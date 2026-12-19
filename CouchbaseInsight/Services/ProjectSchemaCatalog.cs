using System.IO;
using System.Text.Json;
using CouchbaseInsight.Models;

namespace CouchbaseInsight.Services;

internal sealed record CatalogConnection(string Name, DateTimeOffset RefreshedAt, CatalogBucket[] Buckets);
internal sealed record CatalogBucket(string Name, CatalogScope[] Scopes, bool ListingFailed = false);
internal sealed record CatalogScope(string Name, CatalogCollection[] Collections);
internal sealed record CatalogCollection(string Name, CatalogField[]? Fields, bool SamplingUnavailable = false,
    bool IsEmpty = false);
internal sealed record CatalogField(string Name, string Types);

internal sealed class ProjectSchemaCatalog(string directory)
{
    private readonly string _path = Path.Combine(directory, "schema-catalog.json");

    public CatalogConnection[] Load()
    {
        try
        {
            using var stream = File.Open(_path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            var connections = JsonSerializer.Deserialize<CatalogConnection[]>(stream);
            if (connections is null || connections.Any(connection => connection?.Name is null ||
                connection.Buckets is null || connection.Buckets.Any(bucket => bucket?.Name is null ||
                bucket.Scopes is null || bucket.Scopes.Any(scope => scope?.Name is null ||
                scope.Collections is null || scope.Collections.Any(collection => collection?.Name is null ||
                collection.Fields?.Any(field => field?.Name is null || field.Types is null) == true)))))
                throw new JsonException("Invalid schema catalog.");
            return connections;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return [];
        }
    }

    public void Save(IReadOnlyCollection<CatalogConnection> connections)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temporary = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = File.Create(temporary))
                JsonSerializer.Serialize(stream, connections);
            File.Move(temporary, _path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    public static async Task<CatalogConnection> ReadConnectionAsync(
        ICouchbaseService service, ConnectionProfile profile, CatalogConnection? previous,
        Action<string> progress, Action<string> reportFailure, CancellationToken ct)
    {
        await service.ConnectAsync(profile.ToSettings(), ct);
        ct.ThrowIfCancellationRequested();
        progress($"Listing buckets in {profile.Name}");
        var buckets = new List<CatalogBucket>();
        var bucketNames = await service.GetBucketsAsync(ct);
        for (var bucketIndex = 0; bucketIndex < bucketNames.Count; bucketIndex++)
        {
            ct.ThrowIfCancellationRequested();
            var bucket = bucketNames[bucketIndex];
            var oldBucket = previous?.Buckets.FirstOrDefault(item => item.Name == bucket);
            var bucketProgress = $"Bucket {bucketIndex + 1:N0} of {bucketNames.Count:N0}";
            progress($"{bucketProgress} · Listing scopes in {profile.Name} / {bucket}");
            IReadOnlyList<ScopeInfo> scopes;
            try
            {
                scopes = await service.GetScopesAsync(bucket, ct);
                ct.ThrowIfCancellationRequested();
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                reportFailure($"{profile.Name} / {bucket}: {ExceptionReport.Summarize(ex)}");
                buckets.Add(new CatalogBucket(bucket, oldBucket?.Scopes ?? [], ListingFailed: true));
                continue;
            }

            var indexedScopes = new List<CatalogScope>();
            var collectionCount = scopes.Sum(scope => scope.Collections.Count);
            var collectionIndex = 0;
            foreach (var scope in scopes)
            {
                var oldScope = oldBucket?.Scopes.FirstOrDefault(item => item.Name == scope.Name);
                var collections = new List<CatalogCollection>();
                foreach (var collection in scope.Collections)
                {
                    ct.ThrowIfCancellationRequested();
                    var path = $"{profile.Name} / {bucket} / {scope.Name} / {collection}";
                    progress($"{bucketProgress} · Collection {++collectionIndex:N0} of {collectionCount:N0} in bucket" +
                        $"{Environment.NewLine}{path}");
                    var previousFields = oldScope?.Collections.FirstOrDefault(item => item.Name == collection)?.Fields;
                    try
                    {
                        collections.Add(await ReadCollectionAsync(service, bucket, scope.Name, collection,
                            previousFields, ct));
                    }
                    catch (Exception ex) when (!ct.IsCancellationRequested)
                    {
                        reportFailure($"{path}: {ExceptionReport.Summarize(ex)}");
                        collections.Add(new CatalogCollection(collection, previousFields));
                    }
                }
                indexedScopes.Add(new CatalogScope(scope.Name, collections.ToArray()));
            }
            buckets.Add(new CatalogBucket(bucket, indexedScopes.ToArray()));
        }
        ct.ThrowIfCancellationRequested();
        return new CatalogConnection(profile.Name, DateTimeOffset.UtcNow, buckets.ToArray());
    }

    private static async Task<CatalogCollection> ReadCollectionAsync(ICouchbaseService service, string bucket,
        string scope, string collection, CatalogField[]? previousFields, CancellationToken ct)
    {
        try
        {
            var sample = await service.GetCollectionFieldsAsync(bucket, scope, collection, cancellationToken: ct);
            return new CatalogCollection(collection,
                sample.Select(field => new CatalogField(field.Name, field.Types)).ToArray());
        }
        catch (SchemaSamplingUnavailableException) when (!ct.IsCancellationRequested)
        {
            // COUNT(*) can use the item count even when there is no index for a document sample.
            try
            {
                if (await service.CountDocumentsAsync(bucket, scope, collection, ct) == 0)
                    return new CatalogCollection(collection, [], IsEmpty: true);
            }
            catch (Couchbase.CouchbaseException ex) when (CouchbaseService.IsMissingSchemaIndex(ex))
            {
                // Some query services also require an index for the count.
            }
            return new CatalogCollection(collection, previousFields is { Length: > 0 } ? previousFields : null,
                SamplingUnavailable: true);
        }
    }
}

using System.Buffers;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CouchbaseInsight.Models;

namespace CouchbaseInsight.Services;

internal sealed class ProjectArchive(ProjectStore projects, ICredentialStore credentials)
{
    internal const string Extension = ".cbiproject";
    private const int MaxMetadataBytes = 64 * 1024 * 1024;
    private const int MaxFileNameBytes = 1024;
    private const int MaxFiles = 100_000;
    private const string ExportsPrefix = "exports/";
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly Regex DeviceName = new(
        @"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|COM[1-9¹²³]|LPT[1-9¹²³])$", RegexOptions.IgnoreCase);

    internal void Export(WorkspaceProject project, string path, string password)
    {
        RequirePassword(password);
        if (!string.Equals(Path.GetExtension(path), Extension, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Use the {Extension} extension for project archives.");

        var directory = projects.DirectoryFor(project);
        var connections = new ConnectionStore(credentials, directory, project.Id).LoadForExport();
        var manifest = new Metadata(project.Name, connections);
        ValidateMetadata(manifest);
        var files = ProjectFiles(directory).ToArray();
        if (files.Length > MaxFiles) throw new InvalidDataException("The project contains too many files to archive.");

        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                ProjectArchiveEncryption.Write(output, password, payload =>
                {
                    using var writer = new BinaryWriter(payload, Utf8, leaveOpen: true);
                    var metadata = JsonSerializer.SerializeToUtf8Bytes(manifest);
                    try { WriteField(writer, metadata, MaxMetadataBytes); }
                    finally { CryptographicOperations.ZeroMemory(metadata); }

                    writer.Write(files.Length);
                    foreach (var name in files)
                    {
                        using var input = File.OpenRead(ResolveProjectFile(directory, name));
                        WriteField(writer, Utf8.GetBytes(name), MaxFileNameBytes);
                        writer.Write(input.Length);
                        CopyBytes(input, payload, input.Length);
                    }
                });
                output.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    internal WorkspaceProject Import(string path, string password)
    {
        RequirePassword(password);
        using var input = File.OpenRead(path);
        var project = new WorkspaceProject(Guid.NewGuid(), "");
        var directory = projects.DirectoryFor(project);
        var store = new ConnectionStore(credentials, directory, project.Id);
        var createdDirectory = false;
        List<ConnectionProfile>? importedCredentials = null;
        try
        {
            var metadata = ProjectArchiveEncryption.Read(input, password, payload =>
            {
                using var reader = new BinaryReader(payload, Utf8, leaveOpen: true);
                var bytes = ReadField(reader, MaxMetadataBytes);
                Metadata? contents;
                try { contents = JsonSerializer.Deserialize<Metadata>(bytes); }
                finally { CryptographicOperations.ZeroMemory(bytes); }
                ValidateMetadata(contents);

                if (Directory.Exists(directory)) throw new IOException("The new project folder already exists.");
                Directory.CreateDirectory(directory);
                createdDirectory = true;
                ReadFiles(reader, directory, input.Length);
                return contents!;
            });

            importedCredentials = metadata.Connections;
            store.Save(importedCredentials);
            return projects.AddImported(project with { Name = metadata.Name });
        }
        catch
        {
            try
            {
                if (importedCredentials is not null) store.DeleteCredentials(importedCredentials);
            }
            finally
            {
                if (createdDirectory) Directory.Delete(directory, recursive: true);
            }
            throw;
        }
    }

    private static void ReadFiles(BinaryReader reader, string directory, long archiveSize)
    {
        var count = reader.ReadInt32();
        if (count is < 0 or > MaxFiles) throw new InvalidDataException("Invalid project archive file count.");
        for (var index = 0; index < count; index++)
        {
            var name = Utf8.GetString(ReadField(reader, MaxFileNameBytes));
            var path = ResolveProjectFile(directory, name);
            var size = reader.ReadInt64();
            if (size < 0 || size > archiveSize) throw new InvalidDataException("Invalid project archive file size.");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            CopyBytes(reader.BaseStream, output, size);
        }
    }

    private static void ValidateMetadata(Metadata? metadata)
    {
        if (metadata?.Name is null || metadata.Name.Trim() != metadata.Name ||
            ProjectStore.NameError(metadata.Name, []) is not null || metadata.Connections is null ||
            metadata.Connections.Any(profile => profile is null || string.IsNullOrWhiteSpace(profile.Name) ||
                profile.ConnectionString is null || profile.Username is null || profile.Password is null) ||
            metadata.Connections.Select(profile => profile.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()
                != metadata.Connections.Count)
            throw new InvalidDataException("The project archive contains invalid project or connection details.");
    }

    private static IEnumerable<string> ProjectFiles(string directory) =>
        FilesIn(directory, "queries.json", "queries.json.bak")
            .Concat(FilesIn(Path.Combine(directory, "exports")).Where(name =>
                name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)).Select(name => ExportsPrefix + name));

    private static string[] FilesIn(string directory, params string[] include)
    {
        try
        {
            return Directory.EnumerateFiles(directory).Select(Path.GetFileName)
                .Where(name => name is not null && (include.Length == 0 || include.Contains(name, StringComparer.OrdinalIgnoreCase)))
                .Select(name => name!).ToArray();
        }
        catch (DirectoryNotFoundException) { return []; }
    }

    private static string ResolveProjectFile(string directory, string name)
    {
        if (string.Equals(name, "queries.json", StringComparison.OrdinalIgnoreCase))
            return Path.Combine(directory, "queries.json");
        if (string.Equals(name, "queries.json.bak", StringComparison.OrdinalIgnoreCase))
            return Path.Combine(directory, "queries.json.bak");
        if (name.StartsWith(ExportsPrefix, StringComparison.Ordinal))
        {
            var file = name[ExportsPrefix.Length..];
            if (file.EndsWith(".json", StringComparison.OrdinalIgnoreCase) &&
                file.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
                !DeviceName.IsMatch(file.Split('.', 2)[0].TrimEnd()))
                return Path.Combine(directory, "exports", file);
        }
        throw new InvalidDataException("The project archive contains an unexpected file name.");
    }

    private static void WriteField(BinaryWriter writer, byte[] bytes, int limit)
    {
        if (bytes.Length > limit) throw new InvalidDataException("A project archive field is too large.");
        writer.Write(bytes.Length);
        writer.Write(bytes);
    }

    private static byte[] ReadField(BinaryReader reader, int limit)
    {
        var length = reader.ReadInt32();
        if (length < 0 || length > limit) throw new InvalidDataException("Invalid project archive field length.");
        var data = new byte[length];
        reader.BaseStream.ReadExactly(data);
        return data;
    }

    private static void CopyBytes(Stream input, Stream output, long size)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(128 * 1024);
        try
        {
            while (size > 0)
            {
                var count = (int)Math.Min(size, buffer.Length);
                input.ReadExactly(buffer.AsSpan(0, count));
                output.Write(buffer, 0, count);
                size -= count;
            }
        }
        finally { ArrayPool<byte>.Shared.Return(buffer, clearArray: true); }
    }

    private static void RequirePassword(string password)
    {
        if (string.IsNullOrWhiteSpace(password)) throw new ArgumentException("Enter an archive password.");
    }

    private sealed record Metadata(string Name, List<ConnectionProfile> Connections);
}

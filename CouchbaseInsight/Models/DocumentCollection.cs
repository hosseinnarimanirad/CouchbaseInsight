namespace CouchbaseInsight.Models;

public sealed record DocumentCollection(string Bucket, string Scope, string Name)
{
    public string Path => $"{Bucket} / {Scope} / {Name}";
}

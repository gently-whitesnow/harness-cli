namespace Harness.Repository;

/// <summary>Vendor directories are rooted beside Go modules recorded in the Git index.</summary>
internal sealed class GoVendor(IReadOnlyList<TrackedEntry> entries)
{
    private readonly HashSet<string> directories = entries
        .Where(entry => !entry.IsSymbolicLink
            && (entry.Path == "go.mod" || entry.Path.EndsWith("/go.mod", StringComparison.Ordinal)))
        .Select(entry => entry.Path[..^"go.mod".Length] + "vendor")
        .ToHashSet(StringComparer.Ordinal);

    public bool Contains(string path)
    {
        for (var slash = path.LastIndexOf('/'); slash > 0; slash = path.LastIndexOf('/', slash - 1))
        {
            if (directories.Contains(path[..slash]))
            {
                return true;
            }
        }

        return false;
    }
}

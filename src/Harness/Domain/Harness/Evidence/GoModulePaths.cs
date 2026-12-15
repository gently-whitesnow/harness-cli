namespace Harness.Repository;

/// <summary>Go module directories recorded in the Git index.</summary>
internal sealed class GoModulePaths(IReadOnlyList<TrackedEntry> entries)
{
    private readonly HashSet<string> modules = entries
        .Where(IsModuleFile)
        .Select(entry => entry.Path[..^"go.mod".Length])
        .ToHashSet(StringComparer.Ordinal);

    public static bool IsModuleFile(TrackedEntry entry)
        => !entry.IsSymbolicLink
            && (entry.Path == "go.mod" || entry.Path.EndsWith("/go.mod", StringComparison.Ordinal));

    public static bool IsInVendor(string path)
        => path.StartsWith("vendor/", StringComparison.Ordinal)
            || path.Contains("/vendor/", StringComparison.Ordinal);

    public bool ContainsVendor(string path)
        => ParentDirectories(path).Any(directory =>
            directory.EndsWith("vendor/", StringComparison.Ordinal)
            && (directory.Length == "vendor/".Length || directory[^("vendor/".Length + 1)] == '/')
            && modules.Contains(directory[..^"vendor/".Length]));

    public bool ContainsTestData(string path)
    {
        if (IsInVendor(path))
        {
            return false;
        }

        return ParentDirectories(path)
            .SkipWhile(directory => directory != "testdata/" && !directory.EndsWith("/testdata/", StringComparison.Ordinal))
            .Skip(1)
            .Any(modules.Contains);
    }

    private static IEnumerable<string> ParentDirectories(string path)
    {
        for (var slash = path.LastIndexOf('/'); slash >= 0; slash = slash == 0 ? -1 : path.LastIndexOf('/', slash - 1))
        {
            yield return path[..(slash + 1)];
        }

        yield return string.Empty;
    }
}

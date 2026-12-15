using Harness.Repository;

namespace Harness.Infrastructure.Languages.Go;

/// <summary>Resolves Go embed directives over the tracked files in the Git repository.</summary>
internal static class GoEmbedAssets
{
    public static (IReadOnlySet<string> Paths, string? Failure) FindMarkdown(IRepository repository)
    {
        var assets = new HashSet<string>(StringComparer.Ordinal);
        var candidates = repository.TrackedEntries.Where(entry => !entry.IsSymbolicLink
            && entry.Path.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
            && !GoModulePaths.IsInVendor(entry.Path)).ToList();
        if (candidates.Count == 0)
        {
            return (assets, null);
        }

        var patterns = new Dictionary<string, List<GoEmbedPattern>>(StringComparer.Ordinal);
        foreach (var entry in repository.TrackedEntries.Where(IsEmbedSource))
        {
            var (text, failure) = repository.ReadTrackedText(entry);
            if (text is null)
            {
                return (assets, failure ?? $"Could not read '{entry.Path}'.");
            }

            var directives = GoEmbedDirective.Read(text).Select(GoEmbedPattern.Parse).OfType<GoEmbedPattern>().ToList();
            if (directives.Count > 0)
            {
                var directory = entry.Path[..(entry.Path.LastIndexOf('/') + 1)];
                if (!patterns.TryGetValue(directory, out var inDirectory))
                {
                    inDirectory = [];
                    patterns.Add(directory, inDirectory);
                }

                inDirectory.AddRange(directives);
            }
        }

        var modules = repository.TrackedEntries.Where(GoModulePaths.IsModuleFile)
            .Select(entry => entry.Path[..^"go.mod".Length]).ToHashSet(StringComparer.Ordinal);
        assets.UnionWith(candidates.Select(entry => entry.Path).Where(path => Matches(path, patterns, modules)));
        return (assets, null);
    }

    private static bool IsEmbedSource(TrackedEntry entry)
        => !entry.IsSymbolicLink && entry.Path.EndsWith(".go", StringComparison.Ordinal)
            && !GoModulePaths.IsInVendor(entry.Path);

    private static bool Matches(
        string path,
        Dictionary<string, List<GoEmbedPattern>> patterns,
        HashSet<string> modules)
    {
        var segments = path.Split('/');
        var prefixLength = path.Length - segments[^1].Length;
        for (var depth = segments.Length - 1; depth >= 0; depth--)
        {
            var directory = path[..prefixLength];
            if (patterns.TryGetValue(directory, out var local) && local.Any(pattern => pattern.Matches(segments.AsSpan(depth))))
            {
                return true;
            }

            if (depth == 0 || modules.Contains(directory) || segments[depth - 1] is ".git" or ".hg" or ".svn" or ".bzr")
            {
                break;
            }

            prefixLength -= segments[depth - 1].Length + 1;
        }

        return false;
    }
}

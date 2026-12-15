namespace Harness.Tests;

public sealed class GoMarkdownAssetsTests
{
    [Fact]
    public void Testdata_requires_a_tracked_go_module_above_the_directory()
    {
        using var repository = Fixtures.Compliant()
            .WriteFile("server/go.mod", "module example.com/server\n")
            .WriteFile("server/testdata/case.md", "fixture")
            .WriteFile("server/pkg/testdata/nested/case.md", "fixture")
            .WriteFile("server/pkg/testdatabase/notes.md", "document")
            .WriteFile("server/pkg/vendor/lib/testdata/notes.md", "document")
            .WriteFile("other/testdata/notes.md", "document")
            .WriteFile("testdata/notes.md", "document")
            .Commit()
            .WriteFile("other/go.mod", "module example.com/other\n");

        CheckFindings(repository,
            allowed: ["server/testdata/case.md", "server/pkg/testdata/nested/case.md"],
            blocked: ["server/pkg/testdatabase/notes.md", "server/pkg/vendor/lib/testdata/notes.md", "other/testdata/notes.md", "testdata/notes.md"]);
    }

    [Theory]
    [InlineData("one.md", "one.md", "other.md")]
    [InlineData("dir", "dir/sub/one.md", "directory/one.md")]
    [InlineData("dir", "dir/sub/one.md", "dir/.hidden.md")]
    [InlineData("dir", "dir/sub/one.md", "dir/_private/one.md")]
    [InlineData("dir", "dir/sub/one.md", "dir/.private/one.md")]
    [InlineData("dir", "dir/sub/one.md", "dir/_hidden.md")]
    [InlineData("all:dir", "dir/._private/_hidden.md", "other/.hidden.md")]
    [InlineData("*.md", ".hidden.md", "dir/one.md")]
    [InlineData("dir/*.md", "dir/_hidden.md", "dir/deep/one.md")]
    [InlineData("dir/*", "dir/_matched/deep/one.md", "dir/_matched/deep/_hidden.md")]
    [InlineData("all:dir/*", "dir/_matched/deep/_hidden.md", "other/_hidden.md")]
    [InlineData("dir/[a-c]?.md", "dir/bé.md", "dir/de.md")]
    [InlineData("dir/[^a-c].md", "dir/z.md", "dir/a.md")]
    [InlineData("dir/bracket\\[.md", "dir/bracket[.md", "dir/bracket].md")]
    [InlineData("\"with space.md\"", "with space.md", "with.md")]
    [InlineData("`with space.md`", "with space.md", "with.md")]
    [InlineData("\"with\\x20space.md\"", "with space.md", "with.md")]
    [InlineData("\"caf\\u00e9.md\"", "café.md", "cafe.md")]
    [InlineData("\"caf\\xc3\\xa9.md\"", "café.md", "cafe.md")]
    public void Embed_matches_paths_relative_to_the_tracked_go_file(string pattern, string asset, string document)
    {
        using var repository = Fixtures.Compliant()
            .WriteFile("server/go.mod", "module example.com/server\n")
            .WriteFile("server/pkg/assets.go", EmbedSource($"//go:embed {pattern}"))
            .WriteFile($"server/pkg/{asset}", "asset")
            .WriteFile($"server/pkg/{document}", "document")
            .WriteFile($"{asset}", "document outside the package")
            .Commit();

        CheckFindings(repository, allowed: [$"server/pkg/{asset}"], blocked: [$"server/pkg/{document}", asset]);
    }

    [Fact]
    public void Multiple_patterns_and_consecutive_directives_are_combined()
    {
        using var repository = Fixtures.Compliant()
            .WriteFile("assets.go", EmbedSource("//go:embed one.md\t\"two words.md\"\n//go:embed `three words.md`"))
            .WriteFile("one.md", "asset")
            .WriteFile("two words.md", "asset")
            .WriteFile("three words.md", "asset")
            .Commit();

        CheckFindings(repository, allowed: ["one.md", "two words.md", "three words.md"], blocked: []);
    }

    [Fact]
    public void Embed_does_not_cross_a_tracked_nested_module_boundary()
    {
        using var repository = Fixtures.Compliant()
            .WriteFile("go.mod", "module example.com/root\n")
            .WriteFile("assets.go", EmbedSource("//go:embed tree\n//go:embed tree/server/explicit.md"))
            .WriteFile("tree/asset.md", "asset")
            .WriteFile("tree/server/go.mod", "module example.com/server\n")
            .WriteFile("tree/server/assets.go", EmbedSource("//go:embed own.md"))
            .WriteFile("tree/server/own.md", "asset")
            .WriteFile("tree/server/walked.md", "document")
            .WriteFile("tree/server/explicit.md", "document")
            .Commit();

        CheckFindings(repository,
            allowed: ["tree/asset.md", "tree/server/own.md"],
            blocked: ["tree/server/walked.md", "tree/server/explicit.md"]);
    }

    [Fact]
    public void Only_tracked_nonvendor_directive_comments_can_exempt_assets()
    {
        using var repository = Fixtures.Compliant()
            .WriteFile("pkg/vendor/lib/assets.go", EmbedSource("//go:embed vendored.md"))
            .WriteFile("pkg/vendor/lib/vendored.md", "document")
            .WriteFile("assets.go", """
                package example
                const raw = `
                //go:embed raw.md
                `
                /*
                //go:embed block.md
                */
                //go:embed "bad\q.md"
                //go:embed valid-looking.md "unterminated
                //go:embed "no-space.md"extra
                //go:embedding different.md
                //go:embed ../relative.md
                //go:embed [malformed.md
                //go:embed link.md
                """)
            .WriteSymbolicLink("link.md", "README.md")
            .WriteFile("raw.md", "document")
            .WriteFile("block.md", "document")
            .WriteFile("valid-looking.md", "document")
            .WriteFile("no-space.md", "document")
            .WriteFile("different.md", "document")
            .WriteFile("relative.md", "document")
            .WriteFile("malformed.md", "document")
            .WriteFile("untracked-source.md", "document")
            .WriteFile("staged.go", EmbedSource("//go:embed staged.md"))
            .WriteFile("staged.md", "asset")
            .Commit()
            .Remove("staged.go")
            .WriteFile("untracked.go", EmbedSource("//go:embed untracked-source.md"));

        CheckFindings(repository, allowed: ["staged.md"], blocked:
            ["pkg/vendor/lib/vendored.md", "link.md", "raw.md", "block.md", "valid-looking.md",
             "no-space.md", "different.md", "relative.md", "malformed.md", "untracked-source.md"]);
    }

    private static string EmbedSource(string directives)
        => $"package example\nimport \"embed\"\n{directives}\nvar assets embed.FS\n";

    private static void CheckFindings(RepositoryFixture repository, string[] allowed, string[] blocked)
    {
        var run = HarnessCli.Run(repository.Path, "check", "--only", "docs.policy", "--all");
        Assert.Equal(blocked.Length == 0 ? 0 : 1, run.ExitCode);
        const string prefix = "violation  ";
        const string message = ": unexpected tracked Markdown";
        var violations = run.Output.Split('\n').Select(line => line.TrimStart())
            .Where(line => line.StartsWith(prefix, StringComparison.Ordinal) && line.Contains(message, StringComparison.Ordinal))
            .SelectMany(line => line[prefix.Length..line.IndexOf(message, StringComparison.Ordinal)].Split(", "))
            .ToArray();
        Assert.Equal(blocked.Order(StringComparer.Ordinal), violations.Order(StringComparer.Ordinal));
        Assert.Empty(allowed.Intersect(violations, StringComparer.Ordinal));
    }
}

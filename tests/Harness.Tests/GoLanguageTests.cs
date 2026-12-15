using System.Text.Json;

namespace Harness.Tests;

/// <summary>
/// The Go axis of contract 3.1 (ADR-0055): comment density, cross-file repetition, the package
/// DSM and lint suppressions, each read through the compiled CLI on a fixture repository.
/// </summary>
public sealed class GoLanguageTests
{
    private const string Duplication = "duplication.go";

    private const string Complexity = "complexity.go";

    private const string LintSuppressions = "lint-suppressions.go";

    private const string GoModule = "module example.com/app\n\ngo 1.25\n";

    [Fact]
    public void A_repository_without_go_sources_is_not_applicable_to_every_go_check()
    {
        using var repository = Fixtures.Compliant();

        foreach (var check in new[] { Duplication, Complexity, LintSuppressions, "functions.go" })
        {
            var run = HarnessCli.RunVerbose(repository.Path, "check", "--only", check);

            Assert.Equal(0, run.ExitCode);
            Assert.True(run.OutputContains("not applicable"), run.Output);
        }
    }

    [Fact]
    public void A_block_repeated_across_files_with_other_names_is_reported_once_with_both_places()
    {
        using var repository = Fixtures.Compliant()
            .WriteFile("internal/first/build.go", Chain("first", "Build", "v"))
            .WriteFile("internal/second/assemble.go", Chain("second", "Assemble", "w"))
            .Commit();

        var run = HarnessCli.RunVerbose(repository.Path, "check", "--only", Duplication);

        Assert.Equal(1, run.ExitCode);
        Assert.True(run.OutputContains("normalized lines"), run.Output);
        Assert.True(run.OutputContains("internal/first/build.go:"), run.Output);
        Assert.True(run.OutputContains("internal/second/assemble.go:"), run.Output);
    }

    [Fact]
    public void The_package_graph_is_measured_whole_with_the_main_package_as_composition_root()
    {
        using var repository = Packages();

        var run = HarnessCli.RunVerbose(repository.Path, "check", "--only", Complexity);

        Assert.Equal(0, run.ExitCode);
        Assert.True(run.OutputContains("limits: average reachable packages 8.00 packages · largest cyclic group size 0 packages"), run.Output);
        Assert.True(run.OutputContains("average reachable packages: 2.80 packages (14 reachable package pairs / 5 packages"), run.Output);
        Assert.True(run.OutputContains("largest cyclic group size: 0 packages (0.00% of 5 packages)"), run.Output);
        Assert.True(run.OutputContains("scope: 5 authored packages of the tracked go.mod modules (test files are not read; 1 main package [cmd/app] is the composition root)"), run.Output);
    }

    [Theory]
    [InlineData("//go:build ignore\n")]
    [InlineData("//go:build (ignore)\n")]
    [InlineData("  //go:build ignore\n")]
    [InlineData("/* license */\n//go:build ignore\n")]
    [InlineData("//go:build ignore && ignore\n")]
    [InlineData("// +build ignore\n")]
    public void A_file_under_a_build_ignore_constraint_lends_no_edge_and_is_named_in_the_details(string constraint)
    {
        var tool = constraint + "\npackage p4\n\nimport \"example.com/app/internal/p1\"\n\nfunc main() {}\n";
        using var repository = Packages().WriteFile("internal/p4/tool.go", tool).Commit();

        var run = HarnessCli.RunVerbose(repository.Path, "check", "--only", Complexity);

        Assert.Equal(0, run.ExitCode);
        Assert.True(run.OutputContains("average reachable packages: 2.80 packages (14 reachable package pairs / 5 packages"), run.Output);
        Assert.True(run.OutputContains("largest cyclic group size: 0 packages"), run.Output);
        Assert.True(run.OutputContains("build constraints: 1 tracked Go file under a `//go:build ignore` constraint is not read: internal/p4/tool.go"), run.Output);
    }

    [Theory]
    [InlineData("//go:build !ignore\n")]
    [InlineData("//go:build linux || ignore\n")]
    [InlineData("// +build linux ignore\n")]
    public void Other_build_constraints_are_not_evaluated_and_the_file_is_read(string constraint)
    {
        var tool = constraint + "\npackage p4\n\nimport \"example.com/app/internal/p1\"\n";
        using var repository = Packages().WriteFile("internal/p4/tool.go", tool).Commit();

        var run = HarnessCli.RunVerbose(repository.Path, "check", "--only", Complexity);

        Assert.False(run.OutputContains("build constraints:"), run.Output);
        Assert.True(run.OutputContains("largest cyclic group size: 4 packages"), run.Output);
    }

    [Theory]
    [InlineData("/*\n//go:build ignore\n*/\n\n")]
    [InlineData("// +build ignore\n")]
    [InlineData("//go:build !ignore\n// +build ignore\n\n")]
    [InlineData("// +build ignore\n//go:build !ignore\n\n")]
    [InlineData("//go:build linux || ignore\n// +build ignore\n\n")]
    [InlineData("/* license */\n// +build ignore\n\n")]
    [InlineData("/* license */ //go:build ignore\n\n")]
    public void Inactive_ignore_markers_preserve_edges_and_lint_findings(string header)
    {
        var source = header + "package p4\n\nimport \"example.com/app/internal/p1\"\n"
            + "//nolint because legacy\nfunc Tool() int { return p1.One() }\n";
        using var repository = Packages().WriteFile("internal/p4/tool.go", source).Commit();

        var complexity = HarnessCli.RunVerbose(repository.Path, "check", "--only", Complexity);
        var lint = HarnessCli.RunVerbose(repository.Path, "check", "--only", LintSuppressions);

        Assert.Equal(1, complexity.ExitCode);
        Assert.True(complexity.OutputContains("largest cyclic group size: 4 packages"), complexity.Output);
        Assert.False(complexity.OutputContains("build constraints:"), complexity.Output);
        Assert.Equal(1, lint.ExitCode);
        Assert.True(lint.OutputContains("silences every linter"), lint.Output);
    }

    [Fact]
    public void Exceeding_the_declared_ceiling_names_the_hubs_but_never_the_main_package()
    {
        using var repository = Packages(Frame.AllPresent().Settings(
            """{ "complexity.go": { "averageReachableFiles": 2.0, "largestCyclicGroupSize": 0 } }"""));

        var run = HarnessCli.RunVerbose(repository.Path, "check", "--only", Complexity);

        Assert.Equal(1, run.ExitCode);
        Assert.True(run.OutputContains("average reachable packages 2.80 packages exceeds the 2.00 packages the standard allows"), run.Output);
        Assert.True(run.OutputContains("internal/p1: Dependencies from here reach 4 of 5 packages."), run.Output);
        Assert.False(run.OutputContains("cmd/app: Dependencies"), run.Output);
    }

    [Theory]
    [InlineData("module example.com/app // module comment\n")]
    [InlineData("module\texample.com/app\n")]
    [InlineData("  module\t\"example.com/app\"\t// module comment\r\n")]
    [InlineData("module example.com/app// module comment\n")]
    public void Module_whitespace_quotes_and_comments_preserve_import_edges(string declaration)
    {
        using var repository = Packages(Frame.AllPresent().Settings(
            """{ "complexity.go": { "averageReachableFiles": 2.0, "largestCyclicGroupSize": 0 } }"""))
            .WriteFile("go.mod", declaration).Commit();

        var run = HarnessCli.RunVerbose(repository.Path, "check", "--only", Complexity);

        Assert.Equal(1, run.ExitCode);
        Assert.True(run.OutputContains("average reachable packages: 2.80 packages (14 reachable package pairs / 5 packages"), run.Output);
        Assert.True(run.OutputContains("internal/p1: Dependencies from here reach 4 of 5 packages."), run.Output);
    }

    [Fact]
    public void A_go_mod_left_out_of_the_index_makes_the_dsm_incomplete_and_is_named()
    {
        using var repository = Fixtures.Compliant()
            .WriteFile("internal/p1/p1.go", "package p1\n\nfunc One() int { return 1 }\n")
            .Commit()
            .WriteFile("go.mod", GoModule);

        var run = HarnessCli.RunVerbose(repository.Path, "check", "--only", Complexity);

        Assert.Equal(2, run.ExitCode);
        Assert.True(run.OutputContains("no tracked go.mod names a module path"), run.Output);
        Assert.True(run.OutputContains("not in the index  go.mod"), run.Output);
    }

    [Fact]
    public void Nolint_without_linters_or_without_a_reason_is_blocking_and_a_justified_one_passes()
    {
        var source = "package sample\n\nfunc Run() {\n"
            + "\t_ = f() //nolint:errcheck\n"
            + "\t_ = f() //nolint\n"
            + "\t_ = f() //nolint:all // reason\n"
            + "\t_ = f() //nolint:gosec,errcheck // closing a read-only file\n"
            + "\t// nolint is discussed in prose here\n"
            + "}\n\nfunc f() error { return nil }\n";
        using var repository = Fixtures.Compliant().WriteFile("internal/sample/run.go", source).Commit();

        var run = HarnessCli.RunVerbose(repository.Path, "check", "--only", LintSuppressions);

        Assert.Equal(1, run.ExitCode);
        Assert.True(run.OutputContains("internal/sample/run.go:4: silences errcheck at one address via //nolint"), run.Output);
        Assert.True(run.OutputContains("internal/sample/run.go:5: silences every linter via //nolint;"), run.Output);
        Assert.True(run.OutputContains("internal/sample/run.go:6: silences every linter via //nolint:all;"), run.Output);
        Assert.True(run.OutputContains("run.go:7"), run.Output);
        Assert.False(run.OutputContains("run.go:8"), run.Output);
    }

    [Theory]
    [InlineData("//nolint because legacy")]
    [InlineData("//nolint because legacy // explanation")]
    [InlineData("//nolint:all because legacy // explanation")]
    [InlineData("//nolint:all! // explanation")]
    public void Blanket_nolint_directives_remain_blocking_with_trailing_text(string directive)
    {
        using var repository = Fixtures.Compliant()
            .WriteFile("run.go", $"package sample\n{directive}\nfunc Run() {{}}\n").Commit();

        var run = HarnessCli.RunVerbose(repository.Path, "check", "--only", LintSuppressions);

        Assert.Equal(1, run.ExitCode);
        Assert.True(run.OutputContains("run.go:2: silences every linter"), run.Output);
    }

    [Theory]
    [InlineData("//nolintish is ordinary prose")]
    [InlineData("// nolint is ordinary prose")]
    [InlineData("//nolint:errcheck // closing a read-only file")]
    public void Prose_and_justified_specific_nolint_directives_still_pass(string comment)
    {
        using var repository = Fixtures.Compliant()
            .WriteFile("run.go", $"package sample\n{comment}\nfunc Run() {{}}\n").Commit();

        var run = HarnessCli.RunVerbose(repository.Path, "check", "--only", LintSuppressions);

        Assert.Equal(comment.StartsWith("//nolint:", StringComparison.Ordinal) ? 1 : 0, run.ExitCode);
    }

    [Fact]
    public void A_v1_yaml_configuration_prints_repository_wide_switches_and_blocks_a_path_scoped_rule()
    {
        const string config = "linters:\n  disable-all: true\n  disable: [gosec]\nissues:\n  exclude-rules:\n"
            + "    - path: _test\\.go\n      linters:\n        - gosec\n"
            + "    - linters: [errcheck]\n      text: \"Close\"\n"
            + "    - path: internal/legacy/\n"
            + "  exclude-dirs:\n    - internal/generated\n    - .\n"
            + "  exclude-files:\n    - \".*_mock\\\\.go$\"\n";
        using var repository = Fixtures.Compliant()
            .WriteFile("internal/sample/run.go", "package sample\n\nfunc Run() {}\n")
            .WriteFile(".golangci.yml", config)
            .Commit();

        var run = HarnessCli.RunVerbose(repository.Path, "check", "--only", LintSuppressions);

        Assert.Equal(1, run.ExitCode);
        Assert.True(run.OutputContains("every linter is switched off repository-wide via linters.disable-all: true without linters.enable at .golangci.yml:2"), run.Output);
        Assert.True(run.OutputContains("gosec is switched off repository-wide via linters.disable at .golangci.yml:3"), run.Output);
        Assert.True(run.OutputContains(".golangci.yml:6: silences gosec for path `_test\\.go` via issues.exclude-rules at one address"), run.Output);
        Assert.True(run.OutputContains("issues.exclude-rules at .golangci.yml:9 excludes errcheck matching text \"Close\" repository-wide, without a path"), run.Output);
        Assert.True(run.OutputContains("issues.exclude-rules at .golangci.yml:11 excludes every linter repository-wide, for path `internal/legacy/`"), run.Output);
        Assert.True(run.OutputContains(".golangci.yml:13: silences every linter for path `internal/generated` via issues.exclude-dirs at one address"), run.Output);
        Assert.True(run.OutputContains("issues.exclude-dirs at .golangci.yml:14 excludes every linter repository-wide, for path `.`"), run.Output);
        Assert.True(run.OutputContains(".golangci.yml:16: silences every linter for path `.*_mock\\.go$` via issues.exclude-files at one address"), run.Output);
    }

    [Theory]
    [InlineData(".golangci.yml", "issues:\n  exclude-dirs: [internal/legacy]\n")]
    [InlineData(".golangci.yaml", "issues:\n  exclude-dirs: [internal/legacy]\n")]
    [InlineData(".golangci.toml", "[issues]\nexclude-dirs = [\"internal/legacy\"]\n")]
    public void Vendored_golangci_config_is_skipped_and_authored_config_is_read(string name, string config)
    {
        using var repository = Fixtures.Compliant()
            .WriteFile("service/go.mod", GoModule)
            .WriteFile("service/app.go", "package app\n")
            .WriteFile("service/vendor/lib/" + name, config)
            .WriteFile("other/vendor/lib/" + name, config)
            .Commit()
            .WriteFile("other/go.mod", GoModule);

        var run = HarnessCli.RunVerbose(repository.Path, "check", "--only", LintSuppressions);

        Assert.Equal(1, run.ExitCode);
        Assert.True(run.OutputContains("other/vendor/lib/" + name), run.Output);
        Assert.False(run.OutputContains("service/vendor/lib/" + name), run.Output);
    }

    [Fact]
    public void Vendored_go_functions_do_not_enter_duplication_or_function_size()
    {
        var large = "func Large() {\n" + Lines(250, line => $"\t_ = {line} + 1") + "}\n";
        using var repository = Fixtures.Compliant()
            .WriteFile("service/go.mod", GoModule)
            .WriteFile("service/app.go", Chain("app", "Build", "v"))
            .WriteFile("service/vendor/lib/lib.go", Chain("lib", "Assemble", "w") + large)
            .Commit();

        foreach (var check in new[] { Duplication, "functions.go" })
        {
            var run = HarnessCli.RunVerbose(repository.Path, "check", "--only", check);

            Assert.Equal(0, run.ExitCode);
            Assert.False(run.OutputContains("not applicable"), run.Output);
            Assert.True(run.OutputContains("ToolchainIgnored: service/vendor/lib/lib.go"), run.Output);
        }
    }

    [Fact]
    public void A_v2_yaml_configuration_reads_default_none_and_exclusions_rules()
    {
        const string config = "version: \"2\"\nlinters:\n  default: none\n  exclusions:\n    rules:\n"
            + "      - path: internal/legacy/\n        linters: [staticcheck]\n"
            + "      - path: .*\n        text: \"should have comment\"\n"
            + "    paths:\n      - third_party$\n      - ./\n"
            + "    paths-except:\n      - internal/core$\n"
            + "formatters:\n  exclusions:\n    paths:\n      - examples$\n";
        using var repository = Fixtures.Compliant()
            .WriteFile("internal/sample/run.go", "package sample\n\nfunc Run() {}\n")
            .WriteFile(".golangci.yaml", config)
            .Commit();

        var run = HarnessCli.RunVerbose(repository.Path, "check", "--only", LintSuppressions);

        Assert.Equal(1, run.ExitCode);
        Assert.True(run.OutputContains("every linter is switched off repository-wide via linters.default: none without linters.enable at .golangci.yaml:3"), run.Output);
        Assert.True(run.OutputContains(".golangci.yaml:6: silences staticcheck for path `internal/legacy/` via linters.exclusions.rules at one address"), run.Output);
        Assert.True(run.OutputContains("linters.exclusions.rules at .golangci.yaml:8 excludes every linter matching text \"should have comment\" repository-wide, for path `.*`"), run.Output);
        Assert.True(run.OutputContains(".golangci.yaml:11: silences every linter for path `third_party$` via linters.exclusions.paths at one address"), run.Output);
        Assert.True(run.OutputContains("linters.exclusions.paths at .golangci.yaml:12 excludes every linter repository-wide, for path `./`"), run.Output);
        Assert.False(run.OutputContains("internal/core$"), run.Output);
        Assert.False(run.OutputContains("examples$"), run.Output);
    }

    [Fact]
    public void Toml_and_json_configurations_are_read_by_tables_and_by_the_bcl()
    {
        const string toml = "[linters]\ndisable-all = true\nenable = [\"errcheck\"]\n\n[[issues.exclude-rules]]\npath = \"_test\\\\.go\"\nlinters = [\"gosec\"]\n\n"
            + "[issues]\nexclude-dirs = [\"internal/generated\", \".\"]\nexclude-files = [\n  \".*_mock\\\\.go$\",\n]\n";
        const string json = """{ "linters": { "disable-all": true, "exclusions": { "paths": ["third_party$", ".*"] } }, "issues": { "exclude-rules": [ { "path": ".", "linters": ["errcheck"] } ] } }""";
        using var withToml = Fixtures.Compliant()
            .WriteFile("internal/sample/run.go", "package sample\n\nfunc Run() {}\n")
            .WriteFile(".golangci.toml", toml)
            .Commit();
        using var withJson = Fixtures.Compliant()
            .WriteFile("internal/sample/run.go", "package sample\n\nfunc Run() {}\n")
            .WriteFile(".golangci.json", json)
            .Commit();

        var tomlRun = HarnessCli.RunVerbose(withToml.Path, "check", "--only", LintSuppressions);
        var jsonRun = HarnessCli.RunVerbose(withJson.Path, "check", "--only", LintSuppressions);

        Assert.Equal(1, tomlRun.ExitCode);
        Assert.True(tomlRun.OutputContains("linters.disable-all switches off every linter"), tomlRun.Output);
        Assert.True(tomlRun.OutputContains(".golangci.toml:5: silences gosec for path `_test\\.go` via issues.exclude-rules at one address"), tomlRun.Output);
        Assert.True(tomlRun.OutputContains(".golangci.toml:10: silences every linter for path `internal/generated` via issues.exclude-dirs at one address"), tomlRun.Output);
        Assert.True(tomlRun.OutputContains("issues.exclude-dirs at .golangci.toml:10 excludes every linter repository-wide, for path `.`"), tomlRun.Output);
        Assert.True(tomlRun.OutputContains(".golangci.toml:11: silences every linter for path `.*_mock\\.go$` via issues.exclude-files at one address"), tomlRun.Output);
        Assert.Equal(1, jsonRun.ExitCode);
        Assert.True(jsonRun.OutputContains("every linter is switched off repository-wide via linters.disable-all: true without linters.enable at .golangci.json"), jsonRun.Output);
        Assert.True(jsonRun.OutputContains("issues.exclude-rules at .golangci.json excludes errcheck repository-wide, for path `.`"), jsonRun.Output);
        Assert.True(jsonRun.OutputContains(".golangci.json: silences every linter for path `third_party$` via linters.exclusions.paths at one address"), jsonRun.Output);
        Assert.True(jsonRun.OutputContains("linters.exclusions.paths at .golangci.json excludes every linter repository-wide, for path `.*`"), jsonRun.Output);
    }

    [Fact]
    public void Init_on_a_go_repository_writes_the_go_sections_and_the_vet_and_gofmt_hint()
    {
        using var repository = RepositoryFixture.CreateGitRepository()
            .WriteFile("go.mod", GoModule)
            .WriteFile("cmd/app/main.go", "package main\n\nfunc main() {}\n")
            .Commit();

        var run = HarnessCli.Run(repository.Path, "init");

        Assert.Equal(0, run.ExitCode);
        Assert.Contains("Declared go from the tracked sources", run.StandardOutput, StringComparison.Ordinal);
        Assert.Contains("`go vet ./...`", run.StandardOutput, StringComparison.Ordinal);
        Assert.Contains("`gofmt -l`", run.StandardOutput, StringComparison.Ordinal);
        Assert.False(File.Exists(repository.Absolute(".editorconfig")));

        using var document = JsonDocument.Parse(File.ReadAllText(repository.Absolute(".harness.json")));
        var root = document.RootElement;
        Assert.False(root.TryGetProperty("architecture", out _));
        Assert.Equal(["go"], root.GetProperty("applicability").EnumerateObject().Select(axis => axis.Name));
        Assert.Equal(
            ["complexity.go", "adrs.shape", "duplication.go", "functions.go", "verify.entrypoint", "commits"],
            root.GetProperty("settings").EnumerateObject().Select(section => section.Name));
        Assert.Equal(8.0, root.GetProperty("settings").GetProperty("complexity.go").GetProperty("averageReachableFiles").GetDouble());
        Assert.Equal(30, root.GetProperty("settings").GetProperty("duplication.go").GetProperty("windowLines").GetInt32());
        Assert.Equal("required", root.GetProperty("policy").GetProperty("lint-suppressions.go").GetString());
        Assert.False(root.GetProperty("policy").TryGetProperty("duplication.csharp", out _));
    }

    [Fact]
    public void Coverage_prints_the_go_fragment_for_an_undeclared_go_axis()
    {
        const string frame = """
            {
              "version": "latest",
              "settings": { "commits": { "language": "ru", "requireSetup": false } },
              "policy": { "harness.coverage": "required" }
            }
            """;
        using var repository = Fixtures.WithRawFrame(frame)
            .WriteFile("cmd/app/main.go", "package main\n\nfunc main() {}\n")
            .Commit();

        var run = HarnessCli.RunVerbose(repository.Path, "check", "--only", "harness.coverage");

        Assert.Equal(1, run.ExitCode);
        Assert.True(run.OutputContains("1 tracked Go source (cmd/app/main.go) but no `applicability.go` entry"), run.Output);
        Assert.True(run.OutputContains("\"go\": { \"applicable\": true }"), run.Output);
        Assert.True(run.OutputContains("\"complexity.go\": {"), run.Output);
        Assert.True(run.OutputContains("\"lint-suppressions.go\": \"required\""), run.Output);
    }

    [Fact]
    public void Explain_describes_each_go_check_in_its_own_terms()
    {
        using var repository = Fixtures.Compliant();

        var duplication = HarnessCli.Run(repository.Path, "explain", Duplication);
        var complexity = HarnessCli.Run(repository.Path, "explain", Complexity);
        var suppressions = HarnessCli.Run(repository.Path, "explain", LintSuppressions);

        Assert.Equal(0, duplication.ExitCode);
        Assert.True(duplication.OutputContains("predeclared") && duplication.OutputContains("settings.duplication.go"), duplication.Output);
        Assert.Equal(0, complexity.ExitCode);
        Assert.True(complexity.OutputContains("settings.complexity.go") && complexity.OutputContains("refuses an import cycle"), complexity.Output);
        Assert.Equal(0, suppressions.ExitCode);
        Assert.True(suppressions.OutputContains("Every `//nolint` directive blocks")
            && suppressions.OutputContains("settings.lint-suppressions.go.repositoryWide"), suppressions.Output);
    }

    /// <summary>main → p1 → {p2, p3} → p4: reaches 5 + 4 + 2 + 2 + 1 = 14 over 5 packages.</summary>
    private static RepositoryFixture Packages(Frame? frame = null)
        => Fixtures.Compliant(frame ?? Frame.AllPresent())
            .WriteFile("go.mod", GoModule)
            .WriteFile("cmd/app/main.go", "package main\n\nimport \"example.com/app/internal/p1\"\n\nfunc main() { _ = p1.One() }\n")
            .WriteFile("internal/p1/p1.go", "package p1\n\nimport (\n\t\"example.com/app/internal/p2\"\n\t\"example.com/app/internal/p3\"\n)\n\nfunc One() int { return p2.Two() + p3.Three() }\n")
            .WriteFile("internal/p2/p2.go", "package p2\n\nimport \"example.com/app/internal/p4\"\n\nfunc Two() int { return p4.Four() }\n")
            .WriteFile("internal/p3/p3.go", "package p3\n\nimport \"example.com/app/internal/p4\"\n\nfunc Three() int { return p4.Four() }\n")
            .WriteFile("internal/p3/p3_test.go", "package p3\n\nimport \"example.com/app/cmd/app\"\n")
            .WriteFile("internal/p4/p4.go", "package p4\n\nfunc Four() int { return 4 }\n")
            .Commit();

    private static string Chain(string package, string function, string variable)
        => $"package {package}\n\nfunc {function}(x int) int {{\n\t{variable}0 := x\n"
            + Lines(34, line => $"\t{variable}{line} := {variable}{line - 1} + {line}")
            + $"\treturn {variable}34\n}}\n";

    private static string Lines(int count, Func<int, string> line)
        => string.Concat(Enumerable.Range(1, count).Select(number => line(number) + "\n"));
}

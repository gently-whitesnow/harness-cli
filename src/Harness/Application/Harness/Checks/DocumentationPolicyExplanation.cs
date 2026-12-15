namespace Harness.Checks;

/// <summary>Long-form content for `harness explain docs.policy`.</summary>
internal static class DocumentationPolicyExplanation
{
    public const int WordLimit = 1200;

    public static readonly string Text =
        $"""
        Rationale
          Agent navigation drifts when several root instruction documents exist and when
          those documents grow past what fits comfortably in an agent context. This check
          keeps one canonical root instruction document, keeps the agent entry points
          provably identical to it, and keeps durable rationale in one discoverable place.
          The names an agent opens by itself mean the same thing at every depth, so a
          nested document is judged by its name rather than by the directory holding it.

        Rules
          AGENTS.md    required at the root and allowed in any directory: a tracked regular
                       file of at most {WordLimit} words, never a symbolic link. Words are
                       measured instead of physical lines so deleting blank lines cannot game
                       the budget.
          CLAUDE.md    required at the root and allowed beside any AGENTS.md: always a tracked
                       Git symbolic link whose direct relative target is the sibling AGENTS.md.
          README.md    optional human overview at any depth; at most {WordLimit} words.
          README.<language>.md
                       a translation of that overview, named by a BCP 47 tag such as
                       README.ru.md, README.pt-BR.md or README.zh-Hans.md; allowed only beside
                       a tracked README.md in the same directory and carries the same
                       {WordLimit}-word limit.
          SKILL.md     allowed only at skills/<name>/SKILL.md and the agent toolchain
                       mirrors .agents/skills/<name>/SKILL.md and
                       .claude/skills/<name>/SKILL.md; not measured: a skill is a payload
                       loaded on demand for one task, not navigation carried in every context.
          DESIGN.md    allowed at any depth and not measured: a design document is opened
                       for a UI task, and its size is set by the design system it records.
          adrs/**.md   allowed as durable architectural decisions; adrs.shape checks the form.
          forge files  allowed and not measured, only where a forge reads them by itself:
                       {string.Join(", ", ForgeDocuments.CommunityNames.Take(3))},
                       {string.Join(", ", ForgeDocuments.CommunityNames.Skip(3))},
                       pull_request_template.md and issue_template.md in the root, .github/
                       or docs/; *.md in .github/ISSUE_TEMPLATE/, in PULL_REQUEST_TEMPLATE/
                       under those three locations, and in .gitlab/issue_templates/ or
                       .gitlab/merge_request_templates/. Names match without regard to case;
                       the same name anywhere else is ordinary Markdown.
          other *.md   blocking violation by default.

        Evidence
          The check inventories Git-tracked Markdown. Go vendor trees, testdata/ fixtures
          under tracked go.mod files, and assets matched by //go:embed directives in
          tracked Go source outside vendor/ are out of scope. Symbolic links are read from the Git index, so a
          regular-file copy, a chained link, a broken link, an absolute link and a link to
          another target are all distinguishable from a correct direct relative link.
          Non-Markdown contracts such as OpenAPI documents and schemas are out of scope.
          Word counts are measured on the working tree, so an edit is judged before it is
          staged; when a tracked document is absent there, its staged content is used
          instead. A new document is different: until `git add` it is not in the index and
          the check reads it as missing, which the run says in as many words.
          Evidence that cannot be read at all ends the check as incomplete.

        Remediation
          Blocking findings: create AGENTS.md if it is missing, shorten an AGENTS.md or
          README.md that exceeds the word limit (move task procedures to skills/<name>/SKILL.md
          or rationale to adrs/), and replace CLAUDE.md with a direct relative symbolic link,
          for example `ln -sf AGENTS.md CLAUDE.md && git add CLAUDE.md`.
          A translation without an original: add README.md beside it or move the
          translation next to the README.md it translates.
          Unexpected Markdown: remove the document, rename it to the name an agent already
          opens in that directory, fold its navigation into AGENTS.md, move durable rationale
          into a concise decision record under adrs/, or set `policy.docs.policy` to `advisory` or `off`. The
          harness never edits documentation.
        """;
}

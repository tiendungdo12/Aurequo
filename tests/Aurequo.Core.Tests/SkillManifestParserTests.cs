using System.Text;
using Aurequo.Core.Skills;
using FluentAssertions;

namespace Aurequo.Core.Tests;

[TestClass]
public class SkillManifestParserTests
{
    private string _tempDir = null!;

    [TestInitialize]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "AurequoManifestTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    [TestCleanup]
    public void Cleanup()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
        }
    }

    [TestMethod]
    public void ParseContent_FullAgentSkillsStandardWithYamlMetadata_ExtractsAllFields()
    {
        string skillMd = """
            ---
            name: literature-search-openalex
            description: >
              Search scholarly papers and authors
              using the OpenAlex REST API.
            license: Apache-2.0
            compatibility: Requires Python 3.10+ and internet access
            metadata:
              publisher: google
              nested:
                tier: core
            allowed-tools: Bash(python:*) WebFetch Read
            ---

            # Literature Search
            Use this skill to query OpenAlex.
            """;

        var manifest = SkillManifestParser.ParseContent(skillMd, "fallback-id");

        manifest.HasFrontmatter.Should().BeTrue();
        manifest.Name.Should().Be("literature-search-openalex");
        manifest.Description.Should().Be("Search scholarly papers and authors using the OpenAlex REST API.");
        manifest.License.Should().Be("Apache-2.0");
        manifest.Compatibility.Should().Be("Requires Python 3.10+ and internet access");
        manifest.Metadata["publisher"].Should().Be("google");
        manifest.Metadata["nested.tier"].Should().Be("core");
        manifest.AllowedTools.Should().Equal("Bash(python:*)", "WebFetch", "Read");
        manifest.AllowedToolsRaw.Should().Be("Bash(python:*) WebFetch Read");
        manifest.MarkdownBody.Should().Contain("# Literature Search");
        manifest.MarkdownBody.Should().Contain("Use this skill to query OpenAlex.");
    }

    [TestMethod]
    public void ParseContent_JsonMetadataBlockAndFoldedStripDescription_ParsesCorrectly()
    {
        string skillMd = "\uFEFF" +
            "---\r\n" +
            "name: autoglm-browser-agent\r\n" +
            "description: >-\r\n" +
            "  Intelligent browser automation agent.\r\n" +
            "\r\n" +
            "  Supports web tasks.\r\n" +
            "metadata:\r\n" +
            "  {\r\n" +
            "    \"openclaw\": { \"emoji\": \"globe\", \"version\": 2 }\r\n" +
            "  }\r\n" +
            "allowed-tools:\r\n" +
            "  - Browser\r\n" +
            "  - Fetch\r\n" +
            "---\r\n" +
            "\r\n" +
            "## Steps\r\n1. Open page.\r\n";

        var manifest = SkillManifestParser.ParseContent(skillMd, "autoglm-browser-agent");

        manifest.HasFrontmatter.Should().BeTrue();
        manifest.Name.Should().Be("autoglm-browser-agent");
        manifest.Description.Should().Be("Intelligent browser automation agent.\n\nSupports web tasks.");
        manifest.Metadata["openclaw.emoji"].Should().Be("globe");
        manifest.Metadata["openclaw.version"].Should().Be("2");
        manifest.AllowedTools.Should().Equal("Browser", "Fetch");
        manifest.MarkdownBody.Should().Be("## Steps\n1. Open page.\n");
    }

    [TestMethod]
    public void ParseContent_LiteralBlockScalar_PreservesNewlines()
    {
        string skillMd = """
            ---
            name: literal-skill
            description: |-
              Line one
              Line two
            ---
            Body text
            """;

        var manifest = SkillManifestParser.ParseContent(skillMd, "literal-skill");
        manifest.Description.Should().Be("Line one\nLine two");
    }

    [TestMethod]
    public void ParseDirectory_WithoutFrontmatter_ExtractsSummaryAndDelegatesCleanly()
    {
        string skillDir = Path.Combine(_tempDir, "plain-skill");
        Directory.CreateDirectory(skillDir);
        File.WriteAllText(
            Path.Combine(skillDir, "SKILL.md"),
            "# Plain Skill\nA simple skill without frontmatter.",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        var manifest = SkillManifestParser.ParseDirectory(skillDir, "plain-skill");
        var (name, desc) = SkillsScannerService.ParseSkillMetadata(skillDir, "plain-skill");

        manifest.HasFrontmatter.Should().BeFalse();
        manifest.Name.Should().Be("plain-skill");
        manifest.Description.Should().Contain("simple skill without frontmatter");
        name.Should().Be(manifest.Name);
        desc.Should().Be(manifest.Description);
    }

    [TestMethod]
    public void ParseContent_DoubleQuotedEscapedBackslashBeforeN_DecodesWindowsPathWithoutNewline()
    {
        string skillMd = "---\n" +
                         "name: \"C:\\\\new\\\\path\"\n" +
                         "description: \"line1\\nline2 \\\"quoted\\\" \\\\tail\"\n" +
                         "---\n" +
                         "Body";

        var manifest = SkillManifestParser.ParseContent(skillMd, "fallback-id");

        manifest.Name.Should().Be(@"C:\new\path");
        manifest.Description.Should().Be("line1\nline2 \"quoted\" \\tail");
    }

    [TestMethod]
    public void ParseContent_AllowedToolsWithParenthesizedSpaces_PreservesBalancedParentheses()
    {
        string skillMd = """
            ---
            name: tools-test
            description: Tools parsing test
            allowed-tools: Bash(git status) Read "WebFetch(https://example.com)"
            ---
            Body
            """;

        var manifest = SkillManifestParser.ParseContent(skillMd, "tools-test");

        manifest.AllowedTools.Should().Equal(
            "Bash(git status)",
            "Read",
            "WebFetch(https://example.com)");
    }
}

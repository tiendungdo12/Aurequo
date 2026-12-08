using Aurequo.Core.Skills.Sources;
using FluentAssertions;

namespace Aurequo.Core.Tests;

[TestClass]
public sealed class SkillSourceParserTests
{
    [TestMethod]
    public void TryParse_AcceptsGitHubShorthandAndTreeSubpaths()
    {
        SkillSourceUrlParser.TryParse("microsoft/winappCli", out var shorthand, out var shorthandError)
            .Should().BeTrue(shorthandError);
        shorthand.Should().Be(new SkillSourceRef(
            SkillSourceHost.GitHub,
            "https://github.com",
            "microsoft/winappCli",
            null,
            null,
            "https://github.com/microsoft/winappCli"));

        SkillSourceUrlParser.TryParse(
            "https://github.com/microsoft/winappCli/tree/main/plugins/winui/agent-plugin/skills",
            out var treeLink,
            out var treeError).Should().BeTrue(treeError);
        treeLink.Should().NotBeNull();
        treeLink!.Repo.Should().Be("microsoft/winappCli");
        treeLink.Branch.Should().Be("main");
        treeLink.Subpath.Should().Be("plugins/winui/agent-plugin/skills");

        SkillSourceUrlParser.TryParse(
            "https://github.com/microsoft/winappCli/tree/feature%2Fv2/plugins/winui",
            out var slashBranch,
            out var slashBranchError).Should().BeTrue(slashBranchError);
        slashBranch!.Branch.Should().Be("feature/v2");
        slashBranch.Subpath.Should().Be("plugins/winui");
    }

    [TestMethod]
    public void TryParse_AcceptsNestedGitLabProjectsAndSelfHostedTreePaths()
    {
        SkillSourceUrlParser.TryParse("https://gitlab.com/group/subgroup/project", out var gitlab, out var error)
            .Should().BeTrue(error);
        gitlab.Should().NotBeNull();
        gitlab!.Host.Should().Be(SkillSourceHost.GitLab);
        gitlab.Repo.Should().Be("group/subgroup/project");
        gitlab.Branch.Should().BeNull();

        SkillSourceUrlParser.TryParse(
            "https://git.example.test/group/subgroup/project/-/tree/release/skills",
            out var selfHosted,
            out var selfHostedError).Should().BeTrue(selfHostedError);
        selfHosted.Should().NotBeNull();
        selfHosted!.BaseUrl.Should().Be("https://git.example.test");
        selfHosted.Repo.Should().Be("group/subgroup/project");
        selfHosted.Branch.Should().Be("release");
        selfHosted.Subpath.Should().Be("skills");
    }

    [TestMethod]
    public void TryParse_RejectsUnsafeOrUnsupportedLinksWithActionableErrors()
    {
        foreach (string input in new[]
        {
            "",
            "owner",
            "https://github.com/owner/repo?token=secret",
            "http://gitlab.com/group/project",
            "https://user:password@gitlab.com/group/project",
            "https://github.com/owner/repo/tree/main/../private",
            "https://bitbucket.org/team/repo"
        })
        {
            SkillSourceUrlParser.TryParse(input, out var source, out var error).Should().BeFalse(input);
            source.Should().BeNull();
            error.Should().NotBeNullOrWhiteSpace();
        }
    }

    [TestMethod]
    public void PluginDetector_UsesNearestManifestAncestorWithoutAdditionalFetches()
    {
        string? plugin = PluginDetector.DetectPluginName(
            "plugins/winui/agent-plugin/skills/winui-design",
            [
                "plugins/winui/.claude-plugin/plugin.json",
                "plugins/winui/agent-plugin/skills/winui-design/SKILL.md"
            ]);

        plugin.Should().Be("winui");
        PluginDetector.DetectPluginName("skills/local/SKILL.md", [".claude-plugin/plugin.json"])
            .Should().BeNull();
        PluginDetector.DetectPluginName("skills/local", ["plugins/winui/.claude-plugin/plugin.json"])
            .Should().BeNull();
    }
}
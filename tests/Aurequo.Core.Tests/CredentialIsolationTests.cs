using Aurequo.Core.Security;
using FluentAssertions;

namespace Aurequo.Core.Tests;

[TestClass]
public class CredentialIsolationTests
{
    [TestMethod]
    public void GitHubSkillsPatTargetName_HasDedicatedNamespace()
    {
        Win32CredentialStore.GitHubSkillsPatTargetName.Should().Be("Aurequo:Skills:GitHubPat");
        Win32CredentialStore.GitHubSkillsPatTargetName.Should().NotStartWith("copilot-cli/");
        Win32CredentialStore.GitHubSkillsPatTargetName.Should().NotStartWith("copilot-language-server/");
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("   ")]
    public void SaveGitHubSkillsPat_NullOrWhitespace_ThrowsArgumentException(string? invalidPat)
    {
        Action act = () => Win32CredentialStore.SaveGitHubSkillsPat(invalidPat!);
        act.Should().Throw<ArgumentException>();
    }
}

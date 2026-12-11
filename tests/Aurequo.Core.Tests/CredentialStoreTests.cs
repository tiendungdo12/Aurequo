using Aurequo.Core.Security;
using FluentAssertions;

namespace Aurequo.Core.Tests;

[TestClass]
[TestCategory("Integration")]
public class CredentialStoreTests
{
    [TestMethod]
    public void WriteAndDeleteCredential_Roundtrip_Succeeds()
    {
        string testTarget = "Aurequo_Test_Credential_" + Guid.NewGuid().ToString("N");
        const string testUser = "test_user@example.com";
        const string testSecret = "{\"test\": \"payload_123\"}";

        try
        {
            bool writeOk = Win32CredentialStore.WriteCredential(testTarget, testUser, testSecret);
            writeOk.Should().BeTrue("Credential write should succeed");

            string? readBack = Win32CredentialStore.ReadCredential(testTarget);
            readBack.Should().Be(testSecret);

            bool deleteOk = Win32CredentialStore.DeleteCredential(testTarget);
            deleteOk.Should().BeTrue("Credential delete should succeed");

            string? readAfterDelete = Win32CredentialStore.ReadCredential(testTarget);
            readAfterDelete.Should().BeNull();
        }
        finally
        {
            Win32CredentialStore.DeleteCredential(testTarget);
        }
    }

    [TestMethod]
    public void GitHubSkillsPat_SaveReadOverwriteDelete_RoundtripAndCleanup()
    {
        string? originalPat = Win32CredentialStore.ReadGitHubSkillsPat();

        try
        {
            Win32CredentialStore.SaveGitHubSkillsPat("  example_skills_token_v1  ").Should().BeTrue();
            Win32CredentialStore.ReadGitHubSkillsPat().Should().Be("example_skills_token_v1");

            // Overwrite
            Win32CredentialStore.SaveGitHubSkillsPat("example_skills_token_v2").Should().BeTrue();
            Win32CredentialStore.ReadGitHubSkillsPat().Should().Be("example_skills_token_v2");

            // Delete and verify idempotent delete
            Win32CredentialStore.DeleteGitHubSkillsPat().Should().BeTrue();
            Win32CredentialStore.ReadGitHubSkillsPat().Should().BeNull();
            Win32CredentialStore.DeleteGitHubSkillsPat().Should().BeTrue();
        }
        finally
        {
            if (!string.IsNullOrWhiteSpace(originalPat))
            {
                Win32CredentialStore.SaveGitHubSkillsPat(originalPat);
            }
            else
            {
                Win32CredentialStore.DeleteGitHubSkillsPat();
            }
        }
    }
}

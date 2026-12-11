using System.Net;
using System.Security.Cryptography;
using System.Text;
using Aurequo.Core.Models;
using Aurequo.Core.Skills;
using FluentAssertions;

namespace Aurequo.Core.Tests;

[TestClass]
public class GitHubSkillsRegistryServiceTests
{
    private string _tempDir = null!;

    [TestInitialize]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "AurequoRegistryTest_" + Guid.NewGuid().ToString("N"));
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

    private sealed class RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];
        public List<string?> AuthorizationHeaders { get; } = [];
        public List<string?> IfNoneMatchHeaders { get; } = [];
        public List<string?> UserAgentHeaders { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            AuthorizationHeaders.Add(request.Headers.Authorization?.ToString());
            IfNoneMatchHeaders.Add(request.Headers.TryGetValues("If-None-Match", out var inm) ? string.Join(",", inm) : null);
            UserAgentHeaders.Add(request.Headers.UserAgent.ToString());
            return Task.FromResult(responder(request));
        }
    }

    [TestMethod]
    public async Task FetchTree_SendsUserAgent_ParsesRecursiveTree_AndCachesETag()
    {
        string skillMdSha = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf("# Hello"u8);
        string refSha = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf("ref content"u8);

        string treeJson = $$"""
            {
              "sha": "root-tree-sha-1",
              "truncated": false,
              "tree": [
                { "path": "skills/winui-design/SKILL.md", "mode": "100644", "type": "blob", "sha": "{{skillMdSha}}", "size": 7 },
                { "path": "skills/winui-design/references/guide.md", "mode": "100644", "type": "blob", "sha": "{{refSha}}", "size": 11 },
                { "path": ".github/workflows/ci.yml", "mode": "100644", "type": "blob", "sha": "abc", "size": 5 },
                { "path": "skills/.hidden/SKILL.md", "mode": "100644", "type": "blob", "sha": "def", "size": 5 }
              ]
            }
            """;

        var handler = new RecordingHandler(_ =>
        {
            var msg = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(treeJson, Encoding.UTF8, "application/json")
            };
            msg.Headers.TryAddWithoutValidation("ETag", "\"etag-v1\"");
            return msg;
        });

        using var http = new HttpClient(handler);
        string cachePath = Path.Combine(_tempDir, "skills-tree-cache.json");
        var registry = new GitHubSkillsRegistryService(http, cachePath, patProvider: () => null);
        var repo = new SkillSourceRepo { OwnerRepo = "microsoft/win-dev-skills", Branch = "main", IsEnabled = true };

        var results = await registry.RefreshUpstreamAsync([repo], forceRefresh: true);

        results.Should().ContainSingle();
        results[0].FromCache.Should().BeFalse();
        results[0].NotModified.Should().BeFalse();
        results[0].Skills.Should().ContainSingle();
        results[0].Skills[0].SkillId.Should().Be("winui-design");
        results[0].Skills[0].RelativePath.Should().Be("skills/winui-design");
        results[0].Skills[0].Files.Select(f => f.RelativePath).Should().Equal("references/guide.md", "SKILL.md");

        handler.Requests.Should().ContainSingle();
        handler.Requests[0].RequestUri!.ToString().Should().Be("https://api.github.com/repos/microsoft/win-dev-skills/git/trees/main?recursive=1");
        handler.UserAgentHeaders[0].Should().Contain("Aurequo");
        handler.AuthorizationHeaders[0].Should().BeNull();
        File.Exists(cachePath).Should().BeTrue();
        File.ReadAllText(cachePath).Should().Contain("etag-v1");
    }

    [TestMethod]
    public async Task FetchTree_WithETag_SendsIfNoneMatch_AndHandles304NotModified()
    {
        int callCount = 0;
        string skillMdSha = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf("skill body"u8);

        var handler = new RecordingHandler(_ =>
        {
            callCount++;
            if (callCount == 1)
            {
                string json = $$"""
                    {
                      "sha": "tree-1",
                      "truncated": false,
                      "tree": [
                        { "path": "skills/csharp-async/SKILL.md", "type": "blob", "sha": "{{skillMdSha}}", "size": 10 }
                      ]
                    }
                    """;
                var ok = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                };
                ok.Headers.TryAddWithoutValidation("ETag", "W/\"etag-123\"");
                return ok;
            }

            return new HttpResponseMessage(HttpStatusCode.NotModified);
        });

        using var http = new HttpClient(handler);
        string cachePath = Path.Combine(_tempDir, "skills-tree-cache.json");
        var registry = new GitHubSkillsRegistryService(http, cachePath, patProvider: () => null);
        var repo = new SkillSourceRepo { OwnerRepo = "github/awesome-copilot", Branch = "main", IsEnabled = true };

        var first = await registry.RefreshUpstreamAsync([repo], forceRefresh: true);
        var second = await registry.RefreshUpstreamAsync([repo], forceRefresh: true);

        first[0].Skills.Should().ContainSingle();
        second[0].NotModified.Should().BeTrue();
        second[0].FromCache.Should().BeTrue();
        second[0].Skills.Should().ContainSingle();
        second[0].Skills[0].SkillId.Should().Be("csharp-async");
        handler.IfNoneMatchHeaders[1].Should().Be("W/\"etag-123\"");
    }

    [TestMethod]
    public async Task FetchTree_WithPatProvider_AttachesBearerToken()
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{ "sha": "t1", "truncated": false, "tree": [] }""", Encoding.UTF8, "application/json")
        });

        using var http = new HttpClient(handler);
        var registry = new GitHubSkillsRegistryService(http, Path.Combine(_tempDir, "cache.json"), patProvider: () => "  example_test_secret_123  ");
        var repo = new SkillSourceRepo { OwnerRepo = "private/skills", Branch = "main", IsEnabled = true };

        await registry.RefreshUpstreamAsync([repo], forceRefresh: true);

        handler.AuthorizationHeaders[0].Should().Be("Bearer example_test_secret_123");
    }

    [TestMethod]
    public async Task FetchTree_WhenRateLimited403_FallsBackToCachedTreeWithWarning()
    {
        int call = 0;
        string skillMdSha = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf("cached"u8);

        var handler = new RecordingHandler(_ =>
        {
            call++;
            if (call == 1)
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent($$"""
                        {
                          "sha": "t1",
                          "truncated": false,
                          "tree": [
                            { "path": "skills/cached-skill/SKILL.md", "type": "blob", "sha": "{{skillMdSha}}", "size": 6 }
                          ]
                        }
                        """, Encoding.UTF8, "application/json")
                };
            }

            return new HttpResponseMessage(HttpStatusCode.Forbidden);
        });

        using var http = new HttpClient(handler);
        var registry = new GitHubSkillsRegistryService(http, Path.Combine(_tempDir, "cache.json"), patProvider: () => null);
        var repo = new SkillSourceRepo { OwnerRepo = "github/awesome-copilot", Branch = "main", IsEnabled = true };

        await registry.RefreshUpstreamAsync([repo], forceRefresh: true);
        var fallback = await registry.RefreshUpstreamAsync([repo], forceRefresh: true);

        fallback[0].FromCache.Should().BeTrue();
        fallback[0].Skills.Should().ContainSingle(s => s.SkillId == "cached-skill");
        fallback[0].WarningMessage.Should().Contain("403");
    }

    [TestMethod]
    public async Task FetchTree_WhenTruncated_SetsTruncatedFlagAndWarning()
    {
        string skillMdSha = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf("ok"u8);
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent($$"""
                {
                  "sha": "t-trunc",
                  "truncated": true,
                  "tree": [
                    { "path": "skills/sample/SKILL.md", "type": "blob", "sha": "{{skillMdSha}}", "size": 2 }
                  ]
                }
                """, Encoding.UTF8, "application/json")
        });

        using var http = new HttpClient(handler);
        var registry = new GitHubSkillsRegistryService(http, Path.Combine(_tempDir, "cache.json"), patProvider: () => null);
        var repo = new SkillSourceRepo { OwnerRepo = "huge/repo", Branch = "main", IsEnabled = true };

        var results = await registry.RefreshUpstreamAsync([repo], forceRefresh: true);

        results[0].Truncated.Should().BeTrue();
        results[0].WarningMessage.Should().Contain("truncated");
    }

    [TestMethod]
    public void ComputeGitBlobSha1Lf_CrlfAndLfProduceIdenticalGitBlobSha_AndBinaryPreservesBytes()
    {
        byte[] lfBytes = Encoding.UTF8.GetBytes("hello\nworld\n");
        byte[] crlfBytes = Encoding.UTF8.GetBytes("hello\r\nworld\r\n");

        string lfSha = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf(lfBytes);
        string crlfSha = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf(crlfBytes);

        // Verify exact git blob SHA-1 formula: sha1("blob " + len + "\0" + lfBytes)
        byte[] gitObject = [.. Encoding.ASCII.GetBytes($"blob {lfBytes.Length}\0"), .. lfBytes];
        string expectedGitSha = Convert.ToHexStringLower(SHA1.HashData(gitObject));

        lfSha.Should().Be(expectedGitSha);
        crlfSha.Should().Be(lfSha);

        // Binary payload containing 0x00 must NOT strip \r\n
        byte[] binaryA = [0x00, (byte)'\r', (byte)'\n', 0x01];
        byte[] binaryB = [0x00, (byte)'\n', 0x01];
        GitHubSkillsRegistryService.ComputeGitBlobSha1Lf(binaryA)
            .Should().NotBe(GitHubSkillsRegistryService.ComputeGitBlobSha1Lf(binaryB));
    }

    [TestMethod]
    public async Task DownloadSkillToStagingAsync_ShaMismatch_ThrowsAndDoesNotWriteCorruptFile()
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(Encoding.UTF8.GetBytes("tampered content"))
        });

        using var http = new HttpClient(handler);
        var registry = new GitHubSkillsRegistryService(http, Path.Combine(_tempDir, "cache.json"), patProvider: () => null);

        var entry = new UpstreamSkillEntry
        {
            SkillId = "bad-sha-skill",
            SourceRepo = "microsoft/winappCli",
            Branch = "main",
            RelativePath = "plugins/winui/skills/bad-sha-skill",
            SkillMdBlobSha = new string('0', 40),
            Files = [new UpstreamSkillFile("SKILL.md", new string('0', 40), 16)]
        };

        string stagingDir = Path.Combine(_tempDir, ".aurequo-staging-test");
        Func<Task> act = () => registry.DownloadSkillToStagingAsync(entry, stagingDir);

        await act.Should().ThrowAsync<InvalidDataException>();
        File.Exists(Path.Combine(stagingDir, "SKILL.md")).Should().BeFalse();
    }

    [TestMethod]
    public async Task DownloadSkillToStagingAsync_PathTraversalInRelativePath_ThrowsInvalidOperationException()
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var http = new HttpClient(handler);
        var registry = new GitHubSkillsRegistryService(http, Path.Combine(_tempDir, "cache.json"), patProvider: () => null);

        var entry = new UpstreamSkillEntry
        {
            SkillId = "evil-skill",
            SourceRepo = "evil/repo",
            Branch = "main",
            RelativePath = "skills/evil-skill",
            SkillMdBlobSha = "abc",
            Files = [new UpstreamSkillFile("../../outside.txt", "abc", 3)]
        };

        string stagingDir = Path.Combine(_tempDir, ".aurequo-staging-evil");
        Func<Task> act = () => registry.DownloadSkillToStagingAsync(entry, stagingDir);

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [TestMethod]
    public void ComputeLocalFileBlobShas_IgnoresDotFilesAndDotDirectories()
    {
        string skillDir = Path.Combine(_tempDir, "sample-skill");
        Directory.CreateDirectory(Path.Combine(skillDir, "references"));
        Directory.CreateDirectory(Path.Combine(skillDir, ".git"));

        File.WriteAllText(Path.Combine(skillDir, "SKILL.md"), "# Skill");
        File.WriteAllText(Path.Combine(skillDir, "references", "guide.md"), "Guide");
        File.WriteAllText(Path.Combine(skillDir, ".DS_Store"), "finder-junk");
        File.WriteAllText(Path.Combine(skillDir, ".aurequo-skill.json"), "{}");
        File.WriteAllText(Path.Combine(skillDir, ".bundled-version"), "1.0");
        File.WriteAllText(Path.Combine(skillDir, ".git", "HEAD"), "ref: refs/heads/main");
        File.WriteAllText(Path.Combine(skillDir, "references", ".hidden"), "ignore");

        var shas = GitHubSkillsRegistryService.ComputeLocalFileBlobShas(skillDir);

        shas.Keys.Should().BeEquivalentTo("SKILL.md", "references/guide.md");
    }

    [TestMethod]
    public async Task RefreshUpstreamAsync_ConcurrentDisjointRepos_MergesCacheWithoutClobbering_AndDisposeIsIdempotent()
    {
        string shaA = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf("A"u8);
        string shaB = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf("B"u8);

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int inFlight = 0;

        var handler = new AsyncBarrierHandler(async req =>
        {
            if (Interlocked.Increment(ref inFlight) == 2)
            {
                gate.TrySetResult();
            }

            await gate.Task.ConfigureAwait(false);

            bool isRepoA = req.RequestUri!.AbsolutePath.Contains("ownerA/repoA", StringComparison.OrdinalIgnoreCase);
            string json = isRepoA
                ? $$"""{ "sha": "tA", "truncated": false, "tree": [ { "path": "skills/skill-a/SKILL.md", "type": "blob", "sha": "{{shaA}}", "size": 1 } ] }"""
                : $$"""{ "sha": "tB", "truncated": false, "tree": [ { "path": "skills/skill-b/SKILL.md", "type": "blob", "sha": "{{shaB}}", "size": 1 } ] }""";

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        });

        using var http = new HttpClient(handler);
        string cachePath = Path.Combine(_tempDir, "concurrent-cache.json");
        using var registry = new GitHubSkillsRegistryService(http, cachePath, patProvider: () => null);

        var repoA = new SkillSourceRepo { OwnerRepo = "ownerA/repoA", Branch = "main", IsEnabled = true };
        var repoB = new SkillSourceRepo { OwnerRepo = "ownerB/repoB", Branch = "main", IsEnabled = true };

        await Task.WhenAll(
            registry.RefreshUpstreamAsync([repoA], forceRefresh: true),
            registry.RefreshUpstreamAsync([repoB], forceRefresh: true));

        string cacheJson = File.ReadAllText(cachePath);
        cacheJson.Should().Contain("ownera/repoa");
        cacheJson.Should().Contain("ownerb/repob");

        // Verify subsequent non-forced read hits cache for both repos
        var cachedResults = await registry.RefreshUpstreamAsync([repoA, repoB], forceRefresh: false);
        cachedResults.Should().HaveCount(2);
        cachedResults.Should().OnlyContain(r => r.FromCache);

        // Dispose twice safely (idempotent)
        registry.Dispose();
        registry.Dispose();
    }

    [TestMethod]
    public async Task RefreshUpstreamAsync_RootSkillAndNestedSubSkill_DoesNotAbsorbNestedSkillFilesIntoRoot()
    {
        string rootSha = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf("# Root"u8);
        string rootRefSha = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf("root ref"u8);
        string subSha = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf("# Sub"u8);
        string subExtraSha = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf("extra"u8);

        string treeJson = $$"""
            {
              "sha": "root-plus-nested",
              "truncated": false,
              "tree": [
                { "path": "SKILL.md", "type": "blob", "sha": "{{rootSha}}", "size": 6 },
                { "path": "references/root-guide.md", "type": "blob", "sha": "{{rootRefSha}}", "size": 8 },
                { "path": "skills/sub-skill/SKILL.md", "type": "blob", "sha": "{{subSha}}", "size": 5 },
                { "path": "skills/sub-skill/extra.txt", "type": "blob", "sha": "{{subExtraSha}}", "size": 5 }
              ]
            }
            """;

        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(treeJson, Encoding.UTF8, "application/json")
        });

        using var http = new HttpClient(handler);
        using var registry = new GitHubSkillsRegistryService(http, Path.Combine(_tempDir, "nested-tree-cache.json"), patProvider: () => null);
        var repo = new SkillSourceRepo { OwnerRepo = "owner/rootrepo", Branch = "main", IsEnabled = true };

        var results = await registry.RefreshUpstreamAsync([repo], forceRefresh: true);

        results.Should().ContainSingle();
        var skills = results[0].Skills;
        skills.Should().HaveCount(2);

        var rootSkill = skills.Single(s => s.RelativePath == string.Empty);
        rootSkill.SkillId.Should().Be("rootrepo");
        rootSkill.Files.Select(f => f.RelativePath).Should().Equal("references/root-guide.md", "SKILL.md");

        var subSkill = skills.Single(s => s.RelativePath == "skills/sub-skill");
        subSkill.SkillId.Should().Be("sub-skill");
        subSkill.Files.Select(f => f.RelativePath).Should().Equal("extra.txt", "SKILL.md");
    }

    [TestMethod]
    public async Task RefreshUpstreamAsync_WhenStoredPatReturns401OnPublicRepo_FallsBackToAnonymousAndSurfacesWarning()
    {
        string skillSha = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf("# WinUI Design"u8);
        string treeJson = $$"""
            {
              "sha": "public-fallback-tree",
              "truncated": false,
              "tree": [
                { "path": "skills/winui-design/SKILL.md", "type": "blob", "sha": "{{skillSha}}", "size": 14 }
              ]
            }
            """;

        var handler = new RecordingHandler(request =>
        {
            if (request.Headers.Authorization is not null)
            {
                return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(treeJson, Encoding.UTF8, "application/json")
            };
        });

        using var http = new HttpClient(handler);
        using var registry = new GitHubSkillsRegistryService(
            http,
            Path.Combine(_tempDir, "fallback-cache.json"),
            patProvider: () => "expired-pat-123");
        var repo = new SkillSourceRepo { OwnerRepo = "microsoft/winappCli", Branch = "main", IsEnabled = true };

        var results = await registry.RefreshUpstreamAsync([repo], forceRefresh: true);

        results.Should().ContainSingle();
        results[0].Skills.Should().ContainSingle(s => s.SkillId == "winui-design");
        results[0].WarningMessage.Should().NotBeNullOrWhiteSpace();
        results[0].WarningMessage.Should().Contain("401");
        results[0].WarningMessage.Should().Contain("Settings");
        handler.AuthorizationHeaders.Should().Equal("Bearer expired-pat-123", null);
    }

    [TestMethod]
    public async Task GetDefaultBranchAsync_WhenPatAndAnonymousBothFailOnPrivateRepo_ThrowsActionable401Error()
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized));
        using var http = new HttpClient(handler);
        using var registry = new GitHubSkillsRegistryService(
            http,
            Path.Combine(_tempDir, "private-401-cache.json"),
            patProvider: () => "bad-pat-xyz");

        var ex = await FluentActions.Awaiting(() =>
                registry.GetDefaultBranchAsync("org/private-skills"))
            .Should()
            .ThrowAsync<Aurequo.Core.Skills.Sources.SkillSourceException>();

        ex.Which.Kind.Should().Be(Aurequo.Core.Skills.Sources.SkillSourceFailureKind.Unauthorized);
        ex.Which.Message.Should().Contain("HTTP 401");
        ex.Which.Message.Should().Contain("Settings");
        handler.AuthorizationHeaders.Should().Equal("Bearer bad-pat-xyz", null);
    }

    [TestMethod]
    public async Task DownloadSkillToStagingAsync_WhenPatReturns404OnRawGitHub_FallsBackToAnonymousAndSucceeds()
    {
        const string markdown = "# Winapp Ask\nHello world\n";
        byte[] rawBytes = Encoding.UTF8.GetBytes(markdown);
        string expectedSha = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf(rawBytes);

        var handler = new RecordingHandler(request =>
        {
            if (request.Headers.Authorization is not null)
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(rawBytes)
            };
        });

        using var http = new HttpClient(handler);
        using var registry = new GitHubSkillsRegistryService(
            http,
            Path.Combine(_tempDir, "raw-fallback-cache.json"),
            patProvider: () => "expired-pat-xyz");
        var entry = new UpstreamSkillEntry
        {
            SkillId = "winapp-ask",
            SourceHost = Aurequo.Core.Skills.Sources.SkillSourceHost.GitHub,
            SourceUrl = "https://github.com/microsoft/winappCli",
            SourceRepo = "microsoft/winappCli",
            Branch = "main",
            RelativePath = "plugins/winapp/skills/winapp-ask",
            SkillMdBlobSha = expectedSha,
            Files = [new UpstreamSkillFile("SKILL.md", expectedSha, rawBytes.Length)]
        };

        string stagingDir = Path.Combine(_tempDir, "staging-404");
        var verified = await registry.DownloadSkillToStagingAsync(entry, stagingDir);

        verified["SKILL.md"].Should().Be(expectedSha);
        File.ReadAllText(Path.Combine(stagingDir, "SKILL.md")).Should().Be(markdown);
        handler.AuthorizationHeaders.Should().Equal("Bearer expired-pat-xyz", null);
    }

    [TestMethod]
    public async Task DownloadSkillToStagingAsync_CrlfCommittedBlob_AcceptsRawShaAndRecordsLfSha()
    {
        byte[] crlfBytes = Encoding.UTF8.GetBytes("# CRLF Skill\r\nLine 2\r\n");
        string rawSha = GitHubSkillsRegistryService.ComputeGitBlobSha1Raw(crlfBytes);
        string lfSha = GitHubSkillsRegistryService.ComputeGitBlobSha1Lf(crlfBytes);
        rawSha.Should().NotBe(lfSha);

        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(crlfBytes)
        });

        using var http = new HttpClient(handler);
        using var registry = new GitHubSkillsRegistryService(
            http,
            Path.Combine(_tempDir, "crlf-cache.json"),
            patProvider: () => null);
        var entry = new UpstreamSkillEntry
        {
            SkillId = "crlf-skill",
            SourceHost = Aurequo.Core.Skills.Sources.SkillSourceHost.GitHub,
            SourceUrl = "https://github.com/owner/repo",
            SourceRepo = "owner/repo",
            Branch = "main",
            RelativePath = "skills/crlf-skill",
            SkillMdBlobSha = rawSha,
            Files = [new UpstreamSkillFile("SKILL.md", rawSha, crlfBytes.Length)]
        };

        string stagingDir = Path.Combine(_tempDir, "staging-crlf");
        var verified = await registry.DownloadSkillToStagingAsync(entry, stagingDir);

        verified["SKILL.md"].Should().Be(lfSha);
        File.Exists(Path.Combine(stagingDir, "SKILL.md")).Should().BeTrue();
    }

    private sealed class AsyncBarrierHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            responder(request);
    }
}

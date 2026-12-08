using System.Net;
using System.Text;
using Aurequo.Core.Skills;
using Aurequo.Core.Skills.Sources;
using FluentAssertions;

namespace Aurequo.Core.Tests;

[TestClass]
public sealed class GitLabSkillSourceProviderTests
{
    private const string SkillMarkdown = "---\nname: winui-design\ndescription: Design WinUI applications\n---\n# Design\n";
    private const string Readme = "Source documentation";

    [TestMethod]
    public async Task FetchTreeAsync_ResolvesBranchPaginatesAndDownloadsPluginSkill()
    {
        int treePageCount = 0;
        int projectRequestCount = 0;
        int rawRequestCount = 0;
        var tokenSeen = new List<string>();
        using var http = new HttpClient(new RecordingHandler(request =>
        {
            Uri uri = request.RequestUri!;
            if (request.Headers.TryGetValues("PRIVATE-TOKEN", out var tokens))
            {
                tokenSeen.Add(tokens.Single());
            }

            if (Uri.UnescapeDataString(uri.AbsolutePath).EndsWith("/api/v4/projects/group/subgroup/project", StringComparison.OrdinalIgnoreCase))
            {
                projectRequestCount++;
                return Json("{\"default_branch\":\"main\"}");
            }

            if (uri.AbsolutePath.EndsWith("/repository/tree", StringComparison.OrdinalIgnoreCase))
            {
                treePageCount++;
                string page = ParseQuery(uri.Query, "page");
                if (page == "1")
                {
                    var response = Json("""
                        [
                          { "id": "winui-tree", "name": "winui", "type": "tree", "path": "plugins/winui", "size": 0 },
                          { "id": "manifest", "name": "plugin.json", "type": "blob", "path": "plugins/winui/.claude-plugin/plugin.json", "size": 50 },
                          { "id": "skill-md", "name": "SKILL.md", "type": "blob", "path": "plugins/winui/skills/winui-design/SKILL.md", "size": 90 }
                        ]
                        """);
                    response.Headers.TryAddWithoutValidation("X-Next-Page", "2");
                    return response;
                }

                return Json("""
                    [
                      { "id": "readme", "name": "README.md", "type": "blob", "path": "plugins/winui/skills/winui-design/README.md", "size": 20 },
                      { "id": "hidden", "name": "SKILL.md", "type": "blob", "path": ".github/skills/internal/SKILL.md", "size": 10 }
                    ]
                    """);
            }

            if (uri.AbsolutePath.Contains("/repository/files/", StringComparison.OrdinalIgnoreCase))
            {
                rawRequestCount++;
                string decodedPath = Uri.UnescapeDataString(uri.AbsolutePath);
                string fileName = Path.GetFileName(decodedPath.Replace("/raw", string.Empty, StringComparison.OrdinalIgnoreCase));
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(Encoding.UTF8.GetBytes(
                        fileName.Equals("README.md", StringComparison.OrdinalIgnoreCase) ? Readme : SkillMarkdown))
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));

        var provider = new GitLabSkillSourceProvider(http, () => "gitlab-token-test");
        SkillSourceUrlParser.TryParse(
            "https://git.example.test/group/subgroup/project",
            out SkillSourceRef? source,
            out string? parseError).Should().BeTrue(parseError);

        SkillSourceTree tree = await provider.FetchTreeAsync(source!, forceRefresh: true);

        tree.ResolvedBranch.Should().Be("main");
        tree.Skills.Should().ContainSingle();
        UpstreamSkillEntry skill = tree.Skills.Single();
        skill.SkillId.Should().Be("winui-design");
        skill.PluginName.Should().Be("winui");
        skill.RelativePath.Should().Be("plugins/winui/skills/winui-design");
        skill.Files.Select(file => file.RelativePath).Should().BeEquivalentTo("SKILL.md", "README.md");
        treePageCount.Should().Be(2);
        projectRequestCount.Should().Be(1);
        tokenSeen.Should().OnlyContain(token => token == "gitlab-token-test");

        SkillManifest? manifest = await provider.FetchManifestAsync(tree.Source, skill);
        manifest.Should().NotBeNull();
        manifest!.Name.Should().Be("winui-design");
        manifest.Description.Should().Be("Design WinUI applications");

        string staging = Path.Combine(Path.GetTempPath(), "AurequoGitLabImport_" + Guid.NewGuid().ToString("N"));
        try
        {
            IReadOnlyDictionary<string, string> fileShas = await provider.DownloadToStagingAsync(tree.Source, skill, staging);
            File.ReadAllText(Path.Combine(staging, "SKILL.md")).Should().Be(SkillMarkdown);
            File.ReadAllText(Path.Combine(staging, "README.md")).Should().Be(Readme);
            fileShas.Should().ContainKey("SKILL.md").And.ContainKey("README.md");
            rawRequestCount.Should().Be(3);
        }
        finally
        {
            if (Directory.Exists(staging))
            {
                Directory.Delete(staging, recursive: true);
            }
        }
    }

    [TestMethod]
    public async Task FetchTreeAsync_ClassifiesNotFoundAndRateLimitSeparately()
    {
        SkillSourceUrlParser.TryParse("https://gitlab.com/group/project", out SkillSourceRef? source, out _)
            .Should().BeTrue();

        foreach ((HttpStatusCode status, SkillSourceFailureKind expectedKind) in new[]
        {
            (HttpStatusCode.NotFound, SkillSourceFailureKind.NotFound),
            (HttpStatusCode.TooManyRequests, SkillSourceFailureKind.RateLimited),
            (HttpStatusCode.Forbidden, SkillSourceFailureKind.Forbidden)
        })
        {
            using var http = new HttpClient(new RecordingHandler(_ => new HttpResponseMessage(status)));
            var provider = new GitLabSkillSourceProvider(http, () => null);
            var explicitBranch = source! with { Branch = "main" };

            var exception = await FluentActions.Awaiting(() =>
                    provider.FetchTreeAsync(explicitBranch, forceRefresh: true))
                .Should()
                .ThrowAsync<SkillSourceException>();
            exception.Which.Kind.Should().Be(expectedKind);
        }
    }

    [TestMethod]
    public async Task FetchTreeAsync_ReusesFreshTreeCacheUntilForced()
    {
        int requestCount = 0;
        using var http = new HttpClient(new RecordingHandler(_ =>
        {
            requestCount++;
            return Json("[]");
        }));
        var provider = new GitLabSkillSourceProvider(http, () => null, TimeSpan.FromMinutes(5));
        SkillSourceUrlParser.TryParse("https://gitlab.com/group/project/-/tree/main", out SkillSourceRef? source, out _)
            .Should().BeTrue();

        await provider.FetchTreeAsync(source!, forceRefresh: true);
        await provider.FetchTreeAsync(source!);
        requestCount.Should().Be(1);

        await provider.FetchTreeAsync(source!, forceRefresh: true);
        requestCount.Should().Be(2);
    }

    [TestMethod]
    public async Task FetchTreeAsync_WhenStoredTokenReturns401OnPublicRepo_RetriesAnonymouslyAndSucceeds()
    {
        var seenTokens = new List<string?>();
        using var http = new HttpClient(new RecordingHandler(request =>
        {
            string? token = request.Headers.TryGetValues("PRIVATE-TOKEN", out var values) ? values.SingleOrDefault() : null;
            seenTokens.Add(token);
            if (token is not null)
            {
                return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            }

            if (request.RequestUri!.AbsolutePath.EndsWith("/repository/tree", StringComparison.OrdinalIgnoreCase))
            {
                return Json("""
                    [
                      { "id": "skill-1", "name": "SKILL.md", "type": "blob", "path": "skills/winui-design/SKILL.md", "size": 42 }
                    ]
                    """);
            }

            return Json("{\"default_branch\":\"main\"}");
        }));

        var provider = new GitLabSkillSourceProvider(http, () => "expired-gitlab-token");
        SkillSourceUrlParser.TryParse("https://gitlab.com/group/public-skills", out SkillSourceRef? source, out _).Should().BeTrue();

        SkillSourceTree tree = await provider.FetchTreeAsync(source!, forceRefresh: true);

        tree.ResolvedBranch.Should().Be("main");
        tree.Skills.Should().ContainSingle(s => s.SkillId == "winui-design");
        seenTokens.Should().Equal("expired-gitlab-token", null, "expired-gitlab-token", null);
    }

    [TestMethod]
    public async Task FetchTreeAsync_WhenTokenAndAnonymousBothReturn401_ThrowsActionableSettingsMessage()
    {
        var seenTokens = new List<string?>();
        using var http = new HttpClient(new RecordingHandler(request =>
        {
            string? token = request.Headers.TryGetValues("PRIVATE-TOKEN", out var values) ? values.SingleOrDefault() : null;
            seenTokens.Add(token);
            return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        }));

        var provider = new GitLabSkillSourceProvider(http, () => "bad-gitlab-token");
        SkillSourceUrlParser.TryParse("https://gitlab.com/group/private-skills/-/tree/main", out SkillSourceRef? source, out _).Should().BeTrue();

        var ex = await FluentActions.Awaiting(() => provider.FetchTreeAsync(source!, forceRefresh: true))
            .Should()
            .ThrowAsync<SkillSourceException>();

        ex.Which.Kind.Should().Be(SkillSourceFailureKind.Unauthorized);
        ex.Which.Message.Should().Contain("HTTP 401");
        ex.Which.Message.Should().Contain("Settings");
        seenTokens.Should().Equal("bad-gitlab-token", null);
    }

    private static string ParseQuery(string query, string key) =>
        query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => part.Split('=', 2))
            .Where(parts => Uri.UnescapeDataString(parts[0]).Equals(key, StringComparison.OrdinalIgnoreCase))
            .Select(parts => parts.Length > 1 ? Uri.UnescapeDataString(parts[1]) : string.Empty)
            .FirstOrDefault() ?? string.Empty;

    private static HttpResponseMessage Json(string content) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(content, Encoding.UTF8, "application/json")
    };

    private sealed class RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
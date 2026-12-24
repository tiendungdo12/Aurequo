using System.Net;
using System.Text;
using Aurequo.Core.Models;
using Aurequo.Core.Services;
using FluentAssertions;

namespace Aurequo.Core.Tests;

[TestClass]
public class AppUpdateServiceTests
{
    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

        public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        {
            _responder = responder;
        }

        public HttpRequestMessage? LastRequest { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            return Task.FromResult(_responder(request));
        }
    }

    [TestMethod]
    [DataRow("1.0.0", "1.0.1", true)]
    [DataRow("v1.0.0", "v1.1.0", true)]
    [DataRow("v1.0.0", "2.0.0", true)]
    [DataRow("v1.0.0", "1.0.0.0", false)]
    [DataRow("1.0.0", "v1.0.0", false)]
    [DataRow("1.1.0", "1.0.9", false)]
    [DataRow("1.1.0-beta.1", "1.1.0", true)]
    [DataRow("1.1.0", "1.1.0-beta.1", false)]
    [DataRow("1.0.0", "1.1.0-beta.1", true)]
    [DataRow("1.1.0-alpha.1", "1.1.0-beta.1", true)]
    [DataRow("1.0.0", "invalid-tag", false)]
    [DataRow("", "1.0.1", false)]
    public void IsNewerVersion_EvaluatesSemVerPrecedence(string current, string candidate, bool expected)
    {
        AppUpdateService.IsNewerVersion(current, candidate).Should().Be(expected);
    }

    [TestMethod]
    public void SanitizeReleaseUrl_AcceptsOnlyOfficialHttpsRepoUrls()
    {
        AppUpdateService.SanitizeReleaseUrl("https://github.com/tiendungdo12/Aurequo/releases/tag/v1.0.1")
            .Should().Be("https://github.com/tiendungdo12/Aurequo/releases/tag/v1.0.1");

        AppUpdateService.SanitizeReleaseUrl("https://evil.example.com/phish")
            .Should().Be(AppUpdateService.DefaultReleasesPageUrl);

        AppUpdateService.SanitizeReleaseUrl("http://github.com/tiendungdo12/Aurequo/releases/tag/v1.0.1")
            .Should().Be(AppUpdateService.DefaultReleasesPageUrl);

        AppUpdateService.SanitizeReleaseUrl("https://github.com/otheruser/Aurequo/releases")
            .Should().Be(AppUpdateService.DefaultReleasesPageUrl);
    }

    [TestMethod]
    public void ResolveActionUrl_RoutesPerDistributionChannel()
    {
        var result = new AppUpdateCheckResult(
            AppUpdateStatus.UpdateAvailable,
            CurrentVersion: "v1.0.0",
            LatestVersion: "v1.0.1",
            ReleaseUrl: "https://github.com/tiendungdo12/Aurequo/releases/tag/v1.0.1");

        AppUpdateService.ResolveActionUrl(result, AppDistributionChannel.MicrosoftStore)
            .Should().Be(AppUpdateService.DefaultMicrosoftStoreUri);

        AppUpdateService.ResolveActionUrl(result, AppDistributionChannel.Standalone)
            .Should().Be("https://github.com/tiendungdo12/Aurequo/releases/tag/v1.0.1");
    }

    [TestMethod]
    public async Task CheckForUpdateAsync_ReturnsUpdateAvailable_WhenNewerStableReleaseExists()
    {
        const string json = """
            {
              "tag_name": "v1.0.1",
              "name": "Aurequo v1.0.1",
              "body": "Bug fixes and Store sync improvements.",
              "html_url": "https://github.com/tiendungdo12/Aurequo/releases/tag/v1.0.1",
              "published_at": "2026-12-10T10:00:00Z",
              "draft": false,
              "prerelease": false
            }
            """;

        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        });
        using var client = new HttpClient(handler);
        var service = new AppUpdateService(client);

        AppUpdateCheckResult result = await service.CheckForUpdateAsync("v1.0.0", githubToken: "example-test-token-123");

        result.Status.Should().Be(AppUpdateStatus.UpdateAvailable);
        result.CurrentVersion.Should().Be("v1.0.0");
        result.LatestVersion.Should().Be("v1.0.1");
        result.ReleaseTitle.Should().Be("Aurequo v1.0.1");
        result.ReleaseUrl.Should().Be("https://github.com/tiendungdo12/Aurequo/releases/tag/v1.0.1");
        handler.LastRequest!.Headers.Authorization?.Parameter.Should().Be("example-test-token-123");
    }

    [TestMethod]
    public async Task CheckForUpdateAsync_TreatsNotFoundAndPrereleaseAsUpToDate()
    {
        var notFoundHandler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        using var notFoundClient = new HttpClient(notFoundHandler);
        var notFoundResult = await new AppUpdateService(notFoundClient).CheckForUpdateAsync("v1.0.0");
        notFoundResult.Status.Should().Be(AppUpdateStatus.UpToDate);

        const string preJson = """
            {
              "tag_name": "v1.1.0-rc.1",
              "html_url": "https://github.com/tiendungdo12/Aurequo/releases/tag/v1.1.0-rc.1",
              "draft": false,
              "prerelease": true
            }
            """;
        var preHandler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(preJson, Encoding.UTF8, "application/json")
        });
        using var preClient = new HttpClient(preHandler);
        var preResult = await new AppUpdateService(preClient).CheckForUpdateAsync("v1.0.0");
        preResult.Status.Should().Be(AppUpdateStatus.UpToDate);
    }

    [TestMethod]
    public async Task CheckForUpdateAsync_ReturnsErrorOnServerFailureAndSanitizesUntrustedHtmlUrl()
    {
        var errHandler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        using var errClient = new HttpClient(errHandler);
        var errResult = await new AppUpdateService(errClient).CheckForUpdateAsync("v1.0.0");
        errResult.Status.Should().Be(AppUpdateStatus.Error);
        errResult.ErrorMessage.Should().Contain("500");

        const string badUrlJson = """
            {
              "tag_name": "v1.0.2",
              "html_url": "https://attacker.example/malware.exe",
              "draft": false,
              "prerelease": false
            }
            """;
        var badUrlHandler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(badUrlJson, Encoding.UTF8, "application/json")
        });
        using var badUrlClient = new HttpClient(badUrlHandler);
        var okResult = await new AppUpdateService(badUrlClient).CheckForUpdateAsync("v1.0.0");
        okResult.Status.Should().Be(AppUpdateStatus.UpdateAvailable);
        okResult.ReleaseUrl.Should().Be(AppUpdateService.DefaultReleasesPageUrl);
    }

    [TestMethod]
    public async Task CheckForUpdateAsync_FallsBackAnonymously_WhenTokenIsRejectedWith401()
    {
        const string json = """
            {
              "tag_name": "v1.0.2",
              "name": "Aurequo v1.0.2",
              "html_url": "https://github.com/tiendungdo12/Aurequo/releases/tag/v1.0.2",
              "draft": false,
              "prerelease": false
            }
            """;

        int callCount = 0;
        var seenAuthHeaders = new List<string?>();
        var handler = new StubHttpMessageHandler(req =>
        {
            callCount++;
            seenAuthHeaders.Add(req.Headers.Authorization?.Parameter);
            if (req.Headers.Authorization is not null)
            {
                return new HttpResponseMessage(HttpStatusCode.Unauthorized)
                {
                    ReasonPhrase = "Unauthorized"
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        });
        using var client = new HttpClient(handler);
        var service = new AppUpdateService(client);

        AppUpdateCheckResult result = await service.CheckForUpdateAsync("v1.0.1", githubToken: "expired-token-xyz");

        callCount.Should().Be(2);
        seenAuthHeaders.Should().Equal("expired-token-xyz", null);
        result.Status.Should().Be(AppUpdateStatus.UpdateAvailable);
        result.LatestVersion.Should().Be("v1.0.2");
    }

    [TestMethod]
    public void AppSettingsService_PersistsExplicitBackgroundUpdateOptIn()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "AurequoAppUpdateSettings_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(Path.Combine(tempDir, "settings.json"), "{\"EnableAppUpdateChecks\":true}");
            var svc1 = new AppSettingsService(tempDir);
            svc1.Current.EnableBackgroundAppUpdateChecks.Should().BeFalse();

            var checkedAt = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
            svc1.Update(s => s with
            {
                EnableBackgroundAppUpdateChecks = true,
                LastSuccessfulAppUpdateCheckUtc = checkedAt,
                LastNotifiedAppUpdateVersion = "v1.0.3"
            });

            var svc2 = new AppSettingsService(tempDir);
            svc2.Current.EnableBackgroundAppUpdateChecks.Should().BeTrue();
            svc2.Current.LastSuccessfulAppUpdateCheckUtc.Should().Be(checkedAt);
            svc2.Current.LastNotifiedAppUpdateVersion.Should().Be("v1.0.3");
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }
}

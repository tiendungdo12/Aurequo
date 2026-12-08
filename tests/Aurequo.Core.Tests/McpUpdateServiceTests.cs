using System.Net;
using System.Text;
using System.Text.Json;
using Aurequo.Core.Mcp;
using FluentAssertions;

namespace Aurequo.Core.Tests;

[TestClass]
public class McpUpdateServiceTests
{
    private sealed class MockHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }

    [TestMethod]
    public void TryDetectPackageSpec_ParsesNpmAndPyPiCommandsAccurately()
    {
        var npmPinned = new McpServerDefinition
        {
            Id = "context7",
            Transport = McpTransportKind.Stdio,
            Command = "npx",
            Args = ["-y", "@upstash/context7-mcp@1.0.0"]
        };
        McpUpdateService.TryDetectPackageSpec(npmPinned, out McpPackageSpec? npmPinnedSpec).Should().BeTrue();
        npmPinnedSpec!.Ecosystem.Should().Be(McpPackageEcosystem.Npm);
        npmPinnedSpec.PackageName.Should().Be("@upstash/context7-mcp");
        npmPinnedSpec.PinnedVersion.Should().Be("1.0.0");
        npmPinnedSpec.ArgIndex.Should().Be(1);

        var npmFloating = new McpServerDefinition
        {
            Id = "figma-bridge",
            Transport = McpTransportKind.Stdio,
            Command = "npx",
            Args = ["-y", "@gethopp/figma-mcp-bridge"]
        };
        McpUpdateService.TryDetectPackageSpec(npmFloating, out McpPackageSpec? npmFloatSpec).Should().BeTrue();
        npmFloatSpec!.Ecosystem.Should().Be(McpPackageEcosystem.Npm);
        npmFloatSpec.PackageName.Should().Be("@gethopp/figma-mcp-bridge");
        npmFloatSpec.PinnedVersion.Should().BeNull();

        var uvxUnpinned = new McpServerDefinition
        {
            Id = "ida",
            Transport = McpTransportKind.Stdio,
            Command = "uvx",
            Args = ["--exclude-newer=1s", "ida-mcp", "stdio"]
        };
        McpUpdateService.TryDetectPackageSpec(uvxUnpinned, out McpPackageSpec? uvxSpec).Should().BeTrue();
        uvxSpec!.Ecosystem.Should().Be(McpPackageEcosystem.PyPi);
        uvxSpec.PackageName.Should().Be("ida-mcp");
        uvxSpec.PinnedVersion.Should().BeNull();
        uvxSpec.ArgIndex.Should().Be(1);

        var uvxFromPinned = new McpServerDefinition
        {
            Id = "mcp-srv",
            Transport = McpTransportKind.Stdio,
            Command = "uvx",
            Args = ["--from", "mcp-server[cli]==0.4.0", "mcp-server"]
        };
        McpUpdateService.TryDetectPackageSpec(uvxFromPinned, out McpPackageSpec? uvxFromSpec).Should().BeTrue();
        uvxFromSpec!.Ecosystem.Should().Be(McpPackageEcosystem.PyPi);
        uvxFromSpec.PackageName.Should().Be("mcp-server");
        uvxFromSpec.Extras.Should().Be("[cli]");
        uvxFromSpec.PinnedVersion.Should().Be("0.4.0");
        uvxFromSpec.ArgIndex.Should().Be(1);
    }

    [TestMethod]
    public async Task CheckUpdatesAsync_QueriesRegistries_AndBuildsUpdatedDefinition()
    {
        using var http = new HttpClient(new MockHttpHandler(req =>
        {
            string url = req.RequestUri!.AbsoluteUri;
            if (url.Contains("registry.npmjs.org/@upstash/context7-mcp/latest", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"version":"2.1.0"}""", Encoding.UTF8, "application/json")
                };
            }
            if (url.Contains("pypi.org/pypi/ida-mcp/json", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"info":{"version":"0.9.0"}}""", Encoding.UTF8, "application/json")
                };
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));

        var updateService = new McpUpdateService(httpClient: http, enableNetwork: true);

        var npmDef = new McpServerDefinition
        {
            Id = "context7",
            Transport = McpTransportKind.Stdio,
            Command = "npx",
            Args = ["-y", "@upstash/context7-mcp@1.0.0"],
            Env = new Dictionary<string, string> { ["API_KEY"] = "secret" }
        };
        var uvxDef = new McpServerDefinition
        {
            Id = "ida",
            Transport = McpTransportKind.Stdio,
            Command = "uvx",
            Args = ["--exclude-newer=1s", "ida-mcp", "stdio"]
        };

        var items = new McpInventoryItem[]
        {
            new() { CanonicalId = "context7", DisplayName = "context7", PrimaryDefinition = npmDef },
            new() { CanonicalId = "ida", DisplayName = "ida", PrimaryDefinition = uvxDef }
        };

        var results = await updateService.CheckUpdatesAsync(items);

        results["context7"].Status.Should().Be(McpUpdateStatus.UpdateAvailable);
        results["context7"].LatestVersion.Should().Be("2.1.0");
        results["ida"].Status.Should().Be(McpUpdateStatus.UpToDate);
        results["ida"].LatestVersion.Should().Be("0.9.0");

        McpServerDefinition? upgraded = updateService.BuildUpdatedDefinition(npmDef, results["context7"]);
        upgraded.Should().NotBeNull();
        upgraded!.Args.Should().Equal("-y", "@upstash/context7-mcp@2.1.0");
        upgraded.Env["API_KEY"].Should().Be("secret");

        // Pin floating PyPI package via BuildPinnedDefinition & verify CheckSingleServerAsync
        McpUpdateCheckResult singleResult = await updateService.CheckSingleServerAsync(items[1]);
        singleResult.Status.Should().Be(McpUpdateStatus.UpToDate);
        singleResult.LatestVersion.Should().Be("0.9.0");
        McpServerDefinition? pinned = updateService.BuildPinnedDefinition(uvxDef, singleResult);
        pinned.Should().NotBeNull();
        pinned!.Args.Should().Equal("--exclude-newer=1s", "ida-mcp==0.9.0", "stdio");
    }
}

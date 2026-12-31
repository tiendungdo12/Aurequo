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
    public void StartupVersion_UsesOnlyConcreteConfigurationWithoutChecks()
    {
        var def = new McpServerDefinition { Id = "a", Transport = McpTransportKind.Stdio,
            Command = "uvx", Args = ["--from", "pkg[cli]==20261222.0.1", "pkg"] };
        var item = new McpInventoryItem { CanonicalId = "a", DisplayName = "a", PrimaryDefinition = def };
        var cache = new McpVersionCache();
        cache.Resolve(item)!.Value.Should().Be(("20261222.0.1", true));
        var npm = def with { Command = "npx", Args = ["@scope/pkg@v1.2.3"] };
        cache.Resolve(item with { PrimaryDefinition = npm })!.Value.Should().Be(("1.2.3", true));
        foreach (string token in new[] { "pkg", "pkg@latest", "pkg@^1", "pkg@1.x", "pkg@1?token=secret" })
            cache.Resolve(item with { PrimaryDefinition = npm with { Args = [token] } }).Should().BeNull();
    }

    [TestMethod]
    public void StartupVersion_RestoresOnlyLastRegistryVersionForExactFloatingIdentity()
    {
        string path = Path.Combine(AppContext.BaseDirectory, $"versions-{Guid.NewGuid():N}.txt");
        var def = new McpServerDefinition { Id = "ida", Transport = McpTransportKind.Stdio,
            Command = "uvx", Args = ["--exclude-newer=1s", "ida-mcp", "stdio", "secret"] };
        var item = new McpInventoryItem { CanonicalId = "ida", DisplayName = "ida", PrimaryDefinition = def };
        var result = new McpUpdateCheckResult("ida", McpUpdateStatus.UpToDate, McpPackageEcosystem.PyPi,
            "ida-mcp", null, "20261222.0.1", "secret", "private", DateTimeOffset.UtcNow);
        void Save(McpUpdateCheckResult check) => McpVersionCache.Save([item],
            new Dictionary<string, McpUpdateCheckResult> { ["ida"] = check }, path);
        try
        {
            McpVersionCache.Load(path).Resolve(item).Should().BeNull();
            Save(result);
            File.ReadAllText(path).Trim().Should().MatchRegex(@"^[A-F0-9]{64} 20261222\.0\.1$");
            var cache = McpVersionCache.Load(path);
            cache.Resolve(item)!.Value.Should().Be(("20261222.0.1", false));
            cache.Resolve(item with { CanonicalId = "IDA" }).Should().BeNull();
            cache.Resolve(item with { PrimaryDefinition = def with { Args = ["ida-mcp"] } }).Should().BeNull();
            cache.Resolve(item with { PrimaryDefinition = def with { Args = ["ida-mcp==1.0"] } })!.Value.Should().Be(("1.0", true));
            foreach (var status in new[] { McpUpdateStatus.RemoteOnline, McpUpdateStatus.LocalFound,
                McpUpdateStatus.Error, McpUpdateStatus.UpdateAvailable })
            {
                var failed = result with { Status = status, LatestVersion = null };
                Save(failed);
                McpVersionCache.Load(path).Display(item, failed)!.Value.Should().Be(("20261222.0.1", "cached"));
            }
            Save(result with { LatestVersion = "1.2\nsecret" });
            McpVersionCache.Load(path).Resolve(item)!.Value.Should().Be(("20261222.0.1", false));
            var changed = item with { PrimaryDefinition = def with { Env = new Dictionary<string, string> { ["KEY"] = "secret" } } };
            McpVersionCache.Save([changed], new Dictionary<string, McpUpdateCheckResult>(), path);
            File.ReadAllText(path).Should().BeEmpty();
            File.WriteAllText(path, "broken");
            McpVersionCache.Load(path).Resolve(item).Should().BeNull();
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    public void StartupVersion_ReadsOfflineUvxAndNpxWithoutGuessingAmbiguousVersions()
    {
        string root = Path.Combine(AppContext.BaseDirectory, $"offline-{Guid.NewGuid():N}");
        var def = new McpServerDefinition { Id = "ida", Transport = McpTransportKind.Stdio,
            Command = "uvx", Args = ["--exclude-newer=1s", "ida-mcp", "stdio"] };
        var ida = new McpInventoryItem { CanonicalId = "ida", DisplayName = "ida", PrimaryDefinition = def };
        var npm = ida with { CanonicalId = "demo", PrimaryDefinition = def with { Command = "npx", Args = ["-y", "@demo/pkg"] } };
        McpVersionCache Scan() => McpVersionCache.LoadForScan([ida, npm], Path.Combine(root, "cache"), default, root, root);
        void Write(string relative, string text)
        {
            var path = Path.Combine(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }
        try
        {
            Write("uv/cache/archive-v0/a/Lib/site-packages/ida_mcp-20261222.0.1.dist-info/METADATA",
                "Metadata-Version: 2.1\nName: ida-mcp\nVersion: 20261222.0.1\n\n");
            Write("npm-cache/_npx/b/node_modules/@demo/pkg/package.json", """{"name":"@demo/pkg","version":"1.2.3"}""");
            var cache = Scan();
            cache.Display(ida, null)!.Value.Should().Be(("20261222.0.1", "local"));
            cache.Display(npm, null)!.Value.Should().Be(("1.2.3", "local"));
            cache.Display(ida with { PrimaryDefinition = def with { Args = ["ida-mcp==1.0"] } }, null)!.Value.Should().Be(("1.0", "pin"));
            Write("uv/tools/ida-mcp/Lib/site-packages/ida_mcp-2.0.dist-info/METADATA", "Name: ida-mcp\nVersion: 2.0");
            Write("npm-cache/_npx/b/node_modules/@demo/pkg/package.json", """{"name":"other","version":"2.0"}""");
            cache = Scan();
            cache.Display(ida, null)!.Value.Source.Should().Be("unknown");
            cache.Display(npm, null)!.Value.Source.Should().Be("unknown");
        }
        finally { Directory.Delete(root, true); }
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

    [TestMethod]
    public async Task CheckUpdatesAsync_SkipsWebMcpAndLocalBinary_WithoutNetworkPing()
    {
        int httpCallCount = 0;
        using var http = new HttpClient(new MockHttpHandler(req =>
        {
            Interlocked.Increment(ref httpCallCount);
            if (req.RequestUri!.AbsoluteUri.Contains("registry.npmjs.org/@upstash/context7-mcp/latest", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"version":"2.1.0"}""", Encoding.UTF8, "application/json")
                };
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));

        var updateService = new McpUpdateService(httpClient: http, enableNetwork: true);

        var items = new McpInventoryItem[]
        {
            new()
            {
                CanonicalId = "context7",
                DisplayName = "context7",
                PrimaryDefinition = new McpServerDefinition
                {
                    Id = "context7",
                    Transport = McpTransportKind.Stdio,
                    Command = "npx",
                    Args = ["-y", "@upstash/context7-mcp@1.0.0"]
                }
            },
            new()
            {
                CanonicalId = "remote-http",
                DisplayName = "Remote Web MCP",
                PrimaryDefinition = new McpServerDefinition
                {
                    Id = "remote-http",
                    Transport = McpTransportKind.StreamableHttp,
                    Url = "https://mcp.example.invalid/mcp"
                }
            },
            new()
            {
                CanonicalId = "remote-sse",
                DisplayName = "Remote SSE MCP",
                PrimaryDefinition = new McpServerDefinition
                {
                    Id = "remote-sse",
                    Transport = McpTransportKind.Sse,
                    Url = "https://sse.example.invalid/sse"
                }
            },
            new()
            {
                CanonicalId = "nativescreen",
                DisplayName = "Native Screen",
                PrimaryDefinition = new McpServerDefinition
                {
                    Id = "nativescreen",
                    Transport = McpTransportKind.Stdio,
                    Command = @"C:\Users\demo\AppData\Local\Microsoft\WindowsApps\nativescreen.exe",
                    Args = ["--mcp"]
                }
            }
        };

        var results = await updateService.CheckUpdatesAsync(items);

        httpCallCount.Should().Be(1, "only package-managed npm/PyPI MCPs should trigger registry HTTP requests");
        results.Keys.Should().Equal("context7");
        results["context7"].Status.Should().Be(McpUpdateStatus.UpdateAvailable);

        // Single-server check on non-package-managed MCPs returns neutral Unknown without network ping
        McpUpdateCheckResult remoteSingle = await updateService.CheckSingleServerAsync(items[1]);
        remoteSingle.Status.Should().Be(McpUpdateStatus.Unknown);
        McpUpdateCheckResult localSingle = await updateService.CheckSingleServerAsync(items[3]);
        localSingle.Status.Should().Be(McpUpdateStatus.Unknown);
        httpCallCount.Should().Be(1);
    }
}

using System.Net;
using Aurequo.Core.Models;
using Aurequo.Core.Skills;
using Aurequo.Core.Skills.Sources;
using FluentAssertions;

namespace Aurequo.Core.Tests;

[TestClass]
public sealed class GitHubSkillSourceProviderTests
{
    [TestMethod]
    public async Task FetchTreeAsync_ResolvesDefaultBranchAndAnnotatesHostMetadata()
    {
        var registry = new FakeGitHubRegistry { DefaultBranch = "release/v2" };
        var provider = new GitHubSkillSourceProvider(registry);
        SkillSourceUrlParser.TryParse("https://github.com/owner/repo", out SkillSourceRef? source, out _)
            .Should().BeTrue();

        SkillSourceTree tree = await provider.FetchTreeAsync(source!, forceRefresh: true);

        registry.DefaultBranchLookups.Should().Equal("owner/repo");
        registry.LastRepo.Should().NotBeNull();
        registry.LastRepo!.Branch.Should().Be("release/v2");
        tree.ResolvedBranch.Should().Be("release/v2");
        tree.Skills.Should().ContainSingle();
        tree.Skills[0].SourceHost.Should().Be(SkillSourceHost.GitHub);
        tree.Skills[0].SourceUrl.Should().Be("https://github.com/owner/repo");
    }

    [TestMethod]
    public async Task FetchTreeAsync_MapsRepositoryNotFoundToTypedMissingSource()
    {
        var registry = new FakeGitHubRegistry
        {
            ResultStatusCode = (int)HttpStatusCode.NotFound
        };
        var provider = new GitHubSkillSourceProvider(registry);
        SkillSourceUrlParser.TryParse("https://github.com/owner/repo/tree/main/skills", out SkillSourceRef? source, out _)
            .Should().BeTrue();

        var exception = await FluentActions.Awaiting(() => provider.FetchTreeAsync(source!, forceRefresh: true))
            .Should()
            .ThrowAsync<SkillSourceException>();
        exception.Which.Kind.Should().Be(SkillSourceFailureKind.NotFound);
    }

    private sealed class FakeGitHubRegistry : IGitHubSkillsRegistryService
    {
        private readonly UpstreamSkillEntry _skill = new()
        {
            SkillId = "sample-skill",
            SourceRepo = "owner/repo",
            Branch = "release/v2",
            RelativePath = "skills/sample-skill",
            SkillMdBlobSha = "blob-sha",
            TreeSha = "tree-sha",
            Files = Array.Empty<UpstreamSkillFile>()
        };

        public string DefaultBranch { get; init; } = "main";
        public int? ResultStatusCode { get; init; }
        public List<string> DefaultBranchLookups { get; } = [];
        public SkillSourceRepo? LastRepo { get; private set; }

        public Task<string> GetDefaultBranchAsync(string ownerRepo, CancellationToken cancellationToken = default)
        {
            DefaultBranchLookups.Add(ownerRepo);
            return Task.FromResult(DefaultBranch);
        }

        public Task<IReadOnlyList<RepoTreeFetchResult>> RefreshUpstreamAsync(
            IReadOnlyList<SkillSourceRepo> repos,
            bool forceRefresh = false,
            CancellationToken cancellationToken = default)
        {
            SkillSourceRepo repo = repos.Single();
            LastRepo = repo;
            var result = new RepoTreeFetchResult(
                repo.OwnerRepo,
                repo.Branch,
                ResultStatusCode is null ? new[] { _skill with { Branch = repo.Branch } } : Array.Empty<UpstreamSkillEntry>(),
                FromCache: false,
                NotModified: false,
                Truncated: false,
                WarningMessage: ResultStatusCode is null ? null : "GitHub returned NotFound",
                HttpStatusCode: ResultStatusCode);
            return Task.FromResult<IReadOnlyList<RepoTreeFetchResult>>(new[] { result });
        }

        public async Task<IReadOnlyList<UpstreamSkillEntry>> GetUpstreamSkillsAsync(
            IReadOnlyList<SkillSourceRepo> repos,
            bool forceRefresh = false,
            CancellationToken cancellationToken = default) =>
            (await RefreshUpstreamAsync(repos, forceRefresh, cancellationToken)).SelectMany(result => result.Skills).ToArray();

        public Task<SkillManifest?> FetchSkillManifestAsync(UpstreamSkillEntry skill, CancellationToken cancellationToken = default) =>
            Task.FromResult<SkillManifest?>(null);

        public Task<IReadOnlyDictionary<string, string>> DownloadSkillToStagingAsync(
            UpstreamSkillEntry skill,
            string stagingDirectory,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>());
    }
}
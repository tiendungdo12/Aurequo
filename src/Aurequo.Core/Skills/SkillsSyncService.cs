using System.Text.Json;
using Aurequo.Core.Models;
using Aurequo.Core.Skills.Sources;

namespace Aurequo.Core.Skills;

/// <summary>
/// Synchronizes Agent Skills to global and workspace targets using staging directories and atomic swaps,
/// enforcing structural built-in write/delete locks via <see cref="SkillSafetyGuard"/>.
/// </summary>
public interface ISkillsSyncService
{
    Task<bool> InstallSkillAsync(
        SkillItem skill,
        SkillTargetInstance target,
        CancellationToken cancellationToken = default);

    Task<bool> UpdateSkillAsync(
        SkillItem skill,
        SkillTargetInstance target,
        CancellationToken cancellationToken = default);

    Task<bool> UninstallSkillAsync(
        string skillId,
        SkillTargetInstance target,
        CancellationToken cancellationToken = default);

    Task<bool> KeepSkillAsLocalAsync(
        SkillItem skill,
        SkillTargetInstance target,
        CancellationToken cancellationToken = default);

    Task<int> UpdateAllAsync(
        AppSettings settings,
        CancellationToken cancellationToken = default);

}

public class SkillsSyncService : ISkillsSyncService
{
    private static readonly JsonSerializerOptions MetaJsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly ISkillsScannerService _scanner;
    private readonly IGitHubSkillsRegistryService _registry;
    private readonly ISkillSourceProviderResolver _providers;
    private readonly string? _userProfileOverride;

    public SkillsSyncService() : this(null, null, null) { }

    public SkillsSyncService(
        ISkillsScannerService? scanner,
        IGitHubSkillsRegistryService? registry = null,
        string? userProfileOverride = null,
        ISkillSourceProviderResolver? providers = null)
    {
        _registry = registry ?? new GitHubSkillsRegistryService();
        _providers = providers ?? new SkillSourceProviderResolver(
        [
            new GitHubSkillSourceProvider(_registry),
            new GitLabSkillSourceProvider()
        ]);
        _userProfileOverride = string.IsNullOrWhiteSpace(userProfileOverride) ? null : userProfileOverride;
        _scanner = scanner ?? new SkillsScannerService(_registry, _userProfileOverride, _providers);
    }

    public Task<bool> InstallSkillAsync(
        SkillItem skill,
        SkillTargetInstance target,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(skill);
        ArgumentNullException.ThrowIfNull(target);
        return InstallOrUpdateToTargetAsync(skill, target, cancellationToken);
    }

    public Task<bool> UpdateSkillAsync(
        SkillItem skill,
        SkillTargetInstance target,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(skill);
        ArgumentNullException.ThrowIfNull(target);
        return InstallOrUpdateToTargetAsync(skill, target, cancellationToken);
    }

    public Task<bool> UninstallSkillAsync(
        string skillId,
        SkillTargetInstance target,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);

        string destDir = string.IsNullOrWhiteSpace(skillId)
            ? target.RootPath
            : Path.Combine(target.RootPath, skillId);

        SkillSafetyGuard.VerifySafetyPath(
            target.RootPath,
            skillId,
            destDir,
            target.IsReadOnly,
            _userProfileOverride);

        if (Directory.Exists(destDir))
        {
            Directory.Delete(destDir, recursive: true);
            return Task.FromResult(true);
        }

        return Task.FromResult(false);
    }

    public Task<bool> KeepSkillAsLocalAsync(
        SkillItem skill,
        SkillTargetInstance target,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(skill);
        ArgumentNullException.ThrowIfNull(target);
        cancellationToken.ThrowIfCancellationRequested();
        if (target.IsReadOnly || skill.IsBuiltIn)
        {
            throw new InvalidOperationException($"The skill '{skill.Name}' is read-only and cannot be changed to local.");
        }
        if (!skill.InstalledPaths.TryGetValue(target.TargetId, out string? installedPath)
            || !Directory.Exists(installedPath))
        {
            return Task.FromResult(false);
        }

        SkillSafetyGuard.VerifySafetyPath(
            target.RootPath,
            skill.Id,
            installedPath,
            target.IsReadOnly,
            _userProfileOverride);
        string metadataPath = Path.Combine(installedPath, ".aurequo-skill.json");
        if (!File.Exists(metadataPath))
        {
            return Task.FromResult(false);
        }

        File.Delete(metadataPath);
        return Task.FromResult(true);
    }

    public async Task<int> UpdateAllAsync(
        AppSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        SkillsScanResult scan = await _scanner.ScanAsync(settings, forceRefresh: false, cancellationToken).ConfigureAwait(false);
        int updatedCount = 0;

        foreach (SkillItem skill in scan.Skills)
        {
            foreach (SkillTargetInstance target in skill.TargetInstances)
            {
                cancellationToken.ThrowIfCancellationRequested();

                // Update ONLY UpdateAvailable targets; never overwrite ModifiedLocally, BuiltInReadOnly, or ProjectCustomProtected
                if (skill.GetStatus(target.TargetId) == SkillUpdateStatus.UpdateAvailable)
                {
                    if (await UpdateSkillAsync(skill, target, cancellationToken).ConfigureAwait(false))
                    {
                        updatedCount++;
                    }
                }
            }
        }

        return updatedCount;
    }


    private async Task<bool> InstallOrUpdateToTargetAsync(
        SkillItem skill,
        SkillTargetInstance target,
        CancellationToken cancellationToken)
    {
        skill.InstalledPaths.TryGetValue(target.TargetId, out string? existingInstalledPath);
        string destDir = Path.Combine(target.RootPath, skill.Id);

        SkillSafetyGuard.VerifySafetyPath(
            target.RootPath,
            skill.Id,
            existingInstalledPath ?? destDir,
            target.IsReadOnly,
            _userProfileOverride);

        Directory.CreateDirectory(target.RootPath);

        string stagingDir = Path.Combine(target.RootPath, $".aurequo-staging-{skill.Id}-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(stagingDir);

            IReadOnlyDictionary<string, string> fileBlobShas;
            if (skill.UpstreamFiles.Count > 0)
            {
                var upstreamEntry = new UpstreamSkillEntry
                {
                    SkillId = skill.Id,
                    SourceHost = skill.SourceHost,
                    SourceUrl = skill.SourceUrl,
                    PluginName = skill.PluginName,
                    SourceRepo = skill.SourceRepo,
                    Branch = string.IsNullOrWhiteSpace(skill.Branch) ? "main" : skill.Branch,
                    RelativePath = skill.RelativeSourcePath,
                    SkillMdBlobSha = skill.UpstreamSkillMdBlobSha ?? string.Empty,
                    TreeSha = skill.UpstreamTreeSha,
                    Files = skill.UpstreamFiles
                };

                if (!TryCreateSourceRef(skill, upstreamEntry, out SkillSourceRef? source))
                {
                    throw new InvalidOperationException($"The source metadata for skill '{skill.Name}' is invalid.");
                }

                ISkillSourceProvider provider = _providers.GetProvider(skill.SourceHost);
                fileBlobShas = await provider.DownloadToStagingAsync(
                    source!,
                    upstreamEntry,
                    stagingDir,
                    cancellationToken)
                    .ConfigureAwait(false);

                var metadata = new AurequoSkillMetadata
                {
                    SchemaVersion = 1,
                    SkillId = skill.Id,
                    SourceHost = skill.SourceHost,
                    SourceUrl = skill.SourceUrl,
                    PluginName = skill.PluginName,
                    SourceRepo = skill.SourceRepo,
                    Branch = upstreamEntry.Branch,
                    RelativePath = skill.RelativeSourcePath,
                    UpstreamTreeSha = skill.UpstreamTreeSha,
                    SkillMdBlobSha = skill.UpstreamSkillMdBlobSha,
                    FileBlobShas = new Dictionary<string, string>(fileBlobShas, StringComparer.OrdinalIgnoreCase),
                    InstalledAtUtc = DateTimeOffset.UtcNow
                };

                string metaJson = JsonSerializer.Serialize(metadata, MetaJsonOptions);
                await File.WriteAllTextAsync(Path.Combine(stagingDir, ".aurequo-skill.json"), metaJson, cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                string? localSourceDir = skill.InstalledPaths.Values.FirstOrDefault(Directory.Exists);
                if (string.IsNullOrWhiteSpace(localSourceDir))
                {
                    throw new FileNotFoundException($"No upstream files or local source directory found for skill '{skill.Id}'.");
                }

                CopyDirectory(localSourceDir, stagingDir);
            }

            // Atomic swap into destination directory (same volume as target.RootPath)
            if (Directory.Exists(destDir))
            {
                SkillSafetyGuard.VerifySafetyPath(target.RootPath, skill.Id, destDir, target.IsReadOnly, _userProfileOverride);

                string backupDir = Path.Combine(target.RootPath, $".aurequo-backup-{skill.Id}-{Guid.NewGuid():N}");
                Directory.Move(destDir, backupDir);
                try
                {
                    Directory.Move(stagingDir, destDir);
                }
                catch
                {
                    if (!Directory.Exists(destDir) && Directory.Exists(backupDir))
                    {
                        Directory.Move(backupDir, destDir);
                    }
                    throw;
                }

                TryDeleteDirectory(backupDir);
            }
            else
            {
                Directory.Move(stagingDir, destDir);
            }

            return true;
        }
        finally
        {
            TryDeleteDirectory(stagingDir);
        }
    }

    private static bool TryCreateSourceRef(
        SkillItem skill,
        UpstreamSkillEntry entry,
        out SkillSourceRef? source)
    {
        string input = string.IsNullOrWhiteSpace(skill.SourceUrl)
            ? skill.SourceRepo
            : skill.SourceUrl;
        if (!SkillSourceUrlParser.TryParse(input, out SkillSourceRef? parsed, out _)
            || parsed is null
            || parsed.Host != skill.SourceHost)
        {
            source = null;
            return false;
        }

        source = parsed with
        {
            Repo = skill.SourceRepo,
            Branch = entry.Branch,
            Subpath = null,
            SourceUrl = skill.SourceUrl ?? parsed.SourceUrl
        };
        return true;
    }

    private static void CopyDirectory(string sourceDir, string destinationDir)
    {
        Directory.CreateDirectory(destinationDir);

        foreach (string file in Directory.GetFiles(sourceDir))
        {
            string fileName = Path.GetFileName(file);
            if (fileName.Equals(".bundled-version", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            File.Copy(file, Path.Combine(destinationDir, fileName), overwrite: true);
        }

        foreach (string directory in Directory.GetDirectories(sourceDir))
        {
            string dirName = Path.GetFileName(directory);
            if (dirName.StartsWith('.'))
            {
                continue;
            }

            CopyDirectory(directory, Path.Combine(destinationDir, dirName));
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
        }
    }
}

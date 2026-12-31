using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Aurequo.Core.Mcp;
using Aurequo.Core.Models;
using Aurequo.Core.Services;
using Aurequo.Core.Skills;
using Aurequo.Core.Skills.Sources;

namespace Aurequo.Core.Serialization;

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNameCaseInsensitive = true,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class AppSettingsJsonContext : JsonSerializerContext;

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNameCaseInsensitive = true,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(AurequoSkillMetadata))]
internal sealed partial class SkillMetadataJsonContext : JsonSerializerContext;

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(AurequoSkillMetadata))]
internal sealed partial class SkillMetadataWriteJsonContext : JsonSerializerContext;

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(McpStashStore.StashDocument))]
internal sealed partial class McpStashJsonContext : JsonSerializerContext
{
    public static readonly McpStashJsonContext Relaxed = new(new JsonSerializerOptions
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    });
}

[JsonSerializable(typeof(ShellLaunchOptions.IpcPayloadDto))]
internal sealed partial class IpcPayloadJsonContext : JsonSerializerContext;

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(GitHubSkillsRegistryService.SkillsTreeCacheDocument))]
internal sealed partial class GitHubCacheJsonContext : JsonSerializerContext;

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(GitHubSkillsRegistryService.GitHubTreeResponse))]
internal sealed partial class GitHubApiJsonContext : JsonSerializerContext;

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(GitLabSkillSourceProvider.GitLabTreeNode[]))]
internal sealed partial class GitLabApiJsonContext : JsonSerializerContext;

[JsonSourceGenerationOptions(
    PropertyNameCaseInsensitive = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(InventorySnapshotStore.SnapshotDocument))]
internal sealed partial class InventorySnapshotJsonContext : JsonSerializerContext;

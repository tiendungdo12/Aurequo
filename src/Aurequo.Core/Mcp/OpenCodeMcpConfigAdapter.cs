using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Aurequo.Core.Mcp;

/// <summary>
/// Surgical JSONC MCP configuration adapter for OpenCode (<c>~/.config/opencode/opencode.jsonc</c>
/// or <c>opencode.json</c>). Supports both v2 (<c>mcp.servers.&lt;id&gt;</c> with <c>disabled</c>)
/// and legacy v1 (<c>mcp.&lt;id&gt;</c> with <c>enabled</c>) schemas while preserving comments and trailing commas.
/// </summary>
public sealed class OpenCodeMcpConfigAdapter : IMcpConfigAdapter
{
    private static readonly string[] V2ServersPath = ["mcp", "servers"];
    private static readonly string[] LegacyMcpPath = ["mcp"];

    private static readonly JsonDocumentOptions ParseOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly HashSet<string> CanonicalKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "type",
        "command",
        "cwd",
        "environment",
        "env",
        "url",
        "headers",
        "disabled",
        "enabled",
        "timeout"
    };

    private readonly string? _userProfileOverride;

    public OpenCodeMcpConfigAdapter(string? userProfileOverride = null)
    {
        _userProfileOverride = string.IsNullOrWhiteSpace(userProfileOverride) ? null : userProfileOverride;
    }

    /// <inheritdoc />
    public bool CanHandle(McpTargetInstance target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.AgentTarget == McpAgentTarget.OpenCode;
    }

    /// <inheritdoc />
    public bool SupportsNativeEnabled(McpTargetInstance target) => true;

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<string, McpServerDefinition>> ReadServersAsync(
        McpTargetInstance target,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);

        string resolvedPath = McpSafetyGuard.ResolveFinalTargetPath(target.ConfigPath);
        if (!File.Exists(resolvedPath))
        {
            return new Dictionary<string, McpServerDefinition>(StringComparer.Ordinal);
        }

        string jsonc = await File.ReadAllTextAsync(resolvedPath, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(jsonc))
        {
            return new Dictionary<string, McpServerDefinition>(StringComparer.Ordinal);
        }

        JsonNode? rootNode = JsonNode.Parse(jsonc, documentOptions: ParseOptions);
        if (rootNode is not JsonObject rootObj || rootObj["mcp"] is not JsonObject mcpObj)
        {
            return new Dictionary<string, McpServerDefinition>(StringComparer.Ordinal);
        }

        var result = new Dictionary<string, McpServerDefinition>(StringComparer.Ordinal);

        // 1. Legacy v1 entries directly under mcp.<id> (skipping v2 "servers" and "timeout" metadata)
        foreach (var (key, valueNode) in mcpObj)
        {
            if (string.IsNullOrWhiteSpace(key)
                || string.Equals(key, "servers", StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, "timeout", StringComparison.OrdinalIgnoreCase)
                || valueNode is not JsonObject legacyObj)
            {
                continue;
            }

            if (LooksLikeServerEntry(legacyObj))
            {
                result[key] = ParseServerObject(key, legacyObj);
            }
        }

        // 2. Current v2 entries under mcp.servers.<id> (take precedence over legacy entries with same key)
        if (mcpObj["servers"] is JsonObject serversObj)
        {
            foreach (var (key, valueNode) in serversObj)
            {
                if (string.IsNullOrWhiteSpace(key) || valueNode is not JsonObject serverObj)
                {
                    continue;
                }

                result[key] = ParseServerObject(key, serverObj);
            }
        }

        return result;
    }

    /// <inheritdoc />
    public async Task UpsertServerAsync(
        McpTargetInstance target,
        string nativeKey,
        McpServerDefinition definition,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(definition);

        McpSafetyGuard.VerifyWritable(target, nativeKey, definition, _userProfileOverride);

        string resolvedPath = McpSafetyGuard.ResolveFinalTargetPath(target.ConfigPath);
        string existingJsonc = File.Exists(resolvedPath)
            ? await File.ReadAllTextAsync(resolvedPath, cancellationToken).ConfigureAwait(false)
            : string.Empty;

        // If this exact key already exists in legacy v1 (mcp.<id>) and NOT in v2 (mcp.servers.<id>), update in place.
        bool updateLegacyInPlace = !JsoncSpanPatcher.HasObjectAtPath(existingJsonc, ["mcp", "servers", nativeKey])
            && JsoncSpanPatcher.HasObjectAtPath(existingJsonc, ["mcp", nativeKey]);

        JsonObject serialized = SerializeServerObject(definition, isLegacyV1: updateLegacyInPlace);
        string rawValue = serialized.ToJsonString(WriteOptions);

        string updatedJsonc = JsoncSpanPatcher.UpsertProperty(
            existingJsonc,
            updateLegacyInPlace ? LegacyMcpPath : V2ServersPath,
            nativeKey,
            rawValue);

        await McpSafetyGuard.WriteAllTextAtomicSymlinkSafeAsync(
            target.ConfigPath,
            updatedJsonc,
            createBackupOnFirstEdit: true,
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<bool> RemoveServerAsync(
        McpTargetInstance target,
        string nativeKey,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        McpSafetyGuard.VerifyWritable(target, nativeKey, definition: null, _userProfileOverride);

        string resolvedPath = McpSafetyGuard.ResolveFinalTargetPath(target.ConfigPath);
        if (!File.Exists(resolvedPath))
        {
            return false;
        }

        string existingJsonc = await File.ReadAllTextAsync(resolvedPath, cancellationToken).ConfigureAwait(false);
        string updated = JsoncSpanPatcher.RemoveProperty(existingJsonc, V2ServersPath, nativeKey, out bool removedV2);
        updated = JsoncSpanPatcher.RemoveProperty(updated, LegacyMcpPath, nativeKey, out bool removedV1);

        if (!removedV2 && !removedV1)
        {
            return false;
        }

        await McpSafetyGuard.WriteAllTextAtomicSymlinkSafeAsync(
            target.ConfigPath,
            updated,
            createBackupOnFirstEdit: true,
            cancellationToken).ConfigureAwait(false);

        return true;
    }

    /// <inheritdoc />
    public async Task<bool> SetNativeEnabledAsync(
        McpTargetInstance target,
        string nativeKey,
        bool enabled,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        McpSafetyGuard.VerifyWritable(target, nativeKey, definition: null, _userProfileOverride);

        string resolvedPath = McpSafetyGuard.ResolveFinalTargetPath(target.ConfigPath);
        if (!File.Exists(resolvedPath))
        {
            return false;
        }

        string existingJsonc = await File.ReadAllTextAsync(resolvedPath, cancellationToken).ConfigureAwait(false);
        string updatedJsonc;

        if (JsoncSpanPatcher.HasObjectAtPath(existingJsonc, ["mcp", "servers", nativeKey]))
        {
            // OpenCode v2 uses "disabled": bool
            if (!JsoncSpanPatcher.TrySetBooleanProperty(
                    existingJsonc,
                    ["mcp", "servers", nativeKey],
                    "disabled",
                    !enabled,
                    out updatedJsonc))
            {
                return false;
            }
        }
        else if (JsoncSpanPatcher.HasObjectAtPath(existingJsonc, ["mcp", nativeKey]))
        {
            // OpenCode legacy v1 uses "enabled": bool
            if (!JsoncSpanPatcher.TrySetBooleanProperty(
                    existingJsonc,
                    ["mcp", nativeKey],
                    "enabled",
                    enabled,
                    out updatedJsonc))
            {
                return false;
            }
        }
        else
        {
            return false;
        }

        await McpSafetyGuard.WriteAllTextAtomicSymlinkSafeAsync(
            target.ConfigPath,
            updatedJsonc,
            createBackupOnFirstEdit: true,
            cancellationToken).ConfigureAwait(false);

        return true;
    }

    public static McpServerDefinition ParseServerObject(string nativeKey, JsonObject serverObj)
    {
        string? rawType = GetString(serverObj, "type");
        string? command = null;
        var args = new List<string>();

        if (serverObj["command"] is JsonArray cmdArr && cmdArr.Count > 0)
        {
            for (int i = 0; i < cmdArr.Count; i++)
            {
                if (cmdArr[i] is JsonValue v && v.TryGetValue(out string? part))
                {
                    if (command is null)
                    {
                        command = part;
                    }
                    else
                    {
                        args.Add(part);
                    }
                }
            }
        }
        else if (serverObj["command"] is JsonValue cmdScalar && cmdScalar.TryGetValue(out string? cmdStr))
        {
            command = cmdStr;
        }

        string? url = GetString(serverObj, "url");
        string? cwd = GetString(serverObj, "cwd");
        var env = new Dictionary<string, string>(StringComparer.Ordinal);
        ReadStringDictionary(serverObj["environment"] ?? serverObj["env"], env);
        var headers = new Dictionary<string, string>(StringComparer.Ordinal);
        ReadStringDictionary(serverObj["headers"], headers);

        int? timeoutSeconds = null;
        if (serverObj["timeout"] is JsonValue tv && tv.TryGetValue(out int timeoutMs) && timeoutMs > 0)
        {
            timeoutSeconds = Math.Max(1, timeoutMs / 1000);
        }

        bool? nativeEnabled = null;
        if (GetBool(serverObj, "disabled") is bool disabledVal)
        {
            nativeEnabled = !disabledVal;
        }
        else if (GetBool(serverObj, "enabled") is bool enabledVal)
        {
            nativeEnabled = enabledVal;
        }

        var extras = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var (propName, propValue) in serverObj)
        {
            if (CanonicalKeys.Contains(propName) || propValue is null)
            {
                continue;
            }

            using JsonDocument doc = JsonDocument.Parse(propValue.ToJsonString());
            extras[propName] = doc.RootElement.Clone();
        }

        return new McpServerDefinition
        {
            Id = nativeKey,
            Transport = McpServerDefinition.InferTransport(command, url, rawType),
            Command = command,
            Args = args,
            Url = url,
            Env = env,
            Headers = headers,
            WorkingDirectory = cwd,
            TimeoutSeconds = timeoutSeconds,
            NativeEnabled = nativeEnabled,
            ExtraProperties = extras
        };
    }

    public static JsonObject SerializeServerObject(McpServerDefinition definition, bool isLegacyV1 = false)
    {
        var obj = new JsonObject();

        foreach (var (key, element) in definition.ExtraProperties)
        {
            if (CanonicalKeys.Contains(key))
            {
                continue;
            }

            obj[key] = JsonNode.Parse(element.GetRawText());
        }

        McpTransportKind effectiveTransport = definition.Transport == McpTransportKind.Unknown
            ? McpServerDefinition.InferTransport(definition.Command, definition.Url)
            : definition.Transport;

        if (effectiveTransport == McpTransportKind.Stdio || (!string.IsNullOrWhiteSpace(definition.Command) && string.IsNullOrWhiteSpace(definition.Url)))
        {
            obj["type"] = "local";

            var cmdArr = new JsonArray();
            if (!string.IsNullOrWhiteSpace(definition.Command))
            {
                cmdArr.Add((JsonNode?)JsonValue.Create(definition.Command));
            }
            foreach (string arg in definition.Args)
            {
                cmdArr.Add((JsonNode?)JsonValue.Create(arg));
            }
            obj["command"] = cmdArr;

            if (!string.IsNullOrWhiteSpace(definition.WorkingDirectory))
            {
                obj["cwd"] = definition.WorkingDirectory;
            }

            if (definition.Env.Count > 0)
            {
                var envObj = new JsonObject();
                foreach (var (k, v) in definition.Env)
                {
                    envObj[k] = v;
                }
                obj["environment"] = envObj;
            }
        }
        else
        {
            obj["type"] = "remote";
            if (!string.IsNullOrWhiteSpace(definition.Url))
            {
                obj["url"] = definition.Url;
            }

            if (definition.Headers.Count > 0)
            {
                var headersObj = new JsonObject();
                foreach (var (k, v) in definition.Headers)
                {
                    headersObj[k] = v;
                }
                obj["headers"] = headersObj;
            }
        }

        if (isLegacyV1)
        {
            if (definition.NativeEnabled.HasValue)
            {
                obj["enabled"] = definition.NativeEnabled.Value;
            }
        }
        else if (definition.NativeEnabled == false)
        {
            obj["disabled"] = true;
        }

        return obj;
    }

    private static bool LooksLikeServerEntry(JsonObject obj) =>
        obj["type"] is not null || obj["command"] is not null || obj["url"] is not null;

    private static string? GetString(JsonObject obj, string key) =>
        obj[key] is JsonValue v && v.TryGetValue(out string? s) ? s : null;

    private static bool? GetBool(JsonObject obj, string key) =>
        obj[key] is JsonValue v && v.TryGetValue(out bool b) ? b : null;

    private static void ReadStringDictionary(JsonNode? node, Dictionary<string, string> target)
    {
        if (node is not JsonObject obj)
        {
            return;
        }

        foreach (var (k, valNode) in obj)
        {
            if (valNode is JsonValue v && v.TryGetValue(out string? s))
            {
                target[k] = s;
            }
        }
    }
}

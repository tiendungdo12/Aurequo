using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Aurequo.Core.Mcp;

/// <summary>
/// Surgical JSONC MCP configuration adapter for Zed / Zed Preview (<c>%APPDATA%\Zed\settings.json</c>
/// under <c>context_servers</c>). Uses <see cref="JsoncSpanPatcher"/> so comments, trailing commas,
/// and unrelated editor settings remain intact, and supports native <c>enabled</c> toggling.
/// </summary>
public sealed class ZedMcpConfigAdapter : IMcpConfigAdapter
{
    private static readonly string[] ContextServersPath = ["context_servers"];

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
        "command",
        "args",
        "env",
        "url",
        "headers",
        "enabled",
        "cwd",
        "timeout"
    };

    private readonly string? _userProfileOverride;

    public ZedMcpConfigAdapter(string? userProfileOverride = null)
    {
        _userProfileOverride = string.IsNullOrWhiteSpace(userProfileOverride) ? null : userProfileOverride;
    }

    /// <inheritdoc />
    public bool CanHandle(McpTargetInstance target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.AgentTarget == McpAgentTarget.Zed;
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
        if (rootNode is not JsonObject rootObj || rootObj["context_servers"] is not JsonObject serversObj)
        {
            return new Dictionary<string, McpServerDefinition>(StringComparer.Ordinal);
        }

        var result = new Dictionary<string, McpServerDefinition>(StringComparer.Ordinal);
        foreach (var (nativeKey, valueNode) in serversObj)
        {
            if (string.IsNullOrWhiteSpace(nativeKey) || valueNode is not JsonObject serverObj)
            {
                continue;
            }

            result[nativeKey] = ParseServerObject(nativeKey, serverObj);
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

        JsonObject serialized = SerializeServerObject(definition);
        string rawValue = serialized.ToJsonString(WriteOptions);

        string updatedJsonc = JsoncSpanPatcher.UpsertProperty(
            existingJsonc,
            ContextServersPath,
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
        string updatedJsonc = JsoncSpanPatcher.RemoveProperty(
            existingJsonc,
            ContextServersPath,
            nativeKey,
            out bool removed);

        if (!removed)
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
        if (!JsoncSpanPatcher.TrySetBooleanProperty(
                existingJsonc,
                ["context_servers", nativeKey],
                "enabled",
                enabled,
                out string updatedJsonc))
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
        string? command = null;
        var args = new List<string>();
        var env = new Dictionary<string, string>(StringComparer.Ordinal);

        // Zed supports both flat { "command": "exe", "args": [...], "env": {...} }
        // and nested { "command": { "path": "exe", "args": [...], "env": {...} } }.
        if (serverObj["command"] is JsonValue cmdVal && cmdVal.TryGetValue(out string? cmdStr))
        {
            command = cmdStr;
            ReadStringArray(serverObj["args"], args);
            ReadStringDictionary(serverObj["env"], env);
        }
        else if (serverObj["command"] is JsonObject cmdObj)
        {
            command = GetString(cmdObj, "path") ?? GetString(cmdObj, "command");
            ReadStringArray(cmdObj["args"], args);
            ReadStringDictionary(cmdObj["env"], env);
        }

        // Also merge top-level env if nested command omitted it
        if (env.Count == 0)
        {
            ReadStringDictionary(serverObj["env"], env);
        }

        string? url = GetString(serverObj, "url");
        var headers = new Dictionary<string, string>(StringComparer.Ordinal);
        ReadStringDictionary(serverObj["headers"], headers);
        string? cwd = GetString(serverObj, "cwd");
        int? timeout = GetInt(serverObj, "timeout");
        bool? enabled = GetBool(serverObj, "enabled");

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
            Transport = McpServerDefinition.InferTransport(command, url),
            Command = command,
            Args = args,
            Url = url,
            Env = env,
            Headers = headers,
            WorkingDirectory = cwd,
            TimeoutSeconds = timeout,
            NativeEnabled = enabled,
            ExtraProperties = extras
        };
    }

    public static JsonObject SerializeServerObject(McpServerDefinition definition)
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

        if (definition.NativeEnabled.HasValue)
        {
            obj["enabled"] = definition.NativeEnabled.Value;
        }

        if (effectiveTransport == McpTransportKind.Stdio || (!string.IsNullOrWhiteSpace(definition.Command) && string.IsNullOrWhiteSpace(definition.Url)))
        {
            if (!string.IsNullOrWhiteSpace(definition.Command))
            {
                obj["command"] = definition.Command;
            }

            if (definition.Args.Count > 0)
            {
                var argsArr = new JsonArray();
                foreach (string arg in definition.Args)
                {
                    argsArr.Add((JsonNode?)JsonValue.Create(arg));
                }
                obj["args"] = argsArr;
            }

            if (definition.Env.Count > 0)
            {
                var envObj = new JsonObject();
                foreach (var (k, v) in definition.Env)
                {
                    envObj[k] = v;
                }
                obj["env"] = envObj;
            }

            if (!string.IsNullOrWhiteSpace(definition.WorkingDirectory))
            {
                obj["cwd"] = definition.WorkingDirectory;
            }
        }
        else if (!string.IsNullOrWhiteSpace(definition.Url))
        {
            obj["url"] = definition.Url;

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

        if (definition.TimeoutSeconds.HasValue)
        {
            obj["timeout"] = definition.TimeoutSeconds.Value;
        }

        return obj;
    }

    private static string? GetString(JsonObject obj, string key) =>
        obj[key] is JsonValue v && v.TryGetValue(out string? s) ? s : null;

    private static bool? GetBool(JsonObject obj, string key) =>
        obj[key] is JsonValue v && v.TryGetValue(out bool b) ? b : null;

    private static int? GetInt(JsonObject obj, string key) =>
        obj[key] is JsonValue v && v.TryGetValue(out int n) ? n : null;

    private static void ReadStringArray(JsonNode? node, List<string> target)
    {
        if (node is not JsonArray arr)
        {
            return;
        }

        foreach (JsonNode? item in arr)
        {
            if (item is JsonValue v && v.TryGetValue(out string? s))
            {
                target.Add(s);
            }
        }
    }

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

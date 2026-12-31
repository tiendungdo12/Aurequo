using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Aurequo.Core.Mcp;

/// <summary>
/// Surgical <see cref="JsonNode"/>-based MCP configuration adapter supporting Antigravity, GitHub Copilot,
/// Claude Code (root and project-scoped), VS Code (<c>servers</c>), Cursor, Claude Desktop, Workspace configs,
/// and read-only Antigravity plugins.
/// </summary>
public sealed class JsonMcpConfigAdapter : IMcpConfigAdapter
{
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

    private static readonly HashSet<string> CanonicalJsonKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "command",
        "args",
        "url",
        "serverUrl",
        "type",
        "transport",
        "env",
        "headers",
        "cwd",
        "workingDirectory",
        "timeout",
        "timeoutSeconds",
        "disabled",
        "enabled"
    };

    private readonly string? _userProfileOverride;

    /// <summary>
    /// Initializes a new instance of <see cref="JsonMcpConfigAdapter"/>.
    /// </summary>
    /// <param name="userProfileOverride">Optional user profile override for isolated testing.</param>
    public JsonMcpConfigAdapter(string? userProfileOverride = null)
    {
        _userProfileOverride = string.IsNullOrWhiteSpace(userProfileOverride) ? null : userProfileOverride;
    }

    /// <inheritdoc />
    public bool CanHandle(McpTargetInstance target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.AgentTarget is not (McpAgentTarget.OpenAiCodex or McpAgentTarget.Zed or McpAgentTarget.OpenCode);
    }

    /// <inheritdoc />
    public bool SupportsNativeEnabled(McpTargetInstance target) => false;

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

        string json = await File.ReadAllTextAsync(resolvedPath, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(json))
        {
            return new Dictionary<string, McpServerDefinition>(StringComparer.Ordinal);
        }

        JsonNode? rootNode = JsonNode.Parse(json, documentOptions: ParseOptions);
        if (rootNode is not JsonObject rootObj)
        {
            return new Dictionary<string, McpServerDefinition>(StringComparer.Ordinal);
        }

        JsonObject? serversObj = GetServersObject(rootObj, target, createIfMissing: false);
        if (serversObj is null)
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

            result[nativeKey] = ParseServerObject(nativeKey, serverObj, target.AgentTarget);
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

        JsonObject rootObj = await ReadOrCreateRootObjectAsync(target.ConfigPath, cancellationToken).ConfigureAwait(false);
        JsonObject serversObj = GetServersObject(rootObj, target, createIfMissing: true)!;

        // Also guard against overwriting an existing built-in entry (e.g. agy-node) in place.
        if (serversObj[nativeKey] is JsonObject existingNode)
        {
            McpServerDefinition existingDef = ParseServerObject(nativeKey, existingNode, target.AgentTarget);
            McpSafetyGuard.VerifyWritable(target, nativeKey, existingDef, _userProfileOverride);
        }

        serversObj[nativeKey] = SerializeServerObject(definition, target.AgentTarget);

        string updatedJson = rootObj.ToJsonString(WriteOptions) + Environment.NewLine;
        await McpSafetyGuard.WriteAllTextAtomicSymlinkSafeAsync(
            target.ConfigPath,
            updatedJson,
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

        string json = await File.ReadAllTextAsync(resolvedPath, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        JsonNode? rootNode = JsonNode.Parse(json, documentOptions: ParseOptions);
        if (rootNode is not JsonObject rootObj)
        {
            return false;
        }

        JsonObject? serversObj = GetServersObject(rootObj, target, createIfMissing: false);
        if (serversObj is null || !serversObj.TryGetPropertyValue(nativeKey, out JsonNode? existingNode))
        {
            return false;
        }

        if (existingNode is JsonObject existingServerObj)
        {
            McpServerDefinition existingDef = ParseServerObject(nativeKey, existingServerObj, target.AgentTarget);
            McpSafetyGuard.VerifyWritable(target, nativeKey, existingDef, _userProfileOverride);
        }

        bool removed = serversObj.Remove(nativeKey);
        if (!removed)
        {
            return false;
        }

        string updatedJson = rootObj.ToJsonString(WriteOptions) + Environment.NewLine;
        await McpSafetyGuard.WriteAllTextAtomicSymlinkSafeAsync(
            target.ConfigPath,
            updatedJson,
            createBackupOnFirstEdit: true,
            cancellationToken).ConfigureAwait(false);

        return true;
    }

    /// <inheritdoc />
    public Task<bool> SetNativeEnabledAsync(
        McpTargetInstance target,
        string nativeKey,
        bool enabled,
        CancellationToken cancellationToken = default)
    {
        throw new NotSupportedException(
            $"Target '{target.DisplayName}' ({target.AgentTarget}) does not support native enabled flags; use McpSyncService stash-based toggle.");
    }

    /// <summary>
    /// Parses a single JSON server object into a canonical <see cref="McpServerDefinition"/>.
    /// </summary>
    public static McpServerDefinition ParseServerObject(
        string nativeKey,
        JsonObject serverObj,
        McpAgentTarget agentTarget = McpAgentTarget.Workspace)
    {
        ArgumentNullException.ThrowIfNull(serverObj);

        string? command = GetString(serverObj, "command");
        List<string> args = GetStringList(serverObj, "args");

        string? url = agentTarget == McpAgentTarget.Antigravity
            ? GetString(serverObj, "serverUrl") ?? GetString(serverObj, "url")
            : GetString(serverObj, "url") ?? GetString(serverObj, "serverUrl");

        string? rawType = GetString(serverObj, "type") ?? GetString(serverObj, "transport");
        Dictionary<string, string> env = GetStringDictionary(serverObj, "env");
        Dictionary<string, string> headers = GetStringDictionary(serverObj, "headers");
        string? cwd = GetString(serverObj, "cwd") ?? GetString(serverObj, "workingDirectory");
        int? timeout = GetInt(serverObj, "timeout") ?? GetInt(serverObj, "timeoutSeconds");

        bool? nativeEnabled = null;
        if (GetBool(serverObj, "enabled") is bool enabledVal)
        {
            nativeEnabled = enabledVal;
        }
        else if (GetBool(serverObj, "disabled") is bool disabledVal)
        {
            nativeEnabled = !disabledVal;
        }

        var extras = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var (propName, propValue) in serverObj)
        {
            if (CanonicalJsonKeys.Contains(propName) || propValue is null)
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
            TimeoutSeconds = timeout,
            NativeEnabled = nativeEnabled,
            ExtraProperties = extras
        };
    }

    /// <summary>
    /// Serializes a canonical <see cref="McpServerDefinition"/> into a <see cref="JsonObject"/> formatted for <paramref name="agentTarget"/>.
    /// </summary>
    public static JsonObject SerializeServerObject(McpServerDefinition definition, McpAgentTarget agentTarget)
    {
        ArgumentNullException.ThrowIfNull(definition);

        var obj = new JsonObject();

        // Preserve non-conflicting agent-specific extra fields first
        foreach (var (key, element) in definition.ExtraProperties)
        {
            if (CanonicalJsonKeys.Contains(key))
            {
                continue;
            }

            obj[key] = JsonNode.Parse(element.GetRawText());
        }

        McpTransportKind effectiveTransport = definition.Transport == McpTransportKind.Unknown
            ? McpServerDefinition.InferTransport(definition.Command, definition.Url)
            : definition.Transport;

        if (effectiveTransport == McpTransportKind.Stdio)
        {
            if (agentTarget is McpAgentTarget.VsCode or McpAgentTarget.VsCodeInsiders or McpAgentTarget.VisualStudio)
            {
                obj["type"] = "stdio";
            }

            if (!string.IsNullOrWhiteSpace(definition.Command))
            {
                obj["command"] = definition.Command;
            }

            if (definition.Args.Count > 0)
            {
                var argsArray = new JsonArray();
                foreach (string arg in definition.Args)
                {
                    argsArray.Add((JsonNode?)JsonValue.Create(arg));
                }
                obj["args"] = argsArray;
            }

            if (!string.IsNullOrWhiteSpace(definition.WorkingDirectory))
            {
                obj["cwd"] = definition.WorkingDirectory;
            }
        }
        else if (effectiveTransport is McpTransportKind.StreamableHttp or McpTransportKind.Sse)
        {
            if (agentTarget is McpAgentTarget.VsCode or McpAgentTarget.VsCodeInsiders or McpAgentTarget.VisualStudio or McpAgentTarget.GitHubCopilot or McpAgentTarget.ClaudeCode)
            {
                obj["type"] = effectiveTransport == McpTransportKind.Sse ? "sse" : "http";
            }
            else if (agentTarget != McpAgentTarget.Antigravity && effectiveTransport == McpTransportKind.Sse)
            {
                obj["type"] = "sse";
            }

            if (!string.IsNullOrWhiteSpace(definition.Url))
            {
                string urlKey = agentTarget == McpAgentTarget.Antigravity ? "serverUrl" : "url";
                obj[urlKey] = definition.Url;
            }
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(definition.Command))
            {
                obj["command"] = definition.Command;
            }
            if (!string.IsNullOrWhiteSpace(definition.Url))
            {
                string urlKey = agentTarget == McpAgentTarget.Antigravity ? "serverUrl" : "url";
                obj[urlKey] = definition.Url;
            }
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

        if (definition.Headers.Count > 0)
        {
            var headersObj = new JsonObject();
            foreach (var (k, v) in definition.Headers)
            {
                headersObj[k] = v;
            }
            obj["headers"] = headersObj;
        }

        if (definition.TimeoutSeconds.HasValue)
        {
            obj["timeout"] = definition.TimeoutSeconds.Value;
        }

        return obj;
    }

    /// <summary>
    /// Discovers project keys inside Claude Code's <c>~/.claude.json</c> <c>projects</c> map.
    /// </summary>
    public static async Task<IReadOnlyList<string>> DiscoverClaudeProjectKeysAsync(
        string claudeJsonPath,
        CancellationToken cancellationToken = default)
    {
        string resolvedPath = McpSafetyGuard.ResolveFinalTargetPath(claudeJsonPath);
        if (!File.Exists(resolvedPath))
        {
            return [];
        }

        string json = await File.ReadAllTextAsync(resolvedPath, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        JsonNode? rootNode = JsonNode.Parse(json, documentOptions: ParseOptions);
        if (rootNode is not JsonObject rootObj || rootObj["projects"] is not JsonObject projectsObj)
        {
            return [];
        }

        var keys = new List<string>();
        foreach (var (projectKey, projectNode) in projectsObj)
        {
            if (string.IsNullOrWhiteSpace(projectKey) || projectNode is not JsonObject projObj)
            {
                continue;
            }

            if (projObj["mcpServers"] is JsonObject mcpServers && mcpServers.Count > 0)
            {
                keys.Add(projectKey);
            }
        }

        return keys;
    }

    private static async Task<JsonObject> ReadOrCreateRootObjectAsync(string configPath, CancellationToken cancellationToken)
    {
        string resolvedPath = McpSafetyGuard.ResolveFinalTargetPath(configPath);
        if (!File.Exists(resolvedPath))
        {
            return new JsonObject();
        }

        string json = await File.ReadAllTextAsync(resolvedPath, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(json))
        {
            return new JsonObject();
        }

        JsonNode? parsed = JsonNode.Parse(json, documentOptions: ParseOptions);
        return parsed as JsonObject
            ?? throw new InvalidDataException($"Expected a JSON object at root of '{resolvedPath}'.");
    }

    private static JsonObject? GetServersObject(JsonObject rootObj, McpTargetInstance target, bool createIfMissing)
    {
        if (target.AgentTarget == McpAgentTarget.ClaudeCode && !string.IsNullOrWhiteSpace(target.ClaudeProjectKey))
        {
            JsonObject? projectsObj = rootObj["projects"] as JsonObject;
            if (projectsObj is null)
            {
                if (!createIfMissing)
                {
                    return null;
                }

                projectsObj = new JsonObject();
                rootObj["projects"] = projectsObj;
            }

            string matchedProjectKey = FindMatchingClaudeProjectKey(projectsObj, target.ClaudeProjectKey);
            JsonObject? projectObj = projectsObj[matchedProjectKey] as JsonObject;
            if (projectObj is null)
            {
                if (!createIfMissing)
                {
                    return null;
                }

                projectObj = new JsonObject();
                projectsObj[matchedProjectKey] = projectObj;
            }

            JsonObject? projServers = projectObj["mcpServers"] as JsonObject;
            if (projServers is null && createIfMissing)
            {
                projServers = new JsonObject();
                projectObj["mcpServers"] = projServers;
            }

            return projServers;
        }

        string rootKey = string.IsNullOrWhiteSpace(target.NativeRootKey) ? "mcpServers" : target.NativeRootKey;
        JsonObject? serversObj = rootObj[rootKey] as JsonObject;
        if (serversObj is null && createIfMissing)
        {
            serversObj = new JsonObject();
            rootObj[rootKey] = serversObj;
        }

        return serversObj;
    }

    private static string FindMatchingClaudeProjectKey(JsonObject projectsObj, string targetProjectKey)
    {
        if (projectsObj.ContainsKey(targetProjectKey))
        {
            return targetProjectKey;
        }

        string normTarget = targetProjectKey.Replace('\\', '/').TrimEnd('/');
        foreach (var (existingKey, _) in projectsObj)
        {
            string normExisting = existingKey.Replace('\\', '/').TrimEnd('/');
            if (normExisting.Equals(normTarget, StringComparison.OrdinalIgnoreCase))
            {
                return existingKey;
            }
        }

        return targetProjectKey;
    }

    private static string? GetString(JsonObject obj, string propertyName)
    {
        if (obj.TryGetPropertyValue(propertyName, out JsonNode? node) &&
            node is JsonValue val &&
            val.TryGetValue(out string? str))
        {
            return str;
        }

        return null;
    }

    private static bool? GetBool(JsonObject obj, string propertyName)
    {
        if (obj.TryGetPropertyValue(propertyName, out JsonNode? node) &&
            node is JsonValue val &&
            val.TryGetValue(out bool b))
        {
            return b;
        }

        return null;
    }

    private static int? GetInt(JsonObject obj, string propertyName)
    {
        if (obj.TryGetPropertyValue(propertyName, out JsonNode? node) &&
            node is JsonValue val)
        {
            if (val.TryGetValue(out int i))
            {
                return i;
            }

            if (val.TryGetValue(out long l) && l is >= int.MinValue and <= int.MaxValue)
            {
                return (int)l;
            }
        }

        return null;
    }

    private static List<string> GetStringList(JsonObject obj, string propertyName)
    {
        var list = new List<string>();
        if (obj.TryGetPropertyValue(propertyName, out JsonNode? node) && node is JsonArray array)
        {
            foreach (JsonNode? item in array)
            {
                if (item is JsonValue val)
                {
                    if (val.TryGetValue(out string? s))
                    {
                        list.Add(s);
                    }
                    else
                    {
                        list.Add(val.ToString());
                    }
                }
            }
        }

        return list;
    }

    private static Dictionary<string, string> GetStringDictionary(JsonObject obj, string propertyName)
    {
        var dict = new Dictionary<string, string>(StringComparer.Ordinal);
        if (obj.TryGetPropertyValue(propertyName, out JsonNode? node) && node is JsonObject map)
        {
            foreach (var (key, valNode) in map)
            {
                if (valNode is JsonValue val)
                {
                    dict[key] = val.TryGetValue(out string? s) ? s : val.ToString();
                }
            }
        }

        return dict;
    }
}

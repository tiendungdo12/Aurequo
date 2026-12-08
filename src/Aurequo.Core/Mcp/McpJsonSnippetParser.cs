using System.Text.Json;
using System.Text.Json.Nodes;

namespace Aurequo.Core.Mcp;

/// <summary>
/// Result of parsing a user-pasted JSON MCP configuration snippet.
/// </summary>
public sealed record McpSnippetParseResult
{
    /// <summary>
    /// Whether parsing succeeded with at least one valid server and zero errors.
    /// </summary>
    public bool IsSuccess => Errors.Count == 0 && Servers.Count > 0;

    /// <summary>
    /// Parsed canonical MCP server definitions.
    /// </summary>
    public IReadOnlyList<McpServerDefinition> Servers { get; init; } = [];

    /// <summary>
    /// Validation or syntax errors preventing import.
    /// </summary>
    public IReadOnlyList<string> Errors { get; init; } = [];

    /// <summary>
    /// Non-fatal warnings detected in the snippet (e.g. VS Code <c>${input:...}</c> placeholders).
    /// </summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

/// <summary>
/// Parses pasted MCP JSON snippets from documentation or READMEs:
/// <list type="bullet">
///   <item><c>{"mcpServers": { ... }}</c></item>
///   <item><c>{"servers": { ... }}</c></item>
///   <item>A single server definition object (<c>{"command": ..., "args": ...}</c> or <c>{"url": ...}</c>)</item>
///   <item>A named single-entry or multi-entry map (<c>{"my-server": {"command": ...}}</c> or bare <c>"my-server": {...}</c>)</item>
/// </list>
/// </summary>
public static class McpJsonSnippetParser
{
    private static readonly JsonDocumentOptions ParseOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    /// <summary>
    /// Parses <paramref name="jsonSnippet"/> into one or more validated <see cref="McpServerDefinition"/> entries.
    /// </summary>
    /// <param name="jsonSnippet">Raw JSON text pasted by the user.</param>
    /// <param name="defaultServerId">Fallback server ID used when a single unnamed server object is pasted.</param>
    public static McpSnippetParseResult Parse(string? jsonSnippet, string? defaultServerId = null)
    {
        if (string.IsNullOrWhiteSpace(jsonSnippet))
        {
            return new McpSnippetParseResult
            {
                Errors = ["JSON snippet is empty. Paste a JSON object containing mcpServers, servers, or a single server definition."]
            };
        }

        string trimmed = jsonSnippet.Trim();
        JsonNode? rootNode;
        try
        {
            rootNode = JsonNode.Parse(trimmed, documentOptions: ParseOptions);
        }
        catch (JsonException primaryEx)
        {
            // Support README fragments copied without outer braces, e.g.:  "context7": { "command": "npx", ... }
            if (trimmed.StartsWith('"') && trimmed.Contains(':'))
            {
                try
                {
                    rootNode = JsonNode.Parse("{" + trimmed.TrimEnd(',') + "}", documentOptions: ParseOptions);
                }
                catch (JsonException)
                {
                    return new McpSnippetParseResult
                    {
                        Errors = [$"Invalid JSON syntax: {primaryEx.Message}"]
                    };
                }
            }
            else
            {
                return new McpSnippetParseResult
                {
                    Errors = [$"Invalid JSON syntax: {primaryEx.Message}"]
                };
            }
        }

        if (rootNode is not JsonObject rootObj)
        {
            return new McpSnippetParseResult
            {
                Errors = ["Expected a JSON object at the root of the snippet."]
            };
        }

        var servers = new List<McpServerDefinition>();
        var errors = new List<string>();
        var warnings = new List<string>();

        if (rootObj.TryGetPropertyValue("mcpServers", out JsonNode? mcpServersNode))
        {
            ParseServerMap(mcpServersNode, "mcpServers", servers, errors, warnings);
        }
        else if (rootObj.TryGetPropertyValue("servers", out JsonNode? serversNode))
        {
            ParseServerMap(serversNode, "servers", servers, errors, warnings);
        }
        else if (LooksLikeSingleServerDefinition(rootObj))
        {
            string fallbackId = !string.IsNullOrWhiteSpace(defaultServerId)
                ? defaultServerId.Trim()
                : TryExtractInlineName(rootObj) ?? "mcp-server";

            ParseAndValidateSingle(fallbackId, rootObj, servers, errors, warnings);
        }
        else if (rootObj.Count > 0 && rootObj.All(kv => kv.Value is JsonObject sub && LooksLikeSingleServerDefinition(sub)))
        {
            foreach (var (serverId, node) in rootObj)
            {
                if (node is JsonObject serverObj)
                {
                    ParseAndValidateSingle(serverId, serverObj, servers, errors, warnings);
                }
            }
        }
        else
        {
            errors.Add(
                "Unrecognized MCP JSON structure. Provide {\"mcpServers\": {...}}, {\"servers\": {...}}, or a server object with 'command' or 'url'/'serverUrl'.");
        }

        return new McpSnippetParseResult
        {
            Servers = servers,
            Errors = errors,
            Warnings = warnings
        };
    }

    private static void ParseServerMap(
        JsonNode? mapNode,
        string containerKey,
        List<McpServerDefinition> servers,
        List<string> errors,
        List<string> warnings)
    {
        if (mapNode is not JsonObject mapObj)
        {
            errors.Add($"Property '{containerKey}' must be a JSON object mapping server names to server definitions.");
            return;
        }

        if (mapObj.Count == 0)
        {
            errors.Add($"Property '{containerKey}' does not contain any MCP server definitions.");
            return;
        }

        foreach (var (serverId, entryNode) in mapObj)
        {
            if (string.IsNullOrWhiteSpace(serverId))
            {
                errors.Add($"Encountered an empty server key inside '{containerKey}'.");
                continue;
            }

            if (entryNode is not JsonObject entryObj)
            {
                errors.Add($"Server '{serverId}' must be a JSON object.");
                continue;
            }

            ParseAndValidateSingle(serverId.Trim(), entryObj, servers, errors, warnings);
        }
    }

    private static void ParseAndValidateSingle(
        string serverId,
        JsonObject serverObj,
        List<McpServerDefinition> servers,
        List<string> errors,
        List<string> warnings)
    {
        if (string.IsNullOrWhiteSpace(serverId))
        {
            errors.Add("Server ID cannot be empty.");
            return;
        }

        // Validate field types explicitly for clear user diagnostics
        if (serverObj.TryGetPropertyValue("args", out JsonNode? argsNode) &&
            argsNode is not null &&
            argsNode is not JsonArray)
        {
            errors.Add($"Server '{serverId}': 'args' must be a JSON array of strings.");
            return;
        }

        if (serverObj.TryGetPropertyValue("env", out JsonNode? envNode) &&
            envNode is not null &&
            envNode is not JsonObject)
        {
            errors.Add($"Server '{serverId}': 'env' must be a JSON object of key/value pairs.");
            return;
        }

        if (serverObj.TryGetPropertyValue("headers", out JsonNode? headersNode) &&
            headersNode is not null &&
            headersNode is not JsonObject)
        {
            errors.Add($"Server '{serverId}': 'headers' must be a JSON object of key/value pairs.");
            return;
        }

        McpServerDefinition definition = JsonMcpConfigAdapter.ParseServerObject(serverId, serverObj);

        if (string.IsNullOrWhiteSpace(definition.Command) && string.IsNullOrWhiteSpace(definition.Url))
        {
            errors.Add($"Server '{serverId}' must specify either 'command' (STDIO) or 'url'/'serverUrl' (HTTP/SSE).");
            return;
        }

        if (!string.IsNullOrWhiteSpace(definition.Url) &&
            !definition.Url.Contains("${", StringComparison.Ordinal) &&
            !Uri.TryCreate(definition.Url, UriKind.Absolute, out Uri? parsedUri))
        {
            errors.Add($"Server '{serverId}' has an invalid URL '{definition.Url}'.");
            return;
        }

        if (McpSafetyGuard.ContainsVsCodeInputVariables(definition))
        {
            warnings.Add(
                $"Server '{serverId}' uses VS Code '${{input:...}}' placeholders, which only resolve automatically in VS Code.");
        }

        servers.Add(definition);
    }

    private static bool LooksLikeSingleServerDefinition(JsonObject obj) =>
        obj.ContainsKey("command") ||
        obj.ContainsKey("url") ||
        obj.ContainsKey("serverUrl");

    private static string? TryExtractInlineName(JsonObject obj)
    {
        foreach (string candidate in new[] { "id", "name" })
        {
            if (obj.TryGetPropertyValue(candidate, out JsonNode? node) &&
                node is JsonValue val &&
                val.TryGetValue(out string? str) &&
                !string.IsNullOrWhiteSpace(str))
            {
                return str.Trim();
            }
        }

        return null;
    }
}

using System.Globalization;
using System.Text;
using System.Text.Json;
using Tomlyn;
using Tomlyn.Helpers;
using Tomlyn.Model;
using Tomlyn.Parsing;
using Tomlyn.Syntax;

namespace Aurequo.Core.Mcp;

/// <summary>
/// Format- and comment-preserving TOML configuration adapter for OpenAI Codex (<c>~/.codex/config.toml</c>)
/// backed by <see cref="Tomlyn"/> syntax trees (<see cref="DocumentSyntax"/>).
/// Preserves all unrelated sections (<c>model</c>, <c>projects</c>, <c>plugins</c>, comments, etc.),
/// properly quotes hyphenated server keys (e.g. <c>[mcp_servers."microsoft-learn"]</c>),
/// and supports native <c>enabled = true/false</c>.
/// </summary>
public sealed class CodexTomlMcpConfigAdapter : IMcpConfigAdapter
{
    private static readonly HashSet<string> CanonicalTomlKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "command",
        "args",
        "url",
        "cwd",
        "enabled",
        "env",
        "http_headers",
        "headers",
        "type",
        "transport",
        "tool_timeout_sec",
        "timeout"
    };

    private readonly string? _userProfileOverride;

    /// <summary>
    /// Initializes a new instance of <see cref="CodexTomlMcpConfigAdapter"/>.
    /// </summary>
    /// <param name="userProfileOverride">Optional user profile override for isolated testing.</param>
    public CodexTomlMcpConfigAdapter(string? userProfileOverride = null)
    {
        _userProfileOverride = string.IsNullOrWhiteSpace(userProfileOverride) ? null : userProfileOverride;
    }

    /// <inheritdoc />
    public bool CanHandle(McpTargetInstance target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.AgentTarget == McpAgentTarget.OpenAiCodex;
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

        string tomlText = await File.ReadAllTextAsync(resolvedPath, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(tomlText))
        {
            return new Dictionary<string, McpServerDefinition>(StringComparer.Ordinal);
        }

        TomlTable? rootTable = TomlSerializer.Deserialize<TomlTable>(tomlText);
        if (rootTable is null ||
            !rootTable.TryGetValue("mcp_servers", out object? rawServers) ||
            rawServers is not TomlTable serversTable)
        {
            return new Dictionary<string, McpServerDefinition>(StringComparer.Ordinal);
        }

        var result = new Dictionary<string, McpServerDefinition>(StringComparer.Ordinal);
        foreach (var (nativeKey, serverValue) in serversTable)
        {
            if (string.IsNullOrWhiteSpace(nativeKey) || serverValue is not TomlTable serverTable)
            {
                continue;
            }

            result[nativeKey] = ParseCodexServerTable(nativeKey, serverTable);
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

        // Also check any existing entry on disk before mutating
        var existingServers = await ReadServersAsync(target, cancellationToken).ConfigureAwait(false);
        if (existingServers.TryGetValue(nativeKey, out McpServerDefinition? existingDef))
        {
            McpSafetyGuard.VerifyWritable(target, nativeKey, existingDef, _userProfileOverride);
        }

        string existingText = await ReadFileIfExistsAsync(target.ConfigPath, cancellationToken).ConfigureAwait(false);
        DocumentSyntax doc = ParseSyntaxStrict(existingText, target.ConfigPath);

        string serverSnippet = BuildServerTomlSnippet(nativeKey, definition);
        DocumentSyntax snippetDoc = SyntaxParser.Parse(serverSnippet);
        if (snippetDoc.HasErrors)
        {
            throw new InvalidOperationException(
                $"Generated invalid TOML for Codex MCP server '{nativeKey}': {FormatDiagnostics(snippetDoc.Diagnostics)}");
        }

        var newTables = new List<TableSyntaxBase>();
        while (snippetDoc.Tables.ChildrenCount > 0)
        {
            TableSyntaxBase? table = snippetDoc.Tables.GetChild(0);
            snippetDoc.Tables.RemoveChildAt(0);
            if (table is not null)
            {
                newTables.Add(table);
            }
        }

        // Remove any dotted keys inside root or [mcp_servers] targeting this server
        RemoveDottedEntriesForServer(doc, nativeKey);

        // Locate existing tables for ["mcp_servers", nativeKey, ...]
        List<int> matchingIndices = FindMatchingServerTableIndices(doc, nativeKey);
        List<SyntaxTrivia>? preservedLeadingTrivia = null;
        int insertIndex = doc.Tables.ChildrenCount;

        if (matchingIndices.Count > 0)
        {
            insertIndex = matchingIndices[0];
            TableSyntaxBase? firstExisting = doc.Tables.GetChild(insertIndex);
            if (firstExisting is not null)
            {
                preservedLeadingTrivia = ExtractLeadingTrivia(firstExisting);
            }

            for (int i = matchingIndices.Count - 1; i >= 0; i--)
            {
                doc.Tables.RemoveChildAt(matchingIndices[i]);
            }
        }

        if (newTables.Count > 0)
        {
            if (preservedLeadingTrivia is not null && preservedLeadingTrivia.Count > 0)
            {
                ApplyLeadingTrivia(newTables[0], preservedLeadingTrivia);
            }
            else if (insertIndex > 0 || doc.KeyValues.ChildrenCount > 0)
            {
                EnsureLeadingBlankLine(newTables[0]);
            }
        }

        // Splice newTables into doc.Tables at insertIndex while preserving exact order of subsequent tables
        var tailTables = new List<TableSyntaxBase>();
        for (int i = doc.Tables.ChildrenCount - 1; i >= insertIndex; i--)
        {
            TableSyntaxBase? tailTable = doc.Tables.GetChild(i);
            doc.Tables.RemoveChildAt(i);
            if (tailTable is not null)
            {
                tailTables.Add(tailTable);
            }
        }
        tailTables.Reverse();

        foreach (TableSyntaxBase table in newTables)
        {
            doc.Tables.Add(table);
        }

        foreach (TableSyntaxBase tail in tailTables)
        {
            doc.Tables.Add(tail);
        }

        string output = NormalizeTrailingNewline(doc.ToString());
        ValidateTomlRoundTrip(output, target.ConfigPath);

        await McpSafetyGuard.WriteAllTextAtomicSymlinkSafeAsync(
            target.ConfigPath,
            output,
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

        var existingServers = await ReadServersAsync(target, cancellationToken).ConfigureAwait(false);
        if (existingServers.TryGetValue(nativeKey, out McpServerDefinition? existingDef))
        {
            McpSafetyGuard.VerifyWritable(target, nativeKey, existingDef, _userProfileOverride);
        }

        string resolvedPath = McpSafetyGuard.ResolveFinalTargetPath(target.ConfigPath);
        if (!File.Exists(resolvedPath))
        {
            return false;
        }

        string existingText = await File.ReadAllTextAsync(resolvedPath, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(existingText))
        {
            return false;
        }

        DocumentSyntax doc = ParseSyntaxStrict(existingText, target.ConfigPath);
        bool removedDotted = RemoveDottedEntriesForServer(doc, nativeKey);

        List<int> matchingIndices = FindMatchingServerTableIndices(doc, nativeKey);
        if (matchingIndices.Count == 0 && !removedDotted)
        {
            return false;
        }

        for (int i = matchingIndices.Count - 1; i >= 0; i--)
        {
            doc.Tables.RemoveChildAt(matchingIndices[i]);
        }

        string output = NormalizeTrailingNewline(doc.ToString());
        ValidateTomlRoundTrip(output, target.ConfigPath);

        await McpSafetyGuard.WriteAllTextAtomicSymlinkSafeAsync(
            target.ConfigPath,
            output,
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

        var existingServers = await ReadServersAsync(target, cancellationToken).ConfigureAwait(false);
        if (!existingServers.TryGetValue(nativeKey, out McpServerDefinition? existingDef))
        {
            return false;
        }

        McpSafetyGuard.VerifyWritable(target, nativeKey, existingDef, _userProfileOverride);

        string existingText = await ReadFileIfExistsAsync(target.ConfigPath, cancellationToken).ConfigureAwait(false);
        DocumentSyntax doc = ParseSyntaxStrict(existingText, target.ConfigPath);

        TableSyntax? targetTable = null;
        foreach (TableSyntaxBase table in doc.Tables)
        {
            if (table is TableSyntax ts)
            {
                List<string> segments = ExtractKeySegments(ts.Name);
                if (segments.Count == 2 &&
                    segments[0].Equals("mcp_servers", StringComparison.Ordinal) &&
                    segments[1].Equals(nativeKey, StringComparison.Ordinal))
                {
                    targetTable = ts;
                    break;
                }
            }
        }

        if (targetTable is null)
        {
            // Entry may have been defined via inline/dotted keys; fall back to clean upsert preserving definition
            await UpsertServerAsync(
                target,
                nativeKey,
                existingDef with { NativeEnabled = enabled },
                cancellationToken).ConfigureAwait(false);
            return true;
        }

        KeyValueSyntax? enabledItem = null;
        foreach (KeyValueSyntax item in targetTable.Items)
        {
            List<string> keySegs = ExtractKeySegments(item.Key);
            if (keySegs.Count == 1 && keySegs[0].Equals("enabled", StringComparison.Ordinal))
            {
                enabledItem = item;
                break;
            }
        }

        if (enabledItem is not null)
        {
            List<SyntaxTrivia>? valueLeading = enabledItem.Value?.LeadingTrivia;
            List<SyntaxTrivia>? valueTrailing = enabledItem.Value?.TrailingTrivia;
            var newBool = new BooleanValueSyntax(enabled);
            if (valueLeading is not null)
            {
                foreach (SyntaxTrivia trivia in valueLeading)
                {
                    newBool.AddLeadingTrivia(new SyntaxTrivia(trivia.Kind, trivia.Text ?? string.Empty));
                }
            }
            if (valueTrailing is not null)
            {
                foreach (SyntaxTrivia trivia in valueTrailing)
                {
                    newBool.AddTrailingTrivia(new SyntaxTrivia(trivia.Kind, trivia.Text ?? string.Empty));
                }
            }

            enabledItem.Value = newBool;
        }
        else
        {
            // Ensure previous item ends with a newline before appending enabled = true/false
            if (targetTable.Items.ChildrenCount > 0)
            {
                KeyValueSyntax? lastItem = targetTable.Items.GetChild(targetTable.Items.ChildrenCount - 1);
                if (lastItem is not null && lastItem.EndOfLineToken is null)
                {
                    lastItem.EndOfLineToken = SyntaxFactory.Token(TokenKind.NewLine);
                }
            }

            DocumentSyntax kvSnippet = SyntaxParser.Parse($"enabled = {(enabled ? "true" : "false")}\n");
            if (kvSnippet.KeyValues.ChildrenCount > 0)
            {
                KeyValueSyntax? newKv = kvSnippet.KeyValues.GetChild(0);
                kvSnippet.KeyValues.RemoveChildAt(0);
                if (newKv is not null)
                {
                    targetTable.Items.Add(newKv);
                }
            }
        }

        string output = NormalizeTrailingNewline(doc.ToString());
        ValidateTomlRoundTrip(output, target.ConfigPath);

        await McpSafetyGuard.WriteAllTextAtomicSymlinkSafeAsync(
            target.ConfigPath,
            output,
            createBackupOnFirstEdit: true,
            cancellationToken).ConfigureAwait(false);

        return true;
    }

    /// <summary>
    /// Formats a TOML key segment for Codex <c>mcp_servers</c>, quoting hyphenated or special keys
    /// (e.g. <c>microsoft-learn</c> becomes <c>"microsoft-learn"</c>).
    /// </summary>
    public static string FormatTomlKeySegment(string segment, bool quoteHyphenated = true)
    {
        if (string.IsNullOrEmpty(segment))
        {
            return "\"\"";
        }

        bool needsQuotes = false;
        foreach (char c in segment)
        {
            bool allowedBare = char.IsAsciiLetterOrDigit(c) || c == '_' || (!quoteHyphenated && c == '-');
            if (!allowedBare)
            {
                needsQuotes = true;
                break;
            }
        }

        return needsQuotes
            ? TomlFormatHelper.ToString(segment, TomlPropertyDisplayKind.Default)
            : segment;
    }

    private static McpServerDefinition ParseCodexServerTable(string nativeKey, TomlTable serverTable)
    {
        string? command = GetTomlString(serverTable, "command");
        string? url = GetTomlString(serverTable, "url");
        string? cwd = GetTomlString(serverTable, "cwd");
        string? rawType = GetTomlString(serverTable, "type") ?? GetTomlString(serverTable, "transport");
        bool? enabled = GetTomlBool(serverTable, "enabled");
        int? timeout = GetTomlInt(serverTable, "tool_timeout_sec") ?? GetTomlInt(serverTable, "timeout");

        var args = new List<string>();
        if (serverTable.TryGetValue("args", out object? argsObj) && argsObj is TomlArray tomlArgs)
        {
            foreach (object? item in tomlArgs)
            {
                if (item is not null)
                {
                    args.Add(Convert.ToString(item, CultureInfo.InvariantCulture) ?? string.Empty);
                }
            }
        }

        var env = ParseTomlStringTable(serverTable, "env");
        var headers = ParseTomlStringTable(serverTable, "http_headers");
        if (headers.Count == 0)
        {
            headers = ParseTomlStringTable(serverTable, "headers");
        }

        var extras = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var (key, value) in serverTable)
        {
            if (CanonicalTomlKeys.Contains(key) || value is null)
            {
                continue;
            }

            if (TryConvertTomlValueToJsonElement(value, out JsonElement element))
            {
                extras[key] = element;
            }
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
            NativeEnabled = enabled,
            ExtraProperties = extras
        };
    }

    private static string BuildServerTomlSnippet(string nativeKey, McpServerDefinition definition)
    {
        string formattedKey = FormatTomlKeySegment(nativeKey, quoteHyphenated: true);
        var sb = new StringBuilder();
        sb.Append("[mcp_servers.").Append(formattedKey).AppendLine("]");

        McpTransportKind effectiveTransport = definition.Transport == McpTransportKind.Unknown
            ? McpServerDefinition.InferTransport(definition.Command, definition.Url)
            : definition.Transport;

        if (effectiveTransport == McpTransportKind.Stdio || !string.IsNullOrWhiteSpace(definition.Command))
        {
            if (!string.IsNullOrWhiteSpace(definition.Command))
            {
                sb.Append("command = ").AppendLine(FormatTomlString(definition.Command));
            }

            if (definition.Args.Count > 0)
            {
                sb.Append("args = [");
                for (int i = 0; i < definition.Args.Count; i++)
                {
                    if (i > 0)
                    {
                        sb.Append(", ");
                    }
                    sb.Append(FormatTomlString(definition.Args[i]));
                }
                sb.AppendLine("]");
            }

            if (!string.IsNullOrWhiteSpace(definition.WorkingDirectory))
            {
                sb.Append("cwd = ").AppendLine(FormatTomlString(definition.WorkingDirectory));
            }
        }
        else if (!string.IsNullOrWhiteSpace(definition.Url))
        {
            sb.Append("url = ").AppendLine(FormatTomlString(definition.Url));
        }

        if (definition.TimeoutSeconds.HasValue)
        {
            sb.Append("tool_timeout_sec = ").AppendLine(definition.TimeoutSeconds.Value.ToString(CultureInfo.InvariantCulture));
        }

        if (definition.NativeEnabled.HasValue)
        {
            sb.Append("enabled = ").AppendLine(definition.NativeEnabled.Value ? "true" : "false");
        }

        // Write scalar & array ExtraProperties directly inside [mcp_servers.<id>], deferring object extras to subtables
        var extraSubtables = new List<(string Key, JsonElement Obj)>();
        foreach (var (extraKey, extraVal) in definition.ExtraProperties)
        {
            if (CanonicalTomlKeys.Contains(extraKey))
            {
                continue;
            }

            if (extraVal.ValueKind == JsonValueKind.Object)
            {
                extraSubtables.Add((extraKey, extraVal));
            }
            else if (TryFormatJsonElementAsTomlValue(extraVal, out string tomlLiteral))
            {
                sb.Append(FormatTomlKeySegment(extraKey, quoteHyphenated: false))
                    .Append(" = ")
                    .AppendLine(tomlLiteral);
            }
        }

        if (definition.Env.Count > 0)
        {
            sb.AppendLine();
            sb.Append("[mcp_servers.").Append(formattedKey).AppendLine(".env]");
            foreach (var (k, v) in definition.Env)
            {
                sb.Append(FormatTomlKeySegment(k, quoteHyphenated: false))
                    .Append(" = ")
                    .AppendLine(FormatTomlString(v));
            }
        }

        if (definition.Headers.Count > 0)
        {
            sb.AppendLine();
            sb.Append("[mcp_servers.").Append(formattedKey).AppendLine(".http_headers]");
            foreach (var (k, v) in definition.Headers)
            {
                sb.Append(FormatTomlKeySegment(k, quoteHyphenated: true))
                    .Append(" = ")
                    .AppendLine(FormatTomlString(v));
            }
        }

        foreach (var (subKey, subObj) in extraSubtables)
        {
            sb.AppendLine();
            sb.Append("[mcp_servers.")
                .Append(formattedKey)
                .Append('.')
                .Append(FormatTomlKeySegment(subKey, quoteHyphenated: true))
                .AppendLine("]");

            foreach (JsonProperty prop in subObj.EnumerateObject())
            {
                if (TryFormatJsonElementAsTomlValue(prop.Value, out string literal))
                {
                    sb.Append(FormatTomlKeySegment(prop.Name, quoteHyphenated: true))
                        .Append(" = ")
                        .AppendLine(literal);
                }
            }
        }

        return sb.ToString();
    }

    private static string FormatTomlString(string value) =>
        TomlFormatHelper.ToString(value, TomlPropertyDisplayKind.Default);

    private static bool TryFormatJsonElementAsTomlValue(JsonElement element, out string tomlLiteral)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                tomlLiteral = FormatTomlString(element.GetString() ?? string.Empty);
                return true;
            case JsonValueKind.True:
                tomlLiteral = "true";
                return true;
            case JsonValueKind.False:
                tomlLiteral = "false";
                return true;
            case JsonValueKind.Number:
                if (element.TryGetInt64(out long l))
                {
                    tomlLiteral = l.ToString(CultureInfo.InvariantCulture);
                    return true;
                }
                if (element.TryGetDouble(out double d))
                {
                    tomlLiteral = TomlFormatHelper.ToString(d);
                    return true;
                }
                break;
            case JsonValueKind.Array:
                var items = new List<string>();
                foreach (JsonElement item in element.EnumerateArray())
                {
                    if (TryFormatJsonElementAsTomlValue(item, out string itemLit))
                    {
                        items.Add(itemLit);
                    }
                }
                tomlLiteral = "[" + string.Join(", ", items) + "]";
                return true;
            case JsonValueKind.Object:
                var pairs = new List<string>();
                foreach (JsonProperty prop in element.EnumerateObject())
                {
                    if (TryFormatJsonElementAsTomlValue(prop.Value, out string propLit))
                    {
                        pairs.Add($"{FormatTomlKeySegment(prop.Name, quoteHyphenated: true)} = {propLit}");
                    }
                }
                tomlLiteral = "{ " + string.Join(", ", pairs) + " }";
                return true;
        }

        tomlLiteral = string.Empty;
        return false;
    }

    private static bool TryConvertTomlValueToJsonElement(object value, out JsonElement element)
    {
        object? normalized = NormalizeTomlObjectForJson(value);
        if (normalized is null)
        {
            element = default;
            return false;
        }

        string json = JsonSerializer.Serialize(normalized);
        using JsonDocument doc = JsonDocument.Parse(json);
        element = doc.RootElement.Clone();
        return true;
    }

    private static object? NormalizeTomlObjectForJson(object? value) => value switch
    {
        null => null,
        string or bool or int or long or double or float or decimal => value,
        TomlDateTime dt => dt.ToString(),
        DateTime dt => dt.ToString("O", CultureInfo.InvariantCulture),
        DateTimeOffset dto => dto.ToString("O", CultureInfo.InvariantCulture),
        TomlArray arr => arr.Select(NormalizeTomlObjectForJson).ToList(),
        TomlTable tbl => tbl.ToDictionary(kv => kv.Key, kv => NormalizeTomlObjectForJson(kv.Value), StringComparer.Ordinal),
        TomlTableArray tblArr => tblArr.Select(NormalizeTomlObjectForJson).ToList(),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture)
    };

    private static List<int> FindMatchingServerTableIndices(DocumentSyntax doc, string nativeKey)
    {
        var indices = new List<int>();
        for (int i = 0; i < doc.Tables.ChildrenCount; i++)
        {
            TableSyntaxBase? table = doc.Tables.GetChild(i);
            if (table is null)
            {
                continue;
            }

            List<string> segments = ExtractKeySegments(table.Name);
            if (segments.Count >= 2 &&
                segments[0].Equals("mcp_servers", StringComparison.Ordinal) &&
                segments[1].Equals(nativeKey, StringComparison.Ordinal))
            {
                indices.Add(i);
            }
        }

        return indices;
    }

    private static bool RemoveDottedEntriesForServer(DocumentSyntax doc, string nativeKey)
    {
        bool removedAny = false;

        for (int i = doc.KeyValues.ChildrenCount - 1; i >= 0; i--)
        {
            KeyValueSyntax? kv = doc.KeyValues.GetChild(i);
            if (kv is null)
            {
                continue;
            }

            List<string> segs = ExtractKeySegments(kv.Key);
            if (segs.Count >= 2 &&
                segs[0].Equals("mcp_servers", StringComparison.Ordinal) &&
                segs[1].Equals(nativeKey, StringComparison.Ordinal))
            {
                doc.KeyValues.RemoveChildAt(i);
                removedAny = true;
            }
        }

        for (int t = 0; t < doc.Tables.ChildrenCount; t++)
        {
            TableSyntaxBase? table = doc.Tables.GetChild(t);
            if (table is null)
            {
                continue;
            }

            List<string> tableSegs = ExtractKeySegments(table.Name);
            if (tableSegs.Count == 1 && tableSegs[0].Equals("mcp_servers", StringComparison.Ordinal))
            {
                for (int i = table.Items.ChildrenCount - 1; i >= 0; i--)
                {
                    KeyValueSyntax? kv = table.Items.GetChild(i);
                    if (kv is null)
                    {
                        continue;
                    }

                    List<string> segs = ExtractKeySegments(kv.Key);
                    if (segs.Count >= 1 && segs[0].Equals(nativeKey, StringComparison.Ordinal))
                    {
                        table.Items.RemoveChildAt(i);
                        removedAny = true;
                    }
                }
            }
        }

        return removedAny;
    }

    private static List<string> ExtractKeySegments(KeySyntax? keySyntax)
    {
        var segments = new List<string>();
        if (keySyntax is null)
        {
            return segments;
        }

        if (keySyntax.Key is not null)
        {
            segments.Add(UnwrapKeyPart(keySyntax.Key));
        }

        if (keySyntax.DotKeys is not null)
        {
            foreach (DottedKeyItemSyntax dotItem in keySyntax.DotKeys)
            {
                if (dotItem.Key is not null)
                {
                    segments.Add(UnwrapKeyPart(dotItem.Key));
                }
            }
        }

        return segments;
    }

    private static string UnwrapKeyPart(BareKeyOrStringValueSyntax part) => part switch
    {
        StringValueSyntax str => str.Value ?? string.Empty,
        BareKeySyntax bare => bare.Key?.Text ?? string.Empty,
        _ => part.ToString().Trim().Trim('"', '\'')
    };

    private static List<SyntaxTrivia> ExtractLeadingTrivia(TableSyntaxBase table)
    {
        var result = new List<SyntaxTrivia>();
        if (table.LeadingTrivia is not null)
        {
            foreach (SyntaxTrivia t in table.LeadingTrivia)
            {
                result.Add(new SyntaxTrivia(t.Kind, t.Text ?? string.Empty));
            }
        }

        if (table.OpenBracket?.LeadingTrivia is not null)
        {
            foreach (SyntaxTrivia t in table.OpenBracket.LeadingTrivia)
            {
                result.Add(new SyntaxTrivia(t.Kind, t.Text ?? string.Empty));
            }
        }

        return result;
    }

    private static void ApplyLeadingTrivia(TableSyntaxBase table, List<SyntaxTrivia> trivia)
    {
        if (table.OpenBracket is not null)
        {
            table.OpenBracket.LeadingTrivia?.Clear();
            foreach (SyntaxTrivia t in trivia)
            {
                table.OpenBracket.AddLeadingTrivia(new SyntaxTrivia(t.Kind, t.Text ?? string.Empty));
            }
        }
        else
        {
            table.LeadingTrivia?.Clear();
            foreach (SyntaxTrivia t in trivia)
            {
                table.AddLeadingTrivia(new SyntaxTrivia(t.Kind, t.Text ?? string.Empty));
            }
        }
    }

    private static void EnsureLeadingBlankLine(TableSyntaxBase table)
    {
        var nl = new SyntaxTrivia(TokenKind.NewLine, "\n");
        if (table.OpenBracket is not null)
        {
            table.OpenBracket.AddLeadingTrivia(nl);
        }
        else
        {
            table.AddLeadingTrivia(nl);
        }
    }

    private static async Task<string> ReadFileIfExistsAsync(string configPath, CancellationToken cancellationToken)
    {
        string resolvedPath = McpSafetyGuard.ResolveFinalTargetPath(configPath);
        if (!File.Exists(resolvedPath))
        {
            return string.Empty;
        }

        return await File.ReadAllTextAsync(resolvedPath, cancellationToken).ConfigureAwait(false);
    }

    private static DocumentSyntax ParseSyntaxStrict(string tomlText, string sourcePath)
    {
        DocumentSyntax doc = SyntaxParser.Parse(tomlText, sourcePath);
        if (doc.HasErrors)
        {
            throw new InvalidDataException(
                $"Cannot safely edit TOML file '{sourcePath}' because it contains syntax errors: {FormatDiagnostics(doc.Diagnostics)}");
        }

        return doc;
    }

    private static void ValidateTomlRoundTrip(string output, string sourcePath)
    {
        DocumentSyntax verify = SyntaxParser.Parse(output, sourcePath);
        if (verify.HasErrors)
        {
            throw new InvalidOperationException(
                $"Aborted writing '{sourcePath}' because post-edit TOML validation failed: {FormatDiagnostics(verify.Diagnostics)}");
        }
    }

    private static string NormalizeTrailingNewline(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        return text.EndsWith('\n') ? text : text + "\n";
    }

    private static string FormatDiagnostics(DiagnosticsBag diagnostics) =>
        string.Join("; ", diagnostics.Select(d => d.ToString()));

    private static string? GetTomlString(TomlTable table, string key) =>
        table.TryGetValue(key, out object? val) && val is string s ? s : null;

    private static bool? GetTomlBool(TomlTable table, string key) =>
        table.TryGetValue(key, out object? val) && val is bool b ? b : null;

    private static int? GetTomlInt(TomlTable table, string key)
    {
        if (!table.TryGetValue(key, out object? val))
        {
            return null;
        }

        return val switch
        {
            int i => i,
            long l when l is >= int.MinValue and <= int.MaxValue => (int)l,
            _ => null
        };
    }

    private static Dictionary<string, string> ParseTomlStringTable(TomlTable parent, string key)
    {
        var dict = new Dictionary<string, string>(StringComparer.Ordinal);
        if (parent.TryGetValue(key, out object? raw) && raw is TomlTable subTable)
        {
            foreach (var (k, v) in subTable)
            {
                if (v is not null)
                {
                    dict[k] = Convert.ToString(v, CultureInfo.InvariantCulture) ?? string.Empty;
                }
            }
        }

        return dict;
    }
}

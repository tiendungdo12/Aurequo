using System.Text;
using System.Text.Json;

namespace Aurequo.Core.Skills;

/// <summary>
/// Pure-BCL parser for <c>agentskills.io</c> <c>SKILL.md</c> YAML frontmatter and Markdown bodies.
/// Supports <c>name</c>, <c>description</c> (including <c>&gt;</c>, <c>&gt;-</c>, <c>|</c>, <c>|-</c> blocks),
/// <c>license</c>, <c>compatibility</c>, <c>metadata</c> (YAML maps and JSON objects), <c>allowed-tools</c>,
/// UTF-8 BOM, and CRLF/LF line endings.
/// </summary>
public static class SkillManifestParser
{
    /// <summary>
    /// Reads and parses <c>SKILL.md</c> from <paramref name="skillDirectory"/>.
    /// </summary>
    public static SkillManifest ParseDirectory(string skillDirectory, string defaultId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(skillDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(defaultId);

        string skillFile = Path.Combine(skillDirectory, "SKILL.md");
        if (!File.Exists(skillFile))
        {
            return new SkillManifest
            {
                Name = defaultId,
                Description = "Custom agent skill",
                MarkdownBody = string.Empty,
                HasFrontmatter = false
            };
        }

        try
        {
            string content = File.ReadAllText(skillFile, Encoding.UTF8);
            return ParseContent(content, defaultId);
        }
        catch
        {
            return new SkillManifest
            {
                Name = defaultId,
                Description = "Agent skill",
                MarkdownBody = string.Empty,
                HasFrontmatter = false
            };
        }
    }

    /// <summary>
    /// Parses raw <c>SKILL.md</c> text into a <see cref="SkillManifest"/>.
    /// </summary>
    public static SkillManifest ParseContent(string? content, string defaultId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(defaultId);

        if (string.IsNullOrEmpty(content))
        {
            return new SkillManifest
            {
                Name = defaultId,
                Description = "Custom agent skill",
                MarkdownBody = string.Empty,
                HasFrontmatter = false
            };
        }

        string normalized = StripBom(content).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

        if (!TrySplitFrontmatter(normalized, out string frontmatter, out string markdownBody))
        {
            return new SkillManifest
            {
                Name = defaultId,
                Description = ExtractSummary(normalized),
                MarkdownBody = normalized.TrimStart('\n'),
                HasFrontmatter = false
            };
        }

        var fields = ParseFrontmatterFields(frontmatter);

        string name = fields.Scalars.TryGetValue("name", out string? parsedName) && !string.IsNullOrWhiteSpace(parsedName)
            ? parsedName
            : defaultId;

        string description = fields.Scalars.TryGetValue("description", out string? parsedDesc) && !string.IsNullOrWhiteSpace(parsedDesc)
            ? parsedDesc
            : ExtractSummary(markdownBody);

        string? license = fields.Scalars.TryGetValue("license", out string? parsedLicense) && !string.IsNullOrWhiteSpace(parsedLicense)
            ? parsedLicense
            : null;

        string? compatibility = fields.Scalars.TryGetValue("compatibility", out string? parsedCompat) && !string.IsNullOrWhiteSpace(parsedCompat)
            ? parsedCompat
            : null;

        return new SkillManifest
        {
            Name = name,
            Description = description,
            License = license,
            Compatibility = compatibility,
            Metadata = fields.Metadata,
            AllowedTools = fields.AllowedTools,
            AllowedToolsRaw = fields.AllowedToolsRaw,
            MarkdownBody = markdownBody,
            HasFrontmatter = true
        };
    }

    private static string StripBom(string text) =>
        text.Length > 0 && text[0] == '\uFEFF' ? text[1..] : text;

    private static bool TrySplitFrontmatter(string normalized, out string frontmatter, out string markdownBody)
    {
        frontmatter = string.Empty;
        markdownBody = normalized;

        string[] lines = normalized.Split('\n');
        if (lines.Length < 3 || !lines[0].TrimEnd().Equals("---", StringComparison.Ordinal))
        {
            return false;
        }

        int closingIndex = -1;
        for (int i = 1; i < lines.Length; i++)
        {
            string trimmed = lines[i].TrimEnd();
            if (trimmed.Equals("---", StringComparison.Ordinal) || trimmed.Equals("...", StringComparison.Ordinal))
            {
                closingIndex = i;
                break;
            }
        }

        if (closingIndex < 0)
        {
            return false;
        }

        frontmatter = string.Join('\n', lines, 1, closingIndex - 1);
        markdownBody = closingIndex + 1 < lines.Length
            ? string.Join('\n', lines, closingIndex + 1, lines.Length - closingIndex - 1).TrimStart('\n')
            : string.Empty;

        return true;
    }

    private sealed class ParsedFrontmatter
    {
        public Dictionary<string, string> Scalars { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> Metadata { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> AllowedTools { get; } = [];
        public string? AllowedToolsRaw { get; set; }
    }

    private static ParsedFrontmatter ParseFrontmatterFields(string frontmatter)
    {
        var result = new ParsedFrontmatter();
        string[] lines = frontmatter.Split('\n');
        int i = 0;

        while (i < lines.Length)
        {
            string line = lines[i];
            if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith('#'))
            {
                i++;
                continue;
            }

            int indent = CountLeadingSpaces(line);
            if (indent > 0)
            {
                // Skip orphaned indented lines
                i++;
                continue;
            }

            int colonIndex = line.IndexOf(':');
            if (colonIndex <= 0)
            {
                i++;
                continue;
            }

            string key = line[..colonIndex].Trim();
            string rawValue = line[(colonIndex + 1)..].Trim();
            i++;

            if (key.Equals("metadata", StringComparison.OrdinalIgnoreCase))
            {
                i = ParseMetadataBlock(lines, i, rawValue, result.Metadata);
                continue;
            }

            if (key.Equals("allowed-tools", StringComparison.OrdinalIgnoreCase))
            {
                i = ParseAllowedTools(lines, i, rawValue, result);
                continue;
            }

            if (IsYamlBlockIndicator(rawValue, out bool folded, out bool stripTrailing))
            {
                var blockLines = CollectIndentedBlock(lines, ref i, indent);
                result.Scalars[key] = FormatBlockScalar(blockLines, folded, stripTrailing);
                continue;
            }

            if (string.IsNullOrEmpty(rawValue))
            {
                // Check for indented continuation on subsequent lines (plain multi-line scalar)
                var contLines = CollectIndentedBlock(lines, ref i, indent);
                if (contLines.Count > 0)
                {
                    result.Scalars[key] = string.Join(' ', contLines.Select(l => l.Trim()).Where(l => l.Length > 0));
                }
                continue;
            }

            result.Scalars[key] = UnquoteYamlScalar(rawValue);
        }

        return result;
    }

    private static int ParseMetadataBlock(
        string[] lines,
        int index,
        string inlineValue,
        Dictionary<string, string> metadata)
    {
        // Case 1: Inline JSON object starting on same line: metadata: { ... }
        if (inlineValue.StartsWith('{'))
        {
            var sb = new StringBuilder(inlineValue);
            int depth = CountBraceBalance(inlineValue);
            while (depth > 0 && index < lines.Length)
            {
                string next = lines[index];
                sb.Append('\n').Append(next);
                depth += CountBraceBalance(next);
                index++;
            }

            TryFlattenJsonMetadata(sb.ToString(), metadata);
            return index;
        }

        // Collect all indented lines under `metadata:`
        var block = CollectIndentedBlock(lines, ref index, parentIndent: 0);
        if (block.Count == 0)
        {
            return index;
        }

        string joined = string.Join('\n', block).Trim();
        if (joined.StartsWith('{'))
        {
            TryFlattenJsonMetadata(joined, metadata);
            return index;
        }

        // Case 2: Nested YAML map (supports multi-level nesting via indentation stack)
        var prefixStack = new Stack<(int Indent, string Key)>();
        foreach (string rawLine in block)
        {
            if (string.IsNullOrWhiteSpace(rawLine) || rawLine.TrimStart().StartsWith('#'))
            {
                continue;
            }

            int lineIndent = CountLeadingSpaces(rawLine);
            string trimmed = rawLine.Trim();
            int colonIdx = trimmed.IndexOf(':');
            if (colonIdx <= 0)
            {
                continue;
            }

            string subKey = trimmed[..colonIdx].Trim().Trim('"', '\'');
            string subVal = trimmed[(colonIdx + 1)..].Trim();

            while (prefixStack.Count > 0 && prefixStack.Peek().Indent >= lineIndent)
            {
                prefixStack.Pop();
            }

            string fullKey = prefixStack.Count > 0
                ? string.Join('.', prefixStack.Reverse().Select(p => p.Key).Append(subKey))
                : subKey;

            if (string.IsNullOrEmpty(subVal))
            {
                prefixStack.Push((lineIndent, subKey));
            }
            else
            {
                metadata[fullKey] = UnquoteYamlScalar(subVal);
            }
        }

        return index;
    }

    private static void TryFlattenJsonMetadata(string jsonText, Dictionary<string, string> metadata)
    {
        try
        {
            using var doc = JsonDocument.Parse(jsonText);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                FlattenJsonElement(doc.RootElement, prefix: string.Empty, metadata);
            }
        }
        catch
        {
            // Ignore malformed metadata JSON without failing the rest of SKILL.md parsing
        }
    }

    private static void FlattenJsonElement(JsonElement element, string prefix, Dictionary<string, string> metadata)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var prop in element.EnumerateObject())
                {
                    string key = string.IsNullOrEmpty(prefix) ? prop.Name : $"{prefix}.{prop.Name}";
                    FlattenJsonElement(prop.Value, key, metadata);
                }
                break;

            case JsonValueKind.Array:
                if (!string.IsNullOrEmpty(prefix))
                {
                    var items = element.EnumerateArray().Select(e => e.ValueKind == JsonValueKind.String ? e.GetString() ?? string.Empty : e.GetRawText());
                    metadata[prefix] = string.Join(", ", items);
                }
                break;

            case JsonValueKind.String:
                if (!string.IsNullOrEmpty(prefix))
                {
                    metadata[prefix] = element.GetString() ?? string.Empty;
                }
                break;

            case JsonValueKind.Number:
            case JsonValueKind.True:
            case JsonValueKind.False:
                if (!string.IsNullOrEmpty(prefix))
                {
                    metadata[prefix] = element.GetRawText();
                }
                break;
        }
    }

    private static int ParseAllowedTools(
        string[] lines,
        int index,
        string inlineValue,
        ParsedFrontmatter result)
    {
        if (!string.IsNullOrWhiteSpace(inlineValue))
        {
            string unquoted = UnquoteYamlScalar(inlineValue);
            result.AllowedToolsRaw = unquoted;

            string inner = unquoted;
            if (inner.StartsWith('[') && inner.EndsWith(']'))
            {
                inner = inner[1..^1];
            }

            foreach (string token in SplitAllowedToolsTokens(inner))
            {
                string cleaned = UnquoteYamlScalar(token);
                if (!string.IsNullOrWhiteSpace(cleaned))
                {
                    result.AllowedTools.Add(cleaned);
                }
            }

            return index;
        }

        // Multi-line YAML sequence (`- ToolName`)
        var block = CollectIndentedBlock(lines, ref index, parentIndent: 0);
        if (block.Count == 0)
        {
            return index;
        }

        var rawItems = new List<string>();
        foreach (string rawLine in block)
        {
            string trimmed = rawLine.Trim();
            if (trimmed.StartsWith('-'))
            {
                string item = UnquoteYamlScalar(trimmed[1..].Trim());
                if (!string.IsNullOrWhiteSpace(item))
                {
                    result.AllowedTools.Add(item);
                    rawItems.Add(item);
                }
            }
        }

        if (rawItems.Count > 0)
        {
            result.AllowedToolsRaw = string.Join(' ', rawItems);
        }

        return index;
    }

    private static bool IsYamlBlockIndicator(string rawValue, out bool folded, out bool stripTrailing)
    {
        folded = false;
        stripTrailing = false;

        string trimmed = rawValue.Trim();
        return trimmed switch
        {
            ">" => Set(true, false, out folded, out stripTrailing),
            ">-" => Set(true, true, out folded, out stripTrailing),
            ">+" => Set(true, false, out folded, out stripTrailing),
            "|" => Set(false, false, out folded, out stripTrailing),
            "|-" => Set(false, true, out folded, out stripTrailing),
            "|+" => Set(false, false, out folded, out stripTrailing),
            _ => false
        };

        static bool Set(bool f, bool s, out bool fo, out bool st)
        {
            fo = f;
            st = s;
            return true;
        }
    }

    private static List<string> CollectIndentedBlock(string[] lines, ref int index, int parentIndent)
    {
        var collected = new List<string>();
        int? blockIndent = null;

        while (index < lines.Length)
        {
            string line = lines[index];
            if (string.IsNullOrWhiteSpace(line))
            {
                // Look ahead to see if another indented line follows; if not, stop before trailing blanks
                int lookahead = index + 1;
                while (lookahead < lines.Length && string.IsNullOrWhiteSpace(lines[lookahead]))
                {
                    lookahead++;
                }

                if (lookahead >= lines.Length || CountLeadingSpaces(lines[lookahead]) <= parentIndent)
                {
                    break;
                }

                collected.Add(string.Empty);
                index++;
                continue;
            }

            int indent = CountLeadingSpaces(line);
            if (indent <= parentIndent)
            {
                break;
            }

            blockIndent ??= indent;
            int stripCount = Math.Min(blockIndent.Value, line.Length);
            collected.Add(line[stripCount..]);
            index++;
        }

        return collected;
    }

    private static string FormatBlockScalar(List<string> blockLines, bool folded, bool stripTrailing)
    {
        if (blockLines.Count == 0)
        {
            return string.Empty;
        }

        while (stripTrailing && blockLines.Count > 0 && string.IsNullOrEmpty(blockLines[^1]))
        {
            blockLines.RemoveAt(blockLines.Count - 1);
        }

        if (!folded)
        {
            return string.Join('\n', blockLines).TrimEnd('\n');
        }

        var paragraphs = new List<string>();
        var current = new StringBuilder();

        foreach (string line in blockLines)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                if (current.Length > 0)
                {
                    paragraphs.Add(current.ToString());
                    current.Clear();
                }
            }
            else
            {
                if (current.Length > 0)
                {
                    current.Append(' ');
                }
                current.Append(line.Trim());
            }
        }

        if (current.Length > 0)
        {
            paragraphs.Add(current.ToString());
        }

        return string.Join("\n\n", paragraphs);
    }

    private static IEnumerable<string> SplitAllowedToolsTokens(string input)
    {
        var current = new StringBuilder();
        int parenDepth = 0;
        char quoteChar = '\0';

        for (int i = 0; i < input.Length; i++)
        {
            char c = input[i];
            if (quoteChar != '\0')
            {
                current.Append(c);
                if (c == '\\' && quoteChar == '"' && i + 1 < input.Length)
                {
                    current.Append(input[++i]);
                }
                else if (c == quoteChar)
                {
                    quoteChar = '\0';
                }

                continue;
            }

            if (c is '"' or '\'')
            {
                quoteChar = c;
                current.Append(c);
            }
            else if (c == '(')
            {
                parenDepth++;
                current.Append(c);
            }
            else if (c == ')')
            {
                if (parenDepth > 0)
                {
                    parenDepth--;
                }
                current.Append(c);
            }
            else if (parenDepth == 0 && c is ' ' or ',' or '\t')
            {
                if (current.Length > 0)
                {
                    yield return current.ToString();
                    current.Clear();
                }
            }
            else
            {
                current.Append(c);
            }
        }

        if (current.Length > 0)
        {
            yield return current.ToString();
        }
    }

    private static string UnquoteYamlScalar(string value)
    {
        string trimmed = value.Trim();
        if (trimmed.Length >= 2)
        {
            if (trimmed[0] == '\'' && trimmed[^1] == '\'')
            {
                string innerSingle = trimmed[1..^1];
                return innerSingle.Contains("''", StringComparison.Ordinal)
                    ? innerSingle.Replace("''", "'", StringComparison.Ordinal)
                    : innerSingle;
            }

            if (trimmed[0] == '"' && trimmed[^1] == '"')
            {
                string inner = trimmed[1..^1];
                if (!inner.Contains('\\', StringComparison.Ordinal))
                {
                    return inner;
                }

                var sb = new StringBuilder(inner.Length);
                for (int i = 0; i < inner.Length; i++)
                {
                    char c = inner[i];
                    if (c == '\\' && i + 1 < inner.Length)
                    {
                        char next = inner[i + 1];
                        switch (next)
                        {
                            case '\\':
                                sb.Append('\\');
                                i++;
                                break;
                            case '"':
                                sb.Append('"');
                                i++;
                                break;
                            case 'n':
                                sb.Append('\n');
                                i++;
                                break;
                            case 'r':
                                sb.Append('\r');
                                i++;
                                break;
                            case 't':
                                sb.Append('\t');
                                i++;
                                break;
                            case '0':
                                sb.Append('\0');
                                i++;
                                break;
                            case '/':
                                sb.Append('/');
                                i++;
                                break;
                            case 'b':
                                sb.Append('\b');
                                i++;
                                break;
                            case 'f':
                                sb.Append('\f');
                                i++;
                                break;
                            case 'a':
                                sb.Append('\a');
                                i++;
                                break;
                            case 'v':
                                sb.Append('\v');
                                i++;
                                break;
                            case ' ':
                                sb.Append(' ');
                                i++;
                                break;
                            default:
                                sb.Append('\\').Append(next);
                                i++;
                                break;
                        }
                    }
                    else
                    {
                        sb.Append(c);
                    }
                }

                return sb.ToString();
            }
        }

        return trimmed;
    }

    private static int CountLeadingSpaces(string line)
    {
        int count = 0;
        while (count < line.Length && line[count] == ' ')
        {
            count++;
        }
        return count;
    }

    private static int CountBraceBalance(string text)
    {
        int balance = 0;
        bool inString = false;
        char prev = '\0';

        foreach (char c in text)
        {
            if (c == '"' && prev != '\\')
            {
                inString = !inString;
            }
            else if (!inString)
            {
                if (c == '{') balance++;
                else if (c == '}') balance--;
            }

            prev = c;
        }

        return balance;
    }

    private static string ExtractSummary(string markdown)
    {
        var lines = markdown.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Where(l => !l.StartsWith('#') && !l.StartsWith("---") && !string.IsNullOrWhiteSpace(l))
            .ToList();

        if (lines.Count == 0)
        {
            return "Agent skill";
        }

        string firstLine = lines[0].Trim();
        if (firstLine.Length > 180)
        {
            firstLine = firstLine[..177] + "…";
        }

        return firstLine;
    }
}

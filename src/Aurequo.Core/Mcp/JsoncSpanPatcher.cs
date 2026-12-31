using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Aurequo.Core.Mcp;

/// <summary>
/// AOT-safe surgical UTF-8 JSONC span patcher built on <see cref="Utf8JsonReader"/>.
/// Modifies only targeted property spans so <c>//</c> and <c>/* */</c> comments,
/// trailing commas, key ordering, and unrelated editor settings remain intact.
/// </summary>
public static class JsoncSpanPatcher
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly JsonReaderOptions ReaderOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private sealed record PropertySpan(
        string Name,
        int NameStart,
        int ValueStart,
        int ValueEnd,
        int CommaIndex,
        bool HasTrailingComma);

    private sealed record ObjectBounds(
        int OpenBraceIndex,
        int CloseBraceIndex,
        List<PropertySpan> Properties);

    /// <summary>
    /// Inserts or replaces <paramref name="propertyName"/> inside the nested object at <paramref name="parentObjectPath"/>
    /// with <paramref name="rawJsonValue"/>, preserving all surrounding comments, trailing commas, and sibling properties.
    /// Creates missing parent objects automatically.
    /// </summary>
    public static string UpsertProperty(
        string? jsonc,
        IReadOnlyList<string> parentObjectPath,
        string propertyName,
        string rawJsonValue)
    {
        ArgumentNullException.ThrowIfNull(parentObjectPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(propertyName);
        ArgumentException.ThrowIfNullOrWhiteSpace(rawJsonValue);

        string nl = DetectNewLine(jsonc);
        string current = string.IsNullOrWhiteSpace(jsonc) ? "{}" + nl : jsonc;

        // Ensure every segment in parentObjectPath exists as an object
        for (int i = 0; i < parentObjectPath.Count; i++)
        {
            string[] prefix = parentObjectPath.Take(i).ToArray();
            string segment = parentObjectPath[i];

            byte[] bytes = Utf8NoBom.GetBytes(current);
            if (!TryLocateObject(bytes, prefix, out ObjectBounds? parentBounds) || parentBounds is null)
            {
                throw new InvalidOperationException($"JSONC object path '{string.Join('.', prefix)}' could not be located.");
            }

            PropertySpan? existing = FindProperty(parentBounds, segment);
            if (existing is null)
            {
                current = InsertPropertyIntoObject(bytes, parentBounds, segment, "{}", nl);
            }
            else if (bytes[existing.ValueStart] != (byte)'{')
            {
                // Replace non-object placeholder with an empty object so nested properties can be written.
                current = ReplaceValueSpan(bytes, existing, "{}", nl);
            }
        }

        byte[] finalBytes = Utf8NoBom.GetBytes(current);
        if (!TryLocateObject(finalBytes, parentObjectPath, out ObjectBounds? targetBounds) || targetBounds is null)
        {
            throw new InvalidOperationException($"JSONC object path '{string.Join('.', parentObjectPath)}' is not an object.");
        }

        PropertySpan? targetProp = FindProperty(targetBounds, propertyName);
        string updated = targetProp is not null
            ? ReplaceValueSpan(finalBytes, targetProp, rawJsonValue, nl)
            : InsertPropertyIntoObject(finalBytes, targetBounds, propertyName, rawJsonValue, nl);

        ValidateJsonc(updated);
        return updated;
    }

    /// <summary>
    /// Removes <paramref name="propertyName"/> from the object at <paramref name="parentObjectPath"/> without
    /// altering comments, trailing commas, or unrelated properties.
    /// </summary>
    public static string RemoveProperty(
        string jsonc,
        IReadOnlyList<string> parentObjectPath,
        string propertyName,
        out bool removed)
    {
        ArgumentNullException.ThrowIfNull(parentObjectPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(propertyName);

        removed = false;
        if (string.IsNullOrWhiteSpace(jsonc))
        {
            return jsonc;
        }

        byte[] bytes = Utf8NoBom.GetBytes(jsonc);
        if (!TryLocateObject(bytes, parentObjectPath, out ObjectBounds? bounds) || bounds is null)
        {
            return jsonc;
        }

        int propIndex = bounds.Properties.FindIndex(p => string.Equals(p.Name, propertyName, StringComparison.Ordinal));
        if (propIndex < 0)
        {
            return jsonc;
        }

        PropertySpan target = bounds.Properties[propIndex];
        int deleteStart = ExpandStartToLineIndentation(bytes, target.NameStart, bounds.OpenBraceIndex + 1);
        int deleteEnd = target.HasTrailingComma ? target.CommaIndex + 1 : target.ValueEnd;
        deleteEnd = ConsumeTrailingHorizontalWhitespaceAndSingleNewLine(bytes, deleteEnd, bounds.CloseBraceIndex);

        // If we are removing the last property that had NO trailing comma, and there is a preceding property
        // with a comma before us, remove that preceding comma ONLY if we aren't leaving a trailing comma inside strict JSON.
        // Wait: JSONC allows trailing commas, but removing a preceding comma when it was the separator before the last
        // element keeps strict JSON valid too (e.g. files without trailing commas stay valid strict JSON!).
        int precedingCommaToRemove = -1;
        if (!target.HasTrailingComma && propIndex > 0)
        {
            PropertySpan prev = bounds.Properties[propIndex - 1];
            if (prev.HasTrailingComma && prev.CommaIndex >= 0 && !UsesTrailingCommas(bounds))
            {
                precedingCommaToRemove = prev.CommaIndex;
            }
        }

        using var ms = new MemoryStream(bytes.Length);
        if (precedingCommaToRemove >= 0 && precedingCommaToRemove < deleteStart)
        {
            ms.Write(bytes, 0, precedingCommaToRemove);
            ms.Write(bytes, precedingCommaToRemove + 1, deleteStart - (precedingCommaToRemove + 1));
            ms.Write(bytes, deleteEnd, bytes.Length - deleteEnd);
        }
        else
        {
            ms.Write(bytes, 0, deleteStart);
            ms.Write(bytes, deleteEnd, bytes.Length - deleteEnd);
        }

        string updated = Utf8NoBom.GetString(ms.ToArray());
        ValidateJsonc(updated);
        removed = true;
        return updated;
    }

    /// <summary>
    /// Surgically sets or inserts a boolean property inside an existing object at <paramref name="objectPath"/>.
    /// Returns <see langword="false"/> if the target object does not exist.
    /// </summary>
    public static bool TrySetBooleanProperty(
        string jsonc,
        IReadOnlyList<string> objectPath,
        string propertyName,
        bool value,
        out string updatedJsonc)
    {
        updatedJsonc = jsonc;
        if (string.IsNullOrWhiteSpace(jsonc))
        {
            return false;
        }

        byte[] bytes = Utf8NoBom.GetBytes(jsonc);
        if (!TryLocateObject(bytes, objectPath, out ObjectBounds? bounds) || bounds is null)
        {
            return false;
        }

        string nl = DetectNewLine(jsonc);
        string literal = value ? "true" : "false";
        PropertySpan? existing = FindProperty(bounds, propertyName);
        updatedJsonc = existing is not null
            ? ReplaceValueSpan(bytes, existing, literal, nl)
            : InsertPropertyIntoObject(bytes, bounds, propertyName, literal, nl);

        ValidateJsonc(updatedJsonc);
        return true;
    }

    /// <summary>
    /// Checks whether an object exists at <paramref name="objectPath"/> in <paramref name="jsonc"/>.
    /// </summary>
    public static bool HasObjectAtPath(string? jsonc, IReadOnlyList<string> objectPath)
    {
        if (string.IsNullOrWhiteSpace(jsonc))
        {
            return false;
        }

        try
        {
            byte[] bytes = Utf8NoBom.GetBytes(jsonc);
            return TryLocateObject(bytes, objectPath, out ObjectBounds? bounds) && bounds is not null;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// Validates that <paramref name="jsonc"/> parses cleanly with <see cref="Utf8JsonReader"/> (JSONC mode).
    /// </summary>
    public static void ValidateJsonc(string jsonc)
    {
        byte[] bytes = Utf8NoBom.GetBytes(jsonc);
        var reader = new Utf8JsonReader(bytes, ReaderOptions);
        while (reader.Read())
        {
        }
    }

    private static string ReplaceValueSpan(byte[] bytes, PropertySpan prop, string rawJsonValue, string nl)
    {
        string propIndent = GetLineIndentation(bytes, prop.NameStart);
        string formattedValue = ReindentMultilineJson(rawJsonValue, propIndent, nl);
        byte[] replacement = Utf8NoBom.GetBytes(formattedValue);

        using var ms = new MemoryStream(bytes.Length + replacement.Length);
        ms.Write(bytes, 0, prop.ValueStart);
        ms.Write(replacement, 0, replacement.Length);
        ms.Write(bytes, prop.ValueEnd, bytes.Length - prop.ValueEnd);
        return Utf8NoBom.GetString(ms.ToArray());
    }

    private static string InsertPropertyIntoObject(
        byte[] bytes,
        ObjectBounds bounds,
        string propertyName,
        string rawJsonValue,
        string nl)
    {
        string closeIndent = GetLineIndentation(bytes, bounds.CloseBraceIndex);
        string propIndent = bounds.Properties.Count > 0
            ? GetLineIndentation(bytes, bounds.Properties[^1].NameStart)
            : closeIndent + "  ";

        string encodedName = $"\"{JsonEncodedText.Encode(propertyName, JavaScriptEncoder.UnsafeRelaxedJsonEscaping).Value}\"";
        string formattedValue = ReindentMultilineJson(rawJsonValue, propIndent, nl);
        string propertyChunk = $"{encodedName}: {formattedValue}";

        if (bounds.Properties.Count == 0)
        {
            // Empty object: preserve any comments between '{' and '}'
            int insertPos = bounds.CloseBraceIndex;
            string prefix = EndsWithNewLine(bytes, insertPos) ? string.Empty : nl;
            string insertion = $"{prefix}{propIndent}{propertyChunk}{nl}{closeIndent}";
            byte[] insertBytes = Utf8NoBom.GetBytes(insertion);

            // Replace leading horizontal whitespace right before '}' if we added closeIndent
            int beforeClose = FindLineStart(bytes, bounds.CloseBraceIndex);
            bool onlySpacesBeforeClose = IsOnlyHorizontalWhitespace(bytes, beforeClose, bounds.CloseBraceIndex);
            int writeUpTo = onlySpacesBeforeClose ? beforeClose : bounds.CloseBraceIndex;

            using var msEmpty = new MemoryStream(bytes.Length + insertBytes.Length);
            msEmpty.Write(bytes, 0, writeUpTo);
            msEmpty.Write(insertBytes, 0, insertBytes.Length);
            msEmpty.Write(bytes, bounds.CloseBraceIndex, bytes.Length - bounds.CloseBraceIndex);
            return Utf8NoBom.GetString(msEmpty.ToArray());
        }

        PropertySpan last = bounds.Properties[^1];
        bool keepTrailingComma = UsesTrailingCommas(bounds);
        string trailingCommaSuffix = keepTrailingComma ? "," : string.Empty;

        using var ms = new MemoryStream(bytes.Length + propertyChunk.Length + 32);
        if (last.HasTrailingComma)
        {
            int insertPos = last.CommaIndex + 1;
            string insertion = $"{nl}{propIndent}{propertyChunk}{trailingCommaSuffix}";
            byte[] insertBytes = Utf8NoBom.GetBytes(insertion);

            ms.Write(bytes, 0, insertPos);
            ms.Write(insertBytes, 0, insertBytes.Length);
            ms.Write(bytes, insertPos, bytes.Length - insertPos);
        }
        else
        {
            int insertPos = last.ValueEnd;
            string insertion = $",{nl}{propIndent}{propertyChunk}{trailingCommaSuffix}";
            byte[] insertBytes = Utf8NoBom.GetBytes(insertion);

            ms.Write(bytes, 0, insertPos);
            ms.Write(insertBytes, 0, insertBytes.Length);
            ms.Write(bytes, insertPos, bytes.Length - insertPos);
        }

        return Utf8NoBom.GetString(ms.ToArray());
    }

    private static bool TryLocateObject(
        ReadOnlySpan<byte> utf8,
        IReadOnlyList<string> path,
        out ObjectBounds? bounds)
    {
        bounds = null;
        var reader = new Utf8JsonReader(utf8, ReaderOptions);
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
        {
            return false;
        }

        int depthIndex = 0;
        while (depthIndex < path.Count)
        {
            string wanted = path[depthIndex];
            bool found = false;

            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                {
                    return false;
                }

                if (reader.TokenType != JsonTokenType.PropertyName)
                {
                    continue;
                }

                string propName = reader.GetString() ?? string.Empty;
                if (!reader.Read())
                {
                    return false;
                }

                if (string.Equals(propName, wanted, StringComparison.Ordinal))
                {
                    if (reader.TokenType != JsonTokenType.StartObject)
                    {
                        return false;
                    }

                    found = true;
                    depthIndex++;
                    break;
                }

                reader.Skip();
            }

            if (!found)
            {
                return false;
            }
        }

        bounds = ParseObjectBounds(utf8, ref reader);
        return bounds is not null;
    }

    private static ObjectBounds ParseObjectBounds(ReadOnlySpan<byte> utf8, ref Utf8JsonReader reader)
    {
        int openBraceIndex = (int)reader.TokenStartIndex;
        var properties = new List<PropertySpan>();

        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                int closeBraceIndex = (int)reader.TokenStartIndex;
                return new ObjectBounds(openBraceIndex, closeBraceIndex, properties);
            }

            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                continue;
            }

            string name = reader.GetString() ?? string.Empty;
            int nameStart = (int)reader.TokenStartIndex;

            if (!reader.Read())
            {
                break;
            }

            int valueStart = (int)reader.TokenStartIndex;
            if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
            {
                reader.Skip();
            }

            int valueEnd = (int)reader.BytesConsumed;
            int commaIndex = FindNextCommaSkippingWhitespaceAndComments(utf8, valueEnd);
            properties.Add(new PropertySpan(
                name,
                nameStart,
                valueStart,
                valueEnd,
                commaIndex,
                commaIndex >= 0));
        }

        throw new JsonException("Unterminated JSONC object.");
    }

    private static PropertySpan? FindProperty(ObjectBounds bounds, string propertyName) =>
        bounds.Properties.FirstOrDefault(p => string.Equals(p.Name, propertyName, StringComparison.Ordinal));

    private static bool UsesTrailingCommas(ObjectBounds bounds) =>
        bounds.Properties.Count > 0 && bounds.Properties[^1].HasTrailingComma;

    private static int FindNextCommaSkippingWhitespaceAndComments(ReadOnlySpan<byte> utf8, int startIndex)
    {
        int i = startIndex;
        while (i < utf8.Length)
        {
            byte b = utf8[i];
            if (b is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
            {
                i++;
                continue;
            }

            // Line comment //
            if (b == (byte)'/' && i + 1 < utf8.Length && utf8[i + 1] == (byte)'/')
            {
                i += 2;
                while (i < utf8.Length && utf8[i] != (byte)'\n')
                {
                    i++;
                }
                continue;
            }

            // Block comment /* ... */
            if (b == (byte)'/' && i + 1 < utf8.Length && utf8[i + 1] == (byte)'*')
            {
                i += 2;
                while (i + 1 < utf8.Length && !(utf8[i] == (byte)'*' && utf8[i + 1] == (byte)'/'))
                {
                    i++;
                }
                i = Math.Min(utf8.Length, i + 2);
                continue;
            }

            return b == (byte)',' ? i : -1;
        }

        return -1;
    }

    private static int FindLineStart(ReadOnlySpan<byte> utf8, int index)
    {
        int i = Math.Min(index, utf8.Length);
        while (i > 0 && utf8[i - 1] != (byte)'\n')
        {
            i--;
        }
        return i;
    }

    private static bool IsOnlyHorizontalWhitespace(ReadOnlySpan<byte> utf8, int start, int end)
    {
        for (int i = start; i < end; i++)
        {
            if (utf8[i] is not ((byte)' ' or (byte)'\t'))
            {
                return false;
            }
        }
        return true;
    }

    private static string GetLineIndentation(ReadOnlySpan<byte> utf8, int tokenIndex)
    {
        int lineStart = FindLineStart(utf8, tokenIndex);
        int i = lineStart;
        while (i < tokenIndex && utf8[i] is (byte)' ' or (byte)'\t')
        {
            i++;
        }
        return Utf8NoBom.GetString(utf8[lineStart..i]);
    }

    private static int ExpandStartToLineIndentation(ReadOnlySpan<byte> utf8, int nameStart, int minIndex)
    {
        int lineStart = Math.Max(minIndex, FindLineStart(utf8, nameStart));
        return IsOnlyHorizontalWhitespace(utf8, lineStart, nameStart) ? lineStart : nameStart;
    }

    private static int ConsumeTrailingHorizontalWhitespaceAndSingleNewLine(ReadOnlySpan<byte> utf8, int index, int maxIndex)
    {
        int i = index;
        while (i < maxIndex && utf8[i] is (byte)' ' or (byte)'\t')
        {
            i++;
        }

        if (i < maxIndex && utf8[i] == (byte)'\r')
        {
            i++;
            if (i < maxIndex && utf8[i] == (byte)'\n')
            {
                i++;
            }
            return i;
        }

        if (i < maxIndex && utf8[i] == (byte)'\n')
        {
            return i + 1;
        }

        return index;
    }

    private static bool EndsWithNewLine(ReadOnlySpan<byte> utf8, int index)
    {
        int i = index - 1;
        while (i >= 0 && utf8[i] is (byte)' ' or (byte)'\t')
        {
            i--;
        }
        return i >= 0 && utf8[i] == (byte)'\n';
    }

    private static string DetectNewLine(string? text)
    {
        if (!string.IsNullOrEmpty(text) && text.Contains("\r\n", StringComparison.Ordinal))
        {
            return "\r\n";
        }
        return "\n";
    }

    private static string ReindentMultilineJson(string rawJson, string baseIndent, string nl)
    {
        string normalized = rawJson.Replace("\r\n", "\n").Trim();
        if (!normalized.Contains('\n'))
        {
            return normalized;
        }

        string[] lines = normalized.Split('\n');
        var sb = new StringBuilder(normalized.Length + lines.Length * baseIndent.Length);
        sb.Append(lines[0]);
        for (int i = 1; i < lines.Length; i++)
        {
            sb.Append(nl);
            sb.Append(baseIndent);
            sb.Append(lines[i]);
        }
        return sb.ToString();
    }
}

using System.Text;
using System.Text.RegularExpressions;
using ColorGrade.Core.Models;

namespace ColorGrade.Core.Shaders;

public static partial class FeatureInputSourceSync
{
    [GeneratedRegex(@"/\*\s*@feature\s*(\{[\s\S]*?\})\s*\*/", RegexOptions.IgnoreCase)]
    private static partial Regex FeatureHeaderRegex();

    [GeneratedRegex(@"(""inputSource""\s*:\s*"")[^""]*("")", RegexOptions.IgnoreCase)]
    private static partial Regex InputSourceJsonPropertyRegex();

    [GeneratedRegex(@"^([ \t]*)""name""\s*:\s*""(?:\\.|[^""])*""[ \t]*(,?)[ \t]*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex NameJsonPropertyLineRegex();

    [GeneratedRegex(@"^([ \t]*)""id""\s*:\s*""(?:\\.|[^""])*""[ \t]*(,?)[ \t]*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex IdJsonPropertyLineRegex();

    [GeneratedRegex(@"\bProcess\s*\([^)]*\)\s*\{", RegexOptions.CultureInvariant)]
    private static partial Regex ProcessSignatureRegex();

    [GeneratedRegex(@"\b(Sample(?:Input|Previous|Original))(?=\s*\()", RegexOptions.CultureInvariant)]
    private static partial Regex SampleCallRegex();

    [GeneratedRegex(@"//\s*@input-source\b", RegexOptions.IgnoreCase)]
    private static partial Regex InputSourceMarkerRegex();

    public static string ToJsonValue(InputSourceMode mode) =>
        mode == InputSourceMode.OriginalImage ? "original" : "previous";

    public static string ToSampleFunctionName(InputSourceMode mode) =>
        mode == InputSourceMode.OriginalImage ? "SampleOriginal" : "SamplePrevious";

    /// <summary>
    /// Persists inputSource ("previous" | "original") inside the @feature JSON block
    /// and reflects the matching SamplePrevious(uv) / SampleOriginal(uv) call inside Process(uv).
    /// </summary>
    public static string ApplyInputSourceToSource(string rawSource, InputSourceMode mode)
    {
        string newline = rawSource.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string jsonValue = ToJsonValue(mode);
        string targetSampleFn = ToSampleFunctionName(mode);

        string updated = UpdateFeatureJson(rawSource, jsonValue, newline);
        updated = UpdateProcessSampleCalls(updated, targetSampleFn, newline);
        return updated;
    }

    private static string UpdateFeatureJson(string source, string jsonValue, string newline)
    {
        var headerMatch = FeatureHeaderRegex().Match(source);
        if (!headerMatch.Success)
        {
            return $"/* @feature{newline}{{{newline}  \"inputSource\": \"{jsonValue}\"{newline}}}{newline}*/{newline}{newline}{source}";
        }

        var jsonGroup = headerMatch.Groups[1];
        string jsonText = jsonGroup.Value;

        string newJsonText;
        if (InputSourceJsonPropertyRegex().IsMatch(jsonText))
        {
            newJsonText = InputSourceJsonPropertyRegex().Replace(jsonText, $"${{1}}{jsonValue}${{2}}", 1);
        }
        else
        {
            newJsonText = InsertInputSourceProperty(jsonText, jsonValue, newline);
        }

        return string.Concat(
            source.AsSpan(0, jsonGroup.Index),
            newJsonText,
            source.AsSpan(jsonGroup.Index + jsonGroup.Length));
    }

    private static string InsertInputSourceProperty(string jsonText, string jsonValue, string newline)
    {
        var anchorMatch = NameJsonPropertyLineRegex().Match(jsonText);
        if (!anchorMatch.Success)
        {
            anchorMatch = IdJsonPropertyLineRegex().Match(jsonText);
        }

        if (anchorMatch.Success)
        {
            string indent = anchorMatch.Groups[1].Value;
            bool hadComma = anchorMatch.Groups[2].Length > 0;
            string lineText = anchorMatch.Value.TrimEnd();
            if (!hadComma)
            {
                lineText += ",";
            }

            string insertion = hadComma
                ? $"{lineText}{newline}{indent}\"inputSource\": \"{jsonValue}\","
                : $"{lineText}{newline}{indent}\"inputSource\": \"{jsonValue}\"";

            return string.Concat(
                jsonText.AsSpan(0, anchorMatch.Index),
                insertion,
                jsonText.AsSpan(anchorMatch.Index + anchorMatch.Length));
        }

        // Single-line or unusual JSON object: insert right after opening '{'.
        int openBrace = jsonText.IndexOf('{');
        if (openBrace < 0) return jsonText;

        bool hasFollowingProperty = jsonText.IndexOf('"', openBrace + 1) >= 0;
        string prefixProp = hasFollowingProperty
            ? $" \"inputSource\": \"{jsonValue}\","
            : $" \"inputSource\": \"{jsonValue}\" ";
        return jsonText.Insert(openBrace + 1, prefixProp);
    }

    private static string UpdateProcessSampleCalls(string source, string targetSampleFn, string newline)
    {
        var sigMatch = ProcessSignatureRegex().Match(source);
        if (!sigMatch.Success)
        {
            return source;
        }

        int bodyStart = sigMatch.Index + sigMatch.Length;
        int bodyEnd = FindMatchingClosingBrace(source, bodyStart);
        if (bodyEnd < 0)
        {
            return source;
        }

        string body = source.Substring(bodyStart, bodyEnd - bodyStart);
        string updatedBody = TryReplaceMarkedLine(body, targetSampleFn, newline, out string markedResult)
            ? markedResult
            : ReplaceSingleDistinctSampleCall(body, targetSampleFn);

        if (updatedBody == body)
        {
            return source;
        }

        return string.Concat(
            source.AsSpan(0, bodyStart),
            updatedBody,
            source.AsSpan(bodyEnd));
    }

    private static bool TryReplaceMarkedLine(string body, string targetSampleFn, string newline, out string updatedBody)
    {
        string[] lines = body.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
        bool foundMarker = false;

        for (int i = 0; i < lines.Length; i++)
        {
            if (!InputSourceMarkerRegex().IsMatch(lines[i])) continue;
            foundMarker = true;

            for (int j = i + 1; j < lines.Length; j++)
            {
                string trimmed = lines[j].TrimStart();
                if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith("//", StringComparison.Ordinal))
                {
                    continue;
                }

                if (SampleCallRegex().IsMatch(lines[j]))
                {
                    lines[j] = SampleCallRegex().Replace(lines[j], targetSampleFn);
                }
                break;
            }
            break;
        }

        updatedBody = foundMarker ? string.Join(newline, lines) : body;
        return foundMarker;
    }

    private static string ReplaceSingleDistinctSampleCall(string body, string targetSampleFn)
    {
        var matches = new List<(int Index, int Length, string Name)>();
        var distinctNames = new HashSet<string>(StringComparer.Ordinal);

        int i = 0;
        while (i < body.Length)
        {
            // Skip line comments
            if (i + 1 < body.Length && body[i] == '/' && body[i + 1] == '/')
            {
                int nl = body.IndexOf('\n', i + 2);
                i = nl < 0 ? body.Length : nl + 1;
                continue;
            }

            // Skip block comments
            if (i + 1 < body.Length && body[i] == '/' && body[i + 1] == '*')
            {
                int end = body.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? body.Length : end + 2;
                continue;
            }

            // Match sample call at current token boundary
            if (body[i] == 'S')
            {
                var m = SampleCallRegex().Match(body, i);
                if (m.Success && m.Index == i && (i == 0 || !IsIdentChar(body[i - 1])))
                {
                    matches.Add((m.Index, m.Length, m.Groups[1].Value));
                    distinctNames.Add(m.Groups[1].Value);
                    i += m.Length;
                    continue;
                }
            }

            i++;
        }

        // Only rewrite automatically when there is a single unambiguous sample function used.
        // If a shader intentionally mixes SamplePrevious(uv) and SampleOriginal(uv) without // @input-source,
        // leave Process untouched so dual-sample logic is preserved.
        if (distinctNames.Count != 1 || matches.Count == 0)
        {
            return body;
        }

        var sb = new StringBuilder(body.Length + matches.Count * 6);
        int cursor = 0;
        foreach (var match in matches)
        {
            sb.Append(body, cursor, match.Index - cursor);
            sb.Append(targetSampleFn);
            cursor = match.Index + match.Length;
        }
        sb.Append(body, cursor, body.Length - cursor);
        return sb.ToString();
    }

    private static int FindMatchingClosingBrace(string source, int bodyStart)
    {
        int depth = 1;
        int i = bodyStart;
        while (i < source.Length)
        {
            if (i + 1 < source.Length && source[i] == '/' && source[i + 1] == '/')
            {
                int nl = source.IndexOf('\n', i + 2);
                i = nl < 0 ? source.Length : nl + 1;
                continue;
            }
            if (i + 1 < source.Length && source[i] == '/' && source[i + 1] == '*')
            {
                int end = source.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? source.Length : end + 2;
                continue;
            }
            if (source[i] == '{')
            {
                depth++;
            }
            else if (source[i] == '}')
            {
                depth--;
                if (depth == 0) return i;
            }
            i++;
        }
        return -1;
    }

    private static bool IsIdentChar(char ch) =>
        char.IsLetterOrDigit(ch) || ch == '_';
}

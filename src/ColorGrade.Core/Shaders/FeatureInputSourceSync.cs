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

    public static string ToJsonValue(InputSourceMode mode) =>
        mode == InputSourceMode.OriginalImage ? "original" : "previous";

    /// <summary>
    /// Persists inputSource ("previous" | "original") inside the @feature JSON metadata block ONLY.
    /// User HLSL code outside the @feature JSON block is preserved byte-for-byte untouched.
    /// </summary>
    public static string ApplyInputSourceToSource(string rawSource, InputSourceMode mode)
    {
        string newline = rawSource.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string jsonValue = ToJsonValue(mode);
        return UpdateFeatureJson(rawSource, jsonValue, newline);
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

        string newJsonText = InputSourceJsonPropertyRegex().IsMatch(jsonText)
            ? InputSourceJsonPropertyRegex().Replace(jsonText, $"${{1}}{jsonValue}${{2}}", 1)
            : InsertInputSourceProperty(jsonText, jsonValue, newline);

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

        int openBrace = jsonText.IndexOf('{');
        if (openBrace < 0) return jsonText;

        bool hasFollowingProperty = jsonText.IndexOf('"', openBrace + 1) >= 0;
        string prefixProp = hasFollowingProperty
            ? $" \"inputSource\": \"{jsonValue}\","
            : $" \"inputSource\": \"{jsonValue}\" ";
        return jsonText.Insert(openBrace + 1, prefixProp);
    }
}

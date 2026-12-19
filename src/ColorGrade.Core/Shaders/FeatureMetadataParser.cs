using System.Text.Json;
using System.Text.RegularExpressions;
using ColorGrade.Core.Models;

namespace ColorGrade.Core.Shaders;

public static partial class FeatureMetadataParser
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    [GeneratedRegex(@"/\*\s*@feature\s*(\{[\s\S]*?\})\s*\*/", RegexOptions.IgnoreCase)]
    private static partial Regex FeatureHeaderRegex();

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex ValidHlslIdentifierRegex();

    public static (FeatureMetadata Metadata, string? Error) Parse(
        string rawSource,
        string fallbackFileNameWithoutExt,
        FeatureCategory category)
    {
        var prefix = category == FeatureCategory.BuiltIn ? "builtin" : "custom";
        var fallbackId = $"{prefix}.{fallbackFileNameWithoutExt.ToLowerInvariant()}";

        var match = FeatureHeaderRegex().Match(rawSource);
        if (!match.Success)
        {
            return (new FeatureMetadata
            {
                Id = fallbackId,
                Name = fallbackFileNameWithoutExt,
                Description = string.Empty,
                Author = string.Empty,
                Params = Array.Empty<FeatureParameterDef>()
            }, null);
        }

        var jsonText = match.Groups[1].Value;
        FeatureHeaderDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize<FeatureHeaderDto>(jsonText, JsonOptions);
        }
        catch (JsonException ex)
        {
            return (new FeatureMetadata
            {
                Id = fallbackId,
                Name = fallbackFileNameWithoutExt,
                Params = Array.Empty<FeatureParameterDef>()
            }, $"@feature JSON 解析錯誤：{ex.Message}");
        }

        if (dto is null)
        {
            return (new FeatureMetadata
            {
                Id = fallbackId,
                Name = fallbackFileNameWithoutExt,
                Params = Array.Empty<FeatureParameterDef>()
            }, "@feature JSON 內容為空。");
        }

        var (inputSource, hasExplicitInputSource, inputSourceErr) = ParseInputSource(dto.InputSource);
        if (inputSourceErr is not null)
        {
            return (BuildFallbackMetadata(fallbackId, dto), inputSourceErr);
        }

        var paramList = new List<FeatureParameterDef>();
        var seenNames = new HashSet<string>(StringComparer.Ordinal);

        if (dto.Params is not null)
        {
            for (int i = 0; i < dto.Params.Count; i++)
            {
                var p = dto.Params[i];
                if (string.IsNullOrWhiteSpace(p.Name) || !ValidHlslIdentifierRegex().IsMatch(p.Name))
                {
                    return (BuildFallbackMetadata(fallbackId, dto),
                        $"@feature 參數 #{i + 1} 名稱 '{p.Name}' 不是合法的 HLSL 識別字。");
                }

                if (!seenNames.Add(p.Name))
                {
                    return (BuildFallbackMetadata(fallbackId, dto),
                        $"@feature 參數名稱 '{p.Name}' 重複宣告。");
                }

                if (!TryParseParamType(p.Type, out var paramType))
                {
                    return (BuildFallbackMetadata(fallbackId, dto),
                        $"@feature 參數 '{p.Name}' 的型別 '{p.Type}' 不支援（支援：float, int, bool, color, vec2, vec3）。");
                }

                var (defaultVal, defaultErr) = ParseDefaultValue(p.Name, paramType, p.Default);
                if (defaultErr is not null)
                {
                    return (BuildFallbackMetadata(fallbackId, dto), defaultErr);
                }

                double min = p.Min ?? GetDefaultMin(paramType);
                double max = p.Max ?? GetDefaultMax(paramType);
                double step = p.Step ?? GetDefaultStep(paramType);

                paramList.Add(new FeatureParameterDef
                {
                    Name = p.Name,
                    Label = string.IsNullOrWhiteSpace(p.Label) ? p.Name : p.Label,
                    Type = paramType,
                    DefaultValue = defaultVal,
                    Min = min,
                    Max = max,
                    Step = step,
                    Unit = p.Unit ?? string.Empty
                });
            }
        }

        return (new FeatureMetadata
        {
            Id = string.IsNullOrWhiteSpace(dto.Id) ? fallbackId : dto.Id.Trim(),
            Name = string.IsNullOrWhiteSpace(dto.Name) ? fallbackFileNameWithoutExt : dto.Name.Trim(),
            Description = dto.Description?.Trim() ?? string.Empty,
            Author = dto.Author?.Trim() ?? string.Empty,
            DefaultInputSource = inputSource,
            HasExplicitInputSource = hasExplicitInputSource,
            Params = paramList
        }, null);
    }

    private static (InputSourceMode Mode, bool HasExplicit, string? Error) ParseInputSource(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return (InputSourceMode.PreviousOutput, false, null);
        }

        switch (value.Trim().ToLowerInvariant())
        {
            case "previous":
            case "previousoutput":
                return (InputSourceMode.PreviousOutput, true, null);
            case "original":
            case "originalimage":
                return (InputSourceMode.OriginalImage, true, null);
            default:
                return (InputSourceMode.PreviousOutput, false,
                    "@feature inputSource 僅支援 \"previous\" 或 \"original\"。");
        }
    }

    private static FeatureMetadata BuildFallbackMetadata(string fallbackId, FeatureHeaderDto dto) => new()
    {
        Id = string.IsNullOrWhiteSpace(dto.Id) ? fallbackId : dto.Id.Trim(),
        Name = string.IsNullOrWhiteSpace(dto.Name) ? fallbackId : dto.Name.Trim(),
        Description = dto.Description?.Trim() ?? string.Empty,
        Author = dto.Author?.Trim() ?? string.Empty,
        Params = Array.Empty<FeatureParameterDef>()
    };

    private static bool TryParseParamType(string? typeStr, out FeatureParamType type)
    {
        switch (typeStr?.Trim().ToLowerInvariant())
        {
            case "float":
            case "scalar":
            case null:
            case "":
                type = FeatureParamType.Float;
                return true;
            case "int":
            case "integer":
                type = FeatureParamType.Int;
                return true;
            case "bool":
            case "boolean":
                type = FeatureParamType.Bool;
                return true;
            case "color":
            case "rgb":
                type = FeatureParamType.Color;
                return true;
            case "vec2":
            case "float2":
                type = FeatureParamType.Vec2;
                return true;
            case "vec3":
            case "float3":
                type = FeatureParamType.Vec3;
                return true;
            default:
                type = FeatureParamType.Float;
                return false;
        }
    }

    private static double GetDefaultMin(FeatureParamType type) => type switch
    {
        FeatureParamType.Int => 0,
        _ => 0.0
    };

    private static double GetDefaultMax(FeatureParamType type) => type switch
    {
        FeatureParamType.Int => 10,
        _ => 1.0
    };

    private static double GetDefaultStep(FeatureParamType type) => type switch
    {
        FeatureParamType.Int => 1,
        _ => 0.01
    };

    private static (object Value, string? Error) ParseDefaultValue(
        string paramName,
        FeatureParamType type,
        JsonElement? element)
    {
        if (element is null || element.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return type switch
            {
                FeatureParamType.Float => (0.0, null),
                FeatureParamType.Int => (0, null),
                FeatureParamType.Bool => (false, null),
                FeatureParamType.Vec2 => (new float[] { 0f, 0f }, null),
                FeatureParamType.Color => (new float[] { 1f, 1f, 1f }, null),
                FeatureParamType.Vec3 => (new float[] { 0f, 0f, 0f }, null),
                _ => (0.0, null)
            };
        }

        var el = element.Value;
        try
        {
            switch (type)
            {
                case FeatureParamType.Float:
                    return (el.GetDouble(), null);
                case FeatureParamType.Int:
                    return (el.GetInt32(), null);
                case FeatureParamType.Bool:
                    return (el.ValueKind switch
                    {
                        JsonValueKind.True => true,
                        JsonValueKind.False => false,
                        JsonValueKind.Number => el.GetInt32() != 0,
                        _ => throw new InvalidOperationException("需要布林值")
                    }, null);
                case FeatureParamType.Vec2:
                    return (ReadFloatArray(el, 2), null);
                case FeatureParamType.Color:
                case FeatureParamType.Vec3:
                    return (ReadFloatArray(el, 3), null);
                default:
                    return (0.0, null);
            }
        }
        catch (Exception ex)
        {
            return (0.0, $"@feature 參數 '{paramName}' 的預設值格式錯誤：{ex.Message}");
        }
    }

    private static float[] ReadFloatArray(JsonElement el, int expectedCount)
    {
        if (el.ValueKind != JsonValueKind.Array || el.GetArrayLength() < expectedCount)
        {
            throw new InvalidOperationException($"需要長度至少為 {expectedCount} 的數值陣列");
        }

        var result = new float[expectedCount];
        for (int i = 0; i < expectedCount; i++)
        {
            result[i] = (float)el[i].GetDouble();
        }
        return result;
    }

    private sealed class FeatureHeaderDto
    {
        public string? Id { get; set; }
        public string? Name { get; set; }
        public string? Description { get; set; }
        public string? Author { get; set; }
        public string? InputSource { get; set; }
        public List<FeatureParamDto>? Params { get; set; }
    }

    private sealed class FeatureParamDto
    {
        public string? Name { get; set; }
        public string? Label { get; set; }
        public string? Type { get; set; }
        public JsonElement? Default { get; set; }
        public double? Min { get; set; }
        public double? Max { get; set; }
        public double? Step { get; set; }
        public string? Unit { get; set; }
    }
}

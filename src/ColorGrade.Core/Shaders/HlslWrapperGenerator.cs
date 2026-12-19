using System.Text;
using System.Text.RegularExpressions;
using ColorGrade.Core.Models;

namespace ColorGrade.Core.Shaders;

public static partial class HlslWrapperGenerator
{
    [GeneratedRegex(@"\bPSMain\s*\(", RegexOptions.CultureInvariant)]
    private static partial Regex PsMainRegex();

    public static string Generate(
        FeatureMetadata metadata,
        string rawSource,
        string fileName,
        IReadOnlyList<CommonLibraryFile>? commonLibraries = null)
    {
        var sb = new StringBuilder(rawSource.Length + 1600);

        sb.AppendLine("cbuffer FrameParams : register(b0)");
        sb.AppendLine("{");
        sb.AppendLine("    float2 ImageSize;");
        sb.AppendLine("    float2 TexelSize;");
        sb.AppendLine("    int InputIsOriginal;");
        sb.AppendLine("    int PassIndex;");
        sb.AppendLine("    float _cgPad0;");
        sb.AppendLine("    float _cgPad1;");
        sb.AppendLine("};");
        sb.AppendLine();

        sb.AppendLine("cbuffer FeatureParams : register(b1)");
        sb.AppendLine("{");
        if (metadata.Params.Count == 0)
        {
            sb.AppendLine("    float4 _cgUnusedParams;");
        }
        else
        {
            foreach (var p in metadata.Params)
            {
                string hlslType = p.Type switch
                {
                    FeatureParamType.Float => "float",
                    FeatureParamType.Int => "int",
                    FeatureParamType.Bool => "bool",
                    FeatureParamType.Vec2 => "float2",
                    FeatureParamType.Color => "float3",
                    FeatureParamType.Vec3 => "float3",
                    _ => "float"
                };
                sb.AppendLine($"    {hlslType} {p.Name};");
            }
        }
        sb.AppendLine("};");
        sb.AppendLine();

        sb.AppendLine("Texture2D<float4> InputTexture : register(t0);");
        sb.AppendLine("Texture2D<float4> OriginalTexture : register(t1);");
        sb.AppendLine("Texture2D<float4> PreviousTexture : register(t2);");
        sb.AppendLine("SamplerState LinearSampler : register(s0);");
        sb.AppendLine("SamplerState PointSampler : register(s1);");
        sb.AppendLine();
        sb.AppendLine("struct PSInput");
        sb.AppendLine("{");
        sb.AppendLine("    float4 Position : SV_POSITION;");
        sb.AppendLine("    float2 UV : TEXCOORD0;");
        sb.AppendLine("};");
        sb.AppendLine();
        sb.AppendLine("float4 SampleOriginal(float2 uv)");
        sb.AppendLine("{");
        sb.AppendLine("    return OriginalTexture.Sample(LinearSampler, uv);");
        sb.AppendLine("}");
        sb.AppendLine();
        sb.AppendLine("float4 SamplePrevious(float2 uv)");
        sb.AppendLine("{");
        sb.AppendLine("    return PreviousTexture.Sample(LinearSampler, uv);");
        sb.AppendLine("}");
        sb.AppendLine();
        sb.AppendLine("float4 Sample(float2 uv)");
        sb.AppendLine("{");
        sb.AppendLine("    return (InputIsOriginal != 0) ? SampleOriginal(uv) : SamplePrevious(uv);");
        sb.AppendLine("}");
        sb.AppendLine();
        sb.AppendLine("float4 SampleInput(float2 uv)");
        sb.AppendLine("{");
        sb.AppendLine("    return Sample(uv);");
        sb.AppendLine("}");
        sb.AppendLine();
        sb.AppendLine("bool IsOriginalInput()");
        sb.AppendLine("{");
        sb.AppendLine("    return InputIsOriginal != 0;");
        sb.AppendLine("}");
        sb.AppendLine();
        sb.AppendLine("float3 SrgbToLinear(float3 c)");
        sb.AppendLine("{");
        sb.AppendLine("    float3 safe = max(c, 0.0);");
        sb.AppendLine("    float3 low = safe / 12.92;");
        sb.AppendLine("    float3 high = pow((safe + 0.055) / 1.055, 2.4);");
        sb.AppendLine("    return (safe <= 0.04045) ? low : high;");
        sb.AppendLine("}");
        sb.AppendLine();
        sb.AppendLine("float3 LinearToSrgb(float3 c)");
        sb.AppendLine("{");
        sb.AppendLine("    float3 safe = saturate(c);");
        sb.AppendLine("    float3 low = safe * 12.92;");
        sb.AppendLine("    float3 high = 1.055 * pow(safe, 1.0 / 2.4) - 0.055;");
        sb.AppendLine("    return (safe <= 0.0031308) ? low : high;");
        sb.AppendLine("}");
        sb.AppendLine();
        sb.AppendLine("float Luminance(float3 linearRgb)");
        sb.AppendLine("{");
        sb.AppendLine("    return dot(linearRgb, float3(0.2126, 0.7152, 0.0722));");
        sb.AppendLine("}");
        sb.AppendLine();

        // Inject user-extensible common HLSL libraries (Features/Common/*.hlsl, *.hlsli)
        // with per-file #line directives so compiler diagnostics point to exact Common/<file>(line).
        if (commonLibraries is { Count: > 0 })
        {
            foreach (var lib in commonLibraries)
            {
                var escapedLibName = lib.FileName.Replace("\\", "/").Replace("\"", "'");
                sb.AppendLine($"#line 1 \"Common/{escapedLibName}\"");
                sb.AppendLine(lib.RawSource);
                sb.AppendLine();
            }
        }

        // Map compiler diagnostics directly back to the user's .hlsl file line numbers.
        var escapedFileName = fileName.Replace("\\", "/").Replace("\"", "'");
        sb.AppendLine($"#line 1 \"{escapedFileName}\"");
        sb.AppendLine(rawSource);

        if (!PsMainRegex().IsMatch(rawSource))
        {
            sb.AppendLine();
            sb.AppendLine("float4 PSMain(PSInput input) : SV_TARGET");
            sb.AppendLine("{");
            sb.AppendLine("    return Process(input.UV);");
            sb.AppendLine("}");
        }

        return sb.ToString();
    }
}

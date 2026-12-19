namespace ColorGrade.Core.Shaders;

public static class BuiltinPipelineShaders
{
    public const string FullscreenVertexShader = """
        struct PSInput
        {
            float4 Position : SV_POSITION;
            float2 UV : TEXCOORD0;
        };

        PSInput VSMain(uint vertexId : SV_VertexID)
        {
            PSInput output;
            float2 uv = float2((vertexId << 1) & 2, vertexId & 2);
            output.UV = uv;
            output.Position = float4(uv.x * 2.0 - 1.0, 1.0 - uv.y * 2.0, 0.0, 1.0);
            return output;
        }
        """;

    public const string SrgbToLinearPixelShader = """
        Texture2D<float4> InputTexture : register(t0);
        SamplerState PointSampler : register(s1);

        struct PSInput
        {
            float4 Position : SV_POSITION;
            float2 UV : TEXCOORD0;
        };

        float3 SrgbToLinear(float3 c)
        {
            float3 safe = max(c, 0.0);
            float3 low = safe / 12.92;
            float3 high = pow((safe + 0.055) / 1.055, 2.4);
            return (safe <= 0.04045) ? low : high;
        }

        float4 PSMain(PSInput input) : SV_TARGET
        {
            float4 srgb = InputTexture.Sample(PointSampler, input.UV);
            return float4(SrgbToLinear(srgb.rgb), srgb.a);
        }
        """;

    public const string LinearToSrgbPixelShader = """
        Texture2D<float4> InputTexture : register(t0);
        SamplerState PointSampler : register(s1);

        struct PSInput
        {
            float4 Position : SV_POSITION;
            float2 UV : TEXCOORD0;
        };

        float3 LinearToSrgb(float3 c)
        {
            float3 safe = saturate(c);
            float3 low = safe * 12.92;
            float3 high = 1.055 * pow(safe, 1.0 / 2.4) - 0.055;
            return (safe <= 0.0031308) ? low : high;
        }

        float4 PSMain(PSInput input) : SV_TARGET
        {
            float4 lin = InputTexture.Sample(PointSampler, input.UV);
            return float4(LinearToSrgb(lin.rgb), saturate(lin.a));
        }
        """;
}

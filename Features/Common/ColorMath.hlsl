// ============================================================================
// ColorGrade 共通 HLSL 函式庫 (Features/Common/ColorMath.hlsl)
// ----------------------------------------------------------------------------
// 放置於 Features/Common/ 內的所有 *.hlsl / *.hlsli 檔案會自動注入至每個 Feature，
// 你可以直接在任意 Feature 的 Process(float2 uv) 中呼叫這裡定義的函式（不需 #include），
// 修改並儲存後工具會自動重新編譯並熱重載 (Hot-Reload) 所有 Feature！
//
// 內建核心函式（由系統提供，此檔案亦可直接呼叫）：
//   Sample(uv), SamplePrevious(uv), SampleOriginal(uv), IsOriginalInput()
//   SrgbToLinear(c), LinearToSrgb(c), Luminance(c)
// ============================================================================

// Linear / sRGB RGB (0..1) -> HSV (H: 0..1, S: 0..1, V: 0..1)
float3 RgbToHsv(float3 c)
{
    float4 K = float4(0.0, -1.0 / 3.0, 2.0 / 3.0, -1.0);
    float4 p = lerp(float4(c.bg, K.wz), float4(c.gb, K.xy), step(c.b, c.g));
    float4 q = lerp(float4(p.xyw, c.r), float4(c.r, p.yzx), step(p.x, c.r));
    float d = q.x - min(q.w, q.y);
    float e = 1.0e-10;
    return float3(abs(q.z + (q.w - q.y) / (6.0 * d + e)), d / (q.x + e), q.x);
}

// HSV (H: 0..1, S: 0..1, V: 0..1) -> RGB
float3 HsvToRgb(float3 c)
{
    float4 K = float4(1.0, 2.0 / 3.0, 1.0 / 3.0, 3.0);
    float3 p = abs(frac(c.xxx + K.xyz) * 6.0 - K.www);
    return c.z * lerp(K.xxx, saturate(p - K.xxx), c.y);
}

// 線性空間飽和度調整（saturation = 1.0 為原始值，0.0 為灰階，>1.0 增強）
float3 ApplySaturation(float3 linearRgb, float saturation)
{
    float luma = Luminance(linearRgb);
    return lerp(float3(luma, luma, luma), linearRgb, saturation);
}

// 線性空間對比度調整（pivot 預設 0.18 為 18% 中灰）
float3 ApplyContrast(float3 linearRgb, float contrast, float pivot)
{
    float safePivot = max(pivot, 1.0e-5);
    return max(linearRgb, 0.0) <= 0.0
        ? float3(0.0, 0.0, 0.0)
        : pow(max(linearRgb / safePivot, 0.0), max(contrast, 0.01)) * safePivot;
}

// ACES Filmic Tone Mapping（適合將高動態 HDR 線性值平滑壓回 0..1）
float3 ACESFilm(float3 x)
{
    float3 v = max(x, 0.0);
    float a = 2.51;
    float b = 0.03;
    float c = 2.43;
    float d = 0.59;
    float e = 0.14;
    return saturate((v * (a * v + b)) / (v * (c * v + d) + e));
}

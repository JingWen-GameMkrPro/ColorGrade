/* @feature
{
  "id": "builtin.exposure",
  "name": "曝光度 (Exposure)",
  "description": "在線性色彩空間中以 EV（曝光值）調整影像亮度，並保留高光動態範圍。",
  "author": "ColorGrade",
  "params": [
    {
      "name": "ExposureEV",
      "label": "曝光值 (EV)",
      "type": "float",
      "default": 0.0,
      "min": -5.0,
      "max": 5.0,
      "step": 0.05,
      "unit": "EV"
    }
  ]
}
*/

// 內建可用的資源與函式：
//   SampleInput(uv)     -> 取樣此 Feature 的輸入影像（依切換為上一層輸出或原始圖，Linear RGBA16F）
//   SampleOriginal(uv)  -> 取樣原始影像（Linear RGBA16F）
//   ImageSize / TexelSize / InputIsOriginal / PassIndex
//   SrgbToLinear(c) / LinearToSrgb(c) / Luminance(c)

float4 Process(float2 uv)
{
    float4 color = SampleInput(uv);
    color.rgb *= exp2(ExposureEV);
    return color;
}

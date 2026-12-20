/* @feature
{
  "id": "custom.saturation",
  "name": "Saturation",
  "inputSource": "previous",
  "description": "...",
  "author": "User",
  "params": [
    {
      "name": "saturation",
      "label": "飽和度",
      "type": "float",
      "default": 1.0,
      "min": 0.0,
      "max": 10,
      "step": 0.01
    }
  ]
}
*/

// 可用佔位符（建立新 Feature 時自動替換）：
//   saturation   -> 檔案識別名稱（小寫英數）
//   Saturation -> 顯示名稱
//
// 內建介面與輔助函式：
//   Sample(uv)          -> 系統自動依 JSON inputSource ("previous" / "original") 決定取樣來源（Linear RGBA16F）
//   SamplePrevious(uv)  -> 永遠讀取上一層 Feature 的輸出（Linear RGBA16F）
//   SampleOriginal(uv)  -> 永遠讀取原始影像（Linear RGBA16F）
//   IsOriginalInput()   -> 回傳 bool：true 代表目前輸入為「原始圖」，false 代表「上一層輸出」
//   InputIsOriginal     -> int（1 = 原始圖、0 = 上一層輸出）
//   PassIndex           -> int（目前位於第幾個啟用的計算 Pass，從 0 開始）
//   ImageSize / TexelSize / SrgbToLinear(c) / LinearToSrgb(c) / Luminance(c)
//   共通函式庫 (Features/Common/*.hlsl) 內的所有函式皆可直接呼叫，無需 #include

float4 Process(float2 uv)
{
    float4 color = Sample(uv);
    float luma = Luminance(color.rgb);
    return float4(lerp(float3(luma, luma, luma), color.rgb, saturation), color.a);
}

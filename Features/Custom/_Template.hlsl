/* @feature
{
  "id": "custom.{{ID}}",
  "name": "{{NAME}}",
  "description": "自定義 HLSL 著色器：修改並儲存後會立即熱重載。",
  "author": "User",
  "params": [
    {
      "name": "Strength",
      "label": "強度",
      "type": "float",
      "default": 0.5,
      "min": 0.0,
      "max": 1.0,
      "step": 0.01
    }
  ]
}
*/

// 可用佔位符（建立新 Feature 時自動替換）：
//   {{ID}}   -> 檔案識別名稱（小寫英數）
//   {{NAME}} -> 顯示名稱
//
// 內建資源與輔助函式：
//   SampleInput(uv)     -> 自動讀取卡片切換的輸入來源（上一層輸出 或 原始影像，Linear RGBA16F）
//   SampleOriginal(uv)  -> 永遠讀取原始影像（Linear RGBA16F）
//   IsOriginalInput()   -> 回傳 bool：true 代表目前輸入為「原始圖」，false 代表「上一層輸出」
//   InputIsOriginal     -> int（1 = 原始圖、0 = 上一層輸出），可搭配 IsOriginalInput() 判斷
//   PassIndex           -> int（目前位於第幾個啟用的計算 Pass，從 0 開始）
//   ImageSize / TexelSize / SrgbToLinear(c) / LinearToSrgb(c) / Luminance(c)

float4 Process(float2 uv)
{
    float4 color = SampleInput(uv);
    float luma = Luminance(color.rgb);

    // 範例：若要偵測目前是否切換為「原始圖」輸入，可改寫為：
    // if (IsOriginalInput())
    // {
    //     // 針對原始圖輸入時的自訂邏輯
    // }

    color.rgb = lerp(color.rgb, float3(luma, luma, luma), Strength);
    return color;
}

/* @feature
{
  "id": "custom.vignette",
  "name": "暗角與色偏 (Vignette)",
  "description": "自定義 HLSL 範例：從畫面邊緣加入可調半徑、柔和度與色調的電影暗角效果。",
  "author": "ColorGrade Sample",
  "params": [
    {
      "name": "Intensity",
      "label": "強度",
      "type": "float",
      "default": 0.45,
      "min": 0.0,
      "max": 1.5,
      "step": 0.01
    },
    {
      "name": "Radius",
      "label": "半徑",
      "type": "float",
      "default": 0.75,
      "min": 0.1,
      "max": 1.5,
      "step": 0.01
    },
    {
      "name": "Softness",
      "label": "柔和度",
      "type": "float",
      "default": 0.45,
      "min": 0.05,
      "max": 1.0,
      "step": 0.01
    },
    {
      "name": "TintColor",
      "label": "暗角色調",
      "type": "color",
      "default": [0.04, 0.06, 0.14]
    },
    {
      "name": "InvertMask",
      "label": "反轉遮罩（聚光）",
      "type": "bool",
      "default": false
    }
  ]
}
*/

// 自定義 HLSL Feature：修改並存檔後工具會自動偵測並熱重載 (Hot-Reload)！

float4 Process(float2 uv)
{
    float4 color = SampleInput(uv);

    // 依長寬比校正距離，讓暗角維持圓形
    float aspect = ImageSize.x / max(ImageSize.y, 1.0);
    float2 centered = (uv - 0.5) * float2(aspect, 1.0);
    float dist = length(centered) * 1.41421356;

    float inner = max(Radius - Softness, 0.0);
    float mask = smoothstep(inner, Radius, dist);
    if (InvertMask)
    {
        mask = 1.0 - mask;
    }

    float amount = saturate(mask * Intensity);
    float3 tintLinear = SrgbToLinear(TintColor);
    color.rgb = lerp(color.rgb, tintLinear, amount);
    return color;
}

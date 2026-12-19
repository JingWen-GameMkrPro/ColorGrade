# 專案規格企劃書：影像色彩後製與 Shader 學習工具

## 1. 專案目標與定位
* **核心功能**：提供簡易的 GUI 介面，用於影像色彩後製調整與色彩資訊分析。
* **學習目的**：透過開放使用者自行撰寫影像處理 Feature（著色器/演算法），深入理解電腦圖學與色彩處理底層原理。
* **架構原則**：所有內建與自定義功能皆以模組化的「Feature」呈現，便於後續擴充與維護。

## 2. UI/UX 設計與排版
* **視覺風格**：整體採用 Antigravity 風格的深色主題（Dark Theme）。
* **元件質感**：按鈕與互動元件參考現代主流 App 設計語言（結合漸層、流體感、毛玻璃 Glassmorphism 效果）。
* **畫面佈局**：請嚴格參考附件圖片排版：
  ![alt text](image-1.png)

## 3. 功能模組規格

### 3.1 工具列（Toolbar）
提供基礎的檔案 I/O 操作：
1. **讀取影像**（Open Image）
2. **保存影像**（Save）
3. **另存影像**（Save As）

### 3.2 Feature 管線區塊（Feature Stack）
此區塊為影像處理的核心計算管線（Pipeline）：
* **堆疊與順序**：Feature 卡片由上往下依序堆疊，影像會依照順序逐層計算。使用者必須能**自由拖曳調整 Feature 順序**。
* **輸入來源切換**：每個 Feature 皆可獨立選擇其輸入來源（Input Source），並以對應圖示清楚提示：
  * **原始影像（Original Image）**
  * **上一個 Feature 的輸出（Previous Output）**
* **新增功能**：提供操作按鈕，可選擇新增「內建 Feature」或「自定義 Feature」。
* **目前內建支援Feature列表**：
  1. **曝光度（Exposure）**

### 3.3 自定義 Feature 模組（Custom Feature）
* **撰寫語言**：預設支援 **HLSL**（若有更適合此工具框架或跨平台即時編譯的語言／方案，請主動評估並建議，如 GLSL、WGSL 等）。
* **儲存與熱更新機制**：請 AI 主動規劃最佳架構方案（例如：將自定義腳本統一存於專案內部特定資料夾，並支援執行檔自動掃描讀取、解析參數與熱重載 Hot-Reload）。

### 3.4 資訊列（Status Bar）
* 顯示目前工具的**版本編號**（後續可視需求擴充效能資訊或影像解析度）。

## 4. AI 協作與開發規範（重要）
* **動態規格準則**：本文件為動態更新的規格企劃書（Single Source of Truth），後續所有變更與實作一律以本文件最新內容為準。
* **技術建議權限**：文件中所提及的實現方式若非最佳解，或業界有更推薦、更標準的專業做法（含框架選擇、Shader 編譯方式、UI 效能優化等），**請務必主動提出並說明理由**，不需盲目照單全收。
* 該專案由 git 版本管理，每個對話變更為一個 commit
* 每次功能更新與修正皆自動遞增版本編號（單一來源：[Directory.Build.props](Directory.Build.props)）

## 5. 已確認技術架構與實作規範（v0.1.0）
* **應用程式架構**：`.NET 8 (C# WPF)` 純 Windows 原生桌面執行檔（`ColorGrade.exe`），方案分為 `ColorGrade.Core`（渲染引擎與服務）、`ColorGrade.App`（WPF GUI）、`ColorGrade.Core.Tests`（單元與 GPU 整合測試）。
* **GPU 與著色器管線**：
  * **Direct3D 11 (`Vortice.Direct3D11`)**，支援硬體加速並在無可用硬體裝置時自動回退至 `WARP`。
  * **100% 原生 HLSL (`ps_5_0` / `vs_5_0`)**，呼叫 Windows 內建 `d3dcompiler_47.dll` 即時編譯，透過 `#line 1` 指令精準回報使用者 `.hlsl` 行號錯誤。
  * **線性高動態色彩管線**：載入時 sRGB → Linear `R16G16B16A16_Float`（RGBA16F），所有 Feature 皆於 Linear RGBA16F Ping-Pong RenderTarget 上計算（避免中間層高光截斷），最終顯示與匯出前再轉回 sRGB。
* **統一 Feature 模組格式與 Hot-Reload**：
  * 內建（`Features/BuiltIn/*.hlsl`）與自定義（`Features/Custom/*.hlsl`）共用單一 `.hlsl` 檔案格式。
  * 檔案頂部使用 `/* @feature { ... } */` JSON 區塊宣告名稱、說明與參數（支援 `float`、`int`、`bool`、`color`、`vec2`、`vec3`），程式自動依 HLSL 16-byte 規則打包 `cbuffer` 並動態生成 UI 控制項。
  * 透過 `FileSystemWatcher`（含 150ms 防抖與重試讀取）支援外部編輯器存檔即時熱重載（Hot-Reload），並附內建 HLSL 編輯器視窗。
* **檔案 I/O 與安全覆寫**：透過 WIC (`BitmapCacheOption.OnLoad`) 讀取後立即釋放原檔鎖定，確保「保存影像」可安全覆寫原檔（並採暫存檔原子替換防止損毀）。

# 更新調整
## v0.1.0 調整（已完成）
* **工具列外觀配色**：新增「配色」按鈕，支援預設主題色調（深邃藍黑、純粹曜石、極光深紫、森林墨綠、暖岩灰褐）與按鈕漸層強調色（極光青紫、霓虹洋紅、翡翠青綠、琥珀鎏金、冰晶天藍），亦支援自訂 Hex / RGB 即時預覽並持久化儲存至 `%LocalAppData%\ColorGrade\settings.json`。
* **外部編輯器選擇視窗**：在 Feature 卡片與內建 HLSL 編輯器點擊外部編輯器時，會彈出選擇視窗，自動偵測本機常用編輯器（VS Code、Cursor、Antigravity、Visual Studio、Notepad++、Sublime Text、記事本），支援瀏覽 `.exe`、記憶上次使用、系統預設與 Windows「開啟方式」。
* **可編輯自定義 Feature 模板**：將範本抽離為 `Features/Custom/_Template.hlsl`（支援 `{{ID}}` / `{{NAME}}` 佔位符），於工具面板與新增對話框新增「編輯模板」入口，存檔時即時進行 HLSL 語法驗證並支援一鍵還原預設模板（自動排除於 Feature 掃描清單之外）。
* **Custom Feature 輸入來源偵測說明與輔助函式**：
  * `SampleInput(uv)`：會自動綁定目前卡片切換的輸入來源（`OriginalImage` 或 `PreviousOutput`），多數後製 shader 直接使用即可。
  * `SampleOriginal(uv)`：永遠讀取原始影像（Linear RGBA16F）。
  * `IsOriginalInput()`（新增 HLSL 輔助函式）與 `InputIsOriginal`（`cbuffer FrameParams` 內 `int`：`1` = 原始圖、`0` = 上一層輸出）：供自定義 HLSL 明確判斷並執行條件分支邏輯。
  * `PassIndex`（`int`）：目前啟用管線中的計算 Pass 索引（從 0 開始）。

## v0.1.1 調整（已完成）
* **自動更新版本編號**：建立根目錄 [Directory.Build.props](Directory.Build.props) 作為唯一版本來源（`v0.1.0` → `v0.1.1`），移除各 `.csproj` 重複的 `<Version>` 設定；資訊列與視窗標題皆自動讀取組件版本。
* **修正開啟影像被裁切問題**：將預覽區塊改為 `<Canvas>` 搭配 `Width`/`Height` 明確綁定與 `RenderTransformOrigin="0,0"`（避免 WPF `Grid` 在縮放前預先裁切大圖），支援視窗縮放／拉動分隔線自動重新符合視窗，並升級為以滑鼠游標為中心縮放與更精準的像素座標換算（最低縮放降至 `2%`）。
* **修正 `.jpg` 讀取異常**：改為先讀入記憶體並保持 `MemoryStream` 在解碼、色彩轉換與 `CopyPixels` 全程開啟（同時不鎖定原檔，保留安全覆寫），加入 EXIF Orientation（2–8）自動轉正、CMYK / ICC 色彩設定檔轉換與損毀設定檔回退機制，並強制非透明格式（JPEG / RGB / Grayscale）`Alpha = 255`。

## v0.1.2 調整（已完成）
* **版本號自動遞增**：[Directory.Build.props](Directory.Build.props) 更新為 `v0.1.2`。
* **自定義 Feature 輸入來源持久化與 `Process` 程式碼同步**：
  * 新增 `@feature` JSON 欄位 `"inputSource": "previous" | "original"`，切換卡片輸入來源（`上一層` ↔ `原始圖`）時會自動寫入該自定義 `.hlsl` 的 JSON 並同步更新 `Process(float2 uv)` 內的 `SamplePrevious(uv)` / `SampleOriginal(uv)` 呼叫（支援 `// @input-source` 標記行精準替換；亦相容舊版 `SampleInput(uv)` 自動遷移）。
  * 新增 HLSL `PreviousTexture : register(t2)` 與 `SamplePrevious(uv)` 輔助函式，讓自定義著色器能同時且明確地區分 `SamplePrevious(uv)`（上一層輸出）與 `SampleOriginal(uv)`（原始影像）。
  * 支援雙向 Hot-Reload：於外部編輯器或內建 [ShaderEditorWindow](src/ColorGrade.App/Views/ShaderEditorWindow.xaml) 直接修改 JSON `"inputSource"` 存檔後，卡片切換狀態與編輯器內容（未有未儲存修改時）皆會即時同步更新。

## v0.1.3 調整（已完成）
* **版本號自動遞增**：[Directory.Build.props](Directory.Build.props) 更新為 `v0.1.3`。
* **改採介面式 `Sample(uv)` 函式，絕不修改使用者程式碼**：
  * 移除 [FeatureInputSourceSync.cs](src/ColorGrade.Core/Shaders/FeatureInputSourceSync.cs) 中所有改寫 `Process(...)` 程式碼的邏輯；切換卡片輸入來源時，**只更新 `@feature` JSON 區塊內的 `"inputSource": "previous" | "original"`**，下方所有 HLSL 程式碼逐字元完整保留不動。
  * 於 [HlslWrapperGenerator.cs](src/ColorGrade.Core/Shaders/HlslWrapperGenerator.cs) 提供系統介面函式 `float4 Sample(float2 uv)`，內部會自動依據目前 JSON / 卡片的 `inputSource`（`InputIsOriginal`）呼叫 `SampleOriginal(uv)` 或 `SamplePrevious(uv)`（同時保留 `SampleInput(uv)` 作為向後相容別名，以及 `SamplePrevious(uv)` / `SampleOriginal(uv)` 供進階雙圖混合使用）。
  * 更新預設範本 [\_Template.hlsl](Features/Custom/_Template.hlsl) 與內建編輯器提示列，統一示範 `float4 color = Sample(uv);`。

## v0.1.4 調整（已完成）
* **版本號自動遞增**：[Directory.Build.props](Directory.Build.props) 更新為 `v0.1.4`。
* **可擴充共通 HLSL 函式庫（`Features/Common/*.hlsl`、`*.hlsli`）**：
  * 新增 `Features/Common/` 目錄與預設範例函式庫 [ColorMath.hlsl](Features/Common/ColorMath.hlsl)（內含 `RgbToHsv`、`HsvToRgb`、`ApplySaturation`、`ApplyContrast`、`ACESFilm`）。
  * [HlslWrapperGenerator.cs](src/ColorGrade.Core/Shaders/HlslWrapperGenerator.cs) 會自動依檔名順序將 `Features/Common/` 內所有 `.hlsl` / `.hlsli` 注入至每個 Feature（並附上 `#line 1 "Common/<檔名>"` 精準回報共通函式庫行號錯誤），任何 Feature 的 `Process(float2 uv)` 皆可直接呼叫而無需 `#include`。
  * [FeatureRepository.cs](src/ColorGrade.Core/Services/FeatureRepository.cs) 監聽 `Features/Common/` 變更，存檔後自動重編所有 Feature、清除 GPU Shader 快取（`D3D11PipelineEngine.EvictAllShaderCaches`）並即時熱重載畫面。
  * 新增 [CommonLibraryManagerDialog.xaml](src/ColorGrade.App/Views/CommonLibraryManagerDialog.xaml) 管理視窗（可由 Feature 管線標題列或新增 Feature 視窗開啟），支援清單檢視（顯示偵測到的函式名稱與編譯狀態）、建立新共通 `.hlsl`、內建編輯器即時驗證熱重載，以及外部編輯器選擇開啟。

## v0.1.5 調整（已完成）
* **版本號自動遞增**：[Directory.Build.props](Directory.Build.props) 更新為 `v0.1.5`。
* **修正外部編輯 Feature 程式碼未即時更新影像，並新增手動「更新影像」按鈕（`F5`）**：
  * 修正 [FeatureRepository.cs](src/ColorGrade.Core/Services/FeatureRepository.cs) 監聽機制：改用 `*.*` 監聽並在 C# 端過濾 `.hlsl`，且改以實際 `File.Exists` 判斷（避免 VS Code / Visual Studio / Antigravity 原子暫存檔覆寫時觸發 `Deleted` 誤刪 Feature），並加入 500ms 輕量級時間戳記輪詢備援，確保任何編輯器存檔皆能自動熱重載。
  * 修正 [MainViewModel.cs](src/ColorGrade.App/ViewModels/MainViewModel.cs) 熱重載渲染刷新：移除 `WriteableBitmap.WritePixels` 外層多餘的 `Lock/Unlock`，熱重載後直接立即重繪並刷新畫面，避免視窗未聚焦時延遲更新。
  * 新增 **`ReloadShadersCommand`**（支援 **`F5`** 快捷鍵）並於主視窗 **工具列** 與 **Feature 管線標題列** 加入 **「更新影像」** 按鈕，點擊即可強制重新讀取並編譯所有共通函式庫與 Feature、清除 GPU 快取並立即更新預覽影像。
## v0.1.6 調整（已完成）
* **版本號自動遞增**：[Directory.Build.props](Directory.Build.props) 更新為 `v0.1.6`。
* **Feature 參數支援直接數值輸入**：[FeatureParamViewModel.cs](src/ColorGrade.App/ViewModels/FeatureParamViewModel.cs) 與 [MainWindow.xaml](src/ColorGrade.App/Views/MainWindow.xaml) 為 `float`、`int`、`color`（可編輯 `#RRGGBB` Hex 與 R/G/B 浮點輸入框）、`vec2`（X/Y）、`vec3`（X/Y/Z）全面加入可編輯輸入框；點擊自動全選、`Enter` 套用、`Esc` 還原、離焦自動驗證夾限。
* **更新為五區塊排版（嚴格對應 [image-1.png](image-1.png)）並新增即時「色彩分析」面板**：
  * 中間列升級為三欄可拖曳分隔排版：**`讀取影像區塊` | `色彩分析區塊` | `Feature區塊`**。
  * 新增 [ColorAnalysisService.cs](src/ColorGrade.Core/Analysis/ColorAnalysisService.cs)（背景執行緒非同步採樣與合併排程，不影響滑桿拖曳流暢度）與 [ColorAnalysisViewModel.cs](src/ColorGrade.App/ViewModels/ColorAnalysisViewModel.cs)，內建四項 Photoshop / 調色標準圖表與統計：
    1. **直方圖（Histogram）**：支援 `亮度` / `RGB 疊加` / `三色分離` 切換與 `Log` 對數刻度，並即時提示暗部／高光裁切百分比。
    2. **波形示波器（Waveform / RGB Parade）**：支援 `亮度波形` 與 `RGB 並列` 切換。
    3. **向量示波器（Vectorscope）**：Rec.709 Cb/Cr 色度圓盤，含 50%/100% 飽和度環、膚色參考線與 R/Mg/B/Cy/G/Yl 目標框。
    4. **色彩統計（Statistics）**：亮度均值（Mean）、標準差（Std Dev）、中位數（Median）、平均飽和度，以及 R/G/B 通道均值。
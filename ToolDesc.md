# 專案規格企劃書：影像色彩後製與 Shader 學習工具

## 1. 專案目標與定位
* **核心功能**：提供簡易的 GUI 介面，用於影像色彩後製調整與色彩資訊分析。
* **學習目的**：透過開放使用者自行撰寫影像處理 Feature（著色器/演算法），深入理解電腦圖學與色彩處理底層原理。
* **架構原則**：所有內建與自定義功能皆以模組化的「Feature」呈現，便於後續擴充與維護。

## 2. UI/UX 設計與排版
* **視覺風格**：整體採用 Antigravity 風格的深色主題（Dark Theme）。
* **元件質感**：按鈕與互動元件參考現代主流 App 設計語言（結合漸層、流體感、毛玻璃 Glassmorphism 效果）。
* **畫面佈局**：請嚴格參考附件圖片排版：
  ![UI 排版參考](image.png)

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
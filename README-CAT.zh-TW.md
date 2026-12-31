# Smooth Cat — 0.7.1 貓咪外觀版（原始碼）

基於使用者提供的 Smooth 原始碼，版本 **0.7.1**，原始 ZIP commit
`0b93af734ee2cc3ff02f89d10e24eb874bd22107`。原專案 GPL-3.0 授權及所有授權文件均保留。

## 外觀調整

- 每個原有獨立玻璃區塊外加一對小貓耳和一條右下彎尾；應用程式欄整條只有一組。
- 時鐘所在的 Status 區塊額外加入粉色內耳、小蝴蝶結、尾端小肉球。
- 原本的背景材質、色調、透明度、佈局、點擊區域、圖示、功能均未重寫。裝飾依照現有動畫移動。
- Live 玻璃嘗試沿用目前背景的模糊筆刷，若 Windows 組合器不支援遮罩，裝飾退回半透明著色；桌布模式下裝飾僅用同色半透明著色。
- 整條玻璃底板模式會隱藏區塊裝飾，展開的面板、選單不加耳朵或尾巴。右側直立欄尾巴朝左以避免被螢幕裁切。
- 建議使用預設 8 DIP 間距、直立欄及原本玻璃效果設定。

## Windows 11 x64 編譯

本 ZIP 是改過的原始碼，不是已編譯的 EXE。當前工作環境無 Rust / Windows SDK，未執行或編譯 Smooth，也沒有實機確認顯示效果，無法保證一次編譯成功。

1. 安裝 Rust：<https://rustup.rs/>，選 MSVC 工具鏈（Rust 1.90 或更新）。
2. 安裝 Visual Studio Build Tools 的「使用 C++ 的桌面開發」和 Windows SDK。
3. 解壓此 ZIP，雙擊 `BUILD-CAT.cmd`，或於該目錄開啟終端執行：

   ```powershell
   cargo build --release --locked -p smooth-shell --target x86_64-pc-windows-msvc
   Copy-Item target\x86_64-pc-windows-msvc\release\smooth.exe smooth-cat.exe
   ```

   批次檔僅編譯與複製新檔，不執行或安裝 Smooth；若已存在同名檔，停止並保留原檔。
4. 確認編譯成功後，先正常關閉目前 Smooth（不要移除原程式），可用 `smooth-cat.exe --try` 旁路測試。此版本沿用 Smooth 的設定資料夾，若有重要設定，請先備份 `%LOCALAPPDATA%\Smooth`。不要直接按安裝或更新，以免覆蓋原版或把貓咪版換回官方版。
5. 若要做原始碼測試，可執行 `cargo check --workspace --locked` 和 `cargo test --workspace --locked`。內建的 `--render bar` 也可檢查裝飾外形，但 CLI 渲染本來就不等同於真實桌面模糊。

## 變更檔案

- `crates/compose/src/cat.rs`：裝飾、原生繪圖與遮罩。
- `crates/compose/src/glass.rs`：裝飾生命週期、動畫與外觀配合。
- `crates/compose/src/painter.rs`：小型自訂曲線繪製。
- `crates/compose/src/lib.rs`：模組註冊。
- `crates/shell/src/surface.rs`：只對原有 Island 區塊套用。
- `crates/shell/src/render.rs`：內建離線預覽同步。
- `BUILD-CAT.cmd`：本機編譯腳本。

沒有覆寫原本 smooth.exe、原始 ZIP、原始碼授權、其他功能或設定。

# 《火柴人征戰異世界》修改器

Windows 繁體中文修改器，支援離線編輯世界存檔，也可用隔離的遊戲副本進行即時修改。適用於 Steam **Build 25365143**。啟動時會核對原版遊戲組件，版本不符時會停止載入。

## 下載與執行

**[下載 Windows x64 免安裝版（ZIP）](https://github.com/reaganfue/stickman-strikes-editor/releases/download/v1.0.0-preview.1/StickmanStrikes-v1.0.0-preview.1-win-x64.zip)**　·　[v1.0.0-preview.1 版本說明與校驗碼](https://github.com/reaganfue/stickman-strikes-editor/releases/tag/v1.0.0-preview.1)

壓縮檔已包含 .NET 執行環境，無須安裝 SDK 或自行建置。請先安裝相符版本的原版遊戲。

1. 對下載的 ZIP 按右鍵，選擇「全部解壓縮」。請保留解壓後的所有檔案。
2. 進入解壓後的資料夾，雙擊 **`StickmanStrikes.exe`**。請將 `StickmanStrikes.Live.dll` 留在執行檔旁邊。
3. 若出現資料夾選擇視窗，選取含有 `speak.exe` 的原版遊戲目錄。若世界清單為空，按「選資料夾」指定含有 `world_*.dat` 的存檔目錄。

如果解壓後只看到 `Launch.cmd` 和原始碼，請改用上方的免安裝版下載連結。

> 第一次使用，建議先關閉遊戲、等候雲端同步完成，再把整個存檔資料夾複製到另一處。離線編輯時可先用「另存副本」檢查結果。

## 從原始碼啟動（開發者選用）

1. 準備 Windows x64、已安裝的原版遊戲及 [.NET 8 SDK x64](https://dotnet.microsoft.com/download/dotnet/8.0)。首次建置需要從 NuGet 還原套件。
2. [下載主分支 ZIP](https://github.com/reaganfue/stickman-strikes-editor/archive/refs/heads/main.zip) 並完整解壓縮，開啟含有 `Launch.cmd` 的資料夾。
3. 雙擊 **`Launch.cmd`**。同一層已有 `StickmanStrikes.exe` 和 `StickmanStrikes.Live.dll` 時會直接啟動，任一檔案缺少時才會建置。請將 `ThirdPartyNotices.txt` 留在旁邊。
4. 更新原始碼後若要套用新版，請先關閉修改器，將舊的 `StickmanStrikes.exe` 移出專案資料夾，再執行 `Launch.cmd` 重新建置。

也可以在 PowerShell 依序傳入遊戲和存檔目錄。請按實際位置修改路徑。

```powershell
.\StickmanStrikes.exe "D:\SteamLibrary\steamapps\common\火柴人征战异世界" "E:\GameBackups\Saves"
```

## 離線編輯

先在上方選擇世界，核對「存檔管理」顯示的檔案路徑和進度。各頁的操作會先記入草稿，可以「撤銷上一步」或在「存檔管理」放棄全部草稿。

| 想做的事 | 操作位置 |
| --- | --- |
| 修改金錢、聲望 | 「玩家與資源」輸入數值，按「套用至草稿」 |
| 調整主角或伙伴 | 「角色養成」切換「主角養成」或「伙伴養成」，選好角色後編輯「基礎屬性」「基本信息」或「特性」 |
| 加入松果等任務物品 | 「背包與物品」的「加入物品」選擇物品和數量，按「加入背包草稿」。加入物品不會代為完成任務 |
| 調整裝備、魔法或狀態 | 使用「裝備與強化」或「技能與特性」。學習與裝備魔法是兩個步驟 |
| 管理隊員、坐騎和世界 | 使用「隊伍與坐騎」或「世界與經營」，確認所選對象再套用 |

### 基本信息和特性

- **基本信息**編輯存檔基值。遊戲讀檔時會再計入屬性、裝備和特性加成，所以畫面上的最終數字可能不同。體力欄改的是上限基值。暴擊 25% 填 `25`，移動速度可填 `3.5`。
- **特性**選中指定項目後按「加入特性」或「移除特性」。例如 1 級角色可直接加入「重型武器精通」高級，略過等級、前置特性與任務條件。其他特性與任務進度保留，同系列或互斥效果是否疊加由遊戲決定。
- 每位角色最多 16 項特性，滿格時請先移除一項。若要變更「可騎乘」且角色仍有坐騎關聯，請先在「隊伍與坐騎」解除配對。

### 寫回與還原

1. 在「存檔管理」核對草稿。「另存副本」會建立獨立世界副本，原世界維持不變。
2. 確認遊戲已關閉、同步已結束，再按「寫回遊戲」。修改器會備份所選世界和同目錄的 `save.dat`，只替換該世界檔，隨後重讀核對。回到遊戲後重新載入世界。
3. 如果提示外部檔案已變動，先另存草稿，再「重讀」核對。若缺少 `save.dat`，仍可另存副本。
4. 若要復原，先處理未寫回的草稿，在「存檔管理」選擇相同路徑及世界 UID 的還原點，按「還原選取的世界備份」。還原前會備份現況，帳戶和其他世界維持原樣。

| 資料 | 預設位置 |
| --- | --- |
| 遊戲存檔 | `%USERPROFILE%\AppData\LocalLow\kaierd\speak\saves\Saves` |
| 修改器備份 | `%LOCALAPPDATA%\StickmanStrikes\Backups` |

## 即時修改

登入擁有遊戲的 Steam 帳號，在「即時修改」按「建立隔離副本」。請預留一份遊戲的磁碟空間。修改器會把即時控制元件安裝到副本，原版安裝目錄保持原樣。

新副本的存檔目錄是空的。可在副本內建立新世界，或按「開啟隔離存檔資料夾」放入自備的存檔副本。按「啟動隔離副本」，等候連線後勾選「啟用即時控制」，再設定作用對象、戰鬥資源或地圖倍率。

即時操作與離線草稿彼此獨立。副本內的遊戲可以儲存進度，Steam 成就仍與登入帳號共用。

## 建置與測試

在專案根目錄執行下列指令可建置修改器及測試程式。

```powershell
dotnet build tests -c Release -warnaserror --nologo
```

完整回歸測試需要相符的遊戲安裝，以及原測試世界 `world_-1776069285.dat` 和配套的 `save.dat`。儲存庫不含遊戲檔案或玩家存檔。測試會檢查世界內容和 UID，其他存檔改名後也無法替代。備有相同樣本時，可指定兩個目錄執行。

```powershell
dotnet run --project tests -c Release --no-build -- "D:\SteamLibrary\steamapps\common\火柴人征战异世界" "E:\GameBackups\Saves"
```

測試涵蓋存檔往返、備份還原、外部寫入衝突、介面操作、特性逐項增減及隔離副本。實際遊戲中的任務判定、特性疊加及戰鬥效果仍需在遊戲內核對。

本專案為非官方工具。使用的 Mono.Cecil 0.11.6 授權資訊見 [第三方聲明](src/ThirdPartyNotices.txt)。

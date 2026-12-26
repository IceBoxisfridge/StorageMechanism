# 本機維護速查

在專案或上層開 PowerShell，使用 .\SM.cmd。開新對話時把工作區指到桌面的 StorageMechanism_Mod，或請它先讀該處 AGENTS.md。無法存取本機的對話無法直接使用此入口。

| 指令 | 用途 |
|---|---|
| .\SM.cmd SyncCheck | 對照桌面專案和遊戲的七個執行目錄，逐檔計算 SHA-256。任何缺漏或不同都會回傳失敗。在隔離副本執行時會比較副本與遊戲。 |
| .\SM.cmd Status | 比對原始碼、版本紀錄、遊戲目錄、DLL 和最後啟動日誌。Git 顯示本機尚未提交的變更數。 |
| .\SM.cmd Focus -Topic 交易 | 題目可用錢袋、進料斗、晶片、戰備、背包等繁簡詞。查檔案和舊問題。未命中時改用檔名中的英文。 |
| .\SM.cmd Tools | 查目前實際可用的編譯器、遊戲、相依套件及日誌位置。 |
| .\SM.cmd Logs | 限量讀本次及上次啟動的相關錯誤，保留行號。按需要用 Select-String -SimpleMatch 搜尋及行號取局部上下文。 |
| .\SM.cmd History | 只列版本與重點。完整記錄在 CHANGELOG.md。 |
| .\SM.cmd Version -NewVersion 1.5.2 -Summary "修正交易後的可用額" -SummaryEN "Correct available silver after trade" | 範例。遞增版本並同步 About、C#、工坊本機草稿和歷程。版本號請依 Status 決定。同時改三語更新視窗。簡中預設自動轉換或指定 -SummaryCN。英文請用 -SummaryEN。可再編輯各語言的 SM_WhatsNewHighlights，分項用字面上的 \n。補上該版測試和存檔注意事項。 |
| .\SM.cmd Verify | 先查版本，再建置、嚴格檢查三語與 Harmony、重編測試並跑回歸。完整紀錄在 _dev/scratch/verify.log。最後一次遊戲日誌可能仍屬舊版。 |

## 工作區唯讀或要交付升級包

1. 在原專案執行 .\SM.cmd Stage -WorkDir "C:\workspace\SM-next"。指定一個尚不存在的可寫資料夾。它會建立初始雜湊清單、編譯工具與獨立副本，不複製存檔、日誌或 .git。
2. 切換到新資料夾的 StorageMechanism，修改副本並執行 Version。實際專案及遊戲目錄先維持原狀。請保留原本的檔案，不以刪檔方式停用舊功能。
3. 在副本執行 .\SM.cmd Package。自動 Verify，對照基準產出本機差異 ZIP。僅包含新增或更新項目。若原始碼或遊戲目標有衝突，先合併再重新建包。跨版切勿沿用舊基準。完成後關閉遊戲、保留更新前存檔，解壓到 Mods 外，執行 Install.cmd。Restore.cmd 僅回復此次改動的檔案。
4. 安裝後以 Status 比對，進遊戲讀存檔副本後再看 Logs。有實機結果才更新 NEXT.md。專案可寫時也建議採用這套流程保留備份。

## 需要深入時再讀

- build.ps1 -NoDeploy 使用上層 toolchain/roslyn 和 Source/refs.rsp。後者記錄本機 .NET、遊戲及 Harmony 參照，換電腦須逐一確認。預設 build.ps1 有 robocopy /MIR，可能刪除目標額外檔。
- check.ps1 -Strict -CheckLog 和 _dev/tools/VerifySM105.ps1 有完整輸出。無頭測試會模擬部分 DLC 和堆疊可用性。S34 在 TestSM105 模擬機兵開啟後執行。驗證結果不可當成已載入存檔。
- 在原專案可用 dotnet ..\toolchain\ilspycmd\pkg\tools\net10.0\any\ilspycmd.dll --disable-updatecheck -t Verse.Thing "C:\Program Files (x86)\Steam\steamapps\common\RimWorld\Assembly-CSharp.dll" 檢視單一型別。toolchain/decomp 只作本機對照。
- _dev/tools/GenerateTextures.ps1 會寫入貼圖，先在副本確認影響。保留 docs/images 既有公開引用。工坊說明 _dev/docs/STEAM_DESCRIPTION.txt 控制在 7900 UTF-8 bytes 內。
- 線上專案 IceBoxisfridge/StorageMechanism，工坊 ID 3860955247。publish.ps1 會改 Git、標籤及遠端發布狀態，與例行本地更新分開。

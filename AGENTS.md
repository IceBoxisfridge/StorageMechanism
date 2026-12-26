# 儲能機關開發入口

- 用繁體中文。先跑 .\SM.cmd Status（同一輪只跑一次）和 .\SM.cmd Focus -Topic 錢袋（換成本次主題）。排錯加 Logs，新設計讀 _dev/NEXT.md，用 Tools 找工具。只讀命中檔案與相關舊問題，勿整批讀日誌或反編譯目錄。
- 版本以 About/About.xml 為準。每次交付用 Version -NewVersion x.y.z -Summary "玩家看得到的變化" 同步版本和 CHANGELOG.md。修正另補 _dev/KNOWN_ISSUES_AND_FIXES.md。更新 _dev/NEXT.md 的實測待辦，避免把計畫當完成。
- RimWorld 1.7，必要依賴 Harmony。保留 defName、存檔欄位與舊檔預設。維持 D0 帳本守恆，落地交接要 GrantReabsorbLease，多堆去重 CoalesceDuplicateTargets。每個 C# 檔最多 500 行。CE 僅放 Source/Compat/Compat_CombatExtended.cs。繁簡英同步 Keyed、DefInjected 及 MayRequire 條件。
- 升版加 -SummaryEN 指定英文重點，核對三語 SM_WhatsNewHighlights。安裝成功須通過 .\SM.cmd SyncCheck，遊戲載入版本另查 Logs。
- 交付前 .\SM.cmd Verify。唯讀或需隔離時按 _dev/TOOLS.md 先 Stage，改副本再 Package。勿覆蓋他人變動、改玩家存檔或默認執行 build.ps1、publish.ps1。部署、發布及推送依使用者授權分別處理。說清已驗證、未實測、實際安裝狀態。

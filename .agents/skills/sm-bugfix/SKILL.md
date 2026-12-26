---
name: sm-bugfix
description: 儲能機關遊戲報錯、取料循環、存檔、相容與物資異常的定位和驗證。
---

# 儲能機關修復

讀專案 AGENTS.md，執行 .\SM.cmd Status、Logs 和 Focus -Topic 症狀。對照日誌的實際版本、時間和最接近錯誤的呼叫堆疊。保留他人未提交改動。
從最小重現和 _dev/KNOWN_ISSUES_AND_FIXES.md 命中項開始，先補失敗測試，再修根因。若重現不符，改查相鄰的原版呼叫與 Harmony 補丁。
更新已知問題、版本重點與未實測項。跑 .\SM.cmd Verify，實機結果另記。隔離建包方式見 _dev/TOOLS.md。部署或公開發布依使用者指定範圍。

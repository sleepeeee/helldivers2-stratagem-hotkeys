# 絕地戰備快捷鍵

HELLDIVERS 2（絕地戰兵 2）用的 Windows 小工具。按一顆鍵，就叫出一個戰備。每場選好戰備後，程式會看螢幕認出你選了什麼，自動換好按鍵。

免費。這是玩家自己做的非官方工具，跟遊戲公司沒有關係。

> **先知道這件事：** 遊戲官方沒有說這類工具能不能用。遊戲有防作弊。帳號會不會有事，沒有人能保證，風險要自己承擔。

## 下載

**[下載安裝檔 HD2Hotkeys_Setup.exe](../../releases/latest/download/HD2Hotkeys_Setup.exe)**（[所有版本](../../releases)）

1. 點兩下 `HD2Hotkeys_Setup.exe`。
2. 出現「Windows 已保護您的電腦」時，按「其他資訊」→「仍要執行」。這是因為安裝檔沒有買簽章。請只用這一頁下載的檔案。
3. 一直按「下一步」。不用管理員，也不用另外裝東西。
4. 第一次打開會帶你設定，約 1 分鐘。

需要 Windows 10（1803 以後）或 11，64 位元。

## 怎麼用

先打開程式，再進遊戲，像平常一樣選 4 個戰備。預設用鍵盤最右邊的數字鍵盤：

| | | |
|---|---|---|
| **7** 你選的第 1 個 | **8** 你選的第 2 個 | **9** 任務給的第 1 個 |
| **4** 你選的第 3 個 | **5** 你選的第 4 個 | **6** 任務給的第 2 個 |
| **1** 增援 | **2** 重新補給 | **3** SOS信標 |

- 每一格都能換成別的鍵、滑鼠側鍵，或 F13 到 F24。沒有數字鍵盤也能用。
- 會讀遊戲的按鍵設定，配合你的戰備選單鍵和方向鍵。
- 遊戲不在最前面時不作用，平常打字不受影響。
- 完整說明和沒反應時的處理：安裝後，開始功能表的「使用說明」。

## 它做什麼、不做什麼

只做兩件事：看螢幕畫面、替你按鍵盤。不改遊戲、不讀遊戲記憶體、不裝驅動程式、不連網路。

還沒在真機確認過：21:9 等其他螢幕比例、第二螢幕、視窗化。遇到問題請到 [Issues](../../issues) 告訴我，附上你的螢幕解析度。

## 自己編譯

需要 Windows、.NET SDK 9 和 Git Bash。

```
powershell -ExecutionPolicy Bypass -File tools/get_inno.ps1
bash tools/build.sh
```

安裝檔會在 `dist/`。發布頁的安裝檔由 GitHub Actions 從這裡的原始碼打包。

## 聲明

- 認圖的方法改寫自 [streamdeck-helldivers2-stratagems-plugin](https://github.com/xiaodoudou/streamdeck-helldivers2-stratagems-plugin)（Apache License 2.0，全文在 `LICENSES/`）。
- HELLDIVERS 2 的名稱、戰備名稱和戰備圖示，屬於 Sony Interactive Entertainment 和 Arrowhead Game Studios。

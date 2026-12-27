using System;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using HD2Hotkeys;
using WpfKey = System.Windows.Input.Key;

internal static class LibraryTests
{
    public static void Run(LibraryPanel panel, Action<bool, string> check, Action<string> shot, Action reopen = null)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        T Get<T>(string name) => (T)panel.FindName(name);
        void Click(string name) => Get<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        bool Hit(WpfKey key, bool repeat = false) =>
            (bool)typeof(LibraryPanel).GetMethod("PracticeKey", flags).Invoke(panel, new object[] { key, repeat });
        var query = Get<TextBox>("Query");
        var list = Get<ListBox>("Results");
        var blind = Get<CheckBox>("Blind");
        var status = Get<TextBlock>("Feedback");
        var tiles = Get<StackPanel>("Tiles");
        var brain = (Brain)typeof(LibraryPanel).GetField("brain", flags).GetValue(panel);
        var current = brain.Cells.Select(c => c.Now).ToArray();
        var scopes = Get<WrapPanel>("Filters").Children.Cast<RadioButton>().ToArray();
        string Row() => string.Concat(tiles.Children.Cast<Border>().Select(t => ((TextBlock)t.Child).Text));

        check(LibraryPanel.Search(null).SequenceEqual(Data.All) && LibraryPanel.Search("   ").Count() == Data.All.Length,
              "戰備庫能列出全部指令，含同圖不同指令");
        check(LibraryPanel.Search("frv 強化").Count() == 3 && LibraryPanel.Search("500 KG").Any(s => s.Name == "飛鷹500kg炸彈"),
              "名稱忽略英文大小寫和空白，可搜尋強化");
        check(LibraryPanel.Search("防禦").Any(s => s.Name == "哨戒機槍")
              && new[] { " ↑ ↓ → ← ↑ ", "udrlu", "上下右左上" }.All(q => LibraryPanel.Search(q).First().Name == Data.Reinforce),
              "戰備庫搜尋分類、箭頭、字母與中文指令");
        query.Text = "查無此項";
        check(list.Items.Count == 0 && !Get<Button>("AssignFixed").IsEnabled && !Get<Button>("Start").IsEnabled, "搜尋無結果不能誤按上一個戰備");
        Click("ClearFilters");
        scopes.Single(r => (string)r.Content == "九宮格").IsChecked = true;
        check(list.Items.Count == current.Where(s => s != null).Distinct().Count(), "九宮格練習只列現有戰備，空格與重複項目不列入");
        ((RadioButton)Get<Panel>("Targets").Children[0]).IsChecked = true;
        brain.SetHand(0, Data.Find("軌道雷射"));
        panel.Open();
        check(list.Items.Count == brain.Cells.Where(c => c.Now != null).Select(c => c.Now).Distinct().Count() &&
            !Get<Button>("AssignFixed").IsEnabled, "重開戰備庫同步九宮格，清掉上一次的指派目標");
        brain.Undo();
        Click("ClearFilters");
        query.Text = Data.Reinforce;
        bool wasFavorite = Settings.Load().Favorites.Contains(Data.Reinforce);
        Click("Favorite");
        check(Settings.Load().Favorites.Contains(Data.Reinforce) != wasFavorite, "收藏切換會保存");
        if (wasFavorite) Click("Favorite");
        string folder = Settings.Dir;
        try
        {
            Settings.Dir = System.IO.Path.Combine(folder, "設定.json"); // 已存在的檔案不能當資料夾
            Click("Favorite");
            check(status.Text.Contains("無法儲存"), "收藏寫入失敗時提示，保留原有收藏");
        }
        finally { Settings.Dir = folder; }
        scopes.Single(r => (string)r.Content == "我的最愛").IsChecked = true;
        check(list.Items.Count == 1, "可同時依最愛與名稱篩選");
        if (!wasFavorite) Click("Favorite");
        Click("ClearFilters");
        shot("library");

        query.Text = Data.Reinforce;
        blind.IsChecked = true;
        Click("Start");
        check(!Row().Contains("↑") && Hit(WpfKey.W) && Hit(WpfKey.W, true) && Row().Count(c => c == '↑') == 1 && !Row().Contains("↓"),
              "背誦只揭露答對的方向，長按忽略重複");
        Hit(WpfKey.Down); Hit(WpfKey.D);
        shot("practice");
        Hit(WpfKey.Left); Hit(WpfKey.Up);
        check(status.Text.Contains("答對") && Get<TextBlock>("Score").Text.Contains("連對 1"), "WASD 和方向鍵可混用，整串正確才計分");
        Hit(WpfKey.Enter); Hit(WpfKey.S);
        check(status.Text.Contains("按錯") && Get<TextBlock>("Score").Text.Contains("連對 0") && Row() == Data.Find(Data.Reinforce).Arrows,
              "答錯時揭示指令、清除連對並可重試");
        Click("Start");
        check(Hit(WpfKey.Escape) && !Hit(WpfKey.W), "Esc 立即停止練習");
        Click("Start");
        typeof(LibraryPanel).GetMethod("Deactivated", flags).Invoke(panel, new object[] { null, EventArgs.Empty });
        check(!Hit(WpfKey.W), "練習在視窗失焦時停止");
        Click("Start");
        panel.Leave();
        check(!Hit(WpfKey.W) && brain.Cells.Select(c => c.Now).SequenceEqual(current), "離開練習不再接按鍵，戰備與按鍵不變");
        panel.Open();
        Click("ClearFilters");
        var first = list.SelectedItem;
        Click("Next");
        check(first != list.SelectedItem, "隨機練習從篩選結果出題，不連續抽同一個");
        query.Text = Data.Sos;
        check(!Hit(WpfKey.S) && !Get<Button>("AssignHand").IsEnabled, "更改搜尋會停止練習，未選格子不能指定");
        var before = brain.Cells[0].Hand;
        var original = brain.Cells[0].Fixed;
        ((RadioButton)Get<Panel>("Targets").Children[0]).IsChecked = true;
        Click("AssignHand");
        check(brain.Cells[0].Hand == Data.Find(Data.Sos) && brain.Cells[0].Fixed == original, "戰備庫只換這場，不寫入固定欄");
        brain.SetHand(0, before);
        if (reopen != null)
        {
            reopen();
            query.Text = Data.Resupply;
            ((RadioButton)Get<Panel>("Targets").Children[0]).IsChecked = true;
            Click("AssignFixed");
            check(brain.Cells[0].Fixed == Data.Find(Data.Resupply) && Settings.Load().Cells[0].Fixed == Data.Resupply,
                  "戰備庫的固定指派重新載入後仍可用");
            brain.Undo();
        }
    }
}

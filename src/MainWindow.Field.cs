using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace HD2Hotkeys
{
    public partial class MainWindow
    {
        LibraryPanel library;
        Profile Selected => ProfileList.SelectedItem as Profile;
        Strat[] pendingFour;

        void OpenPage(FrameworkElement page)
        {
            StopEdit();
            Notice(null);
            Home.Visibility = Visibility.Collapsed;
            page.Visibility = Visibility.Visible;
        }

        void OnHome(object sender, RoutedEventArgs e)
        {
            library?.Leave();
            EndImport();
            ProfilePage.Visibility = LibraryHost.Visibility = ReportPage.Visibility = Visibility.Collapsed;
            Home.Visibility = Visibility.Visible;
            Draw();
        }

        void OnLibrary(object sender, RoutedEventArgs e)
        {
            OpenPage(LibraryHost);
            if (library == null) LibraryHost.Content = library = new LibraryPanel(set, brain, () => OnHome(null, null));
            library.Open();
        }

        void Notice(string text, bool warning = false)
        {
            HomeNotice.Text = text ?? "";
            HomeNotice.Foreground = Res(warning ? "Warn" : "Good");
            HomeNotice.Visibility = text == null ? Visibility.Collapsed : Visibility.Visible;
        }

        void DrawFieldInfo()
        {
            int fixedCount = brain.Cells.Count(c => c.Fixed != null);
            int hand = brain.Cells.Count(c => c.Hand != null);
            PadSummary.Text = $"自動 {9 - fixedCount} 格　固定 {fixedCount} 格　臨時覆蓋 {hand} 格";
            UndoBtn.IsEnabled = brain.CanUndo;
            ClearHandsBtn.IsEnabled = hand != 0;
            var stats = engine.History.Read();
            var last = stats.Recent.FirstOrDefault();
            LastPlay.Text = last == null ? "目前還沒有送出紀錄。" :
                $"最近一次　{last.Name}　{(last.Complete ? "已送完" : "已中斷")}";
            if (!brain.Saved) Notice("目前修改只在這次開啟時生效，設定檔寫入失敗。", true);
            if (ReportPage.Visibility == Visibility.Visible) DrawReport(stats);
        }

        void DrawQuick()
        {
            QuickHint.Text = set.QuickPause && !engine.QuickAvailable
                ? "F10 已用在遊戲或九格，暫停鍵未啟用，請用視窗或右下角圖示。"
                : "不會自動判斷聊天狀態。從視窗手動暫停後，也要從視窗或右下角圖示恢復。";
            QuickHint.Foreground = Res(set.QuickPause && !engine.QuickAvailable ? "Warn" : "Dim");
            PauseTip.Text = engine.QuickAvailable
                ? "打字前在遊戲按 F10 暫停，再按一次繼續。若用視窗暫停，請回視窗恢復。"
                : "遊戲內聊天也會觸發快捷鍵。請先按「暫停」，或到設定啟用 F10 暫停鍵。";
            if (engine.QuickPaused) SubText.Text = engine.QuickAvailable ? "在遊戲按 F10 或點「繼續」恢復" : "請點「繼續」恢復";
        }

        void OnQuick(object sender, RoutedEventArgs e)
        {
            set.QuickPause = QuickBox.IsChecked == true;
            engine.QuickPause = set.QuickEnabled(Config);
            DrawQuick();
            if (!set.Save()) LayoutText.Text = "暫停鍵變更暫時有效，設定檔寫入失敗。";
        }

        void OnUndo(object sender, RoutedEventArgs e)
        {
            Notice(brain.Undo() ? "已復原上一次九格變更。" : "目前沒有能復原的變更。");
            Draw();
        }

        void OnClearHands(object sender, RoutedEventArgs e)
        {
            brain.ClearHands();
            Notice("已清除本場指定，恢復固定或自動辨識。");
            Draw();
        }

        static bool CopyText(string text)
        {
            try { Clipboard.SetText(text); return true; }
            catch (ExternalException) { return false; }
        }

        void OnCopyGrid(object sender, RoutedEventArgs e)
        {
            var lines = brain.Cells.Select((c, i) => c.On + "　" + (c.Now == null ?
                (c.Unsure ? "看不準" : AutoText(i)) : c.Now.Name + "　" + c.Now.Arrows));
            bool ok = CopyText(string.Join(Environment.NewLine, lines));
            Notice(ok ? "已複製九格的按鍵、戰備和指令。" : "剪貼簿正忙，請再試一次。", !ok);
        }

        // ---------- 儲存與預覽九格 ----------
        void OnProfiles(object sender, RoutedEventArgs e)
        {
            OpenPage(ProfilePage);
            ReloadProfiles(0);
        }

        void ReloadProfiles(int index)
        {
            ProfileList.ItemsSource = set.Profiles;
            ProfileList.SelectedIndex = Math.Min(index, set.Profiles.Length - 1);
            if (Selected != null) ProfileList.ScrollIntoView(Selected);
            DrawPreview();
        }

        void OnProfileSelected(object sender, SelectionChangedEventArgs e) => DrawPreview();

        void DrawPreview()
        {
            var p = Selected;
            var record = p == null ? brain.Snapshot() : p.Cells;
            string error = Profile.Check(record);
            ProfileName.Text = p?.Name ?? "";
            PreviewTitle.Text = p == null ? "目前九格　·　尚未儲存" : "預覽　·　" + p;
            RenameBtn.IsEnabled = ApplyProfileBtn.IsEnabled = p != null && error == null;
            RemoveBtn.IsEnabled = UpdateBtn.IsEnabled = p != null;
            PreviewGrid.Children.Clear();
            ProfileNotice.Text = error ?? (p == null ? "在左邊輸入名稱，儲存第一套方案。" : "選擇方案只會預覽，按下套用才會換掉九格。");
            if (error != null) return;
            var keys = record.Select(c => Combo.Load(c.On)).ToArray();
            var plan = set.ToPlan();
            if (keys.Any(k => plan.Uses(k.Key))) ProfileNotice.Text = "有快捷鍵也是戰備選單或方向鍵，請檢查按鍵衝突。";
            else if (set.QuickPause && keys.Any(k => k.Key == Key.F10)) ProfileNotice.Text = "這套方案已使用 F10，套用後 F10 暫停會停用。";
            DrawGrid(record, keys);
        }

        void DrawGrid(CellSave[] record, Combo[] keys)
        {
            PreviewGrid.Children.Clear();
            for (int i = 0; i < 9; i++)
            {
                var strat = Data.Find(record[i].Fixed);
                var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                string name = strat == null ? AutoText(i) : strat.Name;
                stack.Children.Add(new TextBlock { Text = keys[i].ToString(), Foreground = Res("Hot"), TextAlignment = TextAlignment.Center, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis });
                if (strat != null) stack.Children.Add(new Image { Source = Data.Thumb(strat), Width = 36, Height = 36, Margin = new Thickness(0, 4, 0, 0) });
                stack.Children.Add(new TextBlock { Text = name, Foreground = Res(strat == null ? "Dim" : "Ink"), FontSize = 14, Margin = new Thickness(0, 4, 0, 0), TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
                PreviewGrid.Children.Add(new Border { Background = Res("Card"), CornerRadius = new CornerRadius(8), Margin = new Thickness(3), Padding = new Thickness(5), Child = stack, ToolTip = keys[i] + "　" + name + "　" + strat?.Arrows });
            }
        }

        void OnPaste(object sender, RoutedEventArgs e)
        {
            try { TryPreviewFour(Clipboard.GetText()); }
            catch (ExternalException) { ProfileNotice.Text = "剪貼簿正忙，請重新複製清單再試。"; }
        }

        public bool TryPreviewFour(string text)
        {
            var four = Profile.ReadFour(text);
            if (four == null)
            {
                ProfileNotice.Text = "請複製含「戰備 1」到「戰備 4」的清單。四行都要有名稱和正確箭頭，戰備不能重複。";
                return false;
            }
            pendingFour = four;
            SavedPanel.IsEnabled = PasteBtn.IsEnabled = false;
            ProfileActions.Visibility = Visibility.Collapsed;
            ImportActions.Visibility = Visibility.Visible;
            PreviewTitle.Text = "四個自選戰備　·　確認後才套用";
            ProfileNotice.Text = "只改自選的四格，其他五格和所有按鍵照舊。「只換這場」在下次進入選戰備畫面時恢復。";
            var preview = brain.PreviewFour(four);
            DrawGrid(preview, preview.Select(c => Combo.Load(c.On)).ToArray());
            return true;
        }

        void EndImport()
        {
            pendingFour = null;
            SavedPanel.IsEnabled = PasteBtn.IsEnabled = true;
            ImportActions.Visibility = Visibility.Collapsed;
            ProfileActions.Visibility = Visibility.Visible;
        }

        void OnCancelImport(object sender, RoutedEventArgs e) { EndImport(); DrawPreview(); }

        void OnUseFour(object sender, RoutedEventArgs e)
        {
            if (pendingFour == null) return;
            bool fixedSlots = sender != TempImportBtn;
            brain.UseFour(pendingFour, fixedSlots);
            OnHome(null, null);
            if (brain.Saved) Notice(fixedSlots ? "四格已固定。可到「九格方案」另存或恢復自動。" : "這場暫時套用四格，可隨時清除。");
        }

        void OnSaveProfile(object sender, RoutedEventArgs e)
        {
            string error = set.AddProfile(ProfileName.Text, brain.Snapshot());
            if (error != null) { ProfileNotice.Text = error; return; }
            ReloadProfiles(set.Profiles.Length - 1);
            ProfileNotice.Text = "已儲存目前的快捷鍵和固定戰備。";
        }

        void OnRename(object sender, RoutedEventArgs e)
        {
            int index = ProfileList.SelectedIndex;
            if (Selected == null) return;
            var error = set.RenameProfile(Selected, ProfileName.Text);
            if (error != null) { ProfileNotice.Text = error; return; }
            ReloadProfiles(index);
            ProfileNotice.Text = "方案已改名。";
        }

        bool Confirm(string message) => MessageBox.Show(this, message, Title, MessageBoxButton.YesNo,
            MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

        void OnUpdate(object sender, RoutedEventArgs e)
        {
            int index = ProfileList.SelectedIndex;
            if (Selected == null || !Confirm($"要用目前九格取代「{Selected}」原本保存的按鍵和固定戰備嗎？")) return;
            var error = set.UpdateProfile(Selected, brain.Snapshot());
            if (error != null) { ProfileNotice.Text = error; return; }
            ReloadProfiles(index);
            ProfileNotice.Text = "方案已更新。";
        }

        void OnRemove(object sender, RoutedEventArgs e)
        {
            int index = ProfileList.SelectedIndex;
            if (Selected == null || !Confirm($"確定要移除「{Selected}」嗎？正在使用的九格不會變動。")) return;
            if (!set.RemoveProfile(Selected)) { ProfileNotice.Text = "無法儲存，已保留原方案。"; return; }
            ReloadProfiles(index);
        }

        void OnApply(object sender, RoutedEventArgs e)
        {
            if (Selected == null || !brain.Apply(Selected.Cells)) { ProfileNotice.Text = "無法套用，原配置已保留。"; return; }
            OnHome(null, null);
            if (brain.Saved) Notice($"已套用「{Selected}」。");
        }

        void OnResetSlots(object sender, RoutedEventArgs e)
        {
            if (!Confirm("上六格改為自動，底排恢復增援、重新補給和 SOS。保留你設定的快捷鍵和已存的方案。確定要恢復嗎？")) return;
            brain.ResetSlots();
            OnHome(null, null);
            if (brain.Saved) Notice("已恢復預設戰備，保留快捷鍵。");
        }

        // ---------- 本次送鍵統計與不含個人路徑的設定摘要 ----------
        void OnHistory(object sender, RoutedEventArgs e)
        {
            OpenPage(ReportPage);
            ReportNotice.Text = "";
            DrawReport(engine.History.Read());
        }

        void DrawReport(History.Summary stats)
        {
            ReportSummary.Text = $"本次開啟　送完 {stats.Sent} 次　中斷 {stats.Cancelled} 次";
            TopUses.Text = stats.Top.Length == 0 ? "尚未送完任何戰備指令。" :
                "最常使用　" + string.Join("、", stats.Top.Select(t => t.Key + " × " + t.Value));
            HistoryList.Children.Clear();
            foreach (var item in stats.Recent)
            {
                var row = new DockPanel { Margin = new Thickness(0, 5, 0, 5) };
                var result = new TextBlock { Foreground = Res(item.Complete ? "Good" : "Warn"),
                    Text = (item.Complete ? "送完" : "中斷") + (item.Milliseconds > 0 ? $"　{item.Milliseconds:F2} ms" : "　未送出") };
                DockPanel.SetDock(result, Dock.Right);
                row.Children.Add(result);
                row.Children.Add(new TextBlock { Text = $"{item.When:HH:mm:ss}　{item.On}　{item.Name}", TextWrapping = TextWrapping.Wrap });
                HistoryList.Children.Add(row);
            }
            var plan = set.ToPlan();
            var keys = string.Join("、", plan.Dirs.Select(Key.Name));
            string source = !set.FollowGame ? "手動設定" : Config?.Keys == null ? "讀不到，沿用目前按鍵" : "跟隨遊戲設定";
            ReportDetails.Text = string.Join("\n", new[] {
                $"版本 {GetType().Assembly.GetName().Version.ToString(3)}　{(engine.Paused ? "已暫停" : "已啟用")}",
                $"按鍵來源　{source}",
                $"選單　{(plan.Hold ? "按住" : "按一下")} {Key.Name(plan.Menu)}",
                $"上、下、左、右　{keys}",
                $"選單按下 {plan.MenuDown} ms，等候 {plan.MenuWait} ms",
                $"方向按下 {plan.KeyDown} ms，間隔 {plan.KeyGap} ms",
                $"可用戰備 {Data.All.Length} 種　已收藏 {set.Favorites.Length} 種",
                $"看不準 {brain.Cells.Count(c => c.Unsure)} 格　未排入 {brain.Left.Count} 項",
                "F10 暫停　" + (engine.QuickAvailable ? "已啟用" : set.QuickPause ? "按鍵衝突" : "未啟用")
            });
            var warnings = Clashes();
            ReportWarnings.Text = warnings.Count == 0 ? "目前沒發現按鍵衝突。" : string.Join("\n", warnings);
            ReportWarnings.Foreground = Res(warnings.Count == 0 ? "Good" : "Warn");
        }

        void OnClearHistory(object sender, RoutedEventArgs e) { engine.History.Clear(); DrawReport(engine.History.Read()); }
        void OnReread(object sender, RoutedEventArgs e)
        {
            var config = GameConfig.Read();
            if (config?.Keys != null) ConfigChanged(config);
            Draw();
            ReportNotice.Text = config?.Keys == null ? "找不到可用的設定，保留目前按鍵。" :
                set.FollowGame ? "已重讀並套用遊戲按鍵。" : "已重讀遊戲設定，保留手動按鍵。";
        }
        void OnCopyReport(object sender, RoutedEventArgs e)
        {
            ReportNotice.Text = CopyText(ReportDetails.Text + Environment.NewLine + ReportSummary.Text)
                ? "已複製設定摘要，不含路徑、帳號與逐筆紀錄。" : "剪貼簿正忙，請再試一次。";
        }
    }
}

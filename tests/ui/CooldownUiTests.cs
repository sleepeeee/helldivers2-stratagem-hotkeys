using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using HD2Hotkeys;
using InputKey = System.Windows.Input.Key;

static partial class U
{
    static T Field<T>(object target, string name) => (T)target.GetType().GetField(name, F).GetValue(target);
    static Button SlotButton(MainWindow w, int index) => (Button)((Panel)w.FindName("Pad")).Children[index];

    static void CooldownPages(MainWindow w, Brain b, Action<string, double, double> shot)
    {
        T Find<T>(string name) where T : class => (T)w.FindName(name);
        Button Cell(int i) => SlotButton(w, i);
        void Right(int i) => Cell(i).RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Right)
            { RoutedEvent = UIElement.PreviewMouseRightButtonUpEvent });
        void Click(string name) => Find<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var editor = Find<FrameworkElement>("CooldownEditor");
        var input = Find<TextBox>("CooldownInput");
        var target = b.Cells[0].Now;
        var keys = b.Cells.Select(c => c.On).ToArray();
        string Label(int index) => AutomationProperties.GetName(Cell(index));
        void Apply(string value) { input.Text = value; Click("ApplyCooldown"); }
        Right(3);
        Is(editor.Visibility == Visibility.Collapsed, "空白格不能誤設冷卻");
        Right(0);
        Is(editor.Visibility == Visibility.Visible && Find<FrameworkElement>("Edit").Visibility == Visibility.Collapsed &&
            Find<TextBlock>("CooldownTarget").Text.Contains(target.Name), "右鍵校正正確的戰備，不進入改鍵");
        foreach (string bad in new[] { "", "-1", "1:60", "2:9", "1:2:3", "100:00", "6000", "9999999999", "1.5" })
        {
            Apply(bad);
            Is(editor.Visibility == Visibility.Visible && Find<TextBlock>("CooldownError").Visibility == Visibility.Visible &&
                b.GetCooldown(target).Phase == CooldownPhase.Unknown, "拒絕無效冷卻時間「" + bad + "」");
        }
        Apply("2:03");
        Is(editor.Visibility == Visibility.Collapsed && b.GetCooldown(target).Manual && Label(0).Contains("手動") &&
            Label(0).Contains("2:03") && !Field<DispatcherTimer>(w, "cooldownTimer").IsEnabled, "手動輸入分秒，未顯示的視窗不啟動計時器");
        Right(0); Click("ReadyCooldown");
        Is(Label(0).Contains("已就緒") && Label(0).Contains("手動"), "標記手動就緒");
        Right(0); Click("ClearCooldown");
        Is(Label(0).Contains("待確認") && !Label(0).Contains("手動"), "清除狀態後不再顯示手動就緒");
        Right(0); Apply("5999");
        Is(Label(0).Contains("99:59"), "可用總秒數校時至 99:59");
        Right(0); Apply("0:00");
        Is(Label(0).Contains("已就緒"), "輸入零秒就緒");
        Right(0); Apply("90");
        var seen = new[] { new CooldownReading(target.Id, CooldownPhase.Cooling, 75, .6) };
        long now = Brain.NowMs;
        b.Cooldowns.Observe(seen, now);
        b.Cooldowns.Observe(seen, now + 1);
        Call(w, "Draw");
        Is(!b.GetCooldown(target).Manual && Label(0).Contains("1:15") && !Label(0).Contains("手動"), "畫面再次確認後取代手動時間");
        Right(0);
        b.SetHand(0, Data.Find("軌道雷射"));
        Call(w, "Draw");
        Is(editor.Visibility == Visibility.Collapsed && Label(0).Contains("待確認"), "換戰備時關閉原本的校時，不繼承前一個戰備的倒數");
        b.Undo(); Call(w, "Draw");
        Is(Label(0).Contains("冷卻") && keys.SequenceEqual(b.Cells.Select(c => c.On)), "復原戰備後找回倒數，九格按鍵不變");
        b.Cooldowns.Reset();

        // 固定讀值讓不同速度的測試機產生相同畫面。倒數與逾時另用真實視窗測試。
        b.SetHand(3, Data.Find("軌道雷射"));
        Call(w, "Draw");
        void Paint(int i, CooldownPhase phase, int seconds = -1, double fraction = -1, bool manual = false) =>
            Call(Cell(i), "ShowCooldown", new CooldownReading(b.Cells[i].Now.Id, phase, seconds, fraction, manual), 0L, false);
        Paint(0, CooldownPhase.Cooling, 225, .90);
        Paint(1, CooldownPhase.Ready);
        Paint(2, CooldownPhase.Inbound, 7, .6);
        Paint(3, CooldownPhase.Cooling, 30, .12);
        Paint(4, CooldownPhase.Expected);
        Paint(5, CooldownPhase.Unavailable);
        Paint(6, CooldownPhase.Unknown);
        Paint(7, CooldownPhase.Cooling, 64, .56, true);
        Paint(8, CooldownPhase.Busy);
        Is(new[] { "3:45", "已就緒", "0:07", "0:30", "預計就緒", "不可用", "待確認", "手動", "啟動中" }
            .Select((s, i) => Label(i).Contains(s)).All(ok => ok) && Label(2).Contains("抵達中") && Label(3).Contains("只換這場") &&
            Label(0).Contains("自動") && Label(7).Contains("固定"), "九格朗讀含倒數、狀態及原本配鍵模式");
        Border Shade(int i) => Field<Border>(Cell(i), "shade");
        double Fill(int i) => ((ScaleTransform)Shade(i).RenderTransform).ScaleY;
        var color = ((SolidColorBrush)Shade(0).Background).Color;
        Is(Shade(0).RenderTransformOrigin.Y == 1 && color.A > 0 && color.A < 255 && color.R + color.G + color.B == 0 &&
            Fill(0) == .9 && Fill(3) == .12 && Fill(1) == 0 && Fill(4) == 0 && Fill(6) == 0, "黑色半透明遮罩從上往下退去，已就緒、預計就緒和待確認不被遮住");
        var spoken = Label(0);
        Paint(0, CooldownPhase.Cooling, 225, .84);
        Is(Fill(0) == .84 && ReferenceEquals(spoken, Label(0)), "同一秒只校正遮罩時保留原本的朗讀文字");
        Paint(0, CooldownPhase.Cooling, 225, .90);
        double first = Fill(2);
        Paint(2, CooldownPhase.Inbound, 1, .1);
        Is(Fill(8) < first && first < Fill(2) && Fill(2) <= 1, "啟動到抵達時黑色遮罩逐漸填滿，不會誤亮就緒");
        Paint(2, CooldownPhase.Inbound, 7, .6);
        foreach (bool small in new[] { false, true })
        {
            shot(small ? "cooldowns-small" : "cooldowns", small ? 924 : 1044, small ? 601 : 681);
            bool Fits(int i)
            {
                var cell = Cell(i);
                Rect Bounds(FrameworkElement el) => el.TransformToAncestor(cell).TransformBounds(new Rect(el.RenderSize));
                var icon = Bounds(Field<Image>(cell, "img"));
                var label = Bounds(Field<TextBlock>(cell, "phaseText"));
                var digits = Field<TextBlock>(cell, "timeText");
                var box = new Rect(cell.RenderSize);
                return icon.Width >= 42 && label.Height >= 11 && box.Contains(icon) && box.Contains(label) && icon.Right <= label.Left + 1 &&
                    (digits.Visibility == Visibility.Collapsed || (box.Contains(Bounds(digits)) && Bounds(digits).Height >= 16 && icon.Right <= Bounds(digits).Left + 1));
            }
            Is(Enumerable.Range(0, 9).All(Fits), (small ? "最小" : "標準") + "視窗的圖示、倒數和文字都在按鍵範圍內且不重疊");
        }
        Right(0); input.Text = "3:45";
        shot("cooldowns-edit", 924, 601);
        Click("CancelCooldown");
        Is(editor.Visibility == Visibility.Collapsed && b.GetCooldown(target).Phase == CooldownPhase.Unknown, "取消校時不儲存輸入");
        b.Undo(); Call(w, "Draw");
    }

    static void RunDispatcher(int ms)
    {
        var frame = new DispatcherFrame();
        var end = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        end.Tick += (o, e) => { end.Stop(); frame.Continue = false; };
        end.Start();
        Dispatcher.PushFrame(frame);
    }

    // ui.exe 輸出資料夾 --perf。新舊版共用此入口，測量顯示九格的程序，不啟動遊戲或送鍵。
    static async System.Threading.Tasks.Task CooldownPerf(Settings settings, string dir)
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") throw new InvalidOperationException("限遠端測試桌面");
        Console.WriteLine("UI_START 載入畫面與計時設定");
        AppDomain.MonitoringIsEnabled = true;
        settings.Ready = true;
        settings.Cells = Settings.Layout(0).Select((key, i) => new CellSave { On = key.Save(), Fixed = Data.All[i].Name }).ToArray();
        using (var engine = new Engine { Paused = true })
        using (var b = new Brain(engine, settings))
        using (var process = Process.GetCurrentProcess())
        {
            // 實際使用時焦點留在遊戲，九格保持可見，不需要向桌面要求前景。
            Console.WriteLine("UI_START 建立九格");
            var w = new MainWindow(settings, engine, b, null) { ShowActivated = false };
            var timer = Field<DispatcherTimer>(w, "cooldownTimer");
            var cells = Enumerable.Range(0, 9).Select(i => SlotButton(w, i)).ToArray();
            w.Show();
            Console.WriteLine("UI_START 預熱九格");
            await System.Threading.Tasks.Task.Delay(500);
            Console.WriteLine("UI_START 錯開九格的換秒時間");
            for (int i = 0; i < cells.Length; i++)
            {
                b.SetCooldown(b.MatchVersion, i, b.Cells[i].Now, 95 + i * 9);
                await System.Threading.Tasks.Task.Delay(105);
            }
            await System.Threading.Tasks.Task.Delay(2000);
            Console.WriteLine("UI_START 驗證可見時間和遮罩");

            int Seconds(int i)
            {
                var cell = cells[i];
                string digits = Field<TextBlock>(cell, "timeText").Text;
                var parts = digits.Split(':');
                if (parts.Length != 2 || !int.TryParse(parts[0], out int m) || !int.TryParse(parts[1], out int s)) return -1;
                var reading = b.GetCooldown(b.Cells[i].Now);
                int displayed = m * 60 + s;
                double cover = ((ScaleTransform)Field<Border>(cell, "shade").RenderTransform).ScaleY;
                // 計時器可能剛好在排隊，顯示最多落後一個整秒。
                if (!cell.IsVisible || cell.ActualWidth <= 0 || !AutomationProperties.GetName(cell).EndsWith(" " + digits) ||
                    reading.Phase != CooldownPhase.Cooling || displayed < reading.Seconds || displayed > reading.Seconds + 1 ||
                    Math.Abs(cover - reading.Fraction) * (95 + i * 9) > 1.2) return -1;
                return displayed;
            }
            var before = Enumerable.Range(0, 9).Select(Seconds).ToArray();
            Is(timer.IsEnabled && before.All(x => x > 0), "量測開始時九格皆顯示倒數，遮罩與朗讀符合時間");
            int ticks = 0;
            timer.Tick += (o, e) => ticks++;
            var domain = AppDomain.CurrentDomain;
            var watch = new Stopwatch();
            int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
            long allocated = domain.MonitoringTotalAllocatedMemorySize;
            var cpu = process.TotalProcessorTime;
            watch.Start();
            await System.Threading.Tasks.Task.Delay(12000);
            watch.Stop();
            double cpuMs = (process.TotalProcessorTime - cpu).TotalMilliseconds;
            allocated = domain.MonitoringTotalAllocatedMemorySize - allocated;
            g0 = GC.CollectionCount(0) - g0;
            g1 = GC.CollectionCount(1) - g1;
            g2 = GC.CollectionCount(2) - g2;
            process.Refresh();
            const string header = "elapsed_ms,cpu_ms,cpu_ms_per_s,working_set_bytes,private_bytes,peak_working_set_bytes,allocated_bytes,gen0,gen1,gen2,animation,render_tier,ticks";
            string row = string.Format(CultureInfo.InvariantCulture, "{0:F1},{1:F2},{2:F2},{3},{4},{5},{6},{7},{8},{9},{10},{11},{12}",
                watch.Elapsed.TotalMilliseconds, cpuMs, cpuMs / watch.Elapsed.TotalSeconds, process.WorkingSet64,
                process.PrivateMemorySize64, process.PeakWorkingSet64, allocated, g0, g1, g2,
                SystemParameters.ClientAreaAnimation ? 1 : 0, RenderCapability.Tier >> 16, ticks);
            var after = Enumerable.Range(0, 9).Select(Seconds).ToArray();
            Is(timer.IsEnabled && ticks > 0 && after.Select((x, i) => x > 0 && before[i] - x >= 10).All(ok => ok),
                "量測期間九格皆持續倒數，結束時時間、遮罩與朗讀符合時鐘");
            File.WriteAllLines(Path.Combine(dir, "ui-perf.csv"), new[] { header, row });
            Console.WriteLine("UI_PERF " + string.Join(" ", header.Split(',').Zip(row.Split(','), (k, v) => k + "=" + v)));
            w.Quit = true;
            w.Close();
            Is(!timer.IsEnabled, "關閉視窗後停止倒數計時器");
        }
    }

    // 僅隨原有的 GitHub Windows 互動測試執行。
    static void CooldownKeyboard(MainWindow w, Brain b)
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") throw new InvalidOperationException("限遠端測試桌面");
        w.Front();
        w.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        var cell = SlotButton(w, 7);
        var timer = Field<DispatcherTimer>(w, "cooldownTimer");
        var input = (TextBox)w.FindName("CooldownInput");
        var mask = (ScaleTransform)Field<Border>(cell, "shade").RenderTransform;
        void Drain() => w.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        void Press(UIElement el, InputKey key) => el.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w),
            Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        cell.Focus();
        Press(cell, InputKey.Apps);
        w.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        Is(input.IsKeyboardFocused, "鍵盤選單鍵可進入校時輸入框");
        Press(input, InputKey.Escape);
        Is(cell.IsKeyboardFocused && !timer.IsEnabled, "Esc 取消校時，焦點回到原格");
        var s = b.Cells[7].Now;
        Press(cell, InputKey.Apps);
        input.Text = "1:30";
        Press(input, InputKey.Enter);
        Is(timer.IsEnabled && b.GetCooldown(s).Manual && cell.IsKeyboardFocused, "Enter 套用手動倒數並回到原格");
        Drain();
        var status = (TextBlock)w.FindName("StatusText");
        status.Text = "只更新倒數";
        System.Threading.Tasks.Task.Run(() => b.SetCooldown(b.MatchVersion, 7, s, 125)).GetAwaiter().GetResult();
        Drain();
        Is(status.Text == "只更新倒數" && AutomationProperties.GetName(cell).Contains("2:05") &&
            mask.HasAnimatedProperties == SystemParameters.ClientAreaAnimation, "背景校時只更新倒數，遮罩遵守系統動畫設定");
        b.SetCooldown(b.MatchVersion, 7, s, 90);
        b.SetHand(7, s);
        Drain();
        Is(status.Text != "只更新倒數" && AutomationProperties.GetName(cell).Contains("只換這場") &&
            AutomationProperties.GetName(cell).Contains("1:30"), "校時和配裝同時到達，保留配裝與最新時間的朗讀");
        b.Undo();
        Drain();
        Is(AutomationProperties.GetName(cell).Contains("固定"), "復原同一圖示的配裝模式也更新朗讀");
        Call(w, "OnHistory", null, null);
        Is(!timer.IsEnabled && !mask.HasAnimatedProperties, "切到紀錄頁停止刷新倒數與遮罩動畫");
        Call(w, "OnHome", null, null);
        Is(timer.IsEnabled && mask.HasAnimatedProperties == SystemParameters.ClientAreaAnimation, "回到首頁恢復倒數與遮罩");
        w.WindowState = WindowState.Minimized;
        Drain();
        Is(!timer.IsEnabled && !mask.HasAnimatedProperties, "最小化時停止刷新倒數與遮罩動畫");
        b.SetCooldown(b.MatchVersion, 7, s, 208);
        w.Front();
        Drain();
        Is(timer.IsEnabled && AutomationProperties.GetName(cell).Contains("3:28"), "還原視窗時讀取最小化期間的校時");
        w.Hide();
        Is(!timer.IsEnabled && !mask.HasAnimatedProperties, "縮到系統匣停止刷新倒數與遮罩動畫");
        int posted = 0;
        void Count(object sender, DispatcherHookEventArgs args)
        {
            if (args.Operation.Priority == DispatcherPriority.Background) posted++;
        }
        w.Dispatcher.Hooks.OperationPosted += Count;
        b.SetCooldown(b.MatchVersion, 7, s, 1);
        w.Dispatcher.Hooks.OperationPosted -= Count;
        Is(posted == 0, "縮到系統匣接收校時不喚醒視窗");
        w.Front();
        var foreground = new Window { Width = 240, Height = 100, Title = "測試九格失焦" };
        foreground.Show(); foreground.Activate();
        RunDispatcher(1600);
        Is(!w.IsActive && w.IsVisible && AutomationProperties.GetName(cell).Contains("預計就緒") && !timer.IsEnabled,
            "首頁失焦仍可倒數，到零只顯示預計就緒，沒有後續變化便停表");
        foreground.Close();
        b.SetCooldown(b.MatchVersion, 7, s, -1); Call(w, "Draw");
        Press(cell, InputKey.Apps);
        input.Text = "1:30";
        int priorMatch = b.MatchVersion;
        Call(b,"NewMatch");
        b.SetCooldown(priorMatch,7,s,90);
        Call(w,"Draw");
        Is(((FrameworkElement)w.FindName("CooldownEditor")).Visibility==Visibility.Collapsed &&
            b.Cells[7].Now==s && b.GetCooldown(s).Phase==CooldownPhase.Unknown,
            "固定格換場自動關閉校時，舊場次的輸入不可寫回");
    }
}

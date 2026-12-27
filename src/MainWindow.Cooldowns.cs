using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using InputKey = System.Windows.Input.Key;

namespace HD2Hotkeys
{
    public partial class MainWindow
    {
        readonly DispatcherTimer cooldownTimer = new DispatcherTimer(DispatcherPriority.Background);
        readonly long[] cooldownDue = new long[9];
        long nextCooldown;
        int cooldownIndex = -1;
        int cooldownMatch;
        Strat cooldownTarget;

        void WatchCooldowns()
        {
            void Sync(bool full)
            {
                // 只有視窗執行緒碰 WPF。背景通知只要讀兩個旗標就能略過隱藏的畫面。
                windowVisible = IsVisible && WindowState != WindowState.Minimized;
                cooldownsVisible = windowVisible && Home.IsVisible;
                if (!cooldownsVisible) StopCooldowns();
                if (full && windowVisible) Draw();
                else if (cooldownsVisible) DrawCooldowns();
            }
            brain.CooldownsChanged += RefreshCooldowns;
            IsVisibleChanged += (o, a) => Sync(true);
            StateChanged += (o, a) => Sync(true);
            Home.IsVisibleChanged += (o, a) => Sync(false);
            Closed += (o, a) =>
            {
                windowVisible = cooldownsVisible = false;
                brain.CooldownsChanged -= RefreshCooldowns;
                StopCooldowns();
            };
            cooldownTimer.Tick += (o, a) =>
            {
                nextCooldown = 0;
                if (cooldownsVisible) DrawCooldowns(true);
                else StopCooldowns();
            };
        }

        void StopCooldowns()
        {
            cooldownTimer.Stop();
            foreach (var cell in cells) cell.StopShade();
        }

        // 九格共用一個計時器。換秒只讀到期的格子，收到校時或恢復顯示時才重讀全部。
        void DrawCooldowns(bool dueOnly = false)
        {
            long now = Brain.NowMs, next = 0;
            bool animate = cooldownsVisible && SystemParameters.ClientAreaAnimation;
            for (int i = 0; i < cells.Length; i++)
            {
                long due = cooldownDue[i];
                if (!dueOnly || (due > 0 && due <= now))
                {
                    // 使用格子正在顯示的戰備，避免換場通知還沒送達就套上另一格的時間。
                    var cell = cells[i];
                    var reading = cell.Current == null ? default : brain.Cooldowns.Read(cell.Current.Id, now);
                    cell.ShowCooldown(reading, now, animate);
                    cooldownDue[i] = due = reading.NextUpdateMs > 0 ? now + reading.NextUpdateMs : 0;
                }
                if (due > 0 && (next == 0 || due < next)) next = due;
            }
            if (next == 0 || !cooldownsVisible)
            {
                cooldownTimer.Stop();
                return;
            }
            if (cooldownTimer.IsEnabled && nextCooldown == next) return;
            nextCooldown = next;
            cooldownTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(80, next - Brain.NowMs));
            cooldownTimer.Start();
        }

        bool OpenCooldown(int index)
        {
            int currentMatch = brain.MatchVersion;
            var target = cells[index].Current;
            if (target == null || target != brain.Cells[index].Now) return false;
            if (edit >= 0) StopEdit();
            cooldownIndex = index;
            cooldownMatch = currentMatch;
            cooldownTarget = target;
            Tips.Visibility = Visibility.Collapsed;
            CooldownEditor.Visibility = Visibility.Visible;
            CooldownEditor.ScrollToTop();
            CooldownTarget.Text = target.Name;
            CooldownIcon.Source = Data.Thumb(target);
            CooldownError.Visibility = Visibility.Collapsed;
            var reading = brain.GetCooldown(target);
            CooldownInput.Text = reading.Phase == CooldownPhase.Cooling && reading.Seconds > 0 ? CellView.Clock(reading.Seconds) : "";
            Draw();
            if (cooldownIndex < 0) return false;
            CooldownEditor.UpdateLayout();
            CooldownInput.Focus();
            CooldownInput.SelectAll();
            return true;
        }

        void EndCooldown(bool focus = false)
        {
            if (cooldownIndex < 0) return;
            int index = cooldownIndex;
            cooldownIndex = -1;
            cooldownTarget = null;
            CooldownEditor.Visibility = Visibility.Collapsed;
            Tips.Visibility = Visibility.Visible;
            if (focus) cells[index].Focus();
        }

        void SaveCooldown(int seconds)
        {
            brain.SetCooldown(cooldownMatch, cooldownIndex, cooldownTarget, seconds);
            EndCooldown(true);
            Draw();
        }

        void OnReadyCooldown(object sender, RoutedEventArgs e) => SaveCooldown(0);
        void OnClearCooldown(object sender, RoutedEventArgs e) => SaveCooldown(-1);
        void OnCancelCooldown(object sender, RoutedEventArgs e) { EndCooldown(true); Draw(); }
        void OnCooldownKey(object sender, KeyEventArgs e)
        {
            if (e.Key != InputKey.Enter) return;
            e.Handled = true;
            OnApplyCooldown(sender, e);
        }

        void OnApplyCooldown(object sender, RoutedEventArgs e)
        {
            bool Number(string text, out int value) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
            var parts = CooldownInput.Text.Trim().Split(':', '：');
            if (parts.Length == 1 && Number(parts[0], out int total) && total <= 5999)
                SaveCooldown(total);
            else if (parts.Length == 2 && parts[0].Length <= 2 && parts[1].Length == 2 &&
                Number(parts[0], out int minutes) && Number(parts[1], out int seconds) && seconds < 60)
                SaveCooldown(minutes * 60 + seconds);
            else
            {
                CooldownError.Text = "請輸入 0:00 到 99:59，或 0 到 5999 的整數秒。";
                CooldownError.Visibility = Visibility.Visible;
                CooldownInput.Focus();
                CooldownInput.SelectAll();
            }
        }
    }

    sealed partial class CellView
    {
        public Strat Current { get; private set; }
        readonly Grid cooldown = new Grid { MaxWidth = 152, IsHitTestVisible = false };
        readonly Border shade = new Border { RenderTransformOrigin = new Point(.5, 1), RenderTransform = new ScaleTransform(1, 0) };
        readonly TextBlock phaseText = new TextBlock { FontSize = 14, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center };
        readonly TextBlock timeText = new TextBlock { FontSize = 23, FontFamily = new FontFamily("Segoe UI"), FontWeight = FontWeights.Bold, TextAlignment = TextAlignment.Center };
        readonly TextBlock manualText = new TextBlock { Text = "手動", FontSize = 12, TextAlignment = TextAlignment.Center };
        bool cooldownDrawn;
        CooldownReading previous;
        string statusLabel;
        long shadeEnd;
        double shadeRate;

        void BuildCooldown()
        {
            shade.Background = (Brush)win.FindResource("CooldownShade");
            timeText.Foreground = (Brush)win.FindResource("Ink");
            manualText.Foreground = (Brush)win.FindResource("Dim");
            cooldown.ColumnDefinitions.Add(new ColumnDefinition());
            cooldown.ColumnDefinitions.Add(new ColumnDefinition());
            var icon = new Grid { Width = img.Width, Height = img.Height };
            icon.Children.Add(img);
            icon.Children.Add(shade);
            cooldown.Children.Add(new Viewbox { Child = icon, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(0, 1, 3, 1) });
            var detail = new StackPanel();
            detail.Children.Add(timeText);
            detail.Children.Add(phaseText);
            detail.Children.Add(manualText);
            var info = new Viewbox { Child = detail, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(3, 0, 0, 0) };
            Grid.SetColumn(info, 1);
            cooldown.Children.Add(info);
        }

        public static string Clock(int seconds) => (seconds / 60) + ":" + (seconds % 60).ToString("D2", CultureInfo.InvariantCulture);

        public void ShowCooldown(CooldownReading r, long now, bool animate)
        {
            bool changed = !cooldownDrawn || previous.Phase != r.Phase || previous.Manual != r.Manual;
            if (changed)
            {
                string phase, color;
                switch (r.Phase)
                {
                    case CooldownPhase.Ready: phase = "已就緒"; color = "Good"; break;
                    case CooldownPhase.Cooling: phase = r.Manual ? "手動冷卻" : "冷卻中"; color = "Hot"; break;
                    case CooldownPhase.Inbound: phase = "抵達中"; color = "Inbound"; break;
                    case CooldownPhase.Busy: phase = "啟動中"; color = "Inbound"; break;
                    case CooldownPhase.Unavailable: phase = "不可用"; color = "Warn"; break;
                    case CooldownPhase.Expected: phase = "預計就緒"; color = "Ink"; break;
                    default: phase = "待確認"; color = "Dim"; break;
                }
                bool marked = r.Manual && r.Phase != CooldownPhase.Cooling;
                phaseText.Text = phase;
                phaseText.Foreground = (Brush)win.FindResource(color);
                manualText.Visibility = marked ? Visibility.Visible : Visibility.Collapsed;
                statusLabel = key.Text + " " + name.Text + " " + tag.Text;
                if (Current != null) statusLabel += " " + (marked ? "手動" : "") + phase;
            }
            bool timed = r.Phase == CooldownPhase.Cooling || r.Phase == CooldownPhase.Inbound;
            if (changed || previous.Seconds != r.Seconds)
            {
                string time = timed && r.Seconds > 0 ? Clock(r.Seconds) : "";
                timeText.Text = time;
                timeText.Visibility = time.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
                AutomationProperties.SetName(this, time.Length > 0 ? statusLabel + " " + time : statusLabel);
            }
            if (changed || timed || shadeEnd != 0) DrawShade(r, now, timed, animate);
            cooldownDrawn = true;
            previous = r;
        }

        public void StopShade()
        {
            if (shadeEnd == 0) return;
            ((ScaleTransform)shade.RenderTransform).BeginAnimation(ScaleTransform.ScaleYProperty, null);
            shadeEnd = 0;
        }

        void DrawShade(CooldownReading r, long now, bool timed, bool animate)
        {
            // 剩餘比例與剩餘時間成正比。同一條直線只建一次動畫，校時或變更狀態才重建。
            long span = timed && animate && r.Seconds > 0 && r.NextUpdateMs > 0 && r.Fraction > 0
                ? (r.Seconds - 1) * 1000L + r.NextUpdateMs : 0;
            if (span > 0 && previous.Phase == r.Phase && shadeEnd == now + span &&
                Math.Abs(r.Fraction - span * shadeRate) < 1e-9) return;
            StopShade();
            var mask = (ScaleTransform)shade.RenderTransform;
            bool inbound = r.Phase == CooldownPhase.Inbound;
            double fraction = Math.Min(1, r.Fraction);
            double cover = timed && fraction >= 0 ? (inbound ? 1 - .65 * fraction : fraction)
                : r.Phase == CooldownPhase.Unavailable ? 1 : timed || r.Phase == CooldownPhase.Busy ? .35 : 0;
            if (mask.ScaleY != cover) mask.ScaleY = cover;
            if (span == 0) return;
            shadeEnd = now + span;
            shadeRate = r.Fraction / span;
            double end = inbound ? 1 : 0;
            var motion = new DoubleAnimation(cover, end, TimeSpan.FromMilliseconds(span));
            // 慢速倒數每次位移控制在約四分之一個畫面單位內，快速抵達沿用每秒 20 幀。
            double speed = Math.Abs(end - cover) * img.Height * 1000 / span;
            Timeline.SetDesiredFrameRate(motion, speed <= .5 ? 2 : speed <= 1.25 ? 5 : speed <= 2.5 ? 10 : 20);
            mask.BeginAnimation(ScaleTransform.ScaleYProperty, motion);
        }
    }
}

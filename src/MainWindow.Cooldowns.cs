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
        int cooldownIndex = -1;
        int cooldownMatch;
        Strat cooldownTarget;

        bool CanTick => Home.IsVisible && WindowState != WindowState.Minimized;

        void WatchCooldowns()
        {
            void Sync()
            {
                if (CanTick) DrawCooldowns();
                else cooldownTimer.Stop();
            }
            Home.IsVisibleChanged += (o, a) => Sync();
            StateChanged += (o, a) => Sync();
            Closed += (o, a) => cooldownTimer.Stop();
            cooldownTimer.Tick += (o, a) => Sync();
        }

        // 倒數只更新九格中有變動的部分。縮小或換頁後再次顯示時，從同一個時鐘重讀。
        void DrawCooldowns()
        {
            cooldownTimer.Stop();
            int next = 0;
            foreach (var cell in cells)
            {
                // 用格子正在顯示的戰備，避免換場通知尚未送達時把新倒數畫到舊圖示上。
                var reading = cell.Current == null ? default : brain.GetCooldown(cell.Current);
                cell.ShowCooldown(reading);
                if (reading.NextUpdateMs > 0 && (next == 0 || reading.NextUpdateMs < next)) next = reading.NextUpdateMs;
            }
            if (next == 0 || !CanTick) return;
            cooldownTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(80, next));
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

        public void ShowCooldown(CooldownReading r)
        {
            if (cooldownDrawn && previous.Phase == r.Phase && previous.Manual == r.Manual &&
                previous.Seconds == r.Seconds && previous.Fraction == r.Fraction) return;
            cooldownDrawn = true;
            previous = r;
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
            bool timed = r.Phase == CooldownPhase.Cooling || r.Phase == CooldownPhase.Inbound;
            bool marked = r.Manual && r.Phase != CooldownPhase.Cooling;
            string time = timed && r.Seconds > 0 ? Clock(r.Seconds) : "";
            timeText.Text = time;
            timeText.Visibility = time.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            phaseText.Text = phase;
            phaseText.Foreground = (Brush)win.FindResource(color);
            manualText.Visibility = marked ? Visibility.Visible : Visibility.Collapsed;
            // 抵達前逐漸變暗，冷卻時自上而下露出圖示。遮罩不改變圖示或按鍵大小。
            var mask = (ScaleTransform)shade.RenderTransform;
            mask.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            double Cover(double left) => r.Phase == CooldownPhase.Inbound ? 1-.65*left : left;
            mask.ScaleY = timed && r.Fraction >= 0 ? Cover(Math.Min(1, r.Fraction))
                : r.Phase == CooldownPhase.Unavailable ? 1 : timed || r.Phase == CooldownPhase.Busy ? .35 : 0;
            if (timed && r.Seconds > 0 && r.NextUpdateMs > 0 && mask.ScaleY > 0 && IsVisible && SystemParameters.ClientAreaAnimation)
            {
                // 數字只在換秒時更新。交給 WPF 畫兩秒刻度間的遮罩，最長一秒後自行結束。
                double span = (r.Seconds-1)*1000.0 + r.NextUpdateMs;
                var motion = new DoubleAnimation(mask.ScaleY, Cover(r.Fraction*(1-r.NextUpdateMs/span)),
                    TimeSpan.FromMilliseconds(r.NextUpdateMs));
                Timeline.SetDesiredFrameRate(motion, 20);
                mask.BeginAnimation(ScaleTransform.ScaleYProperty, motion);
            }
            string label = key.Text + " " + name.Text + " " + tag.Text;
            if (Current != null) label += " " + (marked ? "手動" : "") + phase + (time.Length > 0 ? " " + time : "");
            AutomationProperties.SetName(this, label);
        }
    }
}

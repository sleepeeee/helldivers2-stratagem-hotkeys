using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WpfKey = System.Windows.Input.Key;

namespace HD2Hotkeys
{
    /// <summary>只用內建資料。練習事件只掛在頁內的方向列，沒有全域攔鍵或送鍵。</summary>
    public partial class LibraryPanel : UserControl
    {
        readonly Settings settings;
        readonly Brain brain;
        readonly Action close;
        readonly Random random = new Random();
        readonly Stopwatch watch = new Stopwatch();
        int answered, correct, streak, progress, target = -1;
        bool updating;
        Window owner;
        Choice Current => Results.SelectedItem as Choice;

        // ListBox 只會為看得見的列取圖。
        sealed class Choice
        {
            public Strat Item;
            public bool Favorite;
            public string Name => Item.Name;
            public string Category => Item.Cat;
            public string Marker => Favorite ? "★ " : "";
            public ImageSource Icon => Data.Thumb(Item);
        }

        public LibraryPanel(Settings settings, Brain brain, Action close)
        {
            this.settings = settings;
            this.brain = brain;
            this.close = close;
            InitializeComponent();
            foreach (var name in new[] { "全部", "我的最愛", "九宮格" }.Concat(Data.Cats))
            {
                var filter = Tab(name, "libraryFilter");
                filter.Checked += FilterChanged;
                Filters.Children.Add(filter);
            }
            for (int i = 0; i < brain.Cells.Length; i++)
            {
                int n = i;
                var slot = Tab("", "librarySlot");
                slot.Checked += (o, e) => { target = n; ShowTarget(); };
                Targets.Children.Add(slot);
            }
            Loaded += (o, e) =>
            {
                owner = Window.GetWindow(this);
                if (owner != null) { owner.Deactivated += Deactivated; owner.Activated += Activated; }
            };
            Unloaded += (o, e) =>
            {
                if (owner != null) { owner.Deactivated -= Deactivated; owner.Activated -= Activated; }
                owner = null;
                Leave();
            };
            IsVisibleChanged += (o, e) => { if (!IsVisible) Leave(); };
        }

        static RadioButton Tab(string text, string group)
        {
            var tab = new RadioButton { Content = text, GroupName = group, FontSize = 14, Padding = new Thickness(9, 5, 9, 5) };
            tab.SetResourceReference(StyleProperty, "Tab");
            return tab;
        }

        public void Open()
        {
            if (!Filters.Children.Cast<RadioButton>().Any(r => r.IsChecked == true))
                ((RadioButton)Filters.Children[0]).IsChecked = true;
            else Refresh();
            Query.Focus();
            Query.SelectAll();
        }

        public void Leave() => Cancel();
        void Activated(object o, EventArgs e) { if (IsVisible) Refresh(); }
        void Back(object o, RoutedEventArgs e) { Leave(); close(); }
        void Deactivated(object o, EventArgs e) => Cancel();
        void FocusLost(object o, KeyboardFocusChangedEventArgs e) => Cancel();

        /// <summary>文字可用空格分開；方向從第一個開始比，完整吻合的放前面。</summary>
        public static IEnumerable<Strat> Search(string query)
        {
            var words = (query ?? "").ToUpperInvariant().Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) return Data.All;
            string code = string.Concat(words).Replace('↑', 'U').Replace('↓', 'D').Replace('←', 'L').Replace('→', 'R')
                .Replace('上', 'U').Replace('下', 'D').Replace('左', 'L').Replace('右', 'R');
            bool directions = code.All(c => "UDLR".IndexOf(c) >= 0);
            return Data.All.Where(s => directions && s.Code.StartsWith(code, StringComparison.Ordinal)
                || words.All(w => s.Name.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0 || s.Cat.Contains(w)))
                .OrderByDescending(s => s.Code == code);
        }

        void Clear(object o, RoutedEventArgs e)
        {
            updating = true;
            Query.Clear();
            ((RadioButton)Filters.Children[0]).IsChecked = true;
            updating = false;
            Refresh();
            Query.Focus();
        }

        void FilterChanged(object o, RoutedEventArgs e) { if (!updating) Refresh(); }

        void Refresh()
        {
            var chosen = Current?.Item;
            var scope = (string)Filters.Children.Cast<RadioButton>().FirstOrDefault(r => r.IsChecked == true)?.Content;
            var favorites = new HashSet<string>(settings.Favorites);
            var items = Search(Query.Text);
            if (scope == "我的最愛") items = items.Where(s => favorites.Contains(s.Name));
            else if (scope == "九宮格") items = brain.Cells.Select(c => c.Now).Where(s => s != null).Intersect(items);
            else if (scope != null && scope != "全部") items = items.Where(s => s.Cat == scope);
            var choices = items.Select(s => new Choice { Item = s, Favorite = favorites.Contains(s.Name) }).ToArray();
            Hint.Visibility = Query.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Count.Text = $"找到 {choices.Length} 項　·　共收藏 {favorites.Count} 項";
            updating = true;
            Results.ItemsSource = choices;
            Results.SelectedItem = choices.FirstOrDefault(s => s.Item == chosen) ?? choices.FirstOrDefault();
            updating = false;
            SelectResult(null, null);
        }

        void SelectResult(object o, SelectionChangedEventArgs e)
        {
            if (updating) return;
            var choice = Current;
            watch.Reset();
            target = -1;
            for (int i = 0; i < Targets.Children.Count; i++)
            {
                var button = (RadioButton)Targets.Children[i];
                var c = brain.Cells[i];
                button.IsChecked = false;
                button.Content = new TextBlock { Text = c.On.ToString(), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 96 };
                button.ToolTip = c.On + "　" + (c.Now?.Name ?? MainWindow.AutoText(i));
                System.Windows.Automation.AutomationProperties.SetName(button, (string)button.ToolTip);
            }
            ShowTarget();
            Start.IsEnabled = choice != null;
            Next.IsEnabled = Results.Items.Count > 1;
            Detail.Visibility = choice == null ? Visibility.Collapsed : Visibility.Visible;
            Empty.Visibility = choice == null ? Visibility.Visible : Visibility.Collapsed;
            if (choice == null) return;
            Results.ScrollIntoView(choice);
            Icon.Source = choice.Icon;
            Title.Text = choice.Name;
            Category.Text = choice.Category + "　·　" + choice.Item.Code.Length + " 個方向";
            Favorite.Content = choice.Favorite ? "★ 已收藏" : "☆ 收藏";
            Favorite.SetResourceReference(Button.ForegroundProperty, choice.Favorite ? "Hot" : "Ink");
            Ready();
        }

        void ToggleFavorite(object o, RoutedEventArgs e)
        {
            var choice = Current;
            if (choice == null) return;
            var before = settings.Favorites;
            settings.Favorites = choice.Favorite ? settings.Favorites.Where(s => s != choice.Name).ToArray()
                : settings.Favorites.Concat(new[] { choice.Name }).ToArray();
            if (!settings.Save())
            {
                settings.Favorites = before;
                Feedback.Text = "收藏無法儲存，請檢查設定資料夾與磁碟空間。";
                Feedback.SetResourceReference(TextBlock.ForegroundProperty, "Warn");
                return;
            }
            Refresh();
        }

        void ShowTarget()
        {
            AssignFixed.IsEnabled = AssignHand.IsEnabled = target >= 0 && Current != null;
            if (target < 0) { SlotHint.Text = "指定到九宮格　·　先選要換的格子"; return; }
            var cell = brain.Cells[target];
            SlotHint.Text = cell.On + "　目前是 " + (cell.Now?.Name ?? MainWindow.AutoText(target));
        }

        void Assign(object o, RoutedEventArgs e)
        {
            if (target < 0 || Current == null) return;
            if (o == AssignHand) brain.SetHand(target, Current.Item);
            else brain.SetFixed(target, Current.Item);
            Back(o, e);
        }

        void BlindChanged(object o, RoutedEventArgs e) { if (Current != null) Ready(); }
        void Ready()
        {
            watch.Reset();
            progress = 0;
            Start.Content = "開始練習";
            Feedback.Text = "按「開始練習」後，用方向鍵或 WASD 輸入。";
            Feedback.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            Paint();
        }

        void Retry(object o, RoutedEventArgs e)
        {
            if (Current == null) return;
            Training.Focus();
            progress = 0;
            Start.Content = "重新開始";
            Feedback.Text = "請按方向鍵或 WASD，按 Esc 停止。";
            Feedback.SetResourceReference(TextBlock.ForegroundProperty, "Hot");
            watch.Restart();
            Paint();
        }

        void Randomize(object o, RoutedEventArgs e)
        {
            if (Results.Items.Count < 2) return;
            int i = random.Next(Results.Items.Count - 1);
            Results.SelectedIndex = i >= Results.SelectedIndex ? i + 1 : i;
            Retry(o, e);
        }

        void Cancel()
        {
            if (!watch.IsRunning) return;
            watch.Reset();
            if (Current == null) return;
            Ready();
            Feedback.Text = "練習已停止。按「開始練習」再試一次。";
        }

        void KeyPressed(object o, KeyEventArgs e)
        {
            if (Keyboard.Modifiers == ModifierKeys.None && PracticeKey(e.Key, e.IsRepeat)) e.Handled = true;
        }

        bool PracticeKey(WpfKey key, bool repeat)
        {
            if (Current == null) return false;
            if (key == WpfKey.Enter) { if (!repeat) Retry(null, null); return true; }
            if (!watch.IsRunning) return false;
            if (key == WpfKey.Escape) { Cancel(); return true; }
            char direction;
            switch (key)
            {
                case WpfKey.Up: case WpfKey.W: direction = 'U'; break;
                case WpfKey.Down: case WpfKey.S: direction = 'D'; break;
                case WpfKey.Left: case WpfKey.A: direction = 'L'; break;
                case WpfKey.Right: case WpfKey.D: direction = 'R'; break;
                default: return false;
            }
            if (repeat) return true;
            bool ok = Current.Item.Code[progress] == direction;
            if (ok) progress++;
            if (!ok || progress == Current.Item.Code.Length)
            {
                watch.Stop();
                answered++;
                if (ok) { correct++; streak++; } else streak = 0;
                Feedback.Text = (ok ? $"答對！共用 {watch.Elapsed.TotalSeconds:F2} 秒。" :
                    $"第 {progress + 1} 下按錯了，應按 {Current.Item.Arrows[progress]}。") + "Enter 再試。";
                Feedback.SetResourceReference(TextBlock.ForegroundProperty, ok ? "Good" : "Warn");
                Start.Content = "再練一次";
            }
            Paint(!ok);
            return true;
        }

        void Paint(bool wrong = false)
        {
            Score.Text = $"答對 {correct} / {answered}　·　連對 {streak}　·　切換視窗會停止練習";
            Training.SetResourceReference(Border.BorderBrushProperty, watch.IsRunning ? "Hot" : "Panel");
            var arrows = Current.Item.Arrows;
            Tiles.Children.Clear();
            for (int i = 0; i < arrows.Length; i++)
            {
                bool hidden = Blind.IsChecked == true && i >= progress && !wrong;
                var arrow = new TextBlock { Text = hidden ? "?" : arrows[i].ToString(), FontSize = 21,
                    FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
                arrow.SetResourceReference(TextBlock.ForegroundProperty, i < progress ? "Good" : wrong && i == progress ? "Warn" : hidden ? "Dim" : "Ink");
                var tile = new Border { Width = 32, Height = 35, Margin = new Thickness(2, 0, 2, 0),
                    CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(1), Child = arrow };
                tile.SetResourceReference(Border.BackgroundProperty, "Card");
                tile.SetResourceReference(Border.BorderBrushProperty, i == progress && (watch.IsRunning || wrong) ? wrong ? "Warn" : "Hot" : "Card");
                Tiles.Children.Add(tile);
            }
        }
    }
}

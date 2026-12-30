using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;

namespace HD2Hotkeys
{
    /// <summary>查問題用的紀錄。只寫觸發了哪一格、認到什麼，不寫其他按鍵。太大就從頭開始。</summary>
    static class Log
    {
        static readonly object gate = new object();
        public static string File => Path.Combine(Settings.Dir, "紀錄.txt");
        public static void Write(string s)
        {
            try
            {
                lock (gate)
                {
                    Directory.CreateDirectory(Settings.Dir);
                    var f = new FileInfo(File);
                    if (f.Exists && f.Length > 300_000) System.IO.File.WriteAllText(File, "", Encoding.UTF8);
                    System.IO.File.AppendAllText(File, DateTime.Now.ToString("MM-dd HH:mm:ss.fff ") + s + Environment.NewLine, Encoding.UTF8);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    [DataContract]
    public sealed class CellSave
    {
        [DataMember] public string On;        // 觸發鍵
        [DataMember] public string Fixed;     // 固定戰備的名字；空的代表自動
    }

    [DataContract]
    public sealed class GameKeys
    {
        [DataMember] public int Menu = Key.LCtrl;
        [DataMember] public bool Hold = true;
        [DataMember] public int[] Dirs = { Key.W, Key.S, Key.A, Key.D };
        public bool Ok => Menu > 0 && Menu < 0x3000 && Dirs != null && Dirs.Length == 4 && Dirs.All(d => d > 0 && d < 0x3000) && Dirs.Distinct().Count() == 4 && !Dirs.Contains(Menu);
    }

    [DataContract]
    public sealed partial class Settings
    {
        public static string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HD2Hotkeys");
        static string Path_ => Path.Combine(Dir, "設定.json");

        [DataMember] public int Version = 1;
        [DataMember] public bool Ready;                       // 首次設定做完了
        [DataMember] public CellSave[] Cells;
        [DataMember] public bool FollowGame = true;           // 自動跟著遊戲的按鍵設定
        [DataMember] public GameKeys Keys = new GameKeys();   // 自己選的，或上次讀到的
        [DataMember] public int MenuDown = 50, MenuWait = 200, KeyDown = 50, KeyGap = 50;
        [DataMember] public bool CloseToTray = true;
        [DataMember] public bool TrayTold;
        [DataMember] public double HudScale;
        [DataMember] public Profile[] Profiles = Array.Empty<Profile>();
        [DataMember] public string[] Favorites = Array.Empty<string>();
        [DataMember] public bool QuickPause;
        public bool QuickEnabled(GameConfig config) => Ready && QuickPause && config?.Used.ContainsKey(Key.F10) != true;

        /// <summary>0 數字鍵盤、1 F1~F9、2 上排的 6 到 ]、3 F16~F24。順序是畫面上由左到右、由上到下。</summary>
        public static Combo[] Layout(int n)
        {
            if (n == 3) return Enumerable.Range(0x7F, 9).Select(v => new Combo(Key.Vk | v)).ToArray();
            if (n == 0) return new[] { 0x47, 0x48, 0x49, 0x4B, 0x4C, 0x4D, 0x4F, 0x50, 0x51 }.Select(k => new Combo(k)).ToArray();
            if (n == 1) return Enumerable.Range(0, 9).Select(i => new Combo(0x3B + i)).ToArray();
            return new[] { 0x07, 0x08, 0x09, 0x0A, 0x0B, 0x0C, 0x0D, 0x1A, 0x1B }.Select(k => new Combo(k)).ToArray();
        }

        internal static CellSave[] Fresh() => Layout(0).Select((c, i) => new CellSave
        { On = c.Save(), Fixed = i == 6 ? Data.Reinforce : i == 7 ? Data.Resupply : i == 8 ? Data.Sos : null }).ToArray();

        [OnDeserializing] void Init(StreamingContext c)
        { Keys = new GameKeys(); FollowGame = CloseToTray = true; MenuDown = KeyDown = KeyGap = 50; MenuWait = 200; Version = 1; }

        void Repair()
        {
            Favorites = (Favorites ?? Array.Empty<string>()).Where(n => Data.Find(n) != null).Distinct().ToArray();
            Profiles = (Profiles ?? Array.Empty<Profile>()).Where(p => p != null).ToArray();
            var f = Fresh();
            if (Cells == null || Cells.Length != 9) Cells = f;
            for (int i = 0; i < 9; i++)
            {
                if (Cells[i] == null) Cells[i] = f[i];
                if (Cells[i].Fixed != null && Data.Find(Cells[i].Fixed) == null) Cells[i].Fixed = null; // 名單改版後找不到的，改回自動
                if (i >= 6 && Cells[i].Fixed == null) Cells[i].Fixed = f[i].Fixed;                       // 最下面 3 格一定是固定的
            }
            if (Keys == null || !Keys.Ok) Keys = new GameKeys();
            MenuDown = Clamp(MenuDown, 20, 500); MenuWait = Clamp(MenuWait, 0, 1500); KeyDown = Clamp(KeyDown, 15, 300); KeyGap = Clamp(KeyGap, 15, 300);
        }

        public static int Clamp(int v, int a, int b) => Math.Max(a, Math.Min(b, v));

#if EYE
        // 自己用的版本只需要記住介面多大。不載入讀寫 JSON 的那一大套，開得快、也省記憶體。
        static string Size => Path.Combine(Dir, "介面大小.txt");
        public static Settings Load()
        {
            var s = new Settings { Cells = Fresh() };
            try { if (File.Exists(Size) && double.TryParse(File.ReadAllText(Size), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) && v >= .5 && v <= 2) s.HudScale = v; }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Log.Write("介面大小讀不到：" + e.Message); }
            return s;
        }
        public bool Save()
        {
            try { Directory.CreateDirectory(Dir); File.WriteAllText(Size, HudScale.ToString("R", System.Globalization.CultureInfo.InvariantCulture)); return true; }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Log.Write("介面大小存不起來：" + e.Message); return false; }
        }
#else
        /// <summary>讀設定。檔案壞了就用上一份備份，都壞了才從頭開始。</summary>
        public static Settings Load()
        {
            foreach (var p in new[] { Path_, Path_ + ".bak" })
                try
                {
                    if (!File.Exists(p)) continue;
                    using (var f = File.OpenRead(p))
                    {
                        var s = (Settings)new DataContractJsonSerializer(typeof(Settings)).ReadObject(f);
                        if (s == null) continue;
                        s.Repair();
                        return s;
                    }
                }
                catch (Exception e) { Log.Write("設定檔讀不到，改用備份：" + e.Message); }
            var n = new Settings();
            n.Repair();
            return n;
        }

        static readonly object gate = new object();
        public bool Save()
        {
            lock (gate) try
            {
                Directory.CreateDirectory(Dir);
                string tmp = Path_ + ".tmp";
                using (var f = File.Create(tmp))
                using (var w = JsonReaderWriterFactory.CreateJsonWriter(f, new UTF8Encoding(false), true, true))
                    new DataContractJsonSerializer(typeof(Settings)).WriteObject(w, this);
                if (File.Exists(Path_)) File.Replace(tmp, Path_, Path_ + ".bak"); // 寫到一半斷電，舊的也還在
                else File.Move(tmp, Path_);
                return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is SerializationException)
            { Log.Write("設定存不起來：" + e.Message); return false; }
        }

#endif

        public Plan ToPlan() => new Plan { Menu = Keys.Menu, Hold = Keys.Hold, Dirs = Keys.Dirs.ToArray(), MenuDown = MenuDown, MenuWait = MenuWait, KeyDown = KeyDown, KeyGap = KeyGap };
    }

    /// <summary>唯讀讀取遊戲自己的按鍵設定檔。</summary>
    public sealed class GameConfig
    {
        public string File;
        public DateTime Time;
        public GameKeys Keys;                     // 讀不懂選單鍵或方向鍵時是 null
        public bool AllDefault;                   // 檔案裡沒寫戰備選單的按鍵，代表用遊戲預設
        public readonly Dictionary<int, string> Used = new Dictionary<int, string>(); // 按鍵 → 在遊戲裡做什麼

        static readonly Dictionary<string, string> say = new Dictionary<string, string>
        {
            ["Avatar.Prone"] = "趴下", ["Avatar.Crouch"] = "蹲下", ["Avatar.SwitchAimMode"] = "切換瞄準模式", ["Avatar.CameraSwitchSide"] = "切換左右視角", ["Avatar.Use"] = "互動",
            ["Avatar.Melee"] = "近戰", ["Avatar.Sprint"] = "衝刺", ["Avatar.Dive"] = "飛撲", ["Avatar.JumpPack"] = "跳躍背包", ["Avatar.QuickStim"] = "打治療針", ["Avatar.Reload"] = "換彈",
            ["Avatar.ChangeEquipmentQuickGrenade"] = "丟手榴彈", ["Player.CommunicationSpot"] = "標記", ["Vehicle.Horn"] = "載具喇叭", ["Vehicle.Exit"] = "下車",
            ["Stratagem.Start"] = "打開戰備選單", ["Stratagem.Up"] = "戰備方向 上", ["Stratagem.Down"] = "戰備方向 下", ["Stratagem.Left"] = "戰備方向 左", ["Stratagem.Right"] = "戰備方向 右",
        };
        // 遊戲預設用到的鍵。設定檔只寫玩家改過的，所以沒寫到的用這張表提醒。
        static readonly Tuple<int, string, string>[] normal = Table(
            "W:前進: S:後退: A:往左: D:往右: C:蹲下:Avatar.Crouch Z:趴下:Avatar.Prone Space:翻越: Left_Shift:衝刺:Avatar.Sprint Left_Alt:飛撲:Avatar.Dive Tab:地圖: Left_Ctrl:打開戰備選單:Stratagem.Start "
            + "R:換彈:Avatar.Reload F:近戰:Avatar.Melee V:打治療針:Avatar.QuickStim G:丟手榴彈:Avatar.ChangeEquipmentQuickGrenade E:互動:Avatar.Use Q:標記:Player.CommunicationSpot B:表情動作: X:丟下物品: "
            + "1:主武器: 2:副武器: 3:支援武器: 4:手榴彈: 5:背包功能: Caps_Lock:語音: MouseButtonMiddle:切換瞄準模式:Avatar.SwitchAimMode MouseButton4:切換左右視角:Avatar.CameraSwitchSide Enter:聊天:");

        static Tuple<int, string, string>[] Table(string s) => s.Split(' ').Select(x => x.Split(':'))
            .Select(p => Tuple.Create(Key.FromGame(p[0].Replace('_', ' '), 0), p[1], p[2])).ToArray();

        public GameConfig() { foreach (var t in normal) if (!Used.ContainsKey(t.Item1)) Used[t.Item1] = t.Item2 + "（遊戲預設）"; }

        /// <summary>找所有 Steam 帳號的設定檔，用最近改過的那一份。</summary>
        public static string Find()
        {
            var roots = new List<string>();
            foreach (var hive in new[] { @"HKEY_CURRENT_USER\Software\Valve\Steam|SteamPath", @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam|InstallPath" })
                if (Microsoft.Win32.Registry.GetValue(hive.Split('|')[0], hive.Split('|')[1], null) is string r) roots.Add(r);
            roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam"));
            FileInfo best = null;
            // 現在登入的 Steam 帳號優先，才不會讀到同一台電腦上別人的按鍵
            string now = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam\ActiveProcess", "ActiveUser", 0) is int id && id != 0 ? ((uint)id).ToString() : null;
            foreach (var r in roots)
                try
                {
                    var u = Path.Combine(r, "userdata");
                    if (!Directory.Exists(u)) continue;
                    foreach (var d in Directory.GetDirectories(u))
                    {
                        var f = new FileInfo(Path.Combine(d, @"553850\remote\input_settings.config"));
                        if (f.Exists && Path.GetFileName(d) == now) return f.FullName;
                        if (f.Exists && (best == null || f.LastWriteTimeUtc > best.LastWriteTimeUtc)) best = f;
                    }
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException) { }
            return best?.FullName;
        }

        public static GameConfig Read(string path = null)
        {
            path = path ?? Find();
            if (path == null) return null;
            try
            {
                string t;
                using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var r = new StreamReader(f, Encoding.UTF8)) t = r.ReadToEnd();
                var c = Parse(t);
                if (c == null) { Log.Write("遊戲設定檔空白或格式不完整，保留上次的按鍵。"); return null; }
                c.File = path;
                c.Time = System.IO.File.GetLastWriteTimeUtc(path);
                return c;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Log.Write("遊戲按鍵設定讀不到：" + e.Message); return null; }
        }

        sealed class Entry { public string Action, Trigger, Device, Input; public int Layout, Code; }

        public static GameConfig Parse(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var c = new GameConfig();
            var all = new List<Entry>();
            string group = "", action = "";
            Entry cur = null;
            var open = new Stack<char>();
            foreach (var raw in text.Split('\n'))
            {
                var l = raw.Trim();
                if (l.StartsWith("//", StringComparison.Ordinal) || l.Length == 0) continue;
                var kv = Regex.Match(l, "^(?:\"([^\"]+)\"|([\\w.]+))\\s*=\\s*(.*)$");
                if (kv.Success)
                {
                    string k = kv.Groups[1].Value + kv.Groups[2].Value, v = kv.Groups[3].Value;
                    if (open.Count == 0 && v.StartsWith("{", StringComparison.Ordinal)) group = k;
                    else if (open.Count == 1 && v.StartsWith("[", StringComparison.Ordinal)) action = k;
                    else if (cur != null)
                    {
                        string s = v.Trim('"', ' ');
                        if (k == "trigger") cur.Trigger = s;
                        else if (k == "device_type") cur.Device = s;
                        else if (k == "input") cur.Input = s;
                        else if (k == "fixed_layout_id" && int.TryParse(s, out int id)) cur.Layout = id;
                    }
                    l = v;
                }
                if (l.StartsWith("\"", StringComparison.Ordinal)) continue;
                int comment = l.IndexOf("//", StringComparison.Ordinal);
                if (comment >= 0) l = l.Substring(0, comment);
                foreach (char ch in l)
                {
                    if (ch == '{' || ch == '[') { open.Push(ch); if (ch == '{' && open.Count == 3) cur = new Entry { Action = group + "." + action }; }
                    else if (ch == '}' || ch == ']')
                    {
                        if (open.Count == 0 || open.Pop() != (ch == '}' ? '{' : '[')) return null;
                        if (ch == '}' && open.Count == 2 && cur != null) { all.Add(cur); cur = null; }
                    }
                }
            }
            // 未寫出任何設定區塊、或遊戲還沒寫完的檔案，不能用預設鍵蓋掉上一份。
            if (group.Length == 0 || open.Count != 0) return null;
            var mine = all.Where(e => (e.Device == "Keyboard" || e.Device == "Mouse") && e.Input != null).ToList();
            foreach (var e in mine) e.Code = Key.FromGame(e.Input, e.Layout);
            var touched = new HashSet<string>(mine.Select(e => e.Action));
            foreach (var t in normal) if (touched.Contains(t.Item3)) c.Used.Remove(t.Item1);
            foreach (var t in normal) if (!touched.Contains(t.Item3) && !c.Used.ContainsKey(t.Item1)) c.Used[t.Item1] = t.Item2 + "（遊戲預設）";
            foreach (var e in mine.Where(e => e.Code != 0))
            {
                string n = say.TryGetValue(e.Action, out var zh) ? zh : e.Action;
                c.Used[e.Code] = c.Used.TryGetValue(e.Code, out var old) && !old.EndsWith("（遊戲預設）", StringComparison.Ordinal) && old != n ? old + "、" + n : n;
            }

            // 戰備選單的 5 個動作。沒寫到的用遊戲預設：按住左 Ctrl、WASD
            var k5 = new GameKeys();
            c.AllDefault = !touched.Any(a => a.StartsWith("Stratagem.", StringComparison.Ordinal));
            var start = mine.FirstOrDefault(e => e.Action == "Stratagem.Start" && e.Code != 0);
            bool bad = touched.Contains("Stratagem.Start") && (start == null || start.Trigger == "DoubleTap");
            if (start != null) { k5.Menu = start.Code; k5.Hold = start.Trigger == "Hold" || start.Trigger == "LongPress"; }
            string[] d = { "Up", "Down", "Left", "Right" };
            for (int i = 0; i < 4; i++)
            {
                var e = mine.FirstOrDefault(x => x.Action == "Stratagem." + d[i] && x.Code != 0);
                if (e != null) k5.Dirs[i] = e.Code;
                else if (touched.Contains("Stratagem." + d[i])) bad = true;
            }
            c.Keys = !bad && k5.Ok ? k5 : null;
            return c;
        }
    }
}

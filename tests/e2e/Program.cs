// 整套流程測試：開一個假的遊戲視窗（標題跟真的一樣），放真截圖，用 SendInput 模擬按鍵，記錄視窗真的收到什麼。
// 會搶畫面和鍵盤，約 1 分鐘。只在沒人用電腦時跑。用法：e2e.exe HD2Hotkeys.exe 選戰備截圖.png 任務畫面.png 暫存資料夾
// 模擬輸入不是實體裝置，不能代替真的鍵盤滑鼠。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using A11y = System.Windows.Automation;

class Fake : Form
{
    [StructLayout(LayoutKind.Sequential)] struct RID { public ushort page, usage; public uint flags; public IntPtr h; }
    [DllImport("user32")] static extern bool RegisterRawInputDevices(RID[] r, uint n, uint size);
    [DllImport("user32")] static extern uint GetRawInputData(IntPtr h, uint cmd, byte[] d, ref uint size, uint head);
    public readonly List<string> Raw = new List<string>(), Msg = new List<string>();
    public readonly List<long> At = new List<long>();
    public Image Pic;
    public Fake(string title, Rectangle r)
    {
        Text = title; FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.Manual; Bounds = r; DoubleBuffered = true; BackColor = Color.FromArgb(60, 66, 58); KeyPreview = true;
    }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (!Text.StartsWith("HELL")) return; // 原始輸入一個程式只能有一個視窗收
        RegisterRawInputDevices(new[] { new RID { page = 1, usage = 6, h = Handle }, new RID { page = 1, usage = 2, h = Handle } }, 2, (uint)Marshal.SizeOf(typeof(RID)));
    }
    protected override void OnPaint(PaintEventArgs e) { base.OnPaint(e); if (Pic != null) { e.Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic; e.Graphics.DrawImage(Pic, ClientRectangle); } }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0xFF)
        {
            uint n = 0; GetRawInputData(m.LParam, 0x10000003, null, ref n, 24);
            var b = new byte[n]; GetRawInputData(m.LParam, 0x10000003, b, ref n, 24);
            if (BitConverter.ToUInt32(b, 0) == 1)
            {
                int scan = BitConverter.ToUInt16(b, 24), fl = BitConverter.ToUInt16(b, 26), vk = BitConverter.ToUInt16(b, 30);
                lock (Raw) { Raw.Add((scan | ((fl & 2) != 0 ? 0x100 : 0) | (scan == 0 || vk >= 0x7C && vk <= 0x87 ? 0x1000 | vk : 0)).ToString("X") + ((fl & 1) != 0 ? "^" : "v")); At.Add(Stopwatch.GetTimestamp()); }
            }
            else { int f = BitConverter.ToUInt16(b, 28); for (int i = 2; i < 10; i++) if ((f & (1 << i)) != 0) lock (Raw) { Raw.Add("M" + (i / 2 + 1) + (i % 2 == 0 ? "v" : "^")); At.Add(Stopwatch.GetTimestamp()); } }
        }
        else if (m.Msg == 0x100 || m.Msg == 0x104 || m.Msg == 0x101 || m.Msg == 0x105)
        {
            long l = m.LParam.ToInt64();
            lock (Raw) Msg.Add(((l >> 16) & 0xFF | ((l >> 24 & 1) << 8)).ToString("X") + ((m.Msg & 1) == 0 ? "v" : "^"));
        }
        base.WndProc(ref m);
    }
}

static class E
{
    [StructLayout(LayoutKind.Sequential)] struct KB { public ushort vk, sc; public uint fl, t; public IntPtr x; public long pad; }
    [StructLayout(LayoutKind.Sequential)] struct IN { public uint type; public KB k; }
    [StructLayout(LayoutKind.Sequential)] struct MI { public int x, y; public uint data, fl, t; public IntPtr e; }
    [StructLayout(LayoutKind.Sequential)] struct INM { public uint type; public MI m; }
    [DllImport("user32")] static extern uint SendInput(uint n, IN[] a, int cb);
    [DllImport("user32")] static extern uint SendInput(uint n, INM[] a, int cb);
    [DllImport("user32")] static extern short GetAsyncKeyState(int vk);
    [DllImport("user32")] static extern short GetKeyState(int vk);
    [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32")] static extern bool SetProcessDpiAwarenessContext(IntPtr v);
    [DllImport("user32")] static extern uint MapVirtualKey(uint c, uint t);

    static void Sc(int code, bool up)
    {
        var i = new IN { type = 1 };
        if ((code & 0x1000) != 0) i.k.vk = (ushort)(code & 0xFF); else { i.k.sc = (ushort)(code & 0xFF); i.k.fl = 8u | ((code & 0x100) != 0 ? 1u : 0); }
        if (up) i.k.fl |= 2;
        SendInput(1, new[] { i }, Marshal.SizeOf(typeof(IN)));
    }
    static void Tap(int code, int ms = 30) { Sc(code, false); Thread.Sleep(ms); Sc(code, true); }
    static void Btn(int b, bool up) => SendInput(1, new[] { new INM { type = 0, m = new MI { fl = b == 3 ? (up ? 0x40u : 0x20u) : up ? 0x100u : 0x80u, data = b == 4 ? 1u : b == 5 ? 2u : 0 } } }, Marshal.SizeOf(typeof(INM)));

    static Fake f, other;
    static string exe, dir, data;
    static int pass, fail;
    static Process app;
    static readonly List<double> lat = new List<double>();
    static void Ok(bool ok, string what) { if (ok) pass++; else fail++; Console.WriteLine((ok ? "過　" : "★沒過 ") + what); }
    static void UI(Action a) => f.Invoke(a);
    static void Clear() { lock (f.Raw) { f.Raw.Clear(); f.Msg.Clear(); f.At.Clear(); } }
    static string Raw() { lock (f.Raw) return string.Join(" ", f.Raw); }
    static void Focus(Form w) { UI(() => { w.Activate(); SetForegroundWindow(w.Handle); }); Thread.Sleep(250); }

    static readonly string[] cells = { "軌道雷射:RDURD", "雷射大炮:DLDUL", ":", "傳送背包:DLRDLR", "炮手FRV:LDRDRDU", ":", "增援:UDRLU", "重新補給:DDUR", "SOS信標:UDRU" };

    /// <summary>寫設定檔。on：9 格的觸發鍵（輔助鍵:按鍵）。</summary>
    static void Setup(string[] on, int menu, bool hold, int[] dirs, int menuWait = 200, int key = 50, bool quick = false)
    {
        Directory.CreateDirectory(data);
        string c = string.Join(",", on.Select((o, i) => $"{{\"On\":\"{o}\",\"Fixed\":{(i == 6 ? "\"增援\"" : i == 7 ? "\"重新補給\"" : i == 8 ? "\"SOS信標\"" : "null")}}}"));
        string pause = quick ? "\"QuickPause\":true," : "";
        File.WriteAllText(Path.Combine(data, "設定.json"), $"{{{pause}\"Version\":1,\"Ready\":true,\"Cells\":[{c}],\"FollowGame\":false,\"Keys\":{{\"Menu\":{menu},\"Hold\":{(hold ? "true" : "false")},\"Dirs\":[{string.Join(",", dirs)}]}},\"MenuDown\":50,\"MenuWait\":{menuWait},\"KeyDown\":{key},\"KeyGap\":{key},\"CloseToTray\":true,\"TrayTold\":true,\"HudScale\":0}}", new UTF8Encoding(false));
    }
    static string Log => Path.Combine(data, "紀錄.txt");
    static string LogText() { using (var s = new FileStream(Log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) using (var r = new StreamReader(s)) return r.ReadToEnd(); }
    static void Run(bool visible = false)
    {
        string mode = visible ? "" : "--tray ";
        app = Process.Start(new ProcessStartInfo(exe, $"{mode}--data \"{data}\"") { UseShellExecute = false });
        Thread.Sleep(1800);
    }
    static void Quit() { Process.Start(new ProcessStartInfo(exe, $"--quit --data \"{data}\"") { UseShellExecute = false }).WaitForExit(10000); app.WaitForExit(5000); }

    static string Want(string code, int menu, bool hold, int[] dirs)
    {
        string H(int k) => k.ToString("X");
        var s = new List<string> { H(menu) + "v" };
        if (!hold) s.Add(H(menu) + "^");
        foreach (char c in code) { s.Add(H(dirs["UDLR".IndexOf(c)]) + "v"); s.Add(H(dirs["UDLR".IndexOf(c)]) + "^"); }
        if (hold) s.Add(H(menu) + "^");
        return string.Join(" ", s);
    }

    /// <summary>觸發一次，等它送完，回傳遊戲視窗收到的原始輸入。</summary>
    static string Fire(Action press, int codeLen, int wait = 250, int step = 100)
    {
        Clear();
        long t = Stopwatch.GetTimestamp();
        press();
        Thread.Sleep(wait + codeLen * step + 150);
        lock (f.Raw) if (f.At.Count > 0) lat.Add((f.At[0] - t) * 1000.0 / Stopwatch.Frequency);
        return Raw();
    }

    static readonly int[] arrows = { 0x148, 0x150, 0x14B, 0x14D }, wasd = { 0x11, 0x1F, 0x1E, 0x20 }, numpad = { 0x47, 0x48, 0x49, 0x4B, 0x4C, 0x4D, 0x4F, 0x50, 0x51 };
    static bool AllUp() => !new[] { 0x25, 0x26, 0x27, 0x28, 'Q', 'W', 'A', 'S', 'D', 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0x62, 0x64, 0x66, 0x68 }.Any(v => (GetAsyncKeyState(v) & 0x8000) != 0);

    static void Tests(string card, string mission)
    {
        Image im = Image.FromFile(card), mi = Image.FromFile(mission);
        // 前兩個戰備對調的同一張圖。程式看到跟上次一樣的 4 個不會再放一次，所以每一輪要換不同的
        var im2 = new Bitmap(im.Width, im.Height);
        using (var g = Graphics.FromImage(im2))
        {
            Rectangle a = new Rectangle(78, 1119, 98, 98), b = new Rectangle(192, 1119, 98, 98);
            g.DrawImage(im, new Rectangle(0, 0, im.Width, im.Height)); g.DrawImage(im, a, b, GraphicsUnit.Pixel); g.DrawImage(im, b, a, GraphicsUnit.Pixel);
        }
        const int limit = 1000;
        var on = numpad.Select(k => "0:" + k.ToString("X")).ToArray();
        // 按下時尚未監聽，切回遊戲後第一個重複訊號仍須放行，放開再按才可觸發。
        void ReturnHeld(int code, string name)
        {
            Focus(other);
            Sc(code, false); Thread.Sleep(90);
            Focus(f); Clear();
            Sc(code, false); Thread.Sleep(50); Sc(code, true); Thread.Sleep(350);
            string got = Raw();
            Ok(got == $"{code:X}v {code:X}^" && AllUp(), "從另一視窗按住 " + name + " 切回，重複訊號不觸發　" + got);
        }
        Setup(on, 0x10, false, arrows);
        Run();
        // 1. 認圖換格
        UI(() => { f.Pic = mi; f.Invalidate(); });
        Focus(f);
        Thread.Sleep(3500);
        for (int round = 0; round < 3; round++)
        {
            int had = LogText().Split('\n').Count(l => l.Contains("選戰備畫面："));
            var w = Stopwatch.StartNew();
            UI(() => { f.Pic = round == 1 ? im2 : im; f.Refresh(); });
            while (LogText().Split('\n').Count(l => l.Contains("選戰備畫面：")) == had && w.ElapsedMilliseconds < 5000) Thread.Sleep(10);
            long elapsed = w.ElapsedMilliseconds;
            var written = LogText().Split('\n').Where(l=>l.Contains("選戰備畫面：")).Skip(had).FirstOrDefault();
            int[] order = round == 1 ? new[]{1,0,3,4} : new[]{0,1,3,4};
            int[] positions = { 7,8,4,5 };
            bool correctSlots = written != null && order.Select((index,i) =>
                written.Contains("數字鍵盤 "+positions[i]+"="+cells[index].Split(':')[0])).All(ok=>ok);
            Ok(correctSlots && elapsed <= limit, $"第 {round+1} 輪四格送鍵設定核對 {correctSlots}，換好 {elapsed} 毫秒（上限 {limit}）");
            UI(() => { f.Pic = mi; f.Refresh(); });
            Thread.Sleep(round < 2 ? 5600 : 1000);
        }
        Console.WriteLine("　　" + LogText().Split('\n').Last(l => l.Contains("選戰備畫面：")).Trim());
        // 2. 每一格都叫一次
        string mine = "";
        foreach (int i in new[] { 0, 1, 3, 4, 6, 7, 8 })
        {
            string code = cells[i].Split(':')[1], got = Fire(() => Tap(numpad[i]), code.Length);
            Ok(got == Want(code, 0x10, false, arrows), $"第 {i + 1} 格 {cells[i]}" + (got == Want(code, 0x10, false, arrows) ? "" : "　收到 " + got));
            mine += " " + got;
        }
        Ok(!mine.Split(' ', 'v', '^').Any(x => numpad.Any(n => x == n.ToString("X"))) && !f.Msg.Any(m => numpad.Any(n => m.StartsWith(n.ToString("X") + "v"))), "觸發鍵本身沒有漏給遊戲（視窗訊息和原始輸入都看）");
        // 3. NumLock 另一種狀態、按住 Shift、沒有掃描碼的裝置、按著不放
        Tap(0x145); Thread.Sleep(100);
        string s1 = Fire(() => Tap(0x4F), 5);
        Ok(s1 == Want("UDRLU", 0x10, false, arrows), "NumLock 切到另一種狀態，1 一樣叫增援" + "　NumLock=" + (GetKeyState(0x90) & 1));
        Tap(0x145); Thread.Sleep(100);
        foreach (int lockTimes in new[] { 0, 1 })
        {
            if (lockTimes == 1) { Tap(0x145); Thread.Sleep(80); }
            Sc(0x2A, false); Thread.Sleep(40);
            s1 = Fire(() => Tap(0x50), 4);
            Ok(s1 == Want("DDUR", 0x10, false, arrows), "按住 Shift 衝刺時按 2，叫重新補給，Shift 沒有中斷" + (s1 == Want("DDUR", 0x10, false, arrows) ? "" : "　收到 " + s1));
            Sc(0x2A, true); Thread.Sleep(60);
            if (lockTimes == 1) { Tap(0x145); Thread.Sleep(80); }
        }
        s1 = Fire(() => Tap(0x1000 | 0x61), 5);
        Ok(s1 == Want("UDRLU", 0x10, false, arrows), "只送鍵碼、沒有掃描碼的裝置（數字鍵盤 1）");
        s1 = Fire(() => { for (int i = 0; i < 20; i++) { Sc(0x4F, false); Thread.Sleep(30); } Sc(0x4F, true); }, 5);
        Ok(s1 == Want("UDRLU", 0x10, false, arrows), "按著不放只叫一次");
        s1 = Fire(() => { Tap(0x4F); Thread.Sleep(100); Tap(0x50); }, 5);
        Ok(s1 == Want("UDRLU", 0x10, false, arrows), "送到一半又按別格：忽略，不會混在一起");
        s1 = Fire(() => { Tap(0x4F); Thread.Sleep(300); Tap(0x148); }, 5);
        Ok(s1 == Want("UDRLU", 0x10, false, arrows), "送到一半手按到方向鍵：不會打亂指令");
        // 4. 切換視窗
        Clear();
        Tap(0x4F); Thread.Sleep(330);
        Focus(other); Thread.Sleep(900);
        Ok(AllUp() && Raw().Split(' ').Length < 12, "送到一半切走視窗：停止，而且沒有卡住的鍵");
        lock (other.Raw) { other.Raw.Clear(); other.Msg.Clear(); }
        foreach (int k in numpad) Tap(k, 10);
        Thread.Sleep(200);
        lock (other.Raw) Ok(other.Msg.Count == 18, $"遊戲不在最前面時，9 顆鍵照常打字（收到 {other.Msg.Count}/18 個按下和放開）");
        Focus(f);
        s1 = Fire(() => Tap(0x4F), 5);
        Ok(s1 == Want("UDRLU", 0x10, false, arrows), "切回來馬上能用");
        // 5. 延遲
        lat.Clear();
        int correct = 0;
        for (int i = 0; i < 25; i++) if (Fire(() => Tap(0x50, 15), 4) == Want("DDUR", 0x10, false, arrows)) correct++;
        Ok(correct == 25 && lat.Count == 25, $"連續 25 次測量每次都須完整收到補給鍵序，收到 {correct} 次");
        lat.Sort();
        Console.WriteLine($"　　按下到遊戲視窗收到第一鍵：{lat.Count} 次，中間值 {lat[lat.Count / 2]:F2}，95% 在 {lat[(int)(lat.Count * 0.95)]:F2}，最慢 {lat.Last():F2} 毫秒（含測試視窗自己收訊息的時間）");
        Ok(lat.Count == 25 && lat[(int)(lat.Count * 0.95)] <= 10, "95% 在 10 毫秒內");
        app.Refresh();
        Console.WriteLine($"　　記憶體：工作集 {app.WorkingSet64 / 1048576} MB，私有 {app.PrivateMemorySize64 / 1048576} MB；備援 " + string.Join("、", Process.GetProcessesByName("HD2Hotkeys").Where(p => p.Id != app.Id).Select(p => p.WorkingSet64 / 1048576 + " MB")));
        Quit();
        Ok(Process.GetProcessesByName("HD2Hotkeys").Length == 0, "關掉後，程式和備援都結束");

        // 6. 按住 Ctrl + WASD、各種觸發鍵
        int[] keys = { 0x1000 | 0x7D, 0x1000 | 0x87, 0x3B, 0x47, 0x2003, 0x2004, 0x2005, 0x50, 0x3A };
        Setup(new[] { "0:107D", "0:1087", "0:3B", "1:47", "2:4B", "4:4D", "0:2003", "0:2004", "0:2005" }, 0x1D, true, wasd);
        Run();
        Focus(f);
        UI(() => { f.Pic = im; f.Refresh(); }); Thread.Sleep(2500); UI(() => { f.Pic = mi; f.Refresh(); }); Thread.Sleep(600);
        string W5(string c) => Want(c, 0x1D, true, wasd);
        string NoMouse(string x) => string.Join(" ", x.Split(' ').Where(y => !y.StartsWith("M"))); // 滑鼠的原始訊號擋不住，另外報告
        s1 = Fire(() => Tap(0x107D), 5); Ok(s1 == W5("RDURD"), "F14 觸發，按住 Ctrl + WASD 模式" + (s1 == W5("RDURD") ? "" : "　收到 " + s1));
        s1 = Fire(() => Tap(0x1087), 5); Ok(s1 == W5("DLDUL"), "F24 觸發");
        s1 = Fire(() => { Btn(3, false); Thread.Sleep(30); Btn(3, true); }, 5); Ok(NoMouse(s1) == W5("UDRLU"), "滑鼠中鍵觸發　原始訊號有沒有漏給遊戲：" + (s1.Contains("M") ? "有" : "沒有"));
        s1 = Fire(() => { Btn(4, false); Thread.Sleep(30); Btn(4, true); }, 4); Ok(NoMouse(s1) == W5("DDUR"), "滑鼠側鍵 1 觸發　原始訊號有沒有漏給遊戲：" + (s1.Contains("M") ? "有" : "沒有"));
        s1 = Fire(() => { Btn(5, false); Thread.Sleep(30); Btn(5, true); }, 4); Ok(NoMouse(s1) == W5("UDRU"), "滑鼠側鍵 2 觸發　原始訊號有沒有漏給遊戲：" + (s1.Contains("M") ? "有" : "沒有"));
        // Ctrl 同時是選單鍵又是輔助鍵：要先放開再按，送完手還按著就按回去
        Sc(0x1D, false); Thread.Sleep(50);
        s1 = Fire(() => Tap(0x47), 6);
        Ok(s1 == "1D^ " + W5("DLRDLR") + " 1Dv", "Ctrl + 數字鍵盤 7，而且 Ctrl 就是選單鍵" + "　" + s1);
        Sc(0x1D, true); Thread.Sleep(80);
        // 邊走邊叫
        Sc(0x11, false); Thread.Sleep(50);
        s1 = Fire(() => Tap(0x107D), 5);
        Ok(s1 == "11^ " + W5("RDURD") + " 11v", "按著 W 往前走時叫，送完 W 會按回去　" + s1);
        Sc(0x11, true); Thread.Sleep(80);
        Clear();
        Sc(0x11, false); Thread.Sleep(50); Tap(0x107D); Thread.Sleep(200); Sc(0x11, true); Thread.Sleep(900);
        Ok(AllUp(), "叫到一半放開 W：沒有卡住");
        // 7. 送到一半被強制關掉
        Tap(0x107D); Thread.Sleep(150);
        bool was = (GetAsyncKeyState(0xA2) & 0x8000) != 0;
        app.Kill(); app.WaitForExit();
        Thread.Sleep(400);
        Ok(was && AllUp(), "按住 Ctrl 的時候被強制關掉：備援把 Ctrl 放開了（關掉前 Ctrl " + (was ? "按著" : "沒按著") + "）");
        Thread.Sleep(300);
        Ok(Process.GetProcessesByName("HD2Hotkeys").Length == 0, "備援做完自己結束");
        // 8. 遊戲的方向鍵剛好就是觸發鍵，而且按著不放到送完
        Setup(on, 0x10, false, new[] { 0x48, 0x50, 0x4B, 0x4D });
        Run(); Focus(f);
        Sc(0x50, false); Thread.Sleep(1300); Sc(0x50, true); Thread.Sleep(200);
        Ok(LogText().Contains("重新補給 DDUR　送完") && AllUp(), "觸發鍵同時是方向鍵，按著不放到送完再放：沒有卡住");
        Quit();
        // 9. 斷電弄壞設定檔（整個檔案都是 0），備份還在
        string js = Path.Combine(data, "設定.json");
        Setup(new[] { "0:3B", "0:3C", "0:3D", "0:3E", "0:3F", "0:40", "0:41", "0:42", "0:43" }, 0x10, false, arrows);
        File.Copy(js, js + ".bak", true); File.WriteAllBytes(js, new byte[900]);
        Run();
        bool alive = !app.HasExited;
        Focus(f);
        ReturnHeld(0x41, "F7");
        s1 = Fire(() => Tap(0x41), 5);
        Ok(alive && s1 == Want("UDRLU", 0x10, false, arrows), "設定檔壞掉：照樣打得開，而且用回備份的按鍵（F7 叫增援）");
        Quit();

        Setup(on, 0x10, false, arrows, quick: true);
        Run(); Focus(f);
        ReturnHeld(0x44, "F10");
        ReturnHeld(0x4F, "數字鍵盤 1");
        Tap(0x145); Thread.Sleep(80);
        ReturnHeld(0x4F, "切換 NumLock 後的數字鍵盤 1");
        Tap(0x145); Thread.Sleep(80);
        Ok(Fire(() => Tap(0x4F), 5) == Want("UDRLU", 0x10, false, arrows), "切回來放開按鍵後可重新叫增援");
        Clear();
        Sc(0x44, false); Sc(0x44, false); Sc(0x44, true);
        Thread.Sleep(120); Tap(0x4F); Thread.Sleep(500);
        Ok(Raw() == "4Fv 4F^" && AllUp(), "F10 按住只暫停一次，原本快捷鍵回到遊戲");
        Focus(other); Tap(0x44); Focus(f);
        Clear(); Tap(0x4F); Thread.Sleep(250);
        Ok(Raw() == "4Fv 4F^", "其他視窗的 F10 不會恢復遊戲快捷鍵");
        Clear(); Sc(0x4F, false); Tap(0x44); Sc(0x4F, false); Sc(0x4F, true); Thread.Sleep(500);
        Ok(Raw().StartsWith("4Fv") && Raw().EndsWith("4F^") && !Raw().Contains("10v") && AllUp(),
           "暫停時按住 1，恢復後的重複訊號不誤叫增援，也不吃掉放開");
        Clear(); Sc(0x2A, false); Sc(0x44, false); Sc(0x2A, true); Sc(0x44, false); Sc(0x44, true); Thread.Sleep(150);
        Ok(Raw().Contains("44v") && Raw().Contains("44^") && AllUp(), "先放 Shift 再放 F10，不把重複訊號誤當暫停");
        Ok(Fire(() => Tap(0x4F), 5) == Want("UDRLU", 0x10, false, arrows), "回遊戲再按 F10 恢復");
        Clear(); Tap(0x4F); Thread.Sleep(100); Tap(0x44); Thread.Sleep(450);
        Ok(AllUp() && !Raw().Contains("148v"), "輸入中暫停會中止剩餘方向，並放開按鍵");
        Quit();
        var used = (string[])on.Clone(); used[6] = "0:44";
        Setup(used, 0x10, false, arrows, quick: true);
        Run(); Focus(f);
        Ok(Fire(() => Tap(0x44), 5) == Want("UDRLU", 0x10, false, arrows), "F10 撞鍵時保留原本增援");
        Quit();
    }

    // 與一般回歸分開執行。固定假視窗，CPU 只計入快捷鍵程式，排除換圖和測試工具本身。
    static void Measure(string[] args)
    {
        Setup(numpad.Select(k => "0:" + k.ToString("X")).ToArray(), 0x10, false, arrows);
        using (var card = Image.FromFile(args[1]))
        using (var scene = Image.FromFile(args[2]))
        {
            Bitmap Overlay(string file)
            {
                var copy = new Bitmap(scene);
                using (var g = Graphics.FromImage(copy))
                using (var hud = Image.FromFile(file)) g.DrawImageUnscaled(hud, 56, 43);
                return copy;
            }
            using (var open = Overlay(args[5]))
            using (var changed = Overlay(args[6]))
            {
                void Show(Image im) => UI(() => { f.Pic = im; f.Refresh(); });
                Show(scene);
                Run(visible:true);
                try
                {
                    // 等到快捷鍵主畫面確實出現，再讓假遊戲取得焦點。兩個版本皆先完成相同的暖機。
                    var startup = Stopwatch.StartNew();
                    while (app.MainWindowHandle==IntPtr.Zero && startup.ElapsedMilliseconds<10000)
                    {
                        if (app.HasExited) throw new InvalidOperationException("快捷鍵程序提前結束");
                        Thread.Sleep(100); app.Refresh();
                    }
                    if (app.MainWindowHandle==IntPtr.Zero) throw new InvalidOperationException("主畫面尚未出現");
                    var game = IntPtr.Zero;
                    UI(()=>game=f.Handle);
                    for (int attempt=0; attempt<4; attempt++)
                    {
                        Focus(f);
                        Thread.Sleep(250);
                        if (GetForegroundWindow()==game) break;
                    }
                    if (GetForegroundWindow()!=game)
                    {
                        GetWindowThreadProcessId(GetForegroundWindow(),out uint pid);
                        throw new InvalidOperationException($"假遊戲視窗未取得前景，前景程序 {pid}，面板程序 {app.Id}");
                    }
                    Thread.Sleep(1800);
                    Show(card);
                    var firstCard=Stopwatch.StartNew();
                    while(firstCard.ElapsedMilliseconds<5000 && !LogText().Contains("選戰備畫面：")) Thread.Sleep(20);
                    Console.WriteLine("APP_LOG 測試在 " + DateTime.Now.AddMilliseconds(-firstCard.ElapsedMilliseconds).ToString("HH:mm:ss.fff") + " 放出選戰備畫面\n" + string.Join("\n", LogText().Split('\n').Select(l => "APP_LOG " + l.Trim())));
                    Console.WriteLine($"APP_START front={GetForegroundWindow()==game} card_ms={firstCard.ElapsedMilliseconds}");
                    if (GetForegroundWindow()!=game || !LogText().Contains("選戰備畫面："))
                        throw new InvalidOperationException("未確認前景偵測 " + LogText());
                    Thread.Sleep(600);
                    void Sample(string name, Image first, Image next)
                    {
                        Show(first);
                        Thread.Sleep(1800);
                        app.Refresh();
                        var start = Cycles();
                        var watch = Stopwatch.StartNew();
                        long peak = 0;
                        for (int i = 0; i < 10; i++)
                        {
                            if (next != null) Show((i & 1) == 0 ? next : first);
                            Thread.Sleep(640);
                            UI(() => { if (GetForegroundWindow() != f.Handle) throw new InvalidOperationException("前景視窗已改變"); });
                            app.Refresh();
                            peak = Math.Max(peak, app.WorkingSet64);
                        }
                        double cpu = (Cycles() - start) / watch.Elapsed.TotalSeconds;
                        Console.WriteLine($"APP {name} cpu_ms/s={cpu:F2} peak_sample_MiB={peak/1048576.0:F1} private_MiB={app.PrivateMemorySize64/1048576.0:F1}");
                    }
                    // 量測以外才讀取快捷鍵自己的無障礙資訊，確認看見的確實是這一格的狀態與時間。
                    void Verify(string item, string phase, int min, int max)
                    {
                        app.Refresh();
                        var window = A11y.AutomationElement.FromHandle(app.MainWindowHandle);
                        var nodes = window.FindAll(A11y.TreeScope.Descendants,
                            new A11y.PropertyCondition(A11y.AutomationElement.ControlTypeProperty, A11y.ControlType.Button));
                        var labels = nodes.Cast<A11y.AutomationElement>().Select(e=>e.Current.Name).Where(s=>s.Contains(item)).ToArray();
                        Console.WriteLine("APP_VERIFY " + item + " " + string.Join(" / ",labels));
                        bool valid = labels.Any(s=>{
                            if (!s.Contains(phase)) return false;
                            if (min<0) return s.EndsWith(phase,StringComparison.Ordinal);
                            var t = s.Split(' ').Last().Split(':');
                            return t.Length==2 && int.TryParse(t[0],out int m) && int.TryParse(t[1],out int sec)
                                && m*60+sec>=min && m*60+sec<=max;
                        });
                        Ok(valid, "前景測試畫面與格子一致 " + item + " " + phase);
                    }
                    Sample("mission", scene, null);
                    Sample("menu", open, null);
                    Verify("傳送背包","冷卻中",274,288);
                    Verify("重新補給","已就緒",-1,-1);
                    // 收起選單，讓原本的就緒訊號停止刷新。送指令後不投擲，也不顯示任何冷卻畫面。
                    Show(scene);
                    Thread.Sleep(900);
                    Ok(Fire(()=>Tap(0x50,15),4)==Want("DDUR",0x10,false,arrows),"未投擲時補給指令完整送達");
                    Verify("重新補給","已就緒",-1,-1);
                    Thread.Sleep(1250);
                    Verify("重新補給","已就緒",-1,-1);
                    Sample("switch", open, changed);
                    Show(changed);
                    Thread.Sleep(2100);
                    Verify("重新補給","冷卻中",5,16);
                    lat.Clear();
                    int complete=0;
                    for (int i=0;i<25;i++) if (Fire(()=>Tap(0x50,15),4)==Want("DDUR",0x10,false,arrows)) complete++;
                    lat.Sort();
                    double p95=lat.Count==25 ? lat[23] : double.PositiveInfinity;
                    Ok(complete==25 && p95<=10, $"APP_KEYS complete={complete}/25 p95_ms={p95:F2}");
                }
                finally
                {
                    Quit();
                    UI(() => { f.Pic = null; f.Refresh(); });
                    if (!app.HasExited) throw new InvalidOperationException("上一次量測的程式未關閉");
                    app.Dispose();
                    app = null;
                }
            }
        }
    }

    // Windows 的處理器時間一格是 15.6 毫秒，用量很小時看不出差別。改數處理器週期，再換算成毫秒。
    [DllImport("kernel32")] static extern bool QueryProcessCycleTime(IntPtr process, out ulong cycles);
    [DllImport("kernel32")] static extern bool QueryThreadCycleTime(IntPtr thread, out ulong cycles);
    static double perMs;
    static double Cycles()
    {
        if (perMs == 0)
        {
            QueryThreadCycleTime(new IntPtr(-2), out ulong a);
            var w = Stopwatch.StartNew();
            while (w.ElapsedMilliseconds < 200) { }
            QueryThreadCycleTime(new IntPtr(-2), out ulong b);
            perMs = (b-a)/w.Elapsed.TotalMilliseconds;
        }
        QueryProcessCycleTime(app.Handle, out ulong n);
        return n/perMs;
    }

    static void Compare(string[] args)
    {
        // 兩版沿用同一個假遊戲視窗與訊息迴圈。兩個產品程序分開啟動，資料也隔離。
        string folder = data;
        for (int i=0;i<2;i++)
        {
            exe = Path.GetFullPath(i==0 ? args[0] : args[7]);
            data = Path.Combine(folder,i==0 ? "base" : "current");
            Console.WriteLine("BINARY " + FileVersionInfo.GetVersionInfo(exe).ProductVersion);
            Clear();
            Measure(args);
        }
    }

    [STAThread]
    static int Main(string[] a)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        SetProcessDpiAwarenessContext(new IntPtr(-4));
        exe = Path.GetFullPath(a[0]); dir = Path.GetFullPath(a[3]); data = Path.Combine(dir, "data-" + DateTime.Now.ToString("HHmmss"));
        bool measure = a.Length == 8 && a[4] == "--perf";
        if (measure && Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true")
            throw new InvalidOperationException("限遠端測試桌面");
        var scr = !measure && a.Length > 4 ? Screen.AllScreens[int.Parse(a[4])] : Screen.PrimaryScreen;
        var b = scr.Bounds;
        if (!measure && a.Length > 5) { var p = a[5].Split('x'); b = new Rectangle(b.X + 60, b.Y + 40, int.Parse(p[0]), int.Parse(p[1])); }
        Console.WriteLine($"假遊戲視窗 {b.Width}×{b.Height} 在 {b.X},{b.Y}");
        f = new Fake("HELLDIVERS™ 2", b);
        other = new Fake("別的視窗", new Rectangle(b.X + 100, b.Y + 100, 500, 300));
        f.Load += (o, e) =>
        {
            other.Show(); other.SendToBack();
            var t = new Thread(() => { try { if (measure) Compare(a); else Tests(a[1], a[2]); } catch (Exception x) { fail++; Console.WriteLine("★ 測試中斷 " + x); try { app?.Kill(); } catch { } } finally { UI(() => f.Close()); } }) { IsBackground = true };
            t.Start();
        };
        Application.Run(f);
        Console.WriteLine($"通過 {pass}，沒過 {fail}");
        return fail;
    }
}

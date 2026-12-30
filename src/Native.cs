using System;
using System.Runtime.InteropServices;
using System.Text;

namespace HD2Hotkeys
{
    /// <summary>Windows 內建功能的宣告。只用公開的按鍵、視窗、截圖功能，沒有任何一個會打開或讀寫遊戲程式。</summary>
    static class Native
    {
        public static readonly IntPtr Tag = new IntPtr(0x48443248); // 蓋在自己送的按鍵上，才不會自己觸發自己

        [StructLayout(LayoutKind.Sequential)] public struct KBD { public uint vk, scan, flags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Sequential)] public struct MSL { public int x, y; public uint data, flags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Sequential)] public struct KEYBD { public ushort vk, scan; public uint flags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Sequential)] public struct MOUSE { public int x, y; public uint data, flags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Explicit)] public struct UNION { [FieldOffset(0)] public MOUSE m; [FieldOffset(0)] public KEYBD k; }
        [StructLayout(LayoutKind.Sequential)] public struct INPUT { public uint type; public UNION u; }
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int l, t, r, b; }
        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int x, y; }
        [StructLayout(LayoutKind.Sequential)] public struct MSG { public IntPtr h; public uint m; public IntPtr w, l; public uint t; public POINT p; }
        [StructLayout(LayoutKind.Sequential)]
        public struct BMI { public int size, w, h; public short planes, bits; public int comp, img, xp, yp, used, imp; }

        public delegate IntPtr HookProc(int n, IntPtr w, IntPtr l);
        public delegate void EventProc(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint tid, uint time);

        [DllImport("user32", SetLastError = true)] public static extern IntPtr SetWindowsHookEx(int id, HookProc p, IntPtr mod, uint tid);
        [DllImport("user32")] public static extern bool UnhookWindowsHookEx(IntPtr h);
        [DllImport("user32")] public static extern IntPtr CallNextHookEx(IntPtr h, int n, IntPtr w, IntPtr l);
        [DllImport("user32", SetLastError = true)] public static extern uint SendInput(uint n, ref INPUT a, int size);
        [DllImport("user32")] public static extern IntPtr SetWinEventHook(uint a, uint b, IntPtr mod, EventProc p, uint pid, uint tid, uint fl);
        [DllImport("user32")] public static extern bool UnhookWinEvent(IntPtr h);
        [DllImport("user32")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder b, int n);
        [DllImport("user32", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder b, int n);
        [DllImport("user32", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string t);
        [DllImport("user32")] public static extern bool IsWindow(IntPtr h);
        [DllImport("user32")] public static extern bool ShowWindow(IntPtr h, int n);
        [DllImport("user32")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32", CharSet = CharSet.Unicode)] public static extern uint RegisterWindowMessage(string s);
        [DllImport("user32")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
        [DllImport("user32")] public static extern bool GetClientRect(IntPtr h, out RECT r);
        [DllImport("user32")] public static extern bool ClientToScreen(IntPtr h, ref POINT p);
        [DllImport("user32")] public static extern int GetMessage(out MSG m, IntPtr h, uint a, uint b);
        [DllImport("user32")] public static extern bool PeekMessage(out MSG m, IntPtr h, uint a, uint b, uint rm);
        [DllImport("user32")] public static extern IntPtr DispatchMessage(ref MSG m);
        [DllImport("user32")] public static extern bool PostThreadMessage(uint tid, uint m, IntPtr w, IntPtr l);
        [DllImport("user32")] public static extern UIntPtr SetTimer(IntPtr h, UIntPtr id, uint ms, IntPtr p);
        [DllImport("user32")] public static extern bool KillTimer(IntPtr h, UIntPtr id);
        [DllImport("user32")] public static extern short GetAsyncKeyState(int vk);
        [DllImport("user32")] public static extern uint MapVirtualKey(uint c, uint t);
        [DllImport("user32")] public static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32")] public static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("kernel32")] public static extern uint GetCurrentThreadId();
        [DllImport("kernel32", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandle(string n);
        [DllImport("winmm")] public static extern uint timeBeginPeriod(uint ms);
        [DllImport("winmm")] public static extern uint timeEndPeriod(uint ms);
        [DllImport("gdi32")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32")] public static extern IntPtr CreateDIBSection(IntPtr dc, ref BMI b, uint use, out IntPtr bits, IntPtr sec, uint off);
        [DllImport("gdi32")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
        [DllImport("gdi32")] public static extern bool DeleteObject(IntPtr o);
        [DllImport("gdi32")] public static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32")] public static extern bool BitBlt(IntPtr d, int x, int y, int w, int h, IntPtr s, int sx, int sy, uint op);
        [DllImport("gdi32")] public static extern bool GdiFlush();
        [DllImport("kernel32")] static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32")] static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr min, IntPtr max);

        /// <summary>開啟和做樣板時用過一次、之後不再用的記憶體還給 Windows。會再用到的，用到時 Windows 自己放回來。只在準備完時叫一次，不要一直叫。</summary>
        public static void GiveBack()
        {
            System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect();
            SetProcessWorkingSetSize(GetCurrentProcess(), new IntPtr(-1), new IntPtr(-1));
        }
    }
}

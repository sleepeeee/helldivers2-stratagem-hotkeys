using System;
using System.Collections.Generic;
using System.Globalization;

namespace HD2Hotkeys
{
    public enum CooldownPhase { Unknown, Ready, Cooling, Inbound, Busy, Unavailable, Expected }

    public struct CooldownReading
    {
        public int Icon, Seconds;
        public CooldownPhase Phase;
        public double Fraction;       // 剩餘深色遮罩比例。與秒數一樣，-1 代表未知。
        public bool Manual;
        public bool Vague;            // 圖示褪色，跟同形狀的另一個戰備分不出來，要看配裝決定。
        public int NextUpdateMs;      // 距下次換秒或狀態過期的時間，0 表示等下一次觀測即可。

        public CooldownReading(int icon, CooldownPhase phase, int seconds = -1, double fraction = -1, bool manual = false)
        {
            Icon = icon;
            Phase = phase;
            Seconds = seconds;
            Fraction = fraction;
            Manual = manual;
            Vague = false;
            NextUpdateMs = 0;
        }

        public bool Timed => Phase == CooldownPhase.Cooling || Phase == CooldownPhase.Inbound;
        public string Label
        {
            get
            {
                switch (Phase)
                {
                    case CooldownPhase.Ready: return "已就緒";
                    case CooldownPhase.Cooling: return Manual ? "手動冷卻" : "冷卻中";
                    case CooldownPhase.Inbound: return "抵達中";
                    case CooldownPhase.Busy: return "啟動中";
                    case CooldownPhase.Unavailable: return "不可用";
                    case CooldownPhase.Expected: return "預計就緒";
                    default: return "待確認";
                }
            }
        }
        public string Time => Timed && Seconds > 0 ? Clock(Seconds) : "";
        public static string Clock(int seconds) => (seconds / 60) + ":" + (seconds % 60).ToString("D2", CultureInfo.InvariantCulture);
        /// <summary>黑色遮罩從底部蓋住圖示的比例。冷卻時往下退，抵達中往上蓋滿。</summary>
        public double Cover
        {
            get
            {
                double left = Math.Min(1, Fraction);
                if (Timed && left >= 0) return Phase == CooldownPhase.Inbound ? 1 - .65 * left : left;
                return Phase == CooldownPhase.Unavailable ? 1 : Timed || Phase == CooldownPhase.Busy ? .35 : 0;
            }
        }
    }

    /// <summary>每場各戰備的倒數。以戰備編號為鍵，所有時間來自同一支單調時鐘，單位為毫秒。</summary>
    public sealed class CooldownBook
    {
        const int PairMs = 1200, FreshMs = 8000, HeldMs = 2500, BlinkMs = 6000;
        readonly object gate = new object();
        readonly Dictionary<int, Entry> entries = new Dictionary<int, Entry>();
        Dictionary<int, CooldownReading> previous = new Dictionary<int, CooldownReading>();
        Dictionary<int, CooldownReading> scratch = new Dictionary<int, CooldownReading>();
        long previousAt = -1, editedAt = -1, latest;

        struct Entry
        {
            public CooldownReading Value;
            public long At, Remaining;   // 存下當時剩餘的毫秒，不累加每次更新的誤差。
            public long Ended;           // 上一次冷卻結束的時間，0 代表沒看過。
            public bool Held;            // 就緒後拿出戰備球，還沒看到丟出去。

            public CooldownReading Read(long now)
            {
                var result = Value;
                long elapsed = now - At;
                if (Remaining >= 0)
                {
                    long left = Remaining - elapsed;
                    if (left <= 0) return Expired();
                    result.Seconds = (int)((left + 999) / 1000);
                    result.Fraction *= (double)left / Remaining;
                    result.NextUpdateMs = (int)((left - 1) % 1000 + 1);
                }
                else
                {
                    int fresh = Held ? HeldMs : FreshMs;
                    if (elapsed >= fresh) return Expired();
                    result.NextUpdateMs = fresh - (int)elapsed;
                }
                return result;
            }

            CooldownReading Expired()
            {
                // 抵達完成或一段時間沒看見禁用訊號，都不足以推論戰備可用。
                // 拿著球時那一列會一直在，丟出去會接著顯示抵達。直接消失就是收起來了，沒有開始冷卻。
                if (Value.Phase == CooldownPhase.Ready || Held || Value.Phase == CooldownPhase.Cooling && Remaining >= 0)
                    return new CooldownReading(Value.Icon, CooldownPhase.Expected, 0, 0, Value.Manual);
                return new CooldownReading(Value.Icon, CooldownPhase.Unknown);
            }
        }

        static bool Timed(CooldownPhase phase) => phase == CooldownPhase.Cooling || phase == CooldownPhase.Inbound;

        static bool Valid(CooldownReading row)
        {
            if (row.Manual || row.Seconds < -1 || row.Seconds > 5999 ||
                !(row.Fraction == -1 || row.Fraction >= 0 && row.Fraction <= 1)) return false;
            if (Timed(row.Phase)) return true;
            return row.Seconds <= 0 && (row.Phase == CooldownPhase.Ready && row.Fraction <= 0 ||
                row.Phase == CooldownPhase.Busy || row.Phase == CooldownPhase.Unavailable);
        }

        // 畫面顯示的是整秒。兩次相隔不到一秒時，可能顯示同一秒，也可能剛好跨一秒。
        static bool Consistent(CooldownReading a, CooldownReading b, long gap)
        {
            if (a.Phase == CooldownPhase.Unknown || a.Phase != b.Phase) return false;
            if (!Timed(b.Phase)) return true;
            if (a.Seconds < 0 || b.Seconds < 0) return a.Seconds == b.Seconds;
            int drop = a.Seconds - b.Seconds;
            return drop >= 0 && drop <= (gap + 999) / 1000;
        }

        /// <summary>一次傳入同一張畫面的所有戰備。只有確認後需更新顯示才回傳 true。</summary>
        public bool Observe(IEnumerable<CooldownReading> readings, long nowMs)
        {
            lock (gate)
            {
                if (nowMs <= previousAt || nowMs < editedAt) return false;
                var frame = scratch;
                frame.Clear();
                if (readings != null)
                    foreach (var row in readings)
                    {
                        if (row.Icon < 0) continue;
                        // 同一個編號出現兩次，無法確定是哪一列在計時。
                        frame[row.Icon] = Valid(row) && !frame.ContainsKey(row.Icon)
                            ? row : new CooldownReading(row.Icon, CooldownPhase.Unknown);
                    }
                bool changed = false;
                if (previousAt >= 0 && nowMs - previousAt <= PairMs)
                    foreach (var row in frame.Values)
                        if (previous.TryGetValue(row.Icon, out var prior) && Consistent(prior, row, nowMs - previousAt))
                            changed |= Confirm(prior, row, nowMs);
                scratch = previous;
                previous = frame;
                previousAt = nowMs;
                latest = Math.Max(latest, nowMs);
                return changed;
            }
        }

        bool Confirm(CooldownReading prior, CooldownReading row, long now)
        {
            bool known = entries.TryGetValue(row.Icon, out var old);
            var before = known ? old.Read(now) : new CooldownReading(row.Icon, CooldownPhase.Unknown);
            long ended = !known ? 0 : old.Value.Phase == CooldownPhase.Cooling && old.Remaining >= 0 ? old.At + old.Remaining : old.Ended;
            // 剛冷卻完，遊戲會讓圖示閃暗一兩秒。方向還在，不是真的不能用。
            if (row.Phase == CooldownPhase.Unavailable && ended > 0 && Math.Abs(now - ended) < BlinkMs) return false;
            long remaining = -1;
            if (Timed(row.Phase) && row.Seconds >= 0)
            {
                // 兩次觀測都限制了最晚的結束時間，取較早者，避免等確認時多加半秒。
                long first = prior.Seconds * 1000L;
                remaining = Math.Max(0, Math.Min(first - (now - previousAt), row.Seconds * 1000L));
                if (row.Fraction < 0)
                    row.Fraction = first == 0 ? 0 : (prior.Fraction < 0 ? 1 : prior.Fraction) * remaining / first;
                if (known && old.Value.Phase == row.Phase && old.Remaining >= 0 && !old.Value.Manual)
                {
                    // 已有倒數時，卡住的畫面和固定誤讀的數字不能重啟計時。大幅校正要看到數字真的遞減。
                    long left = old.Remaining - (now - old.At);
                    if (row.Seconds == prior.Seconds || left > 0 && row.Seconds == old.Value.Seconds) return false;
                    if (left > 0 && Math.Abs(left - remaining) <= 1000)
                    {
                        remaining = Math.Min(remaining, left);
                        row.Fraction = Math.Min(row.Fraction, before.Fraction * remaining / left);
                    }
                }
            }
            else
            {
                // 只知道仍在等待時，保留同一段已經辨識出的倒數。
                if (Timed(before.Phase) && before.Seconds > 0 &&
                    (row.Phase == before.Phase || row.Phase == CooldownPhase.Busy)) return false;
                if (row.Phase == CooldownPhase.Ready) { row.Seconds = 0; row.Fraction = 0; }
                else row.Seconds = -1;
            }
            var entry = new Entry { Value = row, At = now, Remaining = remaining, Ended = ended };
            entry.Held = row.Phase == CooldownPhase.Busy && row.Fraction == 0 &&
                (before.Phase == CooldownPhase.Ready || before.Phase == CooldownPhase.Expected || known && old.Held);
            entries[row.Icon] = entry;
            var after = entry.Read(now);
            // 相同狀態仍然續期，介面下次醒來會讀到延長的期限，不必每張圖重畫。
            return before.Phase != after.Phase || before.Seconds != after.Seconds || before.Manual != after.Manual ||
                before.Fraction != after.Fraction || remaining > 0 && before.NextUpdateMs != after.NextUpdateMs;
        }

        public CooldownReading Read(int icon, long nowMs)
        {
            lock (gate)
            {
                latest = Math.Max(latest, nowMs);
                return entries.TryGetValue(icon, out var entry) ? entry.Read(latest)
                    : new CooldownReading(icon, CooldownPhase.Unknown);
            }
        }

        public void SetManual(int icon, int seconds, long nowMs)
        {
            lock (gate)
            {
                if (icon < 0 || nowMs < 0 || nowMs < previousAt || nowMs < editedAt) return;
                previous.Remove(icon);
                editedAt = nowMs;
                latest = Math.Max(latest, nowMs);
                if (seconds < 0) { entries.Remove(icon); return; }
                bool ready = seconds == 0;
                entries[icon] = new Entry
                {
                    Value = new CooldownReading(icon, ready ? CooldownPhase.Ready : CooldownPhase.Cooling, seconds, ready ? 0 : 1, true),
                    At = nowMs, Remaining = ready ? -1 : seconds * 1000L
                };
            }
        }

        public void Reset()
        {
            lock (gate)
            {
                entries.Clear();
                previous.Clear();
                scratch.Clear();
                previousAt = editedAt = -1;
                latest = 0;
            }
        }
    }
}

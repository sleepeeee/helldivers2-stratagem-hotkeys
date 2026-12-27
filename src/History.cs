using System;
using System.Collections.Generic;
using System.Linq;

namespace HD2Hotkeys
{
    /// <summary>只在記憶體計數。記錄送出的戰備，不收集普通打字或遊戲畫面。</summary>
    public sealed class History
    {
        public sealed class Entry
        {
            public DateTime When { get; }
            public string Name { get; }
            public Combo On { get; }
            public bool Complete { get; }
            public double Milliseconds { get; }
            public Entry(Bind bind, bool complete, double ms)
            {
                When = DateTime.Now;
                Name = bind.Strat.Name;
                On = bind.On;
                Complete = complete;
                Milliseconds = ms;
            }
        }

        public sealed class Summary
        {
            public int Sent, Cancelled;
            public Entry[] Recent;
            public KeyValuePair<string, int>[] Top;
        }

        readonly Queue<Entry> recent = new Queue<Entry>();
        readonly Dictionary<string, int> counts = new Dictionary<string, int>();
        int sent, cancelled;

        public void Record(Bind bind, bool complete, double ms)
        {
            var item = new Entry(bind, complete, ms);
            lock (recent)
            {
                if (complete)
                {
                    sent++;
                    counts.TryGetValue(item.Name, out int n);
                    counts[item.Name] = n + 1;
                }
                else cancelled++;
                if (recent.Count == 30) recent.Dequeue();
                recent.Enqueue(item);
            }
        }

        public Summary Read()
        {
            lock (recent) return new Summary
            {
                Sent = sent, Cancelled = cancelled, Recent = recent.Reverse().ToArray(),
                Top = counts.OrderByDescending(p => p.Value).ThenBy(p => p.Key).Take(3).ToArray()
            };
        }

        public void Clear()
        {
            lock (recent) { sent = cancelled = 0; recent.Clear(); counts.Clear(); }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;

namespace HD2Hotkeys
{
    [DataContract]
    public sealed class Profile
    {
        [DataMember] public string Name;
        [DataMember] public CellSave[] Cells;
        public override string ToString() => string.IsNullOrWhiteSpace(Name) ? "未命名方案" : Name;

        // 僅解析使用者主動貼上的四行。圖鑑可能在名稱前列出型號，名稱及指令仍須同時吻合。
        public static Strat[] ReadFour(string text)
        {
            if (string.IsNullOrEmpty(text) || text.Length > 4096) return null;
            var found = new Strat[4];
            foreach (var line in text.Split('\n'))
            {
                var row = Regex.Match(line.Trim(), @"^戰備\s+([1-4])\s+(.+?)\s+([↑↓←→][↑↓←→ ]*)$");
                if (!row.Success)
                {
                    if (Regex.IsMatch(line.Trim(), @"^戰備\s+\d")) return null;
                    continue;
                }
                int n = row.Groups[1].Value[0] - '1';
                var name = row.Groups[2].Value.Trim().Replace('砲', '炮');
                var arrows = row.Groups[3].Value.Replace(" ", "");
                var s = Data.All.FirstOrDefault(a => a.Id < Data.Icons && !a.Mission && a.Arrows == arrows);
                if (s == null || found[n] != null || found.Contains(s)) return null;
                var expected = s.Name.Replace('砲', '炮');
                if (!name.Equals(expected, StringComparison.OrdinalIgnoreCase) &&
                    !(name.EndsWith(" " + expected, StringComparison.OrdinalIgnoreCase) &&
                    Regex.IsMatch(name.Substring(0, name.Length - expected.Length - 1), @"^[A-Za-z0-9./-]+$"))) return null;
                found[n] = s;
            }
            return found.All(s => s != null) ? found : null;
        }

        // 讀舊設定時可以修補，玩家主動換整套時則必須九格全對。
        public static string Check(CellSave[] cells)
        {
            if (cells == null || cells.Length != 9) return "這套方案沒有完整的九格。";
            var used = new HashSet<Combo>();
            for (int i = 0; i < cells.Length; i++)
            {
                var c = cells[i];
                var key = Combo.Load(c?.On);
                if (!Key.CanBind(key)) return $"第 {i + 1} 格的快捷鍵無效。";
                if (!used.Add(key)) return $"「{key}」用在兩格，請重新儲存方案。";
                if (c.Fixed == null ? i >= 6 : Data.Find(c.Fixed) == null)
                    return $"第 {i + 1} 格的固定戰備找不到，請重新儲存方案。";
            }
            return null;
        }
    }

    public sealed partial class Settings
    {
        const string WriteError = "無法寫入設定，請確認資料夾權限和剩餘空間。";

        string Store(Profile previous, string name, CellSave[] cells)
        {
            if (name == null || name.Any(char.IsControl)) return "名稱不能含換行或控制字元。";
            name = name.Trim();
            if (name.Length < 1 || name.Length > 24) return "請取一個 1 到 24 字的名稱。";
            if (Profiles.Any(p => p != previous && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
                return "名稱已經用過。請換個名字，或選擇要更新的方案。";
            var error = Profile.Check(cells);
            if (error != null) return error;
            var copy = new Profile
            {
                Name = name,
                Cells = cells.Select(c => new CellSave { On = c.On, Fixed = c.Fixed }).ToArray()
            };
            var old = Profiles;
            if (previous != null && !old.Contains(previous)) return "請重新選擇方案。";
            Profiles = previous == null ? old.Concat(new[] { copy }).ToArray() : old.Select(p => p == previous ? copy : p).ToArray();
            if (Save()) return null;
            Profiles = old;
            return WriteError;
        }

        public string AddProfile(string name, CellSave[] cells) => Store(null, name, cells);
        public string RenameProfile(Profile p, string name) => Store(p, name, p.Cells);
        public string UpdateProfile(Profile p, CellSave[] cells) => Store(p, p.Name, cells);
        public bool RemoveProfile(Profile p)
        {
            var old = Profiles;
            if (!old.Contains(p)) return false;
            Profiles = old.Where(q => q != p).ToArray();
            if (Save()) return true;
            Profiles = old;
            return false;
        }
    }
}

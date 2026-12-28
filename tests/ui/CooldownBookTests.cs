using System;
using System.Linq;
using System.Threading.Tasks;
using HD2Hotkeys;
using static HD2Hotkeys.CooldownPhase;

public static class CooldownBookTests
{
    // 時間都由測試傳入，不用等真的倒數，也不依賴螢幕、按鍵或遊戲。
    public static void Run(Action<bool, string> check)
    {
        var book = new CooldownBook();
        bool Frame(long at, params CooldownReading[] rows) => book.Observe(rows, at);
        CooldownReading Read(long at, int id = 0) => book.Read(id, at);
        CooldownReading Cool(int seconds, double fraction = -1) => new CooldownReading(0, Cooling, seconds, fraction);
        var ready = new CooldownReading(0, Ready);
        var busy = new CooldownReading(0, Busy);
        var other = new CooldownReading(123, Unavailable);

        var value = Read(0);
        check(value.Phase == Unknown && value.Seconds == -1 && value.Fraction == -1 && value.NextUpdateMs == 0,
            "冷卻初值未知，不啟動計時");
        var invalid = new[] { Cool(-2), Cool(6000), Cool(3, double.NaN), Cool(3, 1.1), Cool(3, -0.1),
            new CooldownReading(-1, Ready), new CooldownReading(0, Ready, 2), new CooldownReading(0, Ready, 0, .8),
            new CooldownReading(0, Expected),
            new CooldownReading(0, (CooldownPhase)99), new CooldownReading(0, Cooling, 5, 1, true) };
        bool rejected = true;
        foreach (var row in invalid)
        {
            book.Reset();
            Frame(0, row);
            rejected &= !Frame(400, row) && Read(400, row.Icon).Phase == Unknown;
        }
        check(rejected, "錯誤鍵值、秒數、遮罩與非畫面來源不能當成已確認");
        book.Reset();
        Frame(0, ready, ready);
        check(!Frame(0, ready) && Read(0).Phase == Unknown, "同一張畫面或同一時間重複送入只算一次");
        Frame(400, ready, Cool(4));
        Frame(800, ready);
        check(Read(800).Phase == Unknown, "同個戰備有互相矛盾的內容，兩側畫面不拼成一次確認");
        Frame(1000);
        Frame(1400, ready);
        Frame(4000, ready);
        check(Read(4000).Phase == Unknown, "空畫面或長時間沒看到，重新累積相鄰兩次確認");

        book.Reset();
        check(!Frame(0, Cool(4, .5), other) && Frame(500, other, Cool(4, .5)), "兩次確認依戰備編號比對，不依列順序");
        value = Read(500);
        check(value.Icon == 0 && value.Phase == Cooling && value.Seconds == 4 && value.Fraction == .5 &&
            value.NextUpdateMs == 500 && !value.Manual && Read(500, 123).Phase == Unavailable && Read(500, 1).Phase == Unknown,
            "編號零與同圖的其他編號各自計時，採用實測遮罩");
        check(!Frame(900, Cool(4, .5)) && !Frame(1300, Cool(4, .5)) && !Frame(1700, Cool(4, .5)),
            "連續重播相同數字不重設起點，也不要求重畫");
        value = Read(2000);
        check(value.Seconds == 2 && value.Fraction > 0 && value.Fraction < .5 && value.NextUpdateMs == 1000,
            "保留最早觀測的截止時間，秒數與遮罩一起縮減");
        check(!Frame(1400, ready) && Read(1000).Seconds == 2, "過期畫面和時鐘倒退不能把秒數加回去");
        check(!book.Observe(null, 2250) && !Frame(2500, new CooldownReading(0, Unknown)) &&
            Read(3999).Seconds == 1 && Read(3999).NextUpdateMs == 1, "畫面消失仍能計時至最後一毫秒");
        value = Read(4000);
        check(value.Phase == Expected && value.Seconds == 0 && value.Fraction == 0 && value.NextUpdateMs == 0,
            "冷卻歸零只能顯示預計可用");
        Frame(4300, ready);
        check(Read(4300).Phase == Expected && Frame(4800, ready) && Read(4800).Phase == Ready,
            "預計可用須再經兩次遊戲畫面確認才改成可用");
        check(!Frame(5200, ready) && Read(5200).NextUpdateMs == 8000 && Read(13199).NextUpdateMs == 1 &&
            Read(13200).Phase == Expected && Read(13200, 123).Phase == Unknown, "相同可用訊號只延長期限，逾時後降為預計，不可用則轉未知");

        book.Reset();
        Frame(0, Cool(12));
        Frame(500, Cool(11));
        check(Read(500).Seconds == 11 && Read(500).NextUpdateMs == 1000, "確認期間秒數跨界仍能採信");
        Frame(800, ready);
        Frame(1100, Cool(500));
        Frame(1400, Cool(500));
        Frame(1700, Cool(1));
        Frame(2000, Cool(1));
        Frame(2300, Cool(-1));
        Frame(2600, Cool(-1));
        Frame(2900, busy);
        Frame(3200, busy);
        check(Read(3500).Phase == Cooling && Read(3500).Seconds == 8, "單次亮起、固定錯字跳大跳小或讀不到秒數都不清掉冷卻");
        Frame(3700, Cool(21));
        Frame(4100, Cool(20));
        check(Read(4100).Seconds == 20, "新畫面證實另一段連續遞減的秒數後才能修正大跳動");

        book.Reset();
        Frame(0, Cool(2));
        Frame(300, Cool(2));
        Frame(650, Cool(1));
        Frame(900, Cool(1));
        Frame(1500, Cool(1));
        Frame(1900, Cool(1));
        check(Read(1900).Phase == Expected, "秒數連續不動，歸零後不能從相同畫面重啟");
        Frame(5000, Cool(2));
        Frame(5500, Cool(1));
        check(Read(5500).Phase == Cooling && Read(5500).Seconds == 1,
            "同個戰備又開始新的倒數，即使最後讀到相同秒數也能辨認");

        book.Reset();
        var arriving = new CooldownReading(0, Inbound, 2);
        Frame(0, arriving);
        Frame(500, arriving);
        check(Read(500).Phase == Inbound && Read(1999).Seconds == 1 && Read(2000).Phase == Unknown,
            "抵達倒數結束不表示可再次使用");
        foreach (var phase in new[] { Busy, Unavailable, Inbound, Cooling })
        {
            book.Reset();
            var row = new CooldownReading(0, phase, -1, .7);
            Frame(0, row);
            Frame(500, row);
            value = Read(500);
            check(value.Phase == phase && value.Seconds == -1 && value.Fraction == .7 && value.NextUpdateMs == 8000 &&
                Read(8500).Phase == Unknown && Read(8500).NextUpdateMs == 0, $"沒有時間的 {phase} 逾時不猜可用");
        }

        // 拿出戰備球再收起來：不能開始冷卻，也不能一直停在啟動中。
        var held = new CooldownReading(0, Busy, -1, 0);
        book.Reset();
        Frame(0, ready); Frame(300, ready);
        Frame(600, held); Frame(900, held); Frame(1200, held);
        check(Read(1200).Phase == Busy && Read(3699).Phase == Busy && Read(3700).Phase == Expected,
            "就緒後拿球再收起來，不開始冷卻");
        book.Reset();
        Frame(0, held); Frame(300, held);
        check(Read(2800).Phase == Busy && Read(8300).Phase == Unknown, "沒看過就緒時，球不見不猜可用");
        book.Reset();
        Frame(0, ready); Frame(300, ready); Frame(600, busy); Frame(900, busy);
        check(Read(8900).Phase == Unknown, "已經落地的戰備不當成收起來");

        var dim = new CooldownReading(0, Unavailable);
        book.Reset();
        Frame(0, Cool(1)); Frame(300, Cool(1));
        Frame(1300, dim); Frame(1600, dim);
        check(Read(1600).Phase == Expected, "剛冷卻完圖示閃暗，不當成不可用");
        Frame(8000, dim); Frame(8300, dim);
        check(Read(8300).Phase == Unavailable, "一直是暗的就顯示不可用");

        book.Reset();
        Frame(100, ready);
        book.SetManual(0, 5999, 300);
        Frame(500, ready);
        value = Read(1300);
        check(value.Manual && value.Seconds == 5998 && value.Fraction < 1 && value.Fraction > .99,
            "手動可設 99 分 59 秒，校時前的舊畫面不能參與確認");
        Frame(1450, Cool(5));
        Frame(1800, Cool(5));
        check(!Read(1800).Manual && Read(1800).Seconds == 5, "兩張新畫面可修正手動倒數");
        book.SetManual(0, 1, 2000);
        check(Read(2000).Fraction == 1 && Read(2999).NextUpdateMs == 1 && Read(3000).Phase == Expected &&
            Read(3000).Manual, "手動冷卻歸零，保留來源並等待確認");
        book.SetManual(0, 0, 3100);
        check(Read(3100).Phase == Ready && Read(3100).Manual && Read(11100).Phase == Expected, "手動確認可用也有期限");
        Frame(11200, busy);
        book.SetManual(0, -1, 11300);
        Frame(11500, busy);
        check(Read(11500).Phase == Unknown && !Read(11500).Manual, "手動清除同時取消未確認的畫面");
        book.SetManual(123, 50, 11600);
        book.Reset();
        Frame(11700, busy);
        check(Read(11700).Phase == Unknown && Read(11700, 123).Phase == Unknown, "關閉或換場時一併清除候選與手動狀態");

        book.Reset();
        Parallel.For(0, 32, id => { book.SetManual(id, id + 1, 0); book.Read(id, 0); });
        check(Enumerable.Range(0, 32).All(id => Read(0, id).Seconds == id + 1), "並行讀取和校時不會混用戰備");
        book.SetManual(int.MaxValue, 2, long.MaxValue - 999);
        value = Read(long.MaxValue, int.MaxValue);
        check(value.Seconds == 2 && value.NextUpdateMs == 1, "長時間運作不因累加截止時間而溢位");
    }
}

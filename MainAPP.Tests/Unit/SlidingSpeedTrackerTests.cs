using Kanban.Contracts.Metrics;
using Xunit;

namespace MainAPP.Tests.Unit;

[Trait("Category", "Unit")]
[Trait("Speed", "Fast")]
public class SlidingSpeedTrackerTests
{
    [Fact]
    public void Record_StartupWithRestoredOutputAndZeroRunTime_DoesNotSpike()
    {
        var tracker = new SlidingSpeedTracker(TimeSpan.FromMinutes(3), minRunDeltaSeconds: 15);
        var t0 = new DateTime(2026, 12, 28, 8, 0, 0);

        // 重启后 baselines.json 恢复了 5000 件，但 RunTime 从 0 开始累计
        Assert.Equal(0, tracker.Record(5000, 0, t0));
        // 前 14 秒内即便继续出件，也不应拿 5000 ÷ runTime 计算，预热期返回 0
        Assert.Equal(0, tracker.Record(5001, 5, t0.AddSeconds(5)));
        Assert.Equal(0, tracker.Record(5002, 10, t0.AddSeconds(10)));

        // 第 15 秒窗口内实际增量 3 件 / 15 秒 = 720 件/h，而不是 5003 ÷ 15s 的百万级尖峰
        var speed = tracker.Record(5003, 15, t0.AddSeconds(15));
        Assert.Equal(720, speed, precision: 6);
    }

    [Fact]
    public void Record_SteadyProduction_ConvergesToExpectedRate()
    {
        var tracker = new SlidingSpeedTracker(TimeSpan.FromMinutes(3), minRunDeltaSeconds: 15);
        var t0 = new DateTime(2026, 12, 28, 8, 0, 0);

        // 目标速度 600 件/小时（每 6 秒 1 件）
        for (int sec = 0; sec <= 240; sec += 6)
        {
            var speed = tracker.Record(sec / 6, sec, t0.AddSeconds(sec));
            if (sec < 15)
                Assert.Equal(0, speed);
            else
                Assert.Equal(600, speed, precision: 6);
        }
    }

    [Fact]
    public void Record_PausedOrAlarm_PreservesLastSpeed()
    {
        var tracker = new SlidingSpeedTracker(TimeSpan.FromMinutes(3), minRunDeltaSeconds: 15);
        var t0 = new DateTime(2026, 12, 28, 8, 0, 0);

        tracker.Record(0, 0, t0);
        var activeSpeed = tracker.Record(10, 30, t0.AddSeconds(30)); // 1200 件/h
        Assert.Equal(1200, activeSpeed, precision: 6);

        // 停机/报警 5 分钟期间，产量和 RunTime 均不变，速度应保持 1200 不归零
        for (int min = 1; min <= 5; min++)
        {
            Assert.Equal(1200, tracker.Record(10, 30, t0.AddSeconds(30).AddMinutes(min)), precision: 6);
        }
    }

    [Fact]
    public void Record_CounterOrShiftReset_ClearsWindowAndRewarms()
    {
        var tracker = new SlidingSpeedTracker(TimeSpan.FromMinutes(3), minRunDeltaSeconds: 15);
        var t0 = new DateTime(2026, 12, 28, 8, 0, 0);

        tracker.Record(100, 1000, t0);
        Assert.Equal(720, tracker.Record(106, 1030, t0.AddSeconds(30)), precision: 6);

        // 换班清零：产量与 RunTime 归 0
        Assert.Equal(0, tracker.Record(0, 0, t0.AddSeconds(35)));
        Assert.Equal(0, tracker.Record(2, 10, t0.AddSeconds(45)));
        Assert.Equal(720, tracker.Record(4, 20, t0.AddSeconds(55)), precision: 6);
    }

    [Fact]
    public void Record_WindowSlides_ReflectsRecentSpeedChange()
    {
        var tracker = new SlidingSpeedTracker(TimeSpan.FromMinutes(1), minRunDeltaSeconds: 15);
        var t0 = new DateTime(2026, 12, 28, 8, 0, 0);

        // 前 1 分钟：600 件/h（每秒 1/6 件，每 6 秒 +1）
        for (int sec = 0; sec <= 60; sec += 6)
            tracker.Record(sec / 6, sec, t0.AddSeconds(sec));

        // 随后 1 分钟提速到 1200 件/h（每 3 秒 +1）
        double latestSpeed = 0;
        for (int sec = 63; sec <= 126; sec += 3)
        {
            int output = 10 + (sec - 60) / 3;
            latestSpeed = tracker.Record(output, sec, t0.AddSeconds(sec));
        }

        // 旧的 1 分钟慢速样本滑出窗口后，速度应收敛到 1200 件/h
        Assert.Equal(1200, latestSpeed, precision: 6);
    }
}

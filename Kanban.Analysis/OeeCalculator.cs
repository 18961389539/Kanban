namespace Kanban.Analysis;

/// <summary>多设备产线拓扑口径：独立并行设备 vs 串联工位。</summary>
public enum ProductionLineTopology
{
    /// <summary>独立并行设备（默认）：各设备独立产出，整组产量和理想产量均为各设备之和。</summary>
    Parallel = 0,
    /// <summary>串联工位：工件依次流经各工位，整线合格数不重复累加，不良数为各工位之和，理想产量取有效瓶颈。</summary>
    Serial = 1,
}

/// <summary>单台设备在统计窗口内的原始 OEE 输入量。</summary>
public readonly record struct DeviceOeeInput(
    int Ok,
    int Ng,
    int TargetCycle,
    double RunTimeSeconds,
    double AlarmTimeSeconds,
    double PausedTimeSeconds = 0);

/// <summary>多设备汇总 OEE 结果（含原始汇总量与四率）。</summary>
public readonly record struct GroupOeeResult(
    int Ok,
    int Ng,
    int Output,
    double IdealOutput,
    double RunTimeSeconds,
    double AlarmTimeSeconds,
    double PausedTimeSeconds,
    double QualityRate,
    double PerformanceRate,
    double AvailabilityRate,
    double Oee);

/// <summary>
/// OEE（设备综合效率）计算器——**全仓库唯一实现**（ADR-4 单源约定）。
/// 所有比率（合格率/性能率/可用率/OEE）均限制在 [0, 1] 范围内，避免 > 100% 的异常值。
///
/// 消费方：
/// - Collector/MainAPP：经 Kanban.Collector.Core.Services.OeeCalculator 委托（该门面保留
///   实体相关的 CalculateStateDurations，四率公式全部转发本类）
/// - Kanban.Web：直接调用（WASM 无法引用 Core，此前在 OeeAnalysis 复制，已收敛为本类）
/// </summary>
public static class OeeCalculator
{
    /// <summary>将比率限制在 [0, 1] 范围内</summary>
    private static double Clamp(double value) =>
        value < 0 ? 0 : (value > 1 ? 1 : value);

    /// <summary>合格率 = OK / (OK + NG)</summary>
    public static double CalculateQualityRate(int ok, int ng)
    {
        var total = ok + ng;
        return total > 0 ? Clamp((double)ok / total) : 0;
    }

    /// <summary>单台设备理想产量 = 目标产能(件/小时) × 运行时间(小时)</summary>
    public static double CalculateIdealOutput(int targetCycle, double runTimeSeconds)
    {
        if (targetCycle <= 0 || runTimeSeconds <= 0) return 0;
        return targetCycle * (runTimeSeconds / 3600.0);
    }

    /// <summary>性能率 = 累计实际产量 / 理想产量</summary>
    public static double CalculatePerformanceRate(int totalOk, int totalNg, double idealOutput)
    {
        if (idealOutput <= 0) return 0;
        return Clamp((totalOk + totalNg) / idealOutput);
    }

    /// <summary>性能率 = 累计实际产量 / 理想产量；理想产量 = 目标产能(件/小时) × 运行时间(小时)</summary>
    public static double CalculatePerformanceRate(int totalOk, int totalNg, int targetCycle, double runTimeSeconds)
    {
        var idealOutput = CalculateIdealOutput(targetCycle, runTimeSeconds);
        return CalculatePerformanceRate(totalOk, totalNg, idealOutput);
    }

    /// <summary>可用率 = 运行时间 / (运行时间 + 报警时间)；业务口径不含 PausedTime（见 project_memory.md）</summary>
    public static double CalculateAvailabilityRate(double runTime, double alarmTime)
    {
        var denom = runTime + alarmTime;
        return denom > 0 ? Clamp(runTime / denom) : 0;
    }

    /// <summary>OEE = 合格率 × 性能率 × 可用率</summary>
    public static double CalculateOee(double qualityRate, double performanceRate, double availabilityRate)
    {
        return Clamp(qualityRate * performanceRate * availabilityRate);
    }

    /// <summary>
    /// 多设备汇总 OEE 计算：逐台独立计算理想产量后按产线拓扑汇总原始统计量，再计算四率。
    /// 所有聚合均为交换律操作，调换设备顺序不影响结果。
    /// </summary>
    public static GroupOeeResult CalculateGroupOee(
        IReadOnlyList<DeviceOeeInput> devices,
        ProductionLineTopology topology = ProductionLineTopology.Parallel)
    {
        if (devices.Count == 0)
            return default;

        double totalRun = 0, totalAlarm = 0, totalPaused = 0;
        int ok = 0, ng = 0;
        double idealOutput = 0;

        if (topology == ProductionLineTopology.Serial)
        {
            int? minSerialOk = null;
            double? minSerialIdeal = null;
            foreach (var d in devices)
            {
                var devOk = Math.Max(0, d.Ok);
                var devNg = Math.Max(0, d.Ng);
                ng += devNg;
                if (devOk + devNg > 0)
                    minSerialOk = minSerialOk.HasValue ? Math.Min(minSerialOk.Value, devOk) : devOk;

                var devIdeal = CalculateIdealOutput(d.TargetCycle, d.RunTimeSeconds);
                if (devIdeal > 0)
                    minSerialIdeal = minSerialIdeal.HasValue ? Math.Min(minSerialIdeal.Value, devIdeal) : devIdeal;

                totalRun += Math.Max(0, d.RunTimeSeconds);
                totalAlarm += Math.Max(0, d.AlarmTimeSeconds);
                totalPaused += Math.Max(0, d.PausedTimeSeconds);
            }
            ok = minSerialOk ?? 0;
            idealOutput = minSerialIdeal ?? 0;
        }
        else
        {
            foreach (var d in devices)
            {
                ok += Math.Max(0, d.Ok);
                ng += Math.Max(0, d.Ng);
                idealOutput += CalculateIdealOutput(d.TargetCycle, d.RunTimeSeconds);
                totalRun += Math.Max(0, d.RunTimeSeconds);
                totalAlarm += Math.Max(0, d.AlarmTimeSeconds);
                totalPaused += Math.Max(0, d.PausedTimeSeconds);
            }
        }

        var quality = CalculateQualityRate(ok, ng);
        var performance = CalculatePerformanceRate(ok, ng, idealOutput);
        var availability = CalculateAvailabilityRate(totalRun, totalAlarm);
        var oee = CalculateOee(quality, performance, availability);
        return new GroupOeeResult(
            ok,
            ng,
            ok + ng,
            idealOutput,
            totalRun,
            totalAlarm,
            totalPaused,
            quality,
            performance,
            availability,
            oee);
    }
}

using Kanban.Collector.Core.Services;
using Kanban.Contracts.Dtos;
using Kanban.Contracts.Enums;

namespace MainAPP.Services;

/// <summary>
/// 质量仿真数据生成器（DEBUG 用）：为设备生成约 30 天真实感检验单 / 测量值 / 不良处置单。
/// 特点：
/// 1. 五类检验混合（IQC/IPQC/FQC/OQC/首件），产品/批次/SN/检验员等元数据齐全；
/// 2. 测量值带 SPC 漂移（能力随刀具磨损缓慢变差）与突发异常期（成片超差→派生 NCR）；
/// 3. 超差项按偏差程度派生 NCR（严重度/处置/根因/措施/状态流转），另有少量巡检/客诉独立 NCR；
/// 4. CreatedAt 全部为历史时间戳，配合 QualityRepository 回填编号（QI/NCR-yyyyMMdd-NNN）；
/// 5. 固定随机种子可复现。判定统一走 QualityEvaluation 单源，不在此处另立规则。
/// 与 SampleDeviceBuilder / SampleWorkOrderBuilder 同类，从 QualityViewModel 抽出。
/// </summary>
public static class SampleDataSeeder
{
    /// <summary>默认历史窗口天数（与质量概览默认 30 天窗口对齐）。</summary>
    public const int DefaultDays = 30;

    /// <summary>检验单 + 由其超差项派生的 NCR（NCR 的 InspectionId 由保存方在落库后回填）。</summary>
    public sealed record SampleInspectionBundle(
        QualityInspectionDto Inspection,
        List<NonconformanceDto> Ncrs);

    /// <summary>仿真数据包：检验单（含派生 NCR）+ 无检验单来源的独立 NCR（巡检/客诉）。</summary>
    public sealed record SampleQualityData(
        List<SampleInspectionBundle> Inspections,
        List<NonconformanceDto> StandaloneNcrs)
    {
        public int InspectionCount => Inspections.Count;
        public int NcrCount => Inspections.Sum(x => x.Ncrs.Count) + StandaloneNcrs.Count;
        public int FailedInspectionCount =>
            Inspections.Count(x => x.Inspection.Result == QualityInspectionResult.Fail);
    }

    /// <summary>
    /// 生成近 <paramref name="days"/> 天历史仿真数据（默认 30 天）。
    /// 同一 (devices, now, days, seed) 输入产出完全一致，便于测试断言。
    /// </summary>
    public static SampleQualityData BuildSampleQualityData(
        IReadOnlyList<(string Id, string Name)> devices,
        DateTime? now = null,
        int days = DefaultDays,
        int seed = 42)
    {
        ArgumentNullException.ThrowIfNull(devices);
        if (devices.Count == 0)
            return new SampleQualityData([], []);
        if (days < 1)
            throw new ArgumentOutOfRangeException(nameof(days), "days must be >= 1.");

        var gen = new Generator(devices, now ?? DateTime.Now, days, seed);
        return SampleDataLocalization.NeutralizeQuality(gen.BuildBatch());
    }

    /// <summary>
    /// 生成"持续仿真"单次增量（默认 2 条当班检验单，含派生 NCR）。
    /// 每次调用独立随机，供定时器追加实时感数据；历史批量请用 <see cref="BuildSampleQualityData"/>。
    /// </summary>
    public static SampleQualityData BuildLiveQualityData(
        IReadOnlyList<(string Id, string Name)> devices,
        int count = 2,
        int? seed = null,
        DateTime? now = null)
    {
        ArgumentNullException.ThrowIfNull(devices);
        if (devices.Count == 0 || count < 1)
            return new SampleQualityData([], []);

        var gen = new Generator(devices, now ?? DateTime.Now, 1, seed ?? Random.Shared.Next());
        return SampleDataLocalization.NeutralizeQuality(gen.BuildLive(count));
    }

    // ──────────── 检验项模板 ────────────

    private sealed record ItemTemplate(
        string Name,
        string Unit,
        double Nominal,
        double? Lsl,
        double? Usl,
        double Sigma,
        string[] DefectNames);

    private static readonly ItemTemplate[] Items =
    [
        new("外壳长度", "mm", 120.0, 119.7, 120.3, 0.075, ["尺寸偏大", "尺寸偏小", "尺寸超差"]),
        new("外壳宽度", "mm", 80.0, 79.75, 80.25, 0.06, ["尺寸偏大", "尺寸偏小", "尺寸超差"]),
        new("壁厚", "mm", 2.5, 2.35, 2.65, 0.035, ["壁厚不均", "尺寸偏小", "缩水"]),
        new("装配高度", "mm", 45.0, 44.8, 45.2, 0.05, ["装配偏高", "装配偏低", "错位"]),
        new("重量", "g", 350.0, 345.0, 355.0, 1.2, ["重量超差", "缺料", "多料"]),
        new("拉力强度", "N", 180.0, 160.0, 200.0, 5.0, ["强度不足", "虚焊", "脱焊"]),
        new("接触电阻", "mΩ", 15.0, 0.0, 25.0, 2.5, ["接触不良", "电阻超差", "虚焊"]),
        new("绝缘电阻", "MΩ", 100.0, 50.0, null, 12.0, ["绝缘不良", "击穿", "受潮"]),
        new("表面硬度", "HRC", 62.0, 60.0, 64.0, 0.5, ["硬度不足", "热处理不良"]),
        new("同轴度", "mm", 0.0, null, 0.08, 0.02, ["同轴度超差", "变形", "偏心"]),
    ];

    private static readonly string[] Products =
    [
        "P-1001", "P-1002", "P-2001", "P-2002", "P-3001", "P-3002", "P-4001", "P-4002",
    ];

    private static readonly string?[] InspectionRemarks =
    [
        "常规巡检", "首件确认", "换线后确认", "巡检抽测", "入库抽检", "出货抽检", "客户退货复检", null,
    ];

    private static readonly string[] Inspectors =
    [
        "王建国", "李慧敏", "张志强", "陈晓峰", "刘美玲",
    ];

    private static readonly string[] Owners =
    [
        "王建国", "李慧敏", "张志强", "陈晓峰", "刘美玲", "赵国庆",
    ];

    private static readonly string[] RootCauses =
    [
        "刀具磨损导致尺寸缓慢漂移",
        "来料批次波动超出预期",
        "设备参数偏移未及时点检",
        "夹具松动引起定位偏差",
        "操作未按 SOP 执行",
        "环境温湿度波动影响工艺",
        "模具老化导致成型不良",
        "测量系统未按时校准",
    ];

    private static readonly string[] Actions =
    [
        "已调整设备参数并首件确认合格",
        "更换刀具并连续追踪 3 批",
        "返工后复检合格放行",
        "隔离批次并通知供应商处理",
        "修订作业指导书并完成培训",
        "校准测量系统后复测",
        "模具保养后恢复生产",
        "加严检验连续监控 5 批",
    ];

    private static readonly string[] StandaloneDefects =
    [
        "划痕", "气泡", "黑点", "缩水", "飞边", "色差", "脏污", "变形",
        "虚焊", "焊穿", "焊偏", "气孔", "裂纹", "脱焊",
        "错件", "漏装", "浮高", "滑丝", "错位", "缺件",
    ];

    private static readonly string[] StandaloneDescriptions =
    [
        "巡检发现外观异常，已隔离在制品",
        "客户投诉反馈功能不良，复现确认",
        "下道工序反馈装配干涉",
        "出货抽检发现包装破损并伴随外观缺陷",
        "产线自检发现连续同类不良",
    ];

    // ──────────── 生成器 ────────────

    private sealed class Generator
    {
        private readonly Random _rng;
        private readonly IReadOnlyList<(string Id, string Name)> _devices;
        private readonly DateTime _now;
        private readonly int _days;

        // [device, item] 过程偏移（能力中心与公称值的固有偏差）与每日漂移量（绝对值）
        private readonly double[,] _bias;
        private readonly double[,] _driftPerDay;

        private readonly List<AnomalyWindow> _anomalies = [];
        private int _snSeq;

        private sealed record AnomalyWindow(int DeviceIndex, int ItemIndex, int StartDay, int LengthDays, double ShiftSigma);

        public Generator(IReadOnlyList<(string Id, string Name)> devices, DateTime now, int days, int seed)
        {
            _devices = devices;
            _now = now;
            _days = days;
            _rng = new Random(seed);
            _bias = new double[devices.Count, Items.Length];
            _driftPerDay = new double[devices.Count, Items.Length];

            for (var di = 0; di < devices.Count; di++)
            {
                for (var ii = 0; ii < Items.Length; ii++)
                {
                    var t = Items[ii];
                    _bias[di, ii] = (_rng.NextDouble() - 0.5) * 0.6 * t.Sigma;
                    // 刀具磨损：单向缓慢漂移（双侧规格随机方向；单侧规格朝开口方向漂）
                    double sign;
                    if (t.Usl is null) sign = -1;
                    else if (t.Lsl is null) sign = 1;
                    else sign = _rng.Next(2) == 0 ? -1 : 1;
                    // 0.01~0.06 σ/天 → 30 天窗口累积约 0.3~1.7 σ，能力缓慢变差但不全军覆没
                    _driftPerDay[di, ii] = sign * (0.01 + _rng.NextDouble() * 0.05) * t.Sigma;
                }
            }

            // 突发异常期：2-3 个（设备, 检验项）窗口，均值整体偏移 + 波动放大 → 成片超差
            if (_days >= 10)
            {
                var windows = 2 + _rng.Next(2);
                for (var w = 0; w < windows; w++)
                {
                    var di = _rng.Next(devices.Count);
                    var ii = _rng.Next(Items.Length);
                    var start = 2 + _rng.Next(_days - 6);
                    var length = 2 + _rng.Next(3);
                    // 3~4.5σ 整体偏移（≈4σ 能力的过程严重失控）→ 窗口内成片超差
                    var shift = (3.0 + _rng.NextDouble() * 1.5) * (_rng.Next(2) == 0 ? -1 : 1);
                    _anomalies.Add(new AnomalyWindow(di, ii, start, length, shift));
                }
            }
        }

        /// <summary>历史批量：按天铺开（0 = 今天），多数 Closed、少量 Open/Void。</summary>
        public SampleQualityData BuildBatch()
        {
            List<SampleInspectionBundle> bundles = [];
            for (var daysAgo = _days - 1; daysAgo >= 0; daysAgo--)
            {
                for (var di = 0; di < _devices.Count; di++)
                {
                    // 工作日概率 ~0.78，命中时 1-2 条；窗口最后一天保底有数据
                    if (_rng.NextDouble() >= 0.78 && daysAgo != 0)
                        continue;
                    var n = 1 + _rng.Next(2);
                    for (var k = 0; k < n; k++)
                        bundles.Add(BuildOne(di, daysAgo));
                }
            }

            // 独立 NCR（巡检/客诉，无检验单来源）
            List<NonconformanceDto> standalone = [];
            var standaloneCount = 5 + _rng.Next(4);
            for (var i = 0; i < standaloneCount; i++)
            {
                var di = _rng.Next(_devices.Count);
                var daysAgo = 3 + _rng.Next(Math.Max(1, _days - 5));
                standalone.Add(BuildStandaloneNcr(di, daysAgo));
            }

            return new SampleQualityData(bundles, standalone);
        }

        /// <summary>持续仿真增量：当班（daysAgo=0）指定条数。</summary>
        public SampleQualityData BuildLive(int count)
        {
            List<SampleInspectionBundle> bundles = [];
            for (var i = 0; i < count; i++)
            {
                var di = _rng.Next(_devices.Count);
                bundles.Add(BuildOne(di, 0));
            }
            return new SampleQualityData(bundles, []);
        }

        private SampleInspectionBundle BuildOne(int deviceIndex, int daysAgo)
        {
            var dev = _devices[deviceIndex];
            var t = PickType();
            var created = _now.Date
                .AddDays(-daysAgo)
                .AddHours(8 + _rng.Next(9))
                .AddMinutes(_rng.Next(60));
            if (created > _now) created = _now;

            var product = Products[_rng.Next(Products.Length)];
            var useSn = _rng.NextDouble() < 0.6;

            // 检验项 2-4 个（类型相关起点错开，避免各类型千篇一律）
            var itemCount = 2 + _rng.Next(3);
            var picked = PickItems(t, itemCount);

            List<QualityInspectionItemDto> itemDtos = [];
            var itemResults = new List<QualityInspectionResult>();
            var failedItems = new List<(ItemTemplate Template, double WorstOvershoot, double MeanText, double MaxDev)>();

            foreach (var (template, itemIndex) in picked)
            {
                var ageFactor = _days - 1 - daysAgo; // 0=窗口最旧，越大越接近今天（磨损累积）
                var mean = template.Nominal
                    + _bias[deviceIndex, itemIndex]
                    + _driftPerDay[deviceIndex, itemIndex] * ageFactor
                    + AnomalyShift(deviceIndex, itemIndex, daysAgo, template.Sigma);

                var inAnomaly = IsInAnomaly(deviceIndex, itemIndex, daysAgo);
                var sigmaEff = template.Sigma * (inAnomaly ? 1.6 : 1.0);

                var sampleSize = 3 + _rng.Next(3);
                List<double> values = [];
                for (var s = 0; s < sampleSize; s++)
                {
                    var v = mean + Gauss() * sigmaEff;
                    if (template.Lsl is >= 0 && v < 0) v = 0.001;
                    values.Add(Math.Round(v, 4));
                }

                var result = QualityEvaluation.EvaluateItem(values, template.Lsl, template.Usl);
                itemResults.Add(result);
                itemDtos.Add(new QualityInspectionItemDto
                {
                    ItemName = template.Name,
                    Unit = template.Unit,
                    Nominal = template.Nominal,
                    LowerLimit = template.Lsl,
                    UpperLimit = template.Usl,
                    Measurements = values,
                    Result = result,
                });

                if (result == QualityInspectionResult.Fail)
                {
                    var overshoot = WorstOvershoot(template, values);
                    var avg = values.Average();
                    var maxDev = values.Max(v => Math.Abs(v - template.Nominal));
                    failedItems.Add((template, overshoot, avg, maxDev));
                }
            }

            var overall = QualityEvaluation.EvaluateInspection(itemResults);
            var status = PickStatus(daysAgo);
            DateTime? closedAt = null;
            if (status == QualityInspectionStatus.Closed)
            {
                closedAt = created.AddHours(2 + _rng.Next(36));
                if (closedAt > _now) closedAt = _now;
            }

            var sn = useSn ? $"{product}-{created:yyMMdd}{_snSeq++:D4}" : null;
            var inspection = new QualityInspectionDto
            {
                Type = t,
                DeviceId = dev.Id,
                DeviceName = dev.Name,
                ProductCode = product,
                BatchNo = $"B{created:yyMMdd}-{1 + _rng.Next(3)}",
                Sn = sn,
                SampleSize = itemDtos.Count == 0 ? 0 : itemDtos.Max(x => x.Measurements.Count),
                Status = status,
                Result = overall,
                Inspector = Inspectors[_rng.Next(Inspectors.Length)],
                Remark = InspectionRemarks[_rng.Next(InspectionRemarks.Length)],
                CreatedAt = created,
                UpdatedAt = closedAt ?? created,
                ClosedAt = closedAt,
                Items = itemDtos,
            };

            List<NonconformanceDto> ncrs = [];
            foreach (var (template, overshoot, avg, maxDev) in failedItems)
                ncrs.Add(BuildNcr(inspection, template, overshoot, avg, maxDev, daysAgo));

            return new SampleInspectionBundle(inspection, ncrs);
        }

        private NonconformanceDto BuildNcr(
            QualityInspectionDto inspection,
            ItemTemplate template,
            double overshoot,
            double avg,
            double maxDev,
            int daysAgo)
        {
            var created = inspection.CreatedAt.AddMinutes(30 + _rng.Next(240));
            if (created > _now) created = _now;

            var severity = overshoot > 0.2 ? NonconformanceSeverity.Critical
                : overshoot > 0.06 ? NonconformanceSeverity.Major
                : NonconformanceSeverity.Minor;

            // 越近的 NCR 越可能仍在处理中
            var roll = _rng.NextDouble();
            NonconformanceStatus status;
            if (daysAgo <= 2)
                status = roll < 0.5 ? NonconformanceStatus.Open : roll < 0.8 ? NonconformanceStatus.InProgress : NonconformanceStatus.Closed;
            else
                status = roll < 0.1 ? NonconformanceStatus.Open : roll < 0.22 ? NonconformanceStatus.InProgress : NonconformanceStatus.Closed;

            DateTime? closedAt = null;
            if (status == NonconformanceStatus.Closed)
            {
                closedAt = created.AddHours(4 + _rng.Next(72));
                if (closedAt > _now) closedAt = _now;
            }

            var dispositionRoll = _rng.NextDouble();
            var disposition = dispositionRoll < 0.35 ? NonconformanceDisposition.Rework
                : dispositionRoll < 0.6 ? NonconformanceDisposition.Scrap
                : dispositionRoll < 0.8 ? NonconformanceDisposition.Concession
                : dispositionRoll < 0.9 ? NonconformanceDisposition.Return
                : NonconformanceDisposition.Pending;

            var specText = (template.Lsl, template.Usl) switch
            {
                (double l, double u) => $"{l}~{u}",
                (double l, null) => $"≥{l}",
                (null, double u) => $"≤{u}",
                _ => "—",
            };

            return new NonconformanceDto
            {
                ItemName = template.Name,
                DeviceId = inspection.DeviceId,
                DeviceName = inspection.DeviceName,
                Sn = inspection.Sn,
                BatchNo = inspection.BatchNo,
                ProductCode = inspection.ProductCode,
                DefectName = template.DefectNames[_rng.Next(template.DefectNames.Length)],
                Description = $"{template.Name} 实测均值 {avg:F2}{template.Unit} 超出规格限（{specText}），最大偏差 {maxDev:F2}",
                Severity = severity,
                Qty = 1 + _rng.Next(5),
                Disposition = disposition,
                Status = status,
                Owner = Owners[_rng.Next(Owners.Length)],
                RootCause = RootCauses[_rng.Next(RootCauses.Length)],
                Action = Actions[_rng.Next(Actions.Length)],
                CreatedBy = inspection.Inspector,
                CreatedAt = created,
                UpdatedAt = closedAt ?? created,
                ClosedAt = closedAt,
            };
        }

        private NonconformanceDto BuildStandaloneNcr(int deviceIndex, int daysAgo)
        {
            var dev = _devices[deviceIndex];
            var created = _now.Date.AddDays(-daysAgo).AddHours(9 + _rng.Next(8)).AddMinutes(_rng.Next(60));
            if (created > _now) created = _now;

            var roll = _rng.NextDouble();
            var status = roll < 0.15 ? NonconformanceStatus.Open
                : roll < 0.3 ? NonconformanceStatus.InProgress
                : NonconformanceStatus.Closed;
            DateTime? closedAt = null;
            if (status == NonconformanceStatus.Closed)
            {
                closedAt = created.AddHours(6 + _rng.Next(96));
                if (closedAt > _now) closedAt = _now;
            }

            return new NonconformanceDto
            {
                DeviceId = dev.Id,
                DeviceName = dev.Name,
                BatchNo = $"B{created:yyMMdd}-{1 + _rng.Next(3)}",
                ProductCode = Products[_rng.Next(Products.Length)],
                DefectName = StandaloneDefects[_rng.Next(StandaloneDefects.Length)],
                Description = StandaloneDescriptions[_rng.Next(StandaloneDescriptions.Length)],
                Severity = (NonconformanceSeverity)_rng.Next(3),
                Qty = 1 + _rng.Next(8),
                Disposition = (NonconformanceDisposition)_rng.Next(5),
                Status = status,
                Owner = Owners[_rng.Next(Owners.Length)],
                RootCause = RootCauses[_rng.Next(RootCauses.Length)],
                Action = Actions[_rng.Next(Actions.Length)],
                CreatedBy = Inspectors[_rng.Next(Inspectors.Length)],
                CreatedAt = created,
                UpdatedAt = closedAt ?? created,
                ClosedAt = closedAt,
            };
        }

        // ── 小工具 ──

        private QualityInspectionType PickType()
        {
            // IPQC 40% / FQC 25% / OQC 15% / IQC 12% / 首件 8%
            var roll = _rng.Next(100);
            return roll < 40 ? QualityInspectionType.IPQC
                : roll < 65 ? QualityInspectionType.FQC
                : roll < 80 ? QualityInspectionType.OQC
                : roll < 92 ? QualityInspectionType.IQC
                : QualityInspectionType.FirstArticle;
        }

        private QualityInspectionStatus PickStatus(int daysAgo)
        {
            var roll = _rng.NextDouble();
            if (daysAgo <= 1)
                return roll < 0.55 ? QualityInspectionStatus.Open
                    : roll < 0.95 ? QualityInspectionStatus.Closed
                    : QualityInspectionStatus.Void;
            return roll < 0.08 ? QualityInspectionStatus.Open
                : roll < 0.96 ? QualityInspectionStatus.Closed
                : QualityInspectionStatus.Void;
        }

        private List<(ItemTemplate Template, int ItemIndex)> PickItems(QualityInspectionType type, int count)
        {
            // 各类型起点错开 + 随机步长抽取，保证同类型检验项组合有变化且不重复
            var start = (int)type * 2 + _rng.Next(Items.Length);
            var step = 1 + _rng.Next(2);
            List<(ItemTemplate, int)> picked = [];
            for (var i = 0; picked.Count < count && i < Items.Length * 2; i++)
            {
                var idx = (start + i * step) % Items.Length;
                if (picked.All(p => p.Item2 != idx))
                    picked.Add((Items[idx], idx));
            }
            return picked;
        }

        private double AnomalyShift(int deviceIndex, int itemIndex, int daysAgo, double sigma)
        {
            foreach (var w in _anomalies)
            {
                if (w.DeviceIndex != deviceIndex || w.ItemIndex != itemIndex)
                    continue;
                var age = _days - 1 - daysAgo; // 窗口内按"第几天"比较
                if (age >= w.StartDay && age < w.StartDay + w.LengthDays)
                    return w.ShiftSigma * sigma;
            }
            return 0;
        }

        private bool IsInAnomaly(int deviceIndex, int itemIndex, int daysAgo)
            => AnomalyShift(deviceIndex, itemIndex, daysAgo, 1.0) != 0;

        private static double WorstOvershoot(ItemTemplate template, IReadOnlyList<double> values)
        {
            var worst = 0.0;
            foreach (var v in values)
            {
                if (template.Usl.HasValue && v > template.Usl.Value)
                {
                    var denom = Math.Max(template.Usl.Value - template.Nominal, template.Sigma);
                    worst = Math.Max(worst, (v - template.Usl.Value) / denom);
                }
                if (template.Lsl.HasValue && v < template.Lsl.Value)
                {
                    var denom = Math.Max(template.Nominal - template.Lsl.Value, template.Sigma);
                    worst = Math.Max(worst, (template.Lsl.Value - v) / denom);
                }
            }
            return worst;
        }

        /// <summary>近似标准正态（3 个均匀和），±3σ，够仿真用。</summary>
        private double Gauss()
            => (_rng.NextDouble() + _rng.NextDouble() + _rng.NextDouble() - 1.5) * 2.0;
    }
}

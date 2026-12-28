using Kanban.Collector.Core.Models;
using Kanban.Collector.Core.Entities;
using Kanban.Collector.Core.Mapping;
using Kanban.Client;
using Kanban.Collector.Core.Data;
using Kanban.Collector.Core.Services;
using Kanban.Collector.Core.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MainAPP.Services;

/// <summary>
/// 应用基础设施注册。生产宿主和测试宿主共享此注册入口，环境差异只覆盖设置和对话框实现。
/// </summary>
public static class MainAppServiceCollectionExtensions
{
    public static IServiceCollection AddMainAppCoreServices(
        this IServiceCollection services,
        AppSettings? appSettings = null)
    {
        // ──────────── 采集/存储核心服务（单一共享入口，与 Kanban.Collector 复用，避免漏注册） ────────────
        services.AddKanbanDataServices(appSettings);

        // ──────────── WPF 绑定同步（UI 进程专属，Core 去 WPF 化收口） ────────────
        // Core 仓库集合（Devices/Runtimes/WorkOrders/Recipes）由后台采集线程写入、UI 线程绑定；
        // EnableCollectionSynchronization 是 WPF API，只在 MainAPP 注册（无头 Collector 走
        // AddKanbanDataServices 不注册）。随宿主启动执行，早于任何视图实例化/绑定。
        services.AddHostedService<WpfCollectionBindingRegistrar>();

        // ──────────── 报警声音通知（UI 进程专属，Core 去 WPF 化收口） ────────────
        // SystemSounds 位于 WPF 的 WindowsBase，实现放 MainAPP；Collector 不注册（静默）。
        services.AddSingleton<IAlarmSessionMute, AlarmSessionMute>();
        services.AddSingleton<IAlarmNotificationChannel, SystemAlarmNotificationChannel>();

        // ──────────── 用户与权限（RBAC）────────────
        services.AddSingleton<UserStore>();
        services.AddSingleton<UserSession>();
        services.AddSingleton<IAuthorizationService, AuthorizationService>();

        services.AddSingleton<LicenseManager.Services.LicenseStore>();
        services.AddSingleton<LicenseManager.Services.TrialRegistryBackup>();
        services.AddSingleton<LicenseManager.Services.TrialTracker>();
        services.AddSingleton<LicenseManager.Services.ActivationAttemptTracker>();
        services.AddSingleton<LicenseManager.Services.LicenseGate>();
        services.AddTransient<LicenseManager.ViewModels.ActivationViewModel>();

        // ──────────── 工单 / 复盘 / 报表（MainAPP 侧业务服务） ────────────
        services.AddSingleton<IWorkOrderService, WorkOrderService>();
        services.AddSingleton<IQualityService, QualityService>();
        services.AddSingleton<QualitySpecTemplateStore>();
        services.AddSingleton<IProductionReviewDataService, ProductionReviewDataService>();
        services.AddSingleton<IProductionReviewMetricsService, ProductionReviewMetricsService>();
        services.AddSingleton<IProductionReviewAlarmAnalysisService, ProductionReviewAlarmAnalysisService>();
        services.AddSingleton<IProductionReviewStatusTimelineService, ProductionReviewStatusTimelineService>();
        services.AddSingleton<IProductionReviewHealthScoreService, ProductionReviewHealthScoreService>();
        services.AddSingleton<IProductionReviewAnalysisService>(sp => new ProductionReviewAnalysisService(
            sp.GetRequiredService<IProductionReviewDataService>(),
            sp.GetRequiredService<DefectHistoryStore>(),
            sp.GetRequiredService<WorkOrderRepository>(),
            sp.GetRequiredService<IProductionReviewAlarmAnalysisService>(),
            sp.GetRequiredService<IProductionReviewStatusTimelineService>(),
            sp.GetRequiredService<IProductionReviewHealthScoreService>()));
        services.AddSingleton<IProductionReviewCsvExportService, ProductionReviewCsvExportService>();
        services.AddSingleton<IProductionReviewChartService, ProductionReviewChartService>();
        services.AddSingleton<IProductionReviewPdfService, ProductionReviewPdfService>();
        // 2026-09-02 拆分（P1-9）：概览页数据聚合服务（从 OverviewViewModel.QueryData 抽出）
        services.AddSingleton<IOverviewDashboardService>(sp => new OverviewDashboardService(
            sp.GetRequiredService<IProductionReviewDataService>(),
            sp.GetRequiredService<IProductionReviewMetricsService>(),
            sp.GetRequiredService<IProductionReviewAnalysisService>(),
            sp.GetRequiredService<DefectHistoryStore>(),
            sp.GetRequiredService<AppSettings>()));
        services.AddSingleton<ProductionDailyReportService>();
        services.AddSingleton<GpuUsageMonitor>();
        services.AddSingleton<SystemResourceMonitor>();
        services.AddSingleton<IDeviceSelectionService, DeviceSelectionService>();
        services.AddSingleton<DeviceConfigIOService>();
        services.AddSingleton<DevicePlcCommandHandler>();
        services.AddSingleton<AlarmCsvIOService>();
        services.AddSingleton<DefectCsvIOService>();
        services.AddSingleton<CounterAlarmCsvIOService>();
        services.AddSingleton<DataSourceCsvIOService>();
        services.AddSingleton<RecipeJsonIOService>();

        // ──────────── Remote 模式数据链路（展示端瘦身） ────────────
        // KanbanDataClient 来自共享库 Kanban.Client（构造解耦：只收 HubUrl 字符串，不依赖 AppSettings/WPF）
        services.AddSingleton<KanbanDataClient>(sp => new KanbanDataClient(
            sp.GetRequiredService<AppSettings>().CollectorHubUrl,
            sp.GetRequiredService<ILogger<KanbanDataClient>>()));
        services.AddSingleton<KanbanAdminClient>(sp => new KanbanAdminClient(
            sp.GetRequiredService<AppSettings>().CollectorHubUrl,
            sp.GetRequiredService<ILogger<KanbanDataClient>>()));
        services.AddSingleton<IKanbanAdminClient>(sp => sp.GetRequiredService<KanbanAdminClient>());
        services.AddSingleton<IRemoteDeviceConfigurationStore, RemoteDeviceConfigurationStore>();
        services.AddSingleton<IRemoteRecipeStore, RemoteRecipeStore>();
        services.AddSingleton<IRemoteWorkOrderStore, RemoteWorkOrderStore>();
        services.AddSingleton<RemoteAuditService>();
        services.AddSingleton<IAuditService>(sp =>
            sp.GetRequiredService<IRuntimeMode>().IsRemote
                ? sp.GetRequiredService<RemoteAuditService>()
                : sp.GetRequiredService<AuditService>());
        services.AddSingleton<RemoteRuntimeSink>();
        // 历史查询路由代理：Local 委托 HistoryService（SQLite），Remote 走 SignalR。
        // ⚠️ 刻意行为：以下 6 个接口**无条件**重定向到 RemoteHistoryQueryService（后注册覆盖
        // AddKanbanDataServices 中的本地实现，依赖 MS DI"后注册胜出"语义）。
        // 代理内部按 IRuntimeMode.IsRemote 分派：Local → 本地 HistoryService；Remote → SignalR 查询。
        // 因此本地实现（HistoryService/ProductionHistoryStore/AlarmHistoryStore 等）仍须保留注册，
        // 作为代理的依赖（Local 分派目标）。新增历史接口时须在此同步重定向。
        services.AddSingleton<RemoteHistoryQueryService>();
        services.AddSingleton<IHistoryService>(sp => sp.GetRequiredService<RemoteHistoryQueryService>());
        services.AddSingleton<IProductionHistoryReader>(sp => sp.GetRequiredService<RemoteHistoryQueryService>());
        services.AddSingleton<IAlarmHistoryService>(sp => sp.GetRequiredService<RemoteHistoryQueryService>());
        services.AddSingleton<IStatusTransitionHistoryService>(sp => sp.GetRequiredService<RemoteHistoryQueryService>());
        services.AddSingleton<IWorkOrderProductionBatchQuery>(sp => sp.GetRequiredService<RemoteHistoryQueryService>());
        services.AddSingleton<IDefectHistoryReader>(sp => sp.GetRequiredService<RemoteHistoryQueryService>());
        // SN 序列号追溯：同样经 RemoteHistoryQueryService 路由（Local → 本地 SnEventStore；Remote → SignalR 查询）。
        // Remote 模式下 ISnEventStore.Append 为忽略（采集只在 Collector 进程发生），查询走 QuerySnEventsAsync。
        services.AddSingleton<ISnEventStore>(sp => sp.GetRequiredService<RemoteHistoryQueryService>());

        services.AddSingleton<AssistantFactSheet>();
        services.AddSingleton<IAssistantFactSheet>(sp => sp.GetRequiredService<AssistantFactSheet>());
        services.AddSingleton<AssistantQueryEngine>();
        services.AddSingleton<IAssistantQueryEngine>(sp => sp.GetRequiredService<AssistantQueryEngine>());
        // AI 业务写入：默认只读 + 分级审批（L0 只读 / L1 自动记录 / L2 人工确认 / L3 禁止）。
        services.AddSingleton<AssistantActionStore>();
        services.AddSingleton<AssistantActionAuditService>();
        services.AddSingleton<IAssistantActionApprovalService>(sp => new AssistantActionApprovalService(
            sp.GetService<IAssistantActionApprover>(),
            sp.GetRequiredService<AssistantActionAuditService>()));
        // ──────────── AI 报警根因分析（P0-05）────────────
        // 报警事件聚类 + 首发报警 + 历史共现/条件概率/序列匹配 + 维修反馈闭环。
        services.AddSingleton<DiagnosisFeedbackStore>();
        services.AddSingleton<RootCauseAnalyzer>(sp => new RootCauseAnalyzer(
            sp.GetRequiredService<IHistoryService>(),
            sp.GetService<DeviceRepository>(),
            sp.GetRequiredService<DiagnosisFeedbackStore>(),
            sp.GetRequiredService<AppSettings>()));
        // ──────────── AI 设备知识库（P1-01）────────────
        // 独立目录 AI/：knowledge.db（SQLite FTS5 全文索引）+ documents/ + indexes/ + attachments/。
        // 资料按客户编号严格隔离，检索完全离线，结果带文件名称与页码/章节出处。
        services.AddSingleton<KnowledgeStore>();
        services.AddSingleton(sp => new KnowledgeBaseService(sp.GetRequiredService<KnowledgeStore>()));
        services.AddSingleton(sp => new DeviceMaintenanceAssistantService(
            sp.GetRequiredService<KnowledgeBaseService>(),
            sp.GetService<DeviceRepository>(),
            sp.GetService<FaultCaseStore>(),
            sp.GetService<IAlarmHistoryService>()));
        // ──────────── AI 历史维修经验自动积累（P1-02）────────────
        // 独立 SQLite 库 AI/repair_experience.db：AI_FaultCases / AI_FaultEvidence / AI_RepairActions /
        // AI_RepairResults / AI_CaseFeedback / AI_CaseSimilarity / AI_KnowledgeVersion。
        services.AddSingleton<FaultCaseStore>();
        services.AddSingleton(sp => new FaultExperienceService(
            sp.GetRequiredService<FaultCaseStore>(),
            sp.GetRequiredService<IHistoryService>(),
            sp.GetRequiredService<RootCauseAnalyzer>(),
            sp.GetService<DeviceRepository>(),
            sp.GetRequiredService<KnowledgeBaseService>()));
        services.AddSingleton<IAssistantActionService>(sp => new AssistantActionService(
            sp.GetRequiredService<AssistantActionStore>(),
            sp.GetRequiredService<IAssistantActionApprovalService>(),
            sp.GetRequiredService<AssistantActionAuditService>(),
            sp.GetRequiredService<DeviceRepository>(),
            sp.GetRequiredService<RootCauseAnalyzer>(),
            sp.GetRequiredService<DiagnosisFeedbackStore>(),
            sp.GetRequiredService<KnowledgeBaseService>(),
            sp.GetRequiredService<FaultExperienceService>()));
        // AI 助手记忆：当前对话在会话内，短期记忆（默认 7 天可配置）/用户记忆/设备记忆落盘到 assistant_memory.json。
        services.AddSingleton<AssistantMemoryStore>();
        services.AddSingleton<AssistantMemoryService>();
        // P1-07：模型路由、查询缓存、执行度量（耗时 / 调用次数 / Token）。
        services.AddSingleton<AssistantQueryCache>();
        services.AddSingleton<AssistantExecutionMetrics>();
        services.AddSingleton<AssistantModelRouter>();
        // P1-08：AI 助手界面（主动发现 / 故障诊断 / 分析报告 / 设备知识库 / 回答反馈）。
        services.AddSingleton<AssistantReportService>();
        services.AddSingleton(sp => new AssistantFeedbackStore(sp.GetRequiredService<AppSettings>()));
        // P1-03：生产损失及经济价值分析（四类损失拆解 + 改善机会自动排名 + 收益估算与估算前提）。
        services.AddSingleton<ProductionLossAnalyzer>(sp => new ProductionLossAnalyzer(
            sp.GetRequiredService<IProductionHistoryReader>(),
            sp.GetRequiredService<IStatusTransitionHistoryService>(),
            sp.GetRequiredService<IAlarmHistoryService>(),
            sp.GetRequiredService<DeviceRepository>(),
            sp.GetRequiredService<AppSettings>()));
        services.AddSingleton(sp => new LineBottleneckAnalyzerService(
            sp.GetRequiredService<AppSettings>(),
            sp.GetRequiredService<DeviceRepository>(),
            sp.GetRequiredService<IHistoryService>(),
            sp.GetService<ISnEventStore>()));
        // P1-05：AI 质量分析（10 个专项工具 + 不良率升高综合排查），只读、复用现有单源服务。
        services.AddSingleton<IQualityAnalysisData>(sp => new QualityAnalysisDataLoader(
            sp.GetRequiredService<IQualityService>(),
            sp.GetRequiredService<IProductionHistoryReader>(),
            sp.GetRequiredService<IAlarmHistoryService>(),
            sp.GetRequiredService<IDefectHistoryReader>(),
            sp.GetRequiredService<WorkOrderRepository>(),
            sp.GetRequiredService<DeviceRepository>(),
            sp.GetService<ISnEventStore>(),
            sp.GetService<KnowledgeBaseService>()));
        services.AddSingleton(sp => new QualityAnalysisService(
            sp.GetRequiredService<IQualityAnalysisData>(),
            sp.GetRequiredService<AppSettings>()));
        services.AddSingleton<AssistantToolBroker>(sp => new AssistantToolBroker(
            sp.GetRequiredService<IAssistantQueryEngine>(),
            sp.GetRequiredService<IAssistantFactSheet>(),
            sp.GetRequiredService<IAuthorizationService>(),
            sp.GetRequiredService<IAssistantSqlExecutor>(),
            sp.GetRequiredService<IAssistantFileReader>(),
            sp.GetRequiredService<IAssistantWebTools>(),
            sp.GetRequiredService<IAssistantActionService>(),
            sp.GetRequiredService<AssistantMemoryService>(),
            sp.GetRequiredService<RootCauseAnalyzer>(),
            sp.GetRequiredService<AssistantQueryCache>(),
            sp.GetRequiredService<KnowledgeBaseService>(),
            sp.GetRequiredService<FaultExperienceService>(),
            reports: sp.GetRequiredService<AssistantReportRepository>(),
            lossAnalysis: sp.GetRequiredService<ProductionLossAnalyzer>(),
            qualityAnalysis: sp.GetRequiredService<QualityAnalysisService>(),
            maintenanceAssistant: sp.GetService<DeviceMaintenanceAssistantService>(),
            lineBottleneck: sp.GetService<LineBottleneckAnalyzerService>()));
        services.AddSingleton<IAssistantToolBroker>(sp => sp.GetRequiredService<AssistantToolBroker>());
        services.AddSingleton(sp => new AssistantSqlExecutor(
            sp.GetRequiredService<AppSettings>(),
            sp.GetRequiredService<ILogger<AssistantSqlExecutor>>(),
            AssistantActionPolicy.Default,
            sp.GetRequiredService<IAssistantActionApprovalService>(),
            sp.GetRequiredService<AssistantActionAuditService>()));
        services.AddSingleton<IAssistantSqlExecutor>(sp => sp.GetRequiredService<AssistantSqlExecutor>());
        services.AddSingleton<AssistantFileReader>();
        services.AddSingleton<IAssistantFileReader>(sp => sp.GetRequiredService<AssistantFileReader>());
        services.AddSingleton<AssistantWebTools>();
        services.AddSingleton<IAssistantWebTools>(sp => sp.GetRequiredService<AssistantWebTools>());
        services.AddSingleton<AssistantContextStore>();
        services.AddSingleton<IAssistantQuestionTally, AssistantQuestionTally>();
        services.AddSingleton<ILocalLlamaChatClient, LocalLlamaChatClient>();

        // ──────────── AI 主动异常检测（P0-03）────────────
        // 本地规则/统计检测 + 去重 + 可选大模型解释 + 主动提醒；不依赖 AI 对话窗口。
        services.AddSingleton<ProductionBaselineService>();
        services.AddSingleton<AnomalySeverityEvaluator>();
        services.AddSingleton<AnomalyDeduplicator>();
        services.AddSingleton<AnomalyDetectionEngine>(sp => new AnomalyDetectionEngine(
            sp.GetRequiredService<IHistoryService>(),
            sp.GetRequiredService<ProductionBaselineService>(),
            sp.GetRequiredService<AnomalySeverityEvaluator>(),
            sp.GetService<WorkOrderRepository>(),
            sp.GetRequiredService<AppSettings>()));
        services.AddSingleton<AnomalyNotificationService>(sp => new AnomalyNotificationService(
            sp.GetService<ILocalLlamaChatClient>(),
            sp.GetRequiredService<AppSettings>(),
            sp.GetService<IDialogService>()));
        services.AddSingleton<AssistantMonitoringService>();

        // ──────────── AI 交接班报告（P0-06）────────────
        // 自动读取班次配置 + 跨天班次 + 每班仅一份正式报告 + 重启补生成 + 历史查看/导出；
        // 大模型不可用时回退到规则版基础统计报告。
        services.AddSingleton<AssistantReportRepository>();
        services.AddSingleton<AssistantShiftReportService>();
        services.AddSingleton<AssistantDailyReportService>();
        services.AddSingleton<AssistantWeeklyReportService>();
        services.AddSingleton<AssistantReportScheduler>();

        return services;
    }
}

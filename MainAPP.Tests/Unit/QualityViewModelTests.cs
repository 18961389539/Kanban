using System.IO;
using Kanban.Collector.Core.Data;
using Kanban.Collector.Core.Models;
using Kanban.Collector.Core.Services;
using Kanban.Contracts.Dtos;
using Kanban.Contracts.Enums;
using MainAPP.Services;
using MainAPP.ViewModels;
using Xunit;

namespace MainAPP.Tests.Unit;

/// <summary>
/// 质量管理页 ViewModel 的 P0 行为测试（纯内存替身，不触碰 SQLite / WPF 窗口）：
/// - 已关闭/已作废检验单锁定（编辑/关闭/删除禁用），作废需工程师及以上；
/// - 待判定检验单不可关闭（前端拦截，不落服务调用）；
/// - NCR 关闭走关闭对话框并透传处置/原因/措施/负责人；已关闭 NCR 禁用编辑/开始/关闭；
/// - 本地模式写操作补记审计，远程模式不重复记（由 Collector 管理 Hub 统一记）。
/// </summary>
[Trait("Category", "Unit")]
[Trait("Speed", "Fast")]
[Trait("Requires", "None")]
public sealed class QualityViewModelTests : IDisposable
{
    private readonly string _tempDir;
    private readonly DeviceRepository _deviceRepo;

    public QualityViewModelTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "KanbanQualityVm_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _deviceRepo = new DeviceRepository(new AppSettings { ConfigDirectory = _tempDir });
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_tempDir, true);
        }
        catch
        {
            // 临时目录清理失败不影响测试结论
        }
    }

    // ──────────── 测试夹具 ────────────

    private sealed class FakeQualityService : IQualityService
    {
        public bool IsRemote { get; set; }
        public List<QualityInspectionDto> Inspections { get; } = [];
        public List<NonconformanceDto> Nonconformances { get; } = [];
        public List<string> Calls { get; } = [];
        public List<QualityInspectionQueryRequest> InspectionQueries { get; } = [];
        public List<NonconformanceQueryRequest> NcrQueries { get; } = [];
        public List<QualitySpcChartRequest> SpcRequests { get; } = [];
        public QualitySpcChartResponse? SpcChartResult { get; set; }
        public List<QualityCapabilityRowDto> OverviewCapabilities { get; } = [];
        public int? OverviewCapabilityTotal { get; set; }
        public List<QualityTrendPointDto> OverviewTrend { get; } = [];
        public QualityInspectionQueryRequest? LastInspectionQuery => InspectionQueries.LastOrDefault();
        public NonconformanceQueryRequest? LastNcrQuery => NcrQueries.LastOrDefault();
        public (int Id, NonconformanceStatus Status, NonconformanceDisposition? Disposition, string? RootCause, string? Action, string? Owner)? LastStatusUpdate { get; private set; }
        private int _nextInspectionId = 1;
        private int _nextNcrId = 1;

        public Task<QualityOverviewDto> GetOverviewAsync(QualityOverviewRequest request, CancellationToken ct = default)
        {
            var items = Inspections.Where(x => x.Status != QualityInspectionStatus.Void).ToList();
            var pass = items.Count(x => x.Result == QualityInspectionResult.Pass);
            var fail = items.Count(x => x.Result == QualityInspectionResult.Fail);
            return Task.FromResult(new QualityOverviewDto
            {
                From = request.From ?? DateTime.Today,
                To = request.To ?? DateTime.Now,
                InspectionCount = items.Count,
                PassCount = pass,
                FailCount = fail,
                PendingCount = items.Count(x => x.Result == QualityInspectionResult.Pending),
                OpenInspectionCount = items.Count(x => x.Status == QualityInspectionStatus.Open),
                PassRate = pass + fail > 0 ? (double)pass / (pass + fail) : 0,
                NonconformanceCount = Nonconformances.Count,
                OpenNonconformanceCount = Nonconformances.Count(x => x.Status != NonconformanceStatus.Closed),
                NonconformanceQty = Nonconformances.Sum(x => x.Qty),
                Capabilities = OverviewCapabilities.ToList(),
                CapabilityTotal = OverviewCapabilityTotal ?? OverviewCapabilities.Count,
                Trend = OverviewTrend.ToList(),
            });
        }

        public Task<QualityInspectionQueryResponse> QueryInspectionsAsync(QualityInspectionQueryRequest request, CancellationToken ct = default)
        {
            InspectionQueries.Add(request);
            return Task.FromResult(new QualityInspectionQueryResponse
            {
                Total = Inspections.Count,
                Page = request.Page,
                PageSize = request.PageSize,
                Items = Inspections.ToList(),
            });
        }

        public Task<QualityInspectionDto?> GetInspectionAsync(int id, CancellationToken ct = default)
            => Task.FromResult(InspectionQueryableOrNull(Inspections.FirstOrDefault(x => x.Id == id)));

        public Task<QualityInspectionDto> SaveInspectionAsync(QualityInspectionDto inspection, CancellationToken ct = default)
        {
            Calls.Add(inspection.Id > 0 ? "UpdateInspection" : "NewInspection");
            if (inspection.Id > 0)
            {
                var index = Inspections.FindIndex(x => x.Id == inspection.Id);
                if (index >= 0) Inspections[index] = inspection;
                return Task.FromResult(inspection);
            }
            var id = _nextInspectionId++;
            var saved = inspection with
            {
                Id = id,
                InspectionNo = string.IsNullOrWhiteSpace(inspection.InspectionNo) ? $"QI-TEST-{id:000}" : inspection.InspectionNo,
                Result = inspection.Items.Any(i => i.Result == QualityInspectionResult.Fail)
                    ? QualityInspectionResult.Fail
                    : inspection.Items.All(i => i.Result == QualityInspectionResult.Pass) && inspection.Items.Count > 0
                        ? QualityInspectionResult.Pass
                        : QualityInspectionResult.Pending,
            };
            Inspections.Add(saved);
            return Task.FromResult(saved);
        }

        public Task<QualityInspectionDto?> CloseInspectionAsync(int id, CancellationToken ct = default)
        {
            Calls.Add("CloseInspection");
            var index = Inspections.FindIndex(x => x.Id == id);
            if (index < 0) return Task.FromResult<QualityInspectionDto?>(null);
            var closed = Inspections[index] with { Status = QualityInspectionStatus.Closed, ClosedAt = DateTime.Now };
            Inspections[index] = closed;
            return Task.FromResult<QualityInspectionDto?>(closed);
        }

        public Task<QualityInspectionDto?> VoidInspectionAsync(int id, CancellationToken ct = default)
        {
            Calls.Add("VoidInspection");
            var index = Inspections.FindIndex(x => x.Id == id);
            if (index < 0) return Task.FromResult<QualityInspectionDto?>(null);
            var voided = Inspections[index] with { Status = QualityInspectionStatus.Void, ClosedAt = DateTime.Now };
            Inspections[index] = voided;
            return Task.FromResult<QualityInspectionDto?>(voided);
        }

        public Task DeleteInspectionAsync(int id, CancellationToken ct = default)
        {
            Calls.Add("DeleteInspection");
            Inspections.RemoveAll(x => x.Id == id);
            return Task.CompletedTask;
        }

        public Task<NonconformanceQueryResponse> QueryNonconformancesAsync(NonconformanceQueryRequest request, CancellationToken ct = default)
        {
            NcrQueries.Add(request);
            return Task.FromResult(new NonconformanceQueryResponse
            {
                Total = Nonconformances.Count,
                Page = request.Page,
                PageSize = request.PageSize,
                Items = Nonconformances.ToList(),
            });
        }

        public Task<QualitySpcChartResponse?> GetSpcChartAsync(QualitySpcChartRequest request, CancellationToken ct = default)
        {
            SpcRequests.Add(request);
            return Task.FromResult(SpcChartResult);
        }

        public Task<NonconformanceDto> SaveNonconformanceAsync(NonconformanceDto nonconformance, CancellationToken ct = default)
        {
            Calls.Add(nonconformance.Id > 0 ? "UpdateNcr" : "NewNcr");
            if (nonconformance.Id > 0)
            {
                var index = Nonconformances.FindIndex(x => x.Id == nonconformance.Id);
                if (index >= 0) Nonconformances[index] = nonconformance;
                return Task.FromResult(nonconformance);
            }
            var id = _nextNcrId++;
            var saved = nonconformance with
            {
                Id = id,
                NcrNo = string.IsNullOrWhiteSpace(nonconformance.NcrNo) ? $"NCR-TEST-{id:000}" : nonconformance.NcrNo,
            };
            Nonconformances.Add(saved);
            return Task.FromResult(saved);
        }

        public Task<NonconformanceDto?> UpdateNonconformanceStatusAsync(
            int id,
            NonconformanceStatus status,
            NonconformanceDisposition? disposition,
            string? rootCause,
            string? action,
            string? owner = null,
            CancellationToken ct = default)
        {
            Calls.Add("UpdateNonconformanceStatus");
            LastStatusUpdate = (id, status, disposition, rootCause, action, owner);
            var index = Nonconformances.FindIndex(x => x.Id == id);
            if (index < 0) return Task.FromResult<NonconformanceDto?>(null);
            var current = Nonconformances[index];
            var updated = current with
            {
                Status = status,
                Disposition = disposition ?? current.Disposition,
                RootCause = rootCause is not null ? rootCause : current.RootCause,
                Action = action is not null ? action : current.Action,
                Owner = owner is not null ? owner : current.Owner,
                ClosedAt = status == NonconformanceStatus.Closed ? current.ClosedAt ?? DateTime.Now : null,
            };
            Nonconformances[index] = updated;
            return Task.FromResult<NonconformanceDto?>(updated);
        }

        private static QualityInspectionDto? InspectionQueryableOrNull(QualityInspectionDto? value) => value;
    }

    private sealed class FakeQualityDialogService : IQualityDialogService
    {
        public QualityInspectionDto? InspectionEditorResult { get; set; }
        public NonconformanceDto? NonconformanceEditorResult { get; set; }
        public NonconformanceDto? NcrCloseEditorResult { get; set; }
        public bool EchoNonconformanceTemplate { get; set; }
        public NonconformanceDto? LastNonconformanceTemplate { get; private set; }
        public List<QualitySpcChartResponse> SpcCharts { get; } = [];
        public int InspectionEditorCalls { get; private set; }
        public int NonconformanceEditorCalls { get; private set; }
        public int NcrCloseEditorCalls { get; private set; }

        public QualityInspectionDto? ShowInspectionEditor(
            QualityInspectionDto? template, IReadOnlyList<(string Id, string Name)> devices)
        {
            InspectionEditorCalls++;
            return InspectionEditorResult;
        }

        public NonconformanceDto? ShowNonconformanceEditor(
            NonconformanceDto? template, IReadOnlyList<(string Id, string Name)> devices)
        {
            NonconformanceEditorCalls++;
            LastNonconformanceTemplate = template;
            return EchoNonconformanceTemplate ? template : NonconformanceEditorResult;
        }

        public NonconformanceDto? ShowNcrCloseEditor(
            NonconformanceDto template, IReadOnlyList<(string Id, string Name)> devices)
        {
            NcrCloseEditorCalls++;
            return NcrCloseEditorResult;
        }

        public void ShowSpcChart(QualitySpcChartResponse data) => SpcCharts.Add(data);
    }

    private sealed class FakeAuditService : IAuditService
    {
        public List<(string Action, string? TargetType, string? TargetId, bool Succeeded, string? Detail, string? OperatorName)> Records { get; } = [];

        public void Record(
            string action, string? targetType = null, string? targetId = null, bool succeeded = true,
            string? detail = null, string? operatorName = null, string? beforeJson = null, string? afterJson = null)
            => Records.Add((action, targetType, targetId, succeeded, detail, operatorName));

        public (List<Kanban.Collector.Core.Entities.AuditEntry> Items, int Total) QueryPaged(
            DateTime from, DateTime to, string? operatorName, string? action, string? targetType,
            bool? succeeded, int page, int pageSize) => ([], 0);

        public (int Succeeded, int Failed) CountByResult(
            DateTime from, DateTime to, string? operatorName, string? action, string? targetType, bool? succeeded)
            => (0, 0);

        public (List<Kanban.Collector.Core.Entities.AuditEntry> Items, int Total) QueryAll(
            DateTime from, DateTime to, string? operatorName, string? action, string? targetType,
            bool? succeeded, int maxResults = 10000) => ([], 0);

        public int CleanupOldEntries(int retentionDays = 365) => 0;

        public Kanban.Collector.Core.Services.AuditChainReport VerifyChain()
            => new(true, 0);

        public int DroppedCount => 0;
    }

    private sealed record VmHarness(
        QualityViewModel Vm,
        FakeQualityService Service,
        FakeQualityDialogService Dialogs,
        FakeDialogService Dialog,
        UserSession Session);

    private VmHarness CreateVm(UserRole role = UserRole.Engineer, bool isRemote = false)
    {
        var service = new FakeQualityService { IsRemote = isRemote };
        var dialogs = new FakeQualityDialogService();
        var dialog = new FakeDialogService();
        var session = new UserSession();
        session.Login(new User { Username = "tester", DisplayName = "测试员", Role = role });
        var vm = new QualityViewModel(service, dialogs, _deviceRepo, dialog, session);
        return new VmHarness(vm, service, dialogs, dialog, session);
    }

    private static QualityInspectionDto Inspection(
        int id,
        QualityInspectionStatus status = QualityInspectionStatus.Open,
        QualityInspectionResult result = QualityInspectionResult.Pass) => new()
    {
        Id = id,
        InspectionNo = $"QI-TEST-{id:000}",
        DeviceId = "dev-1",
        DeviceName = "设备1",
        Type = QualityInspectionType.IPQC,
        Status = status,
        Result = result,
        Inspector = "tester",
    };

    private static NonconformanceDto Ncr(
        int id,
        NonconformanceStatus status = NonconformanceStatus.Open) => new()
    {
        Id = id,
        NcrNo = $"NCR-TEST-{id:000}",
        DeviceId = "dev-1",
        DeviceName = "设备1",
        DefectName = "划伤",
        Severity = NonconformanceSeverity.Major,
        Qty = 1,
        Disposition = NonconformanceDisposition.Pending,
        Status = status,
        Owner = "张三",
        RootCause = "刀具磨损",
        Action = "更换刀具",
    };

    // ──────────── 检验单锁定与按钮可用性 ────────────

    [Fact]
    public async Task ClosedInspection_DisablesEditCloseDelete_ButAllowsVoidForEngineer()
    {
        var h = CreateVm(UserRole.Engineer);
        h.Service.Inspections.Add(Inspection(1, QualityInspectionStatus.Closed));
        await h.Vm.RefreshCommand.ExecuteAsync(null);
        h.Vm.SelectedInspection = h.Vm.Inspections.Single();

        Assert.False(h.Vm.EditInspectionCommand.CanExecute(null));
        Assert.False(h.Vm.CloseInspectionCommand.CanExecute(null));
        Assert.False(h.Vm.DeleteInspectionCommand.CanExecute(null));
        Assert.True(h.Vm.VoidInspectionCommand.CanExecute(null));
    }

    [Fact]
    public async Task VoidedInspection_DisablesAllInspectionCommands()
    {
        var h = CreateVm(UserRole.Engineer);
        h.Service.Inspections.Add(Inspection(1, QualityInspectionStatus.Void));
        await h.Vm.RefreshCommand.ExecuteAsync(null);
        h.Vm.SelectedInspection = h.Vm.Inspections.Single();

        Assert.False(h.Vm.EditInspectionCommand.CanExecute(null));
        Assert.False(h.Vm.CloseInspectionCommand.CanExecute(null));
        Assert.False(h.Vm.DeleteInspectionCommand.CanExecute(null));
        Assert.False(h.Vm.VoidInspectionCommand.CanExecute(null));
    }

    [Fact]
    public async Task OpenInspection_OperatorCanEditAndClose_ButCannotDeleteOrVoid()
    {
        var h = CreateVm(UserRole.Operator);
        h.Service.Inspections.Add(Inspection(1));
        await h.Vm.RefreshCommand.ExecuteAsync(null);
        h.Vm.SelectedInspection = h.Vm.Inspections.Single();

        Assert.True(h.Vm.EditInspectionCommand.CanExecute(null));
        Assert.True(h.Vm.CloseInspectionCommand.CanExecute(null));
        Assert.False(h.Vm.DeleteInspectionCommand.CanExecute(null));
        Assert.False(h.Vm.VoidInspectionCommand.CanExecute(null));
    }

    [Fact]
    public async Task OpenInspection_EngineerCanDelete()
    {
        var h = CreateVm(UserRole.Engineer);
        h.Service.Inspections.Add(Inspection(1));
        await h.Vm.RefreshCommand.ExecuteAsync(null);
        h.Vm.SelectedInspection = h.Vm.Inspections.Single();

        Assert.True(h.Vm.EditInspectionCommand.CanExecute(null));
        Assert.True(h.Vm.CloseInspectionCommand.CanExecute(null));
        Assert.True(h.Vm.DeleteInspectionCommand.CanExecute(null));
        Assert.True(h.Vm.VoidInspectionCommand.CanExecute(null));
    }

    [Fact]
    public async Task RoleGrant_RefreshesDeleteAndVoidCanExecute()
    {
        var h = CreateVm(UserRole.Operator);
        h.Service.Inspections.Add(Inspection(1));
        await h.Vm.RefreshCommand.ExecuteAsync(null);
        h.Vm.SelectedInspection = h.Vm.Inspections.Single();
        Assert.False(h.Vm.DeleteInspectionCommand.CanExecute(null));

        h.Session.Login(new User { Username = "eng", DisplayName = "工程师", Role = UserRole.Engineer });

        Assert.True(h.Vm.DeleteInspectionCommand.CanExecute(null));
        Assert.True(h.Vm.VoidInspectionCommand.CanExecute(null));
    }

    [Fact]
    public async Task Operator_DeleteCommand_ShowsPermissionWarning_AndSkipsService()
    {
        var h = CreateVm(UserRole.Operator);
        h.Service.Inspections.Add(Inspection(1));
        await h.Vm.RefreshCommand.ExecuteAsync(null);
        h.Vm.SelectedInspection = h.Vm.Inspections.Single();

        await h.Vm.DeleteInspectionCommand.ExecuteAsync(null);

        Assert.DoesNotContain("DeleteInspection", h.Service.Calls);
        Assert.Contains(h.Dialog.Warning, w => w == MainAPP.Resources.Strings.Msg_InsufficientPermissionEngineerAboveRequired);
        Assert.Single(h.Service.Inspections);
    }

    [Fact]
    public async Task Operator_VoidCommand_ShowsPermissionWarning_AndSkipsService()
    {
        var h = CreateVm(UserRole.Operator);
        h.Service.Inspections.Add(Inspection(1));
        await h.Vm.RefreshCommand.ExecuteAsync(null);
        h.Vm.SelectedInspection = h.Vm.Inspections.Single();

        await h.Vm.VoidInspectionCommand.ExecuteAsync(null);

        Assert.DoesNotContain("VoidInspection", h.Service.Calls);
        Assert.Contains(h.Dialog.Warning, w => w == MainAPP.Resources.Strings.Msg_InsufficientPermissionEngineerAboveRequired);
    }

    // ──────────── 检验单关闭 / 作废 / 删除流转 ────────────

    [Fact]
    public async Task ClosePendingInspection_Warns_AndSkipsServiceCall()
    {
        var h = CreateVm(UserRole.Engineer);
        h.Service.Inspections.Add(Inspection(1, result: QualityInspectionResult.Pending));
        await h.Vm.RefreshCommand.ExecuteAsync(null);
        h.Vm.SelectedInspection = h.Vm.Inspections.Single();

        await h.Vm.CloseInspectionCommand.ExecuteAsync(null);

        Assert.DoesNotContain("CloseInspection", h.Service.Calls);
        Assert.Contains(h.Dialog.Warning, w => w == MainAPP.Resources.Strings.Qm_ClosePendingBlocked);
    }

    [Fact]
    public async Task CloseInspection_Confirmed_CallsService()
    {
        var h = CreateVm(UserRole.Engineer);
        h.Dialog.ShowResult = System.Windows.MessageBoxResult.Yes;
        h.Service.Inspections.Add(Inspection(1));
        await h.Vm.RefreshCommand.ExecuteAsync(null);
        h.Vm.SelectedInspection = h.Vm.Inspections.Single();

        await h.Vm.CloseInspectionCommand.ExecuteAsync(null);

        Assert.Contains("CloseInspection", h.Service.Calls);
        Assert.Equal(QualityInspectionStatus.Closed, h.Service.Inspections.Single().Status);
    }

    [Fact]
    public async Task VoidInspection_Engineer_Confirmed_CallsService_AndRecordsLocalAudit()
    {
        var audit = new FakeAuditService();
        AuditLog.ResetForTest();
        AuditLog.Initialize(audit, () => "tester");
        try
        {
            var h = CreateVm(UserRole.Engineer);
            h.Dialog.ShowResult = System.Windows.MessageBoxResult.Yes;
            h.Service.Inspections.Add(Inspection(1));
            await h.Vm.RefreshCommand.ExecuteAsync(null);
            h.Vm.SelectedInspection = h.Vm.Inspections.Single();

            await h.Vm.VoidInspectionCommand.ExecuteAsync(null);

            Assert.Contains("VoidInspection", h.Service.Calls);
            Assert.Equal(QualityInspectionStatus.Void, h.Service.Inspections.Single().Status);
            Assert.Contains(h.Dialog.Success, s => s == MainAPP.Resources.Strings.Qm_VoidedInspection);
            var record = Assert.Single(audit.Records.Where(r => r.Action == "Quality.Inspection.Void"));
            Assert.Equal("QualityInspection", record.TargetType);
            Assert.Equal("1", record.TargetId);
            Assert.True(record.Succeeded);
            Assert.Equal("tester", record.OperatorName);
        }
        finally
        {
            AuditLog.ResetForTest();
        }
    }

    [Fact]
    public async Task VoidInspection_RemoteMode_SkipsLocalAudit()
    {
        var audit = new FakeAuditService();
        AuditLog.ResetForTest();
        AuditLog.Initialize(audit, () => "tester");
        try
        {
            var h = CreateVm(UserRole.Engineer, isRemote: true);
            h.Dialog.ShowResult = System.Windows.MessageBoxResult.Yes;
            h.Service.Inspections.Add(Inspection(1));
            await h.Vm.RefreshCommand.ExecuteAsync(null);
            h.Vm.SelectedInspection = h.Vm.Inspections.Single();

            await h.Vm.VoidInspectionCommand.ExecuteAsync(null);

            Assert.Contains("VoidInspection", h.Service.Calls);
            Assert.Empty(audit.Records);
        }
        finally
        {
            AuditLog.ResetForTest();
        }
    }

    [Fact]
    public async Task VoidInspection_UserCancels_DoesNotCallService()
    {
        var h = CreateVm(UserRole.Engineer);
        h.Dialog.ShowResult = System.Windows.MessageBoxResult.No;
        h.Service.Inspections.Add(Inspection(1));
        await h.Vm.RefreshCommand.ExecuteAsync(null);
        h.Vm.SelectedInspection = h.Vm.Inspections.Single();

        await h.Vm.VoidInspectionCommand.ExecuteAsync(null);

        Assert.DoesNotContain("VoidInspection", h.Service.Calls);
    }

    [Fact]
    public async Task DeleteInspection_Open_Engineer_Confirmed_CallsService_AndRecordsLocalAudit()
    {
        var audit = new FakeAuditService();
        AuditLog.ResetForTest();
        AuditLog.Initialize(audit, () => "tester");
        try
        {
            var h = CreateVm(UserRole.Engineer);
            h.Dialog.ShowResult = System.Windows.MessageBoxResult.Yes;
            h.Service.Inspections.Add(Inspection(1));
            await h.Vm.RefreshCommand.ExecuteAsync(null);
            h.Vm.SelectedInspection = h.Vm.Inspections.Single();

            await h.Vm.DeleteInspectionCommand.ExecuteAsync(null);

            Assert.Contains("DeleteInspection", h.Service.Calls);
            Assert.Empty(h.Service.Inspections);
            var record = Assert.Single(audit.Records.Where(r => r.Action == "Quality.Inspection.Delete"));
            Assert.Equal("QualityInspection", record.TargetType);
            Assert.Equal("1", record.TargetId);
        }
        finally
        {
            AuditLog.ResetForTest();
        }
    }

    [Fact]
    public async Task NewInspection_Saved_RefreshesList_AndAuditsLocally()
    {
        var audit = new FakeAuditService();
        AuditLog.ResetForTest();
        AuditLog.Initialize(audit, () => "tester");
        try
        {
            var h = CreateVm(UserRole.Operator);
            h.Dialogs.InspectionEditorResult = Inspection(0);
            h.Dialogs.InspectionEditorResult = h.Dialogs.InspectionEditorResult with
            {
                Result = QualityInspectionResult.Pass,
                Items = [new QualityInspectionItemDto { ItemName = "外径", Unit = "mm", Measurements = [10.0], Result = QualityInspectionResult.Pass }],
            };

            await h.Vm.NewInspectionCommand.ExecuteAsync(null);

            Assert.Contains("NewInspection", h.Service.Calls);
            Assert.Single(h.Vm.Inspections);
            var record = Assert.Single(audit.Records.Where(r => r.Action == "Quality.Inspection.Upsert"));
            Assert.Equal("QualityInspection", record.TargetType);
            Assert.Equal("1", record.TargetId);
        }
        finally
        {
            AuditLog.ResetForTest();
        }
    }

    // ──────────── NCR 关闭校验与状态机 ────────────

    [Fact]
    public async Task NcrCommandStates_FollowStatus()
    {
        var h = CreateVm(UserRole.Operator);
        h.Service.Nonconformances.Add(Ncr(1, NonconformanceStatus.Open));
        h.Service.Nonconformances.Add(Ncr(2, NonconformanceStatus.InProgress));
        h.Service.Nonconformances.Add(Ncr(3, NonconformanceStatus.Closed));
        await h.Vm.RefreshCommand.ExecuteAsync(null);

        h.Vm.SelectedNcr = h.Vm.Nonconformances.Single(r => r.Dto.Id == 1);
        Assert.True(h.Vm.EditNcrCommand.CanExecute(null));
        Assert.True(h.Vm.StartNcrCommand.CanExecute(null));
        Assert.True(h.Vm.CloseNcrCommand.CanExecute(null));

        h.Vm.SelectedNcr = h.Vm.Nonconformances.Single(r => r.Dto.Id == 2);
        Assert.True(h.Vm.EditNcrCommand.CanExecute(null));
        Assert.False(h.Vm.StartNcrCommand.CanExecute(null));
        Assert.True(h.Vm.CloseNcrCommand.CanExecute(null));

        h.Vm.SelectedNcr = h.Vm.Nonconformances.Single(r => r.Dto.Id == 3);
        Assert.False(h.Vm.EditNcrCommand.CanExecute(null));
        Assert.False(h.Vm.StartNcrCommand.CanExecute(null));
        Assert.False(h.Vm.CloseNcrCommand.CanExecute(null));
    }

    [Fact]
    public async Task CloseNcr_UsesCloseDialog_PassesOwnerFields_AndAuditsLocally()
    {
        var audit = new FakeAuditService();
        AuditLog.ResetForTest();
        AuditLog.Initialize(audit, () => "tester");
        try
        {
            var h = CreateVm(UserRole.Operator);
            h.Service.Nonconformances.Add(Ncr(1));
            await h.Vm.RefreshCommand.ExecuteAsync(null);
            h.Vm.SelectedNcr = h.Vm.Nonconformances.Single();
            h.Dialogs.NcrCloseEditorResult = h.Vm.SelectedNcr.Dto with
            {
                Status = NonconformanceStatus.Closed,
                Disposition = NonconformanceDisposition.Rework,
                RootCause = "刀具磨损",
                Action = "更换刀具",
                Owner = "李四",
            };

            await h.Vm.CloseNcrCommand.ExecuteAsync(null);

            Assert.Equal(1, h.Dialogs.NcrCloseEditorCalls);
            Assert.Empty(h.Dialog.ShowCalls); // 关闭对话框即二次确认，不再额外弹确认框
            Assert.Equal(1, h.Service.Calls.Count(c => c == "UpdateNonconformanceStatus"));
            var call = h.Service.LastStatusUpdate!.Value;
            Assert.Equal(NonconformanceStatus.Closed, call.Status);
            Assert.Equal(NonconformanceDisposition.Rework, call.Disposition);
            Assert.Equal("刀具磨损", call.RootCause);
            Assert.Equal("更换刀具", call.Action);
            Assert.Equal("李四", call.Owner);
            Assert.Equal(NonconformanceStatus.Closed, h.Service.Nonconformances.Single().Status);
            var record = Assert.Single(audit.Records.Where(r => r.Action == "Quality.Ncr.UpdateStatus"));
            Assert.Equal("Nonconformance", record.TargetType);
        }
        finally
        {
            AuditLog.ResetForTest();
        }
    }

    [Fact]
    public async Task CloseNcr_DialogCanceled_DoesNotCallService()
    {
        var h = CreateVm(UserRole.Operator);
        h.Service.Nonconformances.Add(Ncr(1));
        await h.Vm.RefreshCommand.ExecuteAsync(null);
        h.Vm.SelectedNcr = h.Vm.Nonconformances.Single();
        h.Dialogs.NcrCloseEditorResult = null;

        await h.Vm.CloseNcrCommand.ExecuteAsync(null);

        Assert.Equal(1, h.Dialogs.NcrCloseEditorCalls);
        Assert.DoesNotContain("UpdateNonconformanceStatus", h.Service.Calls);
        Assert.Equal(NonconformanceStatus.Open, h.Service.Nonconformances.Single().Status);
    }

    [Fact]
    public async Task StartNcr_Open_TransitionsToInProgress_AndAuditsLocally()
    {
        var audit = new FakeAuditService();
        AuditLog.ResetForTest();
        AuditLog.Initialize(audit, () => "tester");
        try
        {
            var h = CreateVm(UserRole.Operator);
            h.Service.Nonconformances.Add(Ncr(1));
            await h.Vm.RefreshCommand.ExecuteAsync(null);
            h.Vm.SelectedNcr = h.Vm.Nonconformances.Single();

            await h.Vm.StartNcrCommand.ExecuteAsync(null);

            Assert.Equal(NonconformanceStatus.InProgress, h.Service.LastStatusUpdate!.Value.Status);
            Assert.Equal(NonconformanceStatus.InProgress, h.Service.Nonconformances.Single().Status);
            var record = Assert.Single(audit.Records.Where(r => r.Action == "Quality.Ncr.UpdateStatus"));
            Assert.Equal("Nonconformance", record.TargetType);
        }
        finally
        {
            AuditLog.ResetForTest();
        }
    }

    [Fact]
    public async Task StartNcr_OnInProgressOrClosed_IsNoOp()
    {
        var h = CreateVm(UserRole.Operator);
        h.Service.Nonconformances.Add(Ncr(1, NonconformanceStatus.InProgress));
        h.Service.Nonconformances.Add(Ncr(2, NonconformanceStatus.Closed));
        await h.Vm.RefreshCommand.ExecuteAsync(null);

        h.Vm.SelectedNcr = h.Vm.Nonconformances.Single(r => r.Dto.Id == 1);
        await h.Vm.StartNcrCommand.ExecuteAsync(null);
        Assert.DoesNotContain("UpdateNonconformanceStatus", h.Service.Calls);

        h.Vm.SelectedNcr = h.Vm.Nonconformances.Single(r => r.Dto.Id == 2);
        await h.Vm.StartNcrCommand.ExecuteAsync(null);
        Assert.DoesNotContain("UpdateNonconformanceStatus", h.Service.Calls);
    }

    // ──────────── P1：筛选 / 互跳 / 控制图 / 导出 ────────────

    [Fact]
    public async Task Refresh_PassesInspectionAndNcrFilters_WithEndOfDayTo()
    {
        var h = CreateVm();
        h.Vm.FromDate = new DateTime(2026, 3, 1);
        h.Vm.ToDate = new DateTime(2026, 3, 10);
        h.Vm.InspectionTypeFilter = nameof(QualityInspectionType.FQC);
        h.Vm.InspectionStatusFilter = nameof(QualityInspectionStatus.Closed);
        h.Vm.InspectionKeyword = "  QI-001  ";
        h.Vm.InspectionUnclosedOnly = false;
        h.Vm.NcrStatusFilter = nameof(NonconformanceStatus.InProgress);
        h.Vm.NcrDispositionFilter = nameof(NonconformanceDisposition.Rework);
        h.Vm.NcrKeyword = " 划伤 ";
        h.Vm.NcrUnclosedOnly = true;
        h.Vm.NcrInspectionFilterId = 42;

        await h.Vm.RefreshCommand.ExecuteAsync(null);

        var iq = h.Service.LastInspectionQuery!;
        Assert.Equal(new DateTime(2026, 3, 1), iq.From);
        Assert.Equal(new DateTime(2026, 3, 10).AddDays(1).AddTicks(-1), iq.To);
        Assert.Equal(QualityInspectionType.FQC, iq.Type);
        Assert.Equal(QualityInspectionStatus.Closed, iq.Status);
        Assert.Equal("QI-001", iq.Keyword);
        Assert.False(iq.UnclosedOnly);

        var nq = h.Service.LastNcrQuery!;
        Assert.Equal(new DateTime(2026, 3, 10).AddDays(1).AddTicks(-1), nq.To);
        Assert.Equal(NonconformanceStatus.InProgress, nq.Status);
        Assert.Equal(NonconformanceDisposition.Rework, nq.Disposition);
        Assert.Equal("划伤", nq.Keyword);
        Assert.True(nq.UnclosedOnly);
        Assert.Equal(42, nq.InspectionId);
    }

    [Fact]
    public async Task SearchCommands_ResetPageAndPassFilters()
    {
        var h = CreateVm();
        h.Vm.InspectionPage = 3;
        h.Vm.InspectionTypeFilter = nameof(QualityInspectionType.IPQC);
        h.Vm.InspectionUnclosedOnly = true;
        await h.Vm.SearchInspectionsCommand.ExecuteAsync(null);

        var iq = h.Service.LastInspectionQuery!;
        Assert.Equal(1, iq.Page);
        Assert.Equal(QualityViewModel.PageSize, iq.PageSize);
        Assert.Equal(QualityInspectionType.IPQC, iq.Type);
        Assert.True(iq.UnclosedOnly);

        h.Vm.NcrPage = 2;
        h.Vm.NcrStatusFilter = nameof(NonconformanceStatus.Open);
        h.Vm.NcrUnclosedOnly = false;
        await h.Vm.SearchNcrsCommand.ExecuteAsync(null);

        var nq = h.Service.LastNcrQuery!;
        Assert.Equal(1, nq.Page);
        Assert.Equal(NonconformanceStatus.Open, nq.Status);
        Assert.False(nq.UnclosedOnly);
    }

    [Fact]
    public async Task Reset_ClearsFiltersAndRecomputesDefaults()
    {
        var h = CreateVm();
        h.Vm.InspectionTypeFilter = nameof(QualityInspectionType.FQC);
        h.Vm.InspectionStatusFilter = nameof(QualityInspectionStatus.Void);
        h.Vm.InspectionKeyword = "x";
        h.Vm.InspectionUnclosedOnly = false;
        h.Vm.NcrStatusFilter = nameof(NonconformanceStatus.Closed);
        h.Vm.NcrDispositionFilter = nameof(NonconformanceDisposition.Scrap);
        h.Vm.NcrKeyword = "y";
        h.Vm.NcrUnclosedOnly = false;
        h.Vm.NcrInspectionFilterId = 1;
        h.Vm.NcrInspectionFilterText = "t";

        await h.Vm.ResetCommand.ExecuteAsync(null);

        Assert.Equal("", h.Vm.InspectionTypeFilter);
        Assert.Equal("", h.Vm.InspectionStatusFilter);
        Assert.Equal("", h.Vm.InspectionKeyword);
        Assert.True(h.Vm.InspectionUnclosedOnly);
        Assert.Equal("", h.Vm.NcrStatusFilter);
        Assert.Equal("", h.Vm.NcrDispositionFilter);
        Assert.Equal("", h.Vm.NcrKeyword);
        Assert.True(h.Vm.NcrUnclosedOnly);
        Assert.Null(h.Vm.NcrInspectionFilterId);
        Assert.Equal("", h.Vm.NcrInspectionFilterText);
        Assert.False(h.Vm.HasLinkedNcrFilter);
    }

    [Fact]
    public async Task GenerateNcr_AutoFillsFailedItem_AndSavesLinkedNcr()
    {
        var h = CreateVm(UserRole.Operator);
        h.Dialogs.EchoNonconformanceTemplate = true;
        h.Service.Inspections.Add(Inspection(7, result: QualityInspectionResult.Fail) with
        {
            ProductCode = "P-100",
            BatchNo = "B-001",
            Sn = "SN-9",
            Items =
            [
                new QualityInspectionItemDto
                {
                    ItemName = "外径", Unit = "mm", LowerLimit = 9.8, UpperLimit = 10.2,
                    Measurements = [10.0], Result = QualityInspectionResult.Pass,
                },
                new QualityInspectionItemDto
                {
                    ItemName = "长度", Unit = "mm", LowerLimit = 4.8, UpperLimit = 5.2,
                    Measurements = [5.5, 5.6], Result = QualityInspectionResult.Fail,
                },
            ],
        });
        await h.Vm.RefreshCommand.ExecuteAsync(null);
        h.Vm.SelectedInspection = h.Vm.Inspections.Single();
        Assert.False(h.Vm.GenerateNcrCommand.CanExecute(null));

        h.Vm.SelectedInspectionItem = h.Vm.SelectedInspectionItems.Single(i => i.ItemName == "长度");
        Assert.True(h.Vm.GenerateNcrCommand.CanExecute(null));

        await h.Vm.GenerateNcrCommand.ExecuteAsync(null);

        var template = h.Dialogs.LastNonconformanceTemplate!;
        Assert.Equal(7, template.InspectionId);
        Assert.Equal("长度", template.ItemName);
        Assert.Equal("dev-1", template.DeviceId);
        Assert.Equal("设备1", template.DeviceName);
        Assert.Equal("P-100", template.ProductCode);
        Assert.Equal("B-001", template.BatchNo);
        Assert.Equal("SN-9", template.Sn);
        Assert.Contains("长度", template.DefectName);
        Assert.Contains("5.5, 5.6", template.Description);
        Assert.Equal(NonconformanceSeverity.Major, template.Severity);
        Assert.Equal(NonconformanceStatus.Open, template.Status);

        var saved = Assert.Single(h.Service.Nonconformances);
        Assert.Equal(7, saved.InspectionId);
        Assert.Equal("长度", saved.ItemName);
        Assert.Contains(h.Dialog.Success, s => s == MainAPP.Resources.Strings.Qm_NcrGenerated);
    }

    [Fact]
    public async Task GenerateNcr_WithoutFailedItem_Warns_AndDoesNotOpenDialog()
    {
        var h = CreateVm();
        h.Service.Inspections.Add(Inspection(1) with
        {
            Items =
            [
                new QualityInspectionItemDto
                {
                    ItemName = "外径", Measurements = [10.0], Result = QualityInspectionResult.Pass,
                },
            ],
        });
        await h.Vm.RefreshCommand.ExecuteAsync(null);
        h.Vm.SelectedInspection = h.Vm.Inspections.Single();
        h.Vm.SelectedInspectionItem = h.Vm.SelectedInspectionItems.Single();

        await h.Vm.GenerateNcrCommand.ExecuteAsync(null);

        Assert.Equal(0, h.Dialogs.NonconformanceEditorCalls);
        Assert.Contains(h.Dialog.Warning, w => w == MainAPP.Resources.Strings.Qm_GenerateNcrRequiresFailedItem);
    }

    [Fact]
    public async Task ViewLinkedNcrs_SetsInspectionFilter_SwitchesTab_AndQueries()
    {
        var h = CreateVm();
        h.Service.Inspections.Add(Inspection(3));
        await h.Vm.RefreshCommand.ExecuteAsync(null);
        h.Vm.SelectedInspection = h.Vm.Inspections.Single();
        h.Vm.NcrUnclosedOnly = true;
        h.Vm.NcrStatusFilter = nameof(NonconformanceStatus.Open);

        await h.Vm.ViewLinkedNcrsCommand.ExecuteAsync(null);

        Assert.Equal(2, h.Vm.SelectedTabIndex);
        Assert.Equal(3, h.Vm.NcrInspectionFilterId);
        Assert.True(h.Vm.HasLinkedNcrFilter);
        Assert.Contains("QI-TEST-003", h.Vm.NcrInspectionFilterText);
        Assert.False(h.Vm.NcrUnclosedOnly);
        Assert.Equal("", h.Vm.NcrStatusFilter);
        Assert.Equal(3, h.Service.LastNcrQuery!.InspectionId);

        await h.Vm.ClearLinkedNcrFilterCommand.ExecuteAsync(null);

        Assert.Null(h.Vm.NcrInspectionFilterId);
        Assert.False(h.Vm.HasLinkedNcrFilter);
        Assert.Null(h.Service.LastNcrQuery!.InspectionId);
    }

    [Fact]
    public async Task NavigateToInspection_LoadsAndSelectsSourceInspection()
    {
        var h = CreateVm();
        h.Service.Inspections.Add(Inspection(5) with { CreatedAt = new DateTime(2026, 1, 5, 8, 0, 0) });
        h.Service.Nonconformances.Add(Ncr(1) with { InspectionId = 5, ItemName = "长度" });
        await h.Vm.RefreshCommand.ExecuteAsync(null);
        h.Vm.SelectedNcr = h.Vm.Nonconformances.Single();
        h.Vm.InspectionStatusFilter = nameof(QualityInspectionStatus.Void);
        h.Vm.InspectionUnclosedOnly = true;

        Assert.True(h.Vm.NavigateToInspectionCommand.CanExecute(null));
        await h.Vm.NavigateToInspectionCommand.ExecuteAsync(null);

        Assert.Equal(1, h.Vm.SelectedTabIndex);
        Assert.Equal("", h.Vm.InspectionStatusFilter);
        Assert.False(h.Vm.InspectionUnclosedOnly);
        Assert.Equal("QI-TEST-005", h.Vm.InspectionKeyword);
        Assert.Equal("QI-TEST-005", h.Service.LastInspectionQuery!.Keyword);
        Assert.Equal(5, h.Vm.SelectedInspection?.Dto.Id);
        Assert.True(h.Vm.FromDate <= new DateTime(2026, 1, 5));
        Assert.True(h.Vm.ToDate >= new DateTime(2026, 1, 5));
    }

    [Fact]
    public async Task NavigateToInspection_MissingSource_Warns()
    {
        var h = CreateVm();
        h.Service.Nonconformances.Add(Ncr(1) with { InspectionId = 999 });
        await h.Vm.RefreshCommand.ExecuteAsync(null);
        h.Vm.SelectedNcr = h.Vm.Nonconformances.Single();

        Assert.True(h.Vm.NavigateToInspectionCommand.CanExecute(null));
        await h.Vm.NavigateToInspectionCommand.ExecuteAsync(null);

        Assert.Contains(h.Dialog.Warning, w => w == MainAPP.Resources.Strings.Qm_LinkedInspectionNotFound);
        Assert.NotEqual(1, h.Vm.SelectedTabIndex);
    }

    private static QualityCapabilityRowDto Capability(string item = "外径") => new()
    {
        DeviceId = "dev-1",
        DeviceName = "设备1",
        ItemName = item,
        Unit = "mm",
        SampleCount = 10,
        Mean = 10,
        StdDev = 0.05,
        Cp = 1.5,
        Cpk = 1.4,
    };

    [Fact]
    public async Task ShowSpcChart_RequestsServerChart_AndOpensDialog()
    {
        var h = CreateVm();
        h.Vm.FromDate = new DateTime(2026, 3, 1);
        h.Vm.ToDate = new DateTime(2026, 3, 5);
        h.Service.OverviewCapabilities.Add(Capability());
        var chart = new QualitySpcChartResponse
        {
            DeviceId = "dev-1",
            ItemName = "外径",
            SampleCount = 2,
            Values = [10.0, 10.2],
            CenterLine = 10.1,
            UpperControlLimit = 10.5,
            LowerControlLimit = 9.7,
        };
        h.Service.SpcChartResult = chart;
        await h.Vm.RefreshCommand.ExecuteAsync(null);
        h.Vm.SelectedCapability = h.Vm.Capabilities.Single();
        Assert.True(h.Vm.ShowSpcChartCommand.CanExecute(null));

        await h.Vm.ShowSpcChartCommand.ExecuteAsync(null);

        var req = Assert.Single(h.Service.SpcRequests);
        Assert.Equal("dev-1", req.DeviceId);
        Assert.Equal("外径", req.ItemName);
        Assert.Equal(new DateTime(2026, 3, 1), req.From);
        Assert.Equal(new DateTime(2026, 3, 5).AddDays(1).AddTicks(-1), req.To);
        Assert.Same(chart, Assert.Single(h.Dialogs.SpcCharts));
    }

    [Fact]
    public async Task ShowSpcChart_NoData_Warns_AndSkipsDialog()
    {
        var h = CreateVm();
        h.Service.OverviewCapabilities.Add(Capability());
        h.Service.SpcChartResult = new QualitySpcChartResponse();
        await h.Vm.RefreshCommand.ExecuteAsync(null);
        h.Vm.SelectedCapability = h.Vm.Capabilities.Single();

        await h.Vm.ShowSpcChartCommand.ExecuteAsync(null);

        Assert.Empty(h.Dialogs.SpcCharts);
        Assert.Contains(h.Dialog.Warning, w => w == MainAPP.Resources.Strings.Qm_SpcNoData);
    }

    [Fact]
    public async Task CapabilitySummary_HintsTruncation_WhenTotalExceedsRows()
    {
        var h = CreateVm();
        h.Service.OverviewCapabilities.Add(Capability());
        h.Service.OverviewCapabilityTotal = 20;
        await h.Vm.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(
            string.Format(MainAPP.Resources.Strings.Qm_CapabilityTruncated, 1, 20),
            h.Vm.CapabilitySummaryText);

        h.Service.OverviewCapabilityTotal = 1;
        await h.Vm.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(
            string.Format(MainAPP.Resources.Strings.Qm_CapabilityTotal, 1),
            h.Vm.CapabilitySummaryText);
    }

    [Fact]
    public async Task OverviewTrend_BuildsTrendChart()
    {
        var h = CreateVm();
        h.Service.OverviewTrend.Add(new QualityTrendPointDto
        {
            Date = DateTime.Today,
            Inspections = 5,
            Passed = 4,
            Failed = 1,
            Nonconformances = 1,
        });

        await h.Vm.RefreshCommand.ExecuteAsync(null);

        Assert.NotNull(h.Vm.TrendChart);
        Assert.Equal(4, h.Vm.TrendChart!.Series.Count);
    }

    [Fact]
    public async Task ExportInspections_WritesCsvFile_AndNotifies()
    {
        var h = CreateVm();
        var file = Path.Combine(_tempDir, "inspections.csv");
        h.Dialog.SaveFilePath = file;
        h.Service.Inspections.Add(Inspection(1) with
        {
            ProductCode = "P-1",
            Items =
            [
                new QualityInspectionItemDto
                {
                    ItemName = "外径", Measurements = [10.0], Result = QualityInspectionResult.Pass,
                },
            ],
        });
        await h.Vm.RefreshCommand.ExecuteAsync(null);

        await h.Vm.ExportInspectionsCommand.ExecuteAsync(null);

        Assert.True(File.Exists(file));
        var bytes = File.ReadAllBytes(file);
        Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);
        var text = File.ReadAllText(file);
        Assert.Contains("QI-TEST-001", text);
        Assert.Contains(MainAPP.Resources.Strings.Qm_InspectionNo, text);
        Assert.Contains(h.Dialog.Success, s => s == string.Format(MainAPP.Resources.Strings.Qm_Exported, file));
    }

    [Fact]
    public async Task ExportInspections_WhenEmpty_WarnsAndSkipsSaveDialog()
    {
        var h = CreateVm();
        h.Dialog.SaveFilePath = Path.Combine(_tempDir, "none.csv");
        await h.Vm.RefreshCommand.ExecuteAsync(null);

        await h.Vm.ExportInspectionsCommand.ExecuteAsync(null);

        Assert.Empty(h.Dialog.SaveFileDialogTitles);
        Assert.Contains(h.Dialog.Warning, w => w == MainAPP.Resources.Strings.Qm_ExportEmpty);
        Assert.False(File.Exists(h.Dialog.SaveFilePath));
    }

    [Fact]
    public async Task ExportNcrs_WritesCsv_WithFilteredRows()
    {
        var h = CreateVm();
        h.Vm.NcrKeyword = "划伤";
        h.Vm.NcrUnclosedOnly = true;
        var file = Path.Combine(_tempDir, "ncrs.csv");
        h.Dialog.SaveFilePath = file;
        h.Service.Nonconformances.Add(Ncr(1));
        await h.Vm.RefreshCommand.ExecuteAsync(null);

        await h.Vm.ExportNcrsCommand.ExecuteAsync(null);

        Assert.True(File.Exists(file));
        var text = File.ReadAllText(file);
        Assert.Contains("NCR-TEST-001", text);
        Assert.Equal("划伤", h.Service.LastNcrQuery!.Keyword);
        Assert.True(h.Service.LastNcrQuery.UnclosedOnly);
        Assert.Equal(200, h.Service.LastNcrQuery.PageSize);
    }

    [Fact]
    public async Task ExportCapabilities_WritesCsv_WithOverviewRows()
    {
        var h = CreateVm();
        var file = Path.Combine(_tempDir, "caps.csv");
        h.Dialog.SaveFilePath = file;
        h.Service.OverviewCapabilities.Add(Capability());
        await h.Vm.RefreshCommand.ExecuteAsync(null);

        await h.Vm.ExportCapabilitiesCommand.ExecuteAsync(null);

        Assert.True(File.Exists(file));
        Assert.Contains("外径", File.ReadAllText(file));
    }
}

using System.Windows;
using Material.Icons;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HandyControl.Controls;
using HandyControl.Data;
using LicenseManager.Models;
using LicenseManager.Services;
using Kanban.Client;
using Kanban.Collector.Core.Localization;
using Kanban.Collector.Core.Models;
using Kanban.Contracts.Display;
using MainAPP.Models;
using MainAPP.Views;
using Kanban.Collector.Core.Services;
using MainAPP.Services;
using MainAPP.Helpers;
using Microsoft.Extensions.DependencyInjection;
using Serilog;
using MainAPP.Resources;

namespace MainAPP.ViewModels;

/// <summary>
/// 主窗口视图模型。
/// 实现 IDisposable：构造时订阅了 PlcConnectionManager 及多个子 ViewModel 的事件，
/// 释放时统一取消订阅，避免事件泄漏（订阅方长生命周期、发布方短生命周期时会导致发布方无法 GC）。
/// 子 ViewModel 自身的释放由 DI 容器负责，此处只解绑事件。
/// </summary>
public partial class MainWindowViewModel : ObservableObject, INavigationService, IDisposable
{
    // 注意：设备详情页是上下文页面（依赖选中设备），不作为侧边栏常驻导航项。
    // 入口在主页"查看详情"按钮（HomeViewModel.ViewDeviceDetailCommand），通过 SelectedIndex=9 切换。
    // 侧边栏视觉位置与页面 Index 存在错位（DeviceDetail=14 隐藏占位，UserManager=10/Audit=11 视觉位置为 9/10）：
    // ListBox 必须绑 SelectedItem（SelectedNavItem，含真实 Index）而非 SelectedIndex（视觉位置），
    // 由 VM 完成"视觉选择 → 页面索引"映射；程序导航到隐藏页时 SelectedNavItem=null（侧边栏无高亮）。
    // 导航名称直接从 s_navItems.AccessibleName 派生（见 GetNavName），避免维护第二份名称数组导致文案分叉。

    // 切换计时：记录从 SelectedIndex 变更到下次渲染完成的时间，用于监控导航切换耗时。
    private long _navSwitchStartTicks;
    private int _navFromIndex = -1;
    /// <summary>
    /// 应用全局设置
    /// </summary>
    public AppSettings AppSettings { get; }

    /// <summary>
    /// 设备管理视图模型（懒加载：页面首次进入时创建，见构造函数 Lazy 初始化注释）。
    /// 测试与显式访问会创建实例；关窗/离开脏检查请用 <see cref="CreatedDeviceManager"/>，避免从未打开过该页时提前构造。
    /// </summary>
    public DeviceManagerViewModel DeviceManagerViewModel => _deviceManagerLazy.Value;

    /// <summary>仅在页面已激活或本 VM 的 Lazy 已触发时返回，从未打开设备页则为 null。</summary>
    public DeviceManagerViewModel? CreatedDeviceManager =>
        FindAttached<DeviceManagerViewModel>()
        ?? (_deviceManagerLazy.IsValueCreated ? _deviceManagerLazy.Value : null);

    public HistoryQueryViewModel HistoryQueryViewModel => _historyQueryLazy.Value;

    public HomeViewModel HomeViewModel => _homeLazy.Value;

    public ProductionLineViewModel ProductionLineViewModel => _productionLineLazy.Value;

    public AlarmCenterViewModel AlarmCenterViewModel => _alarmCenterLazy.Value;

    public OverviewViewModel OverviewViewModel => _overviewLazy.Value;

    public DeviceDetailViewModel DeviceDetailViewModel => _deviceDetailLazy.Value;

    public WorkOrderManagerViewModel WorkOrderManagerViewModel => _workOrderManagerLazy.Value;

    public SettingsViewModel SettingsViewModel => _settingsLazy.Value;

    public RuntimeMonitoringViewModel? RuntimeMonitoringViewModel => _runtimeMonitoringLazy.Value;

    /// <summary>
    /// PLC 连接管理器（暴露给 UI 绑定连接状态/状态文本）
    /// </summary>
    public IPlcConnectionManager ConnectionManager { get; }

    /// <summary>PLC 是否未连接，用于全局连接状态横幅 Visibility 绑定。</summary>
    public bool IsPlcDisconnected => !ConnectionManager.IsConnected;

    /// <summary>PLC 是否正在尝试连接，用于区分连接中与已断开。</summary>
    public bool IsPlcConnecting => IsPlcDisconnected
        && ConnectionManager.ConnectionStatus.StartsWith(ConnectionStatusMessages.ConnectingPrefix, StringComparison.Ordinal);

    /// <summary>当前是否为 Remote 模式（横幅文案区分 PLC 与采集服务）。</summary>
    public bool IsRemoteDataMode => AppSettings.DataMode == KanbanDataMode.Remote;

    /// <summary>
    /// 数据停滞判定阈值：超过该秒数未收到任何实时数据（快照/事件）视为采集停滞。
    /// Remote 模式快照 500ms 一帧，Local 模式 200ms 轮询，10s 无数据可断定链路卡死。
    /// </summary>
    private const int DataStaleThresholdSeconds = 10;

    /// <summary>最近一次收到实时数据的时间（Remote=Collector 快照/事件；Local=PLC 成功轮询）。</summary>
    private DateTime LastDataTimestamp => IsRemoteDataMode
        ? (_dataClient?.LastDataReceivedAt ?? default)
        : (_acquisitionService?.GetDiagnosticsSnapshot().LastSuccessfulAt ?? default);

    /// <summary>采集链路是否活跃（连接正常或采集运行中）。链路不活跃时不算"停滞"（横幅另有断连提示）。</summary>
    private bool IsAcquisitionActive => IsRemoteDataMode
        ? ConnectionManager.IsConnected
        : (_acquisitionService?.IsRunning ?? false);

    /// <summary>数据是否停滞：链路活跃但超过阈值未收到数据。</summary>
    public bool IsDataStale
    {
        get
        {
            var last = LastDataTimestamp;
            return IsAcquisitionActive
                && last != default
                && (DateTime.Now - last).TotalSeconds > DataStaleThresholdSeconds;
        }
    }

    /// <summary>数据停滞秒数（文案用）。</summary>
    public int DataStaleSeconds
    {
        get
        {
            var last = LastDataTimestamp;
            return last == default ? 0 : (int)(DateTime.Now - last).TotalSeconds;
        }
    }

    /// <summary>全局横幅可见性：连接断开或数据停滞（连接正常但采集卡死）。</summary>
    public bool IsConnectionBannerVisible => IsPlcDisconnected || IsDataStale;

    // ──────────── AI 主动异常提醒（P0-03）：无需打开 AI 对话窗口即可显示 ────────────
    private readonly AssistantMonitoringService? _monitoring;
    private AnomalyEvent? _activeAnomaly;

    /// <summary>当前是否有待处理的主动异常提醒。</summary>
    public bool HasActiveAnomaly => _activeAnomaly is not null;

    /// <summary>横幅标题（设备名 + 规则名，或事件自带 Title）。</summary>
    public string ActiveAnomalyTitle => _activeAnomaly is null
        ? string.Empty
        : AssistantMonitoringVocabulary.ResolveTitle(_activeAnomaly);

    /// <summary>横幅摘要（观测值与基线对比）。</summary>
    public string ActiveAnomalySummary => _activeAnomaly is null
        ? string.Empty
        : AssistantMonitoringVocabulary.FormatSummary(_activeAnomaly);

    /// <summary>横幅第三行：原因解释与排查建议（可能为空）。</summary>
    public string ActiveAnomalyExplanation => _activeAnomaly?.Explanation ?? string.Empty;

    /// <summary>是否有解释文案（控制第三行可见性）。</summary>
    public bool HasActiveAnomalyExplanation => !string.IsNullOrWhiteSpace(ActiveAnomalyExplanation);

    /// <summary>严重度（供 XAML DataTrigger 映射描边/药丸/图标颜色）。</summary>
    public AnomalySeverity ActiveAnomalySeverity => _activeAnomaly?.Severity ?? AnomalySeverity.Low;

    /// <summary>严重度名称（药丸文字）。</summary>
    public string ActiveAnomalySeverityName => _activeAnomaly is null
        ? string.Empty
        : AssistantMonitoringVocabulary.SeverityName(_activeAnomaly.Severity);

    /// <summary>主动异常提醒横幅完整文案（标题 — 摘要 + 建议），供通知等复用。</summary>
    public string ActiveAnomalyText => _activeAnomaly is null
        ? string.Empty
        : AssistantMonitoringVocabulary.FormatAlertBanner(_activeAnomaly);

    private void NotifyActiveAnomalyChanged()
    {
        OnPropertyChanged(nameof(HasActiveAnomaly));
        OnPropertyChanged(nameof(ActiveAnomalyTitle));
        OnPropertyChanged(nameof(ActiveAnomalySummary));
        OnPropertyChanged(nameof(ActiveAnomalyExplanation));
        OnPropertyChanged(nameof(HasActiveAnomalyExplanation));
        OnPropertyChanged(nameof(ActiveAnomalySeverity));
        OnPropertyChanged(nameof(ActiveAnomalySeverityName));
        OnPropertyChanged(nameof(ActiveAnomalyText));
    }

    private void OnMonitoringEventDetected(AnomalyEvent evt)
    {
        UiDispatcher.Dispatch(() =>
        {
            _activeAnomaly = evt;
            NotifyActiveAnomalyChanged();
        });
    }

    private void OnMonitoringEventUpdated(AnomalyEvent evt)
    {
        UiDispatcher.Dispatch(() =>
        {
            if (_activeAnomaly is not null && string.Equals(_activeAnomaly.Id, evt.Id, StringComparison.Ordinal))
            {
                _activeAnomaly = evt;
                NotifyActiveAnomalyChanged();
            }
        });
    }

    private void DismissActiveAnomaly()
    {
        _activeAnomaly = null;
        NotifyActiveAnomalyChanged();
    }

    /// <summary>「查看异常」：跳转报警中心查看现场报警与状态。</summary>
    [RelayCommand]
    private void ViewAnomaly()
    {
        if (_activeAnomaly is null)
            return;
        DismissActiveAnomaly();
        Navigate(NavigationPageCatalog.AlarmCenter.Key);
    }

    /// <summary>「分析原因」：打开 AI 助手并自动提交该异常的追问。</summary>
    [RelayCommand]
    private void AnalyzeAnomaly()
    {
        var evt = _activeAnomaly;
        if (evt is null)
            return;
        DismissActiveAnomaly();
        Navigate(NavigationPageCatalog.Assistant.Key);
        var assistant = _serviceProvider.GetService<AssistantViewModel>();
        if (assistant is not null && !string.IsNullOrWhiteSpace(evt.ActionQuestion))
            _ = assistant.AskQuestionAsync(evt.ActionQuestion);
    }

    /// <summary>「暂时忽略」：在配置的忽略时长内不再提醒同一异常。</summary>
    [RelayCommand]
    private void IgnoreAnomaly()
    {
        var evt = _activeAnomaly;
        if (evt is null)
            return;
        _monitoring?.Ignore(evt);
        DismissActiveAnomaly();
    }

    /// <summary>全局连接状态横幅文案（连接断开 / 连接中 / 数据停滞三种态，Remote 文案指向采集服务）。</summary>
    public string PlcConnectionBannerText
    {
        get
        {
            if (IsDataStale && !IsPlcDisconnected)
                return IsRemoteDataMode
                    ? string.Format(Strings.Prompt_DataStalledSCollectionServiceMay, DataStaleSeconds)
                    : string.Format(Strings.Prompt_DataStalledSPLCAcquisitionMay, DataStaleSeconds);
            return IsPlcConnecting
                ? IsRemoteDataMode
                    ? string.Format(Strings.Prompt_ConnectingCollectionService, ConnectionManager.ConnectionStatus)
                    : string.Format(Strings.Prompt_PLCConnecting, ConnectionManager.ConnectionStatus)
                : IsRemoteDataMode
                    ? string.Format(Strings.Prompt_CollectionServiceDisconnected, ConnectionManager.ConnectionStatus)
                    : string.Format(Strings.Prompt_PLCDisconnected, ConnectionManager.ConnectionStatus);
        }
    }

    /// <summary>
    /// 授权门禁（暴露给 UI 绑定授权状态/剩余天数/机器码）
    /// </summary>
    public LicenseGate LicenseGate { get; }

    /// <summary>授权状态枚举（UI 用 DataTrigger 切换颜色）</summary>
    public LicenseStatus LicenseStatus => LicenseGate.CurrentStatus;

    /// <summary>试用剩余天数（已激活或未启动试用时为 null）</summary>
    public int? RemainingTrialDays => LicenseGate.RemainingTrialDays;

    /// <summary>授权状态文本（侧边栏底部显示）</summary>
    public string LicenseStatusText
    {
        get
        {
            var status = LicenseGate.CurrentStatus;
            return status switch
            {
                LicenseStatus.Active when LicenseGate.CurrentLicense?.IsPermanent == false
                    => string.Format(Strings.Prompt_Activated, LicenseGate.CurrentLicense.ExpireDate),
                LicenseStatus.Active => Strings.Msg_ActivatedPermanentLicense,
                LicenseStatus.Trial => string.Format(Strings.Prompt_TrialDaysLeft, RemainingTrialDays ?? 0),
                LicenseStatus.TrialExpired => Strings.Msg_TrialExpired,
                LicenseStatus.TrialManipulated => Strings.Msg_TrialAnomaly,
                LicenseStatus.Expired => Strings.Msg_LicenseExpired,
                LicenseStatus.MachineMismatch => Strings.Msg_LicenseMachineMismatch,
                _ => Strings.Msg_Activated,
            };
        }
    }

    /// <summary>授权状态详细提示（鼠标悬停时显示）</summary>
    public string LicenseStatusTooltip
    {
        get
        {
            var status = LicenseGate.CurrentStatus;
            var machineCode = LicenseGate.MachineCode;
            return status switch
            {
                LicenseStatus.Active when LicenseGate.CurrentLicense?.IsPermanent == false
                    => string.Format(Strings.Prompt_MachineCodeProductKeyExpires, machineCode, LicenseGate.CurrentLicense!.ProductKey, LicenseGate.CurrentLicense.ExpireDate),
                LicenseStatus.Active => string.Format(Strings.Prompt_MachineCodePermanentLicense, machineCode),
                LicenseStatus.Trial => string.Format(Strings.Prompt_MachineCodeTrialDaysRemaining, machineCode, RemainingTrialDays ?? 0),
                LicenseStatus.TrialExpired => string.Format(Strings.Prompt_MachineCodeTrialExpiredPleaseActivate, machineCode),
                LicenseStatus.TrialManipulated => string.Format(Strings.Prompt_MachineCodeSystemTimeAnomalyDetected, machineCode),
                LicenseStatus.Expired => string.Format(Strings.Prompt_MachineCodeLicenseExpiredPleaseActivate, machineCode),
                LicenseStatus.MachineMismatch => string.Format(Strings.Prompt_MachineCodeLicenseDoesMatchMachine, machineCode),
                _ => string.Format(Strings.Prompt_MachineCode, machineCode),
            };
        }
    }

    /// <summary>
    /// 侧边栏导航项集合（绑定到 ListBox.ItemsSource）。
    /// 替代原 hc:SideMenu 的 SideMenuItem 子元素声明方式。
    /// AccessibleName 通过 ItemContainerStyle 绑定到 ListBoxItem.AutomationProperties.Name，
    /// 使 UIA 客户端（FlaUI/WinAppDriver）可通过 ByName 直接定位每个导航项并 Click。
    /// 登录/退出登录后通过 RefreshNavigationForCurrentUser 重建集合以反映角色权限变化。
    /// </summary>
    private readonly ObservableCollection<NavItem> _navItemsBacking = new();
    public ReadOnlyObservableCollection<NavItem> NavItems { get; }

    /// <summary>当前登录用户会话（驱动导航权限过滤）。</summary>
    public UserSession UserSession { get; }

    private readonly ILoginDialogService? _loginDialogService;
    private readonly IUserHelpService? _userHelpService;

    /// <summary>页标题问号打开的右侧短说明。</summary>
    public PageHelpService PageHelp { get; }

    /// <summary>当前用户显示名，供侧边栏用户卡片绑定。</summary>
    public string CurrentUserDisplay => UserSession.CurrentUserDisplay;

    /// <summary>当前用户角色的本地化名称。</summary>
    public string CurrentRoleText => UserSession.CurrentRole switch
    {
        UserRole.Admin => Strings.Msg_Administrator,
        UserRole.Engineer => Strings.Msg_Engineer,
        _ => Strings.Msg_OperatorText,
    };

    /// <summary>
    /// 当前页面索引，由 Navigate()/侧边栏选择驱动；具体页面对应 NavigationPageCatalog 命名键（如 "Home"、"DeviceDetail"）。
    /// 注意：这是"页面索引"（NavigationPageCatalog.Index），与侧边栏视觉位置不同——隐藏页（DeviceDetail=14）
    /// 不显示在 NavItems 中，侧边栏点击必须经 <see cref="SelectedNavItem"/>（含 Index）映射后再写本属性，
    /// 禁止把 ListBox.SelectedIndex（视觉位置）直接双向绑到本属性，否则视觉位置 ≥9 的项会错位。
    /// </summary>
    [ObservableProperty]
    private int _selectedIndex;

    /// <summary>
    /// 侧边栏当前选中的导航项（ListBox.SelectedItem 双向绑定）。
    /// 侧边栏视觉位置与页面 Index 存在错位（DeviceDetail=14 隐藏占位），故以 NavItem.Index 为
    /// 中介完成"视觉选择 → 页面索引"的映射；程序导航到隐藏页时本属性为 null（侧边栏无高亮）。
    /// </summary>
    [ObservableProperty]
    private NavItem? _selectedNavItem;

    /// <summary>侧边栏选中项变化：把 NavItem.Index 映射为页面索引（仅当确实不同，防与
    /// OnSelectedIndexChanged 反向同步形成循环）。程序导航到隐藏页时 value 为 null，不做任何事。</summary>
    partial void OnSelectedNavItemChanged(NavItem? value)
    {
        if (value is not null && value.Index != SelectedIndex)
        {
            SelectedIndex = value.Index;
        }
    }

    /// <summary>
    /// 侧边栏是否折叠（true=窄栏仅图标，false=展开显示文字）
    /// 默认 false：配置员首次进入即可看到页面名称，确认位置后可手动折叠
    /// </summary>
    [ObservableProperty]
    private bool _isSidebarCollapsed;

    // UI Dispatcher：构造时捕获（DI 在 UI 线程构造），用于切换后测量渲染完成耗时
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;

    // 数据新鲜度监控：Remote 取 KanbanDataClient 最后收数时间，Local 取采集服务最后成功轮询
    private readonly KanbanDataClient? _dataClient;
    private readonly IPlcDataAcquisitionService? _acquisitionService;
    private readonly PageRefreshTimer _staleCheckTimer;
    private readonly PageRefreshTimer _carouselTimer;
    private readonly DisplayCarouselClock _carouselClock = new();

    private void OnStaleCheckTick()
    {
        OnPropertyChanged(nameof(IsDataStale));
        OnPropertyChanged(nameof(DataStaleSeconds));
        OnPropertyChanged(nameof(IsConnectionBannerVisible));
        OnPropertyChanged(nameof(PlcConnectionBannerText));
    }

    /// <summary>看板标题配置变更 → 刷新窗口标题（命名方法，Dispose 时解绑）。</summary>
    private void OnAppSettingsPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppSettings.AppTitle))
            OnPropertyChanged(nameof(WindowTitle));
        if (e.PropertyName is nameof(AppSettings.DisplayCarouselEnabled) or nameof(AppSettings.RunMode))
            OnCarouselTick();
    }

    private static IReadOnlyList<NavigationPageDefinition> CatalogDefinitions => NavigationPageCatalog.All;

    /// <summary>
    /// 按索引获取导航项名称（用于日志），取 AccessibleName（完整名称如"设备管理"）。
    /// 索引越界时返回 fallback，避免日志抛异常。
    /// </summary>
    private static string GetNavName(int index, string fallback) =>
        CatalogDefinitions.FirstOrDefault(page => page.Index == index)?.NavItem.AccessibleName ?? fallback;

    public IReadOnlyList<NavigationPageDefinition> PageDefinitions => NavigationPageCatalog.All;

    /// <summary>
    /// Viewer（展示）模式下允许访问的页面键：主页/产线/报警中心 + 主页"查看详情"入口（设备详情）。
    /// 其余管理页（设备/工单/历史/复盘/设置/运行监控）在 Viewer 模式下不可达。
    /// </summary>
    private static readonly HashSet<string> ViewerAllowedPageKeys =
        ["Home", "ProductionLine", "AlarmCenter", "DeviceDetail", "DataSourceMonitoring", "ShiftReport"];

    /// <summary>是否 Viewer（展示）模式：侧栏只留展示页，导航受限，退出需确认。</summary>
    public bool IsViewerMode => AppSettings.RunMode == KanbanRunMode.Viewer;

    /// <summary>窗口标题（跟随 AppSettings.AppTitle，设置页保存后实时刷新）。</summary>
    public string WindowTitle => AppSettings.AppTitle;

    /// <summary>
    /// 基于名称导航到指定页面（INavigationService 实现）。
    /// Viewer 模式下仅允许展示页（<see cref="ViewerAllowedPageKeys"/>），管理页跳转被忽略并记日志。
    /// 角色权限不足时拒绝导航并记日志（如 Operator 导航到 DeviceManager）。
    /// </summary>
    public void Navigate(string pageKey)
    {
        if (IsViewerMode && !ViewerAllowedPageKeys.Contains(pageKey))
        {
            Log.Warning("Viewer 模式 拒绝导航到管理页 {PageKey}", pageKey);
            return;
        }
        var page = PageDefinitions.FirstOrDefault(item => item.Key == pageKey);
        if (page is not null)
        {
            // 角色权限检查：页面有 RequiredRole 时，当前用户角色必须满足
            if (page.RequiredRole is { } required && !UserSession.CurrentRole.AtLeast(required))
            {
                Log.Warning("角色 {Role} 无权访问页面 {PageKey}（需 {Required}）",
                    UserSession.CurrentRole, pageKey, required);
                return;
            }
            // 未保存离开保护（检查 2026-08-30）：离开设备管理页且存在未保存更改时需二次确认。
            // 短路求值保证仅在当前正处于设备管理页时才触达 DeviceManagerViewModel（其必然已实例化）。
            // 登录/权限变更触发的强制回退（RefreshNavigationForCurrentUser 直改 SelectedIndex）不经过此处，属有意豁免。
            if (SelectedIndex == NavigationPageCatalog.DeviceManager.Index
                && page.Index != NavigationPageCatalog.DeviceManager.Index
                && CreatedDeviceManager is { } deviceManager
                && !deviceManager.MayDiscardUnsavedAndLeave())
            {
                Log.Debug("离开设备管理页被未保存确认拦截");
                return;
            }
            SelectedIndex = page.Index;
        }
        else
        {
            Log.Warning("导航 未知页面键 {PageKey}，已忽略", pageKey);
        }
    }

    /// <summary>
    /// 当前用户可见的侧边栏页面：按 Viewer 模式 + 角色门禁过滤，顺序沿用 <see cref="NavigationPageCatalog.All"/>。
    /// 侧边栏渲染与快捷键定位共用本数据源，保证「肉眼看到的第 N 项」与「Ctrl+N」始终一致
    /// （管理员 14 项 / 工程师 10 项 / 操作员 8 项，若按目录 Index 解析必然错位）。
    /// </summary>
    private IEnumerable<NavigationPageDefinition> VisiblePages => PageDefinitions.Where(p => p.ShowInSidebar
        && (!IsViewerMode || ViewerAllowedPageKeys.Contains(p.Key))
        && (p.RequiredRole is null || UserSession.CurrentRole.AtLeast(p.RequiredRole.Value)));

    /// <summary>
    /// 重建侧边栏导航项：按 Viewer 模式 + 当前用户角色过滤。
    /// 构造时和登录/退出登录后调用。
    /// </summary>
    private void RebuildSidebarItems()
    {
        _navItemsBacking.Clear();
        foreach (var page in VisiblePages)
        {
            _navItemsBacking.Add(page.NavItem);
        }
        // 列表重建后重新对齐侧边栏高亮：SelectedIndex 若未变化不会触发 OnSelectedIndexChanged，
        // 必须在此显式同步（构造期/登录后 SelectedIndex 保持原值时保证高亮正确）。
        SelectedNavItem = _navItemsBacking.FirstOrDefault(n => n.Index == SelectedIndex);
    }

    /// <summary>
    /// 登录/退出登录后刷新导航：重建侧边栏并跳转到合法页面。
    /// 若当前页在权限变更后不可访问（如退出登录后停留在设备管理页），回退到主页。
    /// </summary>
    public void RefreshNavigationForCurrentUser()
    {
        RebuildSidebarItems();
        // 检查当前页是否仍可访问：SelectedIndex 对应的页面需通过角色检查
        var currentPage = PageDefinitions.FirstOrDefault(p => p.Index == SelectedIndex);
        if (currentPage?.RequiredRole is { } required && !UserSession.CurrentRole.AtLeast(required))
        {
            SelectedIndex = 0; // 回退到主页
        }
    }

    /// <summary>
    /// 运行中切换用户。Viewer 纯展示模式不开放登录入口；
    /// 取消或验证失败时保留原会话，成功后刷新用户显示及角色导航。
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanSwitchUser))]
    private void SwitchUser()
    {
        if (_loginDialogService?.ShowDialog() != true)
            return;

        OnPropertyChanged(nameof(CurrentUserDisplay));
        OnPropertyChanged(nameof(CurrentRoleText));
        RefreshNavigationForCurrentUser();
        Log.Information("运行中用户切换成功：{Username} ({Role})",
            UserSession.CurrentUser?.Username, UserSession.CurrentRole);
    }

    private bool CanSwitchUser() => !IsViewerMode && _loginDialogService is not null;

    /// <summary>
    /// 展示模式下隐藏的管理员恢复入口（Ctrl+Shift+S）：输入管理员密码验证通过后切回完整模式。
    /// 界面不暴露入口，避免现场人员一键切回管理界面；管理员仍有"界面内恢复"通道，无需改配置文件。
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanExitViewer))]
    private void ExitViewer()
    {
        var dialog = _serviceProvider.GetService<IDialogService>();
        var password = dialog?.ShowPasswordInput(Strings.Ux_ViewerRecoveryTitle, Strings.Ux_ViewerRecoveryPrompt);
        if (string.IsNullOrEmpty(password))
            return; // 取消输入

        var userStore = _serviceProvider.GetService<UserStore>();
        var isAdminPassword = userStore?.GetAll().Any(u =>
            u.IsActive
            && u.Role == UserRole.Admin
            && !string.IsNullOrEmpty(u.PasswordHash)
            && PasswordHasher.Verify(password, u.PasswordHash)) ?? false;

        if (!isAdminPassword)
        {
            AuditLog.Record("Auth.ExitViewer", "User", UserSession.CurrentUser?.Username, succeeded: false, detail: "password-rejected");
            dialog?.NotifyError(Strings.Ux_ViewerRecoveryFailed);
            return;
        }

        AppSettings.RunMode = KanbanRunMode.Full;
        AppSettings.Save();
        OnPropertyChanged(nameof(IsViewerMode));
        RefreshNavigationForCurrentUser();
        AuditLog.Record("Auth.ExitViewer", "System", "run-mode", succeeded: true, detail: "password-verified");
        dialog?.NotifySuccess(Strings.Ux_ViewerRecoverySuccess);
        Log.Information("展示模式已通过管理员密码验证切回完整模式");
    }

    private bool CanExitViewer() => IsViewerMode;

    public MainWindowViewModel(
        AppSettings appSettings,
        IServiceProvider serviceProvider,
        IPlcConnectionManager connectionManager,
        LicenseGate licenseGate,
        UserSession userSession,
        KanbanDataClient? dataClient = null,
        IPlcDataAcquisitionService? acquisitionService = null,
        ILoginDialogService? loginDialogService = null,
        IUserHelpService? userHelpService = null,
        PageHelpService? pageHelp = null,
        AssistantMonitoringService? monitoring = null)
    {
        AppSettings = appSettings;
        PageHelp = pageHelp ?? new PageHelpService(appSettings);
        _serviceProvider = serviceProvider;
        ConnectionManager = connectionManager;
        LicenseGate = licenseGate;
        UserSession = userSession;
        _loginDialogService = loginDialogService;
        _userHelpService = userHelpService;
        _dataClient = dataClient;
        _acquisitionService = acquisitionService;
        _monitoring = monitoring;
        if (_monitoring is not null)
        {
            _monitoring.EventDetected += OnMonitoringEventDetected;
            _monitoring.EventUpdated += OnMonitoringEventUpdated;
        }

        // 页面 ViewModel 懒加载（2026-08-11 启动优化）：
        // 各页面 VM 只在首次进入页面时才创建（NavigationPage.ViewModel 是 Lazy，触发点
        // NavigationPageHost 可见 / ActivatePage 导航），构造期不再全量实例化 10+ VM，
        // 消除 MainWindow 实例化阶段的重型服务链（HistoryService/EF Core/Settings 服务树等）JIT 成本。
        // 首页例外：MainWindow 构造时 ActivatePage(0) 立即创建（首屏必需，语义不变）。
        // 跨页事件订阅在 VM 首次创建时挂接（SubscribeXxx），事件只会在对应页面被用户操作时
        // 触发——此时 VM 必然已创建，订阅时序无竞态。
        _deviceManagerLazy = CreateLazy(GetService<DeviceManagerViewModel>, SubscribeDeviceManager);
        _historyQueryLazy = CreateLazy(GetService<HistoryQueryViewModel>);
        _homeLazy = CreateLazy(GetService<HomeViewModel>, SubscribeHome);
        _productionLineLazy = CreateLazy(GetService<ProductionLineViewModel>, SubscribeProductionLine);
        _alarmCenterLazy = CreateLazy(GetService<AlarmCenterViewModel>, SubscribeAlarmCenter);
        _overviewLazy = CreateLazy(GetService<OverviewViewModel>, SubscribeOverview);
        _deviceDetailLazy = CreateLazy(GetService<DeviceDetailViewModel>, SubscribeDeviceDetail);
        _workOrderManagerLazy = CreateLazy(GetService<WorkOrderManagerViewModel>);
        _settingsLazy = CreateLazy(GetService<SettingsViewModel>);
        _runtimeMonitoringLazy = CreateLazy(GetService<RuntimeMonitoringViewModel>);

        // 数据新鲜度检查：2s 轮询刷新"数据停滞"横幅（连接正常但采集卡死时提示）
        _staleCheckTimer = new PageRefreshTimer(TimeSpan.FromSeconds(2), OnStaleCheckTick);
        _staleCheckTimer.Start();
        _carouselTimer = new PageRefreshTimer(TimeSpan.FromMilliseconds(DisplayCarousel.TickMs), OnCarouselTick);
        _carouselTimer.Start();
        // 窗口标题跟随看板标题配置（设置页保存后实时生效；AppSettings 为进程级单例，生命周期与本 VM 一致）。
        // 命名方法订阅（遵守本文件"事件全部用命名方法"约定），Dispose 精确解绑。
        AppSettings.PropertyChanged += OnAppSettingsPropertyChanged;
        NavItems = new ReadOnlyObservableCollection<NavItem>(_navItemsBacking);
        RebuildSidebarItems();
        ConnectionManager.ConnectionStateChanged += OnConnectionStateChanged;
        // 横幅依赖 IsConnected 与 ConnectionStatus，连接尝试期间两者都会变化。
        ConnectionManager.PropertyChanged += OnConnectionManagerPropertyChanged;
    }

    /// <summary>页面 ViewModel 惰性包装：工厂 + 首次创建时的事件订阅回调。</summary>
    private static Lazy<T> CreateLazy<T>(Func<T> factory, Action<T>? onCreated = null)
        where T : class
        => new(() =>
        {
            var instance = factory();
            onCreated?.Invoke(instance);
            return instance;
        }, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>懒加载服务解析入口（DI 容器，页面 VM 首次进入时解析）。</summary>
    private T GetService<T>() where T : class
        => _serviceProvider.GetRequiredService<T>();

    private readonly IServiceProvider _serviceProvider;

    // ──────────── 页面 VM 惰性字段与订阅挂接（Dispose 按 IsValueCreated 解绑）────────────

    private readonly Lazy<DeviceManagerViewModel> _deviceManagerLazy;
    private readonly Lazy<HistoryQueryViewModel> _historyQueryLazy;
    private readonly Lazy<HomeViewModel> _homeLazy;
    private readonly Lazy<ProductionLineViewModel> _productionLineLazy;
    private readonly Lazy<AlarmCenterViewModel> _alarmCenterLazy;
    private readonly Lazy<OverviewViewModel> _overviewLazy;
    private readonly Lazy<DeviceDetailViewModel> _deviceDetailLazy;
    private readonly Lazy<WorkOrderManagerViewModel> _workOrderManagerLazy;
    private readonly Lazy<SettingsViewModel> _settingsLazy;
    private readonly Lazy<RuntimeMonitoringViewModel> _runtimeMonitoringLazy;
    private readonly HashSet<object> _attachedPageViewModels = new();

    /// <summary>
    /// 页面模块直接从 DI 创建 ViewModel 时的订阅入口。
    /// 页面模块与本 VM 共用 DI 单例；跨页事件只在这里挂，不再依赖本 VM 的第二套 Lazy 工厂。
    /// </summary>
    internal void AttachPageViewModel(object pageViewModel)
    {
        switch (pageViewModel)
        {
            case HomeViewModel home:
                SubscribeHome(home);
                break;
            case ProductionLineViewModel productionLine:
                SubscribeProductionLine(productionLine);
                break;
            case OverviewViewModel overview:
                SubscribeOverview(overview);
                break;
            case DeviceDetailViewModel deviceDetail:
                SubscribeDeviceDetail(deviceDetail);
                break;
            case AlarmCenterViewModel alarmCenter:
                SubscribeAlarmCenter(alarmCenter);
                break;
            case DeviceManagerViewModel deviceManager:
                _attachedPageViewModels.Add(deviceManager);
                break;
        }
    }

    private T? FindAttached<T>() where T : class
    {
        foreach (var pageViewModel in _attachedPageViewModels)
        {
            if (pageViewModel is T typed)
                return typed;
        }
        return null;
    }

    /// <summary>产线页"跳转主页"请求：通过名称导航到主页</summary>
    private void SubscribeProductionLine(ProductionLineViewModel vm)
    {
        if (_attachedPageViewModels.Add(vm))
            vm.FocusDeviceRequested += OnFocusDeviceRequested;
    }

    /// <summary>概览页"跳转主页"请求：通过名称导航到主页</summary>
    private void SubscribeOverview(OverviewViewModel vm)
    {
        if (_attachedPageViewModels.Add(vm))
            vm.FocusDeviceRequested += OnFocusDeviceRequested;
    }

    /// <summary>设备详情页"返回主页"请求：通过名称导航到主页。</summary>
    private void SubscribeDeviceDetail(DeviceDetailViewModel vm)
    {
        if (!_attachedPageViewModels.Add(vm)) return;
        vm.GoBackRequested += OnGoBackRequested;
        vm.ViewAlarmHistoryRequested += OnViewAlarmHistoryRequested;
    }

    /// <summary>
    /// 主页：设备详情跳转（HomeViewModel 已将设备 Id 写入 IDeviceSelectionService，
    /// DeviceDetailViewModel 自动响应）与工单管理跳转。
    /// </summary>
    private void SubscribeHome(HomeViewModel vm)
    {
        if (!_attachedPageViewModels.Add(vm)) return;
        vm.ViewDeviceDetailRequested += OnViewDeviceDetailRequested;
        vm.ViewWorkOrderManagerRequested += OnViewWorkOrderManagerRequested;
    }

    private void SubscribeAlarmCenter(AlarmCenterViewModel vm)
    {
        if (_attachedPageViewModels.Add(vm))
            vm.ViewAlarmHistoryRequested += OnViewAlarmHistoryRequested;
    }

    private void SubscribeDeviceManager(DeviceManagerViewModel vm) { }

    /// <summary>
    /// 释放事件订阅，避免事件泄漏。
    /// 多次调用安全：_disposed 守卫防止重复取消订阅触发空引用或逻辑异常。
    /// </summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _staleCheckTimer.Dispose();
        _carouselTimer.Dispose();
        if (_monitoring is not null)
        {
            _monitoring.EventDetected -= OnMonitoringEventDetected;
            _monitoring.EventUpdated -= OnMonitoringEventUpdated;
        }
        AppSettings.PropertyChanged -= OnAppSettingsPropertyChanged;
        ConnectionManager.ConnectionStateChanged -= OnConnectionStateChanged;
        ConnectionManager.PropertyChanged -= OnConnectionManagerPropertyChanged;
        foreach (var pageViewModel in _attachedPageViewModels)
        {
            switch (pageViewModel)
            {
                case ProductionLineViewModel productionLine:
                    productionLine.FocusDeviceRequested -= OnFocusDeviceRequested;
                    break;
                case OverviewViewModel overview:
                    overview.FocusDeviceRequested -= OnFocusDeviceRequested;
                    break;
                case DeviceDetailViewModel deviceDetail:
                    deviceDetail.GoBackRequested -= OnGoBackRequested;
                    deviceDetail.ViewAlarmHistoryRequested -= OnViewAlarmHistoryRequested;
                    break;
                case HomeViewModel home:
                    home.ViewDeviceDetailRequested -= OnViewDeviceDetailRequested;
                    home.ViewWorkOrderManagerRequested -= OnViewWorkOrderManagerRequested;
                    break;
                case AlarmCenterViewModel alarmCenter:
                    alarmCenter.ViewAlarmHistoryRequested -= OnViewAlarmHistoryRequested;
                    break;
            }
        }
        _attachedPageViewModels.Clear();
    }

    private bool _disposed;

    // ──────────── 事件处理方法（构造时订阅，Dispose 时取消订阅）────────────
    // 全部使用命名方法而非 lambda，确保 Dispose 中可用 -= 精确取消订阅。

    /// <summary>
    /// 横幅依赖 IsConnected 与 ConnectionStatus，连接尝试期间两者都会变化。
    /// 后台线程触发时需封送到 UI 线程后再触发属性变更通知。
    /// </summary>
    private void OnConnectionManagerPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PlcConnectionManager.IsConnected) or nameof(PlcConnectionManager.ConnectionStatus))
        {
            void NotifyConnectionState()
            {
                OnPropertyChanged(nameof(IsPlcDisconnected));
                OnPropertyChanged(nameof(IsPlcConnecting));
                OnPropertyChanged(nameof(PlcConnectionBannerText));
            }

            if (UiDispatcher.MarshalIfNeeded(NotifyConnectionState))
                return;
            NotifyConnectionState();
        }
    }

    /// <summary>
    /// 产线页/概览页点击设备卡片：直达设备详情页（而非主页），
    /// 避免用户在产线页点卡片却跳回主页仪表板。
    /// </summary>
    private void OnFocusDeviceRequested(string _) => Navigate("DeviceDetail");

    /// <summary>设备详情页"返回主页"请求。</summary>
    private void OnGoBackRequested() => Navigate("Home");

    /// <summary>主页"查看设备详情"请求：跳转到设备详情页。</summary>
    private void OnViewDeviceDetailRequested(string _) => Navigate("DeviceDetail");

    /// <summary>主页"工单管理"请求：跳转到工单管理页。</summary>
    private void OnViewWorkOrderManagerRequested() => Navigate("WorkOrder");

    /// <summary>设备详情页/报警中心"查看报警历史"请求：跳转到历史查询页。</summary>
    private void OnViewAlarmHistoryRequested(string deviceId, string alarmName)
    {
        HistoryQueryViewModel.PrepareAlarmHistory(deviceId, alarmName);
        Navigate("HistoryQuery");
    }

    /// <summary>
    /// 刷新授权状态属性通知（激活成功后调用，触发 UI 重新读取计算属性）。
    /// LicenseGate 不是 INotifyPropertyChanged，需手动触发属性变更通知。
    /// </summary>
    public void RefreshLicenseStatus()
    {
        OnPropertyChanged(nameof(LicenseStatus));
        OnPropertyChanged(nameof(RemainingTrialDays));
        OnPropertyChanged(nameof(LicenseStatusText));
        OnPropertyChanged(nameof(LicenseStatusTooltip));
    }

    /// <summary>PLC 连接状态边沿回调：在后台采集线程触发，必须用 UI 线程封送后弹 Growl。
    /// 事件仅 断开/重连 各触发一次，不会刷屏。Remote 模式下文案指向 Collector 采集服务。</summary>
    private void OnConnectionStateChanged(object? sender, ConnectionStateChangedEventArgs e)
    {
        _dispatcher.Invoke(() =>
        {
            if (IsRemoteDataMode)
            {
                if (!e.IsConnected)
                    Growl.Error(new GrowlInfo
                    {
                        Message = string.Format(Strings.Prompt_CollectionServiceDisconnectedRetry, e.IpAddress, e.DisconnectCount),
                        ShowDateTime = false,
                    });
                else
                {
                    var dur = e.DisconnectDuration.HasValue
                        ? $"{e.DisconnectDuration.Value.TotalSeconds:F0}s"
                        : "—";
                    Growl.Success(new GrowlInfo
                    {
                        Message = string.Format(Strings.Prompt_CollectionServiceReconnectedDowntime, dur),
                        ShowDateTime = false,
                    });
                }
                return;
            }

            if (!e.IsConnected)
            {
                Growl.Error(new GrowlInfo
                {
                    Message = string.Format(Strings.Prompt_PLCDisconnectedIPRetry, e.IpAddress, e.DisconnectCount),
                    ShowDateTime = false,
                });
            }
            else
            {
                var dur = e.DisconnectDuration.HasValue
                    ? $"{e.DisconnectDuration.Value.TotalSeconds:F0}s"
                    : "—";
                Growl.Success(new GrowlInfo
                {
                    Message = string.Format(Strings.Prompt_PLCReconnectedDowntime, dur),
                    ShowDateTime = false,
                });
            }
        });
    }

    /// <summary>
    /// SelectedIndex 变更回调：记录切换开始时刻，并在渲染完成后（Background 优先级）
    /// 记录耗时用于监控导航切换性能。预热流程也会经过此方法。
    /// </summary>
    partial void OnSelectedIndexChanged(int value)
    {
        PageHelp.Close();
        _navSwitchStartTicks = Stopwatch.GetTimestamp();
        var fromName = GetNavName(_navFromIndex, "初始");
        var toName = GetNavName(value, value.ToString());
        Log.Debug("导航 切换 {From} → {To} 开始", fromName, toName);
        var toKey = CatalogDefinitions.FirstOrDefault(page => page.Index == value)?.Key;
        if (toKey == AssistantContextStore.PageKey)
        {
            var fromKey = CatalogDefinitions.FirstOrDefault(page => page.Index == _navFromIndex)?.Key;
            _serviceProvider.GetService<AssistantContextStore>()?.NotePage(fromKey);
        }

        // 反向同步侧边栏高亮：仅当目标页是可见导航项时选中对应 NavItem；
        // 隐藏页（如 DeviceDetail=14）在 NavItems 中不存在 → 置 null 取消高亮。
        var visibleItem = _navItemsBacking.FirstOrDefault(n => n.Index == value);
        if (!ReferenceEquals(SelectedNavItem, visibleItem))
        {
            SelectedNavItem = visibleItem;
        }

        if (value == NavigationPageCatalog.DeviceDetail.Index)
        {
            _dispatcher.BeginInvoke(
                () => DeviceDetailViewModel.RefreshOnEnter(),
                DispatcherPriority.Background);
        }

        // Background 优先级在 Render（渲染）之后执行，近似"用户可见切换完成"时刻
        _dispatcher.BeginInvoke(new Action(() =>
        {
            var ms = Stopwatch.GetTimestamp() - _navSwitchStartTicks;
            var elapsedMs = ms * 1000.0 / Stopwatch.Frequency;
            Log.Debug("导航 切换 {From} → {To} 渲染完成，耗时 {ElapsedMs:F1}ms", fromName, toName, elapsedMs);
        }), DispatcherPriority.Background);
    }

    partial void OnSelectedIndexChanging(int value)
    {
        _navFromIndex = SelectedIndex;
    }

    [RelayCommand]
    private void ToggleSidebar() => IsSidebarCollapsed = !IsSidebarCollapsed;

    /// <summary>打开内置使用手册（F1 / 帮助按钮）。</summary>
    [RelayCommand]
    private void OpenHelp()
    {
        var helpKey = PageHelp.IsOpen && !string.IsNullOrEmpty(PageHelp.ActiveKey)
            ? PageHelp.ActiveKey
            : PageHelpContent.HelpKeyForNavigation(CurrentPageKey);
        _userHelpService?.OpenUserManual(UiDispatcher.MainWindow, PageHelp.ChapterAnchorFor(helpKey));
    }

    /// <summary>打开快捷键速查小窗（Ctrl+Shift+K）。复用已显示实例，避免堆叠窗口。</summary>
    [RelayCommand]
    private void OpenShortcutHelp()
    {
        if (_shortcutHelpWindow is null)
        {
            _shortcutHelpWindow = _serviceProvider.GetService<ShortcutHelpWindow>();
            if (_shortcutHelpWindow is null) return;
            _shortcutHelpWindow.Closed += (_, _) => _shortcutHelpWindow = null;
        }
        if (_shortcutHelpWindow.IsVisible)
        {
            _shortcutHelpWindow.Activate();
            return;
        }
        _shortcutHelpWindow.Owner = UiDispatcher.MainWindow;
        _shortcutHelpWindow.Show();
        _shortcutHelpWindow.Activate();
    }

    private ShortcutHelpWindow? _shortcutHelpWindow;

    /// <summary>
    /// 跳转到设置页（授权状态卡片点击时调用）。
    /// </summary>
    [RelayCommand]
    private void GoToLicenseSettings() => Navigate("Settings");

    /// <summary>
    /// 全局快捷键 Ctrl+1~9 按「侧边栏可见位置」切换主导航页。
    /// 参数 idx 是可见列表下标（Ctrl+1 → 0），<b>不是</b> NavigationPageCatalog.Index——
    /// 侧边栏按角色/Viewer 模式过滤后才渲染，若按目录 Index 解析，非管理员角色的 Ctrl+N
    /// 会与屏幕上第 N 项错位，且越权项被门禁静默吞掉（用户以为软件无响应）。
    /// DeviceDetail 是上下文页（ShowInSidebar=false），本来就不在可见列表内。
    /// </summary>
    [RelayCommand]
    private void SelectPage(string indexStr)
    {
        // 转调 Navigate 复用同一套权限门禁（Viewer 白名单 + RequiredRole），
        // 保留「快捷键不得绕过角色/Viewer 限制直达管理页」的修复（2026-08-13）。
        if (!int.TryParse(indexStr, out var idx)) return;

        var visible = VisiblePages.ToList();
        if (idx < 0 || idx >= visible.Count)
        {
            // 超出当前角色可见项数（如操作员仅 8 项却按了 Ctrl+9）：确实没有对应页面，
            // 只记日志，不做无意义的静默导航尝试。
            Log.Debug("快捷键 Ctrl+{Shortcut} 无对应页面：当前可见 {Count} 项", idx + 1, visible.Count);
            return;
        }

        Navigate(visible[idx].Key);
    }

    /// <summary>鼠标/键盘操作：轮播暂停后再转。状态不画在界面上。</summary>
    public void NoteCarouselInteraction() => _carouselClock.NoteInteraction(DateTime.UtcNow);

    private string CurrentPageKey =>
        CatalogDefinitions.FirstOrDefault(page => page.Index == SelectedIndex)?.Key ?? DisplayCarousel.Home;

    private void OnCarouselTick()
    {
        var home = FindAttached<HomeViewModel>()
            ?? (_homeLazy.IsValueCreated ? _homeLazy.Value : null);
        var status = _carouselClock.Step(new DisplayCarouselInput(
            UtcNow: DateTime.UtcNow,
            DeltaMs: DisplayCarousel.TickMs,
            Enabled: AppSettings.IsDisplayCarouselActive,
            HasHighAlarm: home?.HasAnyHighLevelAlarm ?? false,
            HasActiveAlarms: home?.HasAnyActiveAlarm ?? false,
            CurrentPageKey: CurrentPageKey));

        if (status.NavigateTo is { } target && target != CurrentPageKey)
            Navigate(target);
    }
}

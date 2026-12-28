using System.Collections.Generic;
using System.IO;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Text.Json;
using Kanban.Collector.Core.Localization;
using Kanban.Collector.Core.Models;
using Kanban.Collector.Core.Services;
using Serilog;

namespace Kanban.Collector.Core.Data;

/// <summary>
/// 设备仓储抽象接口：供 ViewModel / Service 依赖，解耦具体实现。
/// </summary>
public interface IDeviceRepository
{
    ObservableCollection<Device> Devices { get; }
    ObservableCollection<DeviceRuntime> Runtimes { get; }
    string FilePath { get; }
    string? LoadErrorMessage { get; }
    Task SaveAllAsync();
    void LoadAll();
    void SaveAll();
    void ExportToFile(string path);
    List<Device>? ImportFromJson(string json);
    void ReplaceAll(IEnumerable<Device> newDevices);
    void ReplaceAllAndSave(IEnumerable<Device> newDevices);
    void AddRuntime(Device device);
    void RemoveRuntime(string deviceId);
    void RemoveDevice(string deviceId);
    void SyncTargetCycle(string deviceId, int targetCycle);
    DeviceRuntime EnsureRuntime(Device device);
    List<Device> GetDevicesSnapshot();
    Device? GetDeviceById(string deviceId);
    List<DeviceRuntime> GetRuntimesSnapshot();
    ConcurrentDictionary<string, DeviceRuntime> RuntimeMap { get; }
}

/// <summary>
/// 设备仓储（DI 单例）：封装内存设备列表的访问与持久化操作。
/// 设备配置持久化到 JSON 文件（devices.json），启动时加载、保存时全量覆写。
/// 线程安全：Devices / Runtimes 的所有变更（Add/Clear/Remove/ReplaceAll）在 <see cref="SyncRoot"/> 内进行；
/// WPF 绑定同步锁由 UI 进程（MainAPP）经 <see cref="SyncRoot"/> 注册（Core 不依赖 WPF，见
/// MainAPP.Services.WpfCollectionBindingRegistrar）；
/// 后台采集线程通过 <see cref="GetDevicesSnapshot"/> / <see cref="GetRuntimesSnapshot"/> 获取快照副本，
/// 避免 ObservableCollection 在并发枚举时抛 InvalidOperationException。
/// RuntimeMap 改用 ConcurrentDictionary 以支持并发读写。
/// </summary>
public class DeviceRepository : IDeviceRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>
    /// 保护 Devices / Runtimes 变更的锁对象。
    /// 外部读取应使用 GetDevicesSnapshot / GetRuntimesSnapshot；WPF 绑定进程（MainAPP）经
    /// <see cref="SyncRoot"/> 注册给绑定引擎（BindingOperations.EnableCollectionSynchronization）。
    /// </summary>
    private readonly object _collectionLock = new();

    /// <summary>
    /// 集合同步锁（只读暴露）：供 WPF 绑定引擎注册跨线程同步（MainAPP 启动时调用
    /// BindingOperations.EnableCollectionSynchronization(Devices/Runtimes, SyncRoot)）。
    /// Core 自身不依赖 WPF API，无头 Collector 进程不注册。
    /// </summary>
    public object SyncRoot => _collectionLock;

    /// <summary>
    /// 内存中的设备配置列表
    /// </summary>
    public ObservableCollection<Device> Devices { get; } = new();

    /// <summary>
    /// 设备运行时状态集合（与 Devices 同步）
    /// </summary>
    public ObservableCollection<DeviceRuntime> Runtimes { get; } = new();

    /// <summary>
    /// DeviceId → DeviceRuntime 快速查找。改用 ConcurrentDictionary 以支持后台采集线程读 + UI 线程增删的并发访问。
    /// </summary>
    public ConcurrentDictionary<string, DeviceRuntime> RuntimeMap { get; } = new();

    /// <summary>
    /// DeviceId → Device 快速查找索引（与 <see cref="Devices"/> 同步维护，LoadAll/ReplaceAll 时更新）。
    /// 消除 GetDeviceById 的 O(n) 线性扫描——高频路径（RemoteRuntimeSink 每 500ms × 每设备）由线性退化到 O(1)。
    /// </summary>
    public ConcurrentDictionary<string, Device> DeviceMap { get; } = new();

    private readonly AppSettings _appSettings;
    private readonly IRemoteDeviceConfigurationStore? _remoteStore;

    public string FilePath => _appSettings.GetFilePath("devices.json");

    /// <summary>
    /// 加载时若 devices.json 损坏，记录错误信息供调用方通知用户。null 表示加载正常。
    /// </summary>
    public string? LoadErrorMessage { get; private set; }

    /// <summary>
    /// 是否已成功从 devices.json 完成加载（或已被显式整体替换）。
    /// 启动在 LoadAll 之前失败时该值为 false，退出保存必须跳过，避免用空集合覆盖原配置。
    /// </summary>
    public bool IsLoaded { get; private set; }

    public DeviceRepository(
        AppSettings appSettings,
        IRemoteDeviceConfigurationStore? remoteStore = null)
    {
        _appSettings = appSettings;
        _remoteStore = remoteStore;
        // 注：WPF 绑定同步锁（EnableCollectionSynchronization）不在此注册——那是 UI 进程关注点，
        // 由 MainAPP 的 WpfCollectionBindingRegistrar 在宿主启动时经 SyncRoot 注册（Core 不依赖 WPF）。
    }

    /// <summary>
    /// 异步保存全部设备。Remote 模式下委托 Collector 落盘（不写本地）；
    /// Local 模式走本地原子写（等价于 <see cref="SaveAll"/>）。
    /// </summary>
    public async Task SaveAllAsync()
    {
        // Remote 模式：Collector 是唯一写者，设备配置经 SignalR 推送落盘。
        if (_remoteStore?.IsEnabled == true)
        {
            var remoteSnapshot = CreateDeepSnapshot();
            await _remoteStore.SaveDevicesAsync(remoteSnapshot);
            // Remote 保存即地址可能变更：失效 PLC 地址解析缓存
            PlcAddressParser.ClearCache();
            return;
        }

        SaveAll();
    }

    /// <summary>
    /// 从 devices.json 加载所有设备到内存，并同步创建对应的 DeviceRuntime。
    /// 启动时调用一次。文件不存在时 Devices 保持空集合。
    /// 文件损坏时备份原文件为 devices.json.corrupt，记录错误信息到 LoadErrorMessage 供调用方通知用户，
    /// 避免静默清空后 SaveAll 覆写导致原始配置永久丢失。
    /// </summary>
    public void LoadAll()
    {
        if (!File.Exists(FilePath))
        {
            lock (_collectionLock)
            {
                ReplaceStateLocked([]);
                LoadErrorMessage = null;
                IsLoaded = true;
            }
            return;
        }

        try
        {
            var json = File.ReadAllText(FilePath);
            var devices = JsonSerializer.Deserialize<List<Device>>(json, JsonOptions)
                          ?? throw new InvalidDataException(ServerText.Get("Sv_Dev_ConfigEmpty", "设备配置为空或格式无效"));
            NormalizeAndValidate(devices, migrateLegacy: true);
            lock (_collectionLock)
            {
                ReplaceStateLocked(devices);
                LoadErrorMessage = null;
                IsLoaded = true;
            }
        }
        catch (JsonException ex)
        {
            HandleCorruptFile(ex);
        }
        catch (InvalidDataException ex)
        {
            HandleCorruptFile(ex);
        }
        catch (IOException ex)
        {
            LoadErrorMessage = ServerText.Format("Sv_Dev_LoadFailed", "设备配置文件读取失败：{0}。原文件已保留。", ex.Message);
            Log.Warning(ex, "读取 devices.json 失败，保留当前内存配置");
        }
        catch (UnauthorizedAccessException ex)
        {
            LoadErrorMessage = ServerText.Format("Sv_Dev_NoAccess", "设备配置文件无权访问：{0}。原文件已保留。", ex.Message);
            Log.Warning(ex, "访问 devices.json 权限不足，保留当前内存配置");
        }
    }

    /// <summary>
    /// 将内存中所有设备全量写入 devices.json。
    /// 写入前回填子项的 DeviceId，确保 JSON 中数据完整。
    /// 采用原子写入（写临时文件 → 重命名），避免写入过程中崩溃导致文件损坏。
    /// Remote 模式下改为委托 Collector 落盘（MainAPP 不写本地）。
    /// </summary>
    public void SaveAll()
    {
        // Remote 模式：Collector 是唯一写者，设备配置经 SignalR 推送落盘。
        // 同步版本仅用于退出/迁移等同步上下文：阻塞等待推送完成，避免 fire-and-forget 丢数据。
        // 常规保存请使用 SaveAllAsync。
        if (_remoteStore?.IsEnabled == true)
            throw new InvalidOperationException(ServerText.Get("Sv_Dev_RemoteSaveUnsupported", "Remote 模式不支持同步保存设备配置，请使用 SaveAllAsync。"));

        _appSettings.EnsureDirectory();

        string json;
        lock (_collectionLock)
        {
            // 回填 DeviceId 到子集合（确保 JSON 中数据完整）
            foreach (var device in Devices)
            {
                foreach (var a in device.Alarms) a.DeviceId = device.Id;
                foreach (var d in device.Defects) d.DeviceId = device.Id;
                foreach (var c in device.CounterAlarms) c.DeviceId = device.Id;
                foreach (var s in device.Sources) s.DeviceId = device.Id;
            }
            // 审查修复 2026-09-02（P0-3）：序列化必须在锁内——原"锁内浅拷 + 锁外序列化"
            // 遍历的仍是采集线程正在写的同一批 Device 对象，快照不原子（与 CreateDeepSnapshot 同构）。
            json = JsonSerializer.Serialize(Devices, JsonOptions);
        }

        // 原子写入：复用 AppSettings 的实现，避免写入中途崩溃产生截断的 JSON 文件
        Services.AtomicFileWriter.Write(FilePath, json);

        // 保存即地址可能变更：失效 PLC 地址解析缓存
        PlcAddressParser.ClearCache();
    }

    /// <summary>
    /// 将当前内存中的设备配置序列化并原子写入指定路径（导入/导出用）。
    /// 与 SaveAll 一致先回填子项 DeviceId，保证导出文件数据完整。
    /// </summary>
    public void ExportToFile(string path)
    {
        var snapshot = CreateDeepSnapshot();
        var json = JsonSerializer.Serialize(snapshot, JsonOptions);
        Services.AtomicFileWriter.Write(path, json);
    }

    /// <summary>
    /// 反序列化导入的 JSON 文本为设备列表；格式或结构无效时返回 null。
    /// </summary>
    public List<Device>? ImportFromJson(string json)
    {
        var devices = JsonSerializer.Deserialize<List<Device>>(json, JsonOptions);
        if (devices == null) return null;
        NormalizeAndValidate(devices, migrateLegacy: true);
        return devices;
    }

    /// <summary>
    /// 用导入的设备列表整体替换内存中的设备配置（导入/导出用）。
    /// 替换后同步 Runtimes / RuntimeMap，保证设备列表与运行时状态一致；
    /// 解除旧设备的事件订阅（依赖 CollectionChanged 的 OldItems 处理），
    /// 并重新挂载新设备的事件订阅（AddRuntime + CollectionChanged 的 NewItems 处理）。
    /// 仅替换内存数据，不持久化（由调用方决定是否保存）。
    /// 整个替换在 _collectionLock 内进行，避免后台采集线程观察到半替换状态。
    /// </summary>
    public void ReplaceAll(IEnumerable<Device> newDevices)
    {
        var deviceList = newDevices as IList<Device> ?? newDevices.ToList();
        NormalizeAndValidate(deviceList, migrateLegacy: true);
        lock (_collectionLock)
            ReplaceStateLocked(deviceList);
    }

    /// <summary>
    /// 将候选设备配置原子写入磁盘后再替换内存状态。
    /// 写入失败时不改变当前 Devices/Runtimes，避免内存配置与 devices.json 分叉。
    /// </summary>
    public void ReplaceAllAndSave(IEnumerable<Device> newDevices)
    {
        var deviceList = newDevices as IList<Device> ?? newDevices.ToList();
        NormalizeAndValidate(deviceList, migrateLegacy: true);
        _appSettings.EnsureDirectory();

        lock (_collectionLock)
        {
            foreach (var device in deviceList)
            {
                foreach (var alarm in device.Alarms) alarm.DeviceId = device.Id;
                foreach (var defect in device.Defects) defect.DeviceId = device.Id;
                foreach (var counterAlarm in device.CounterAlarms) counterAlarm.DeviceId = device.Id;
                foreach (var source in device.Sources) source.DeviceId = device.Id;
            }

            var json = JsonSerializer.Serialize(deviceList, JsonOptions);
            Services.AtomicFileWriter.Write(FilePath, json);
            ReplaceStateLocked(deviceList);
            IsLoaded = true;
        }
    }

    /// <summary>同步新增设备的 Runtime；同一设备 Id 已存在时保持幂等。</summary>
    public void AddRuntime(Device device)
    {
        lock (_collectionLock)
        {
            if (RuntimeMap.ContainsKey(device.Id)) return;
            AddRuntimeLocked(device);
        }
    }

    /// <summary>同步删除设备的 Runtime。</summary>
    public void RemoveRuntime(string deviceId)
    {
        lock (_collectionLock)
        {
            if (RuntimeMap.TryRemove(deviceId, out var runtime))
                Runtimes.Remove(runtime);
        }
    }

    /// <summary>仅从内存配置移除设备（Remote tombstone 使用，不触发本地文件持久化）。</summary>
    public void RemoveDevice(string deviceId)
    {
        lock (_collectionLock)
        {
            if (!DeviceMap.TryRemove(deviceId, out var device))
                device = Devices.FirstOrDefault(item => item.Id == deviceId);
            if (device is null) return;
            Devices.Remove(device);
            if (RuntimeMap.TryRemove(deviceId, out var runtime))
                Runtimes.Remove(runtime);
        }
    }

    /// <summary>
    /// 同步 TargetCycle 变更到 Runtime
    /// </summary>
    public void SyncTargetCycle(string deviceId, int targetCycle)
    {
        if (RuntimeMap.TryGetValue(deviceId, out var runtime))
            runtime.SyncTargetCycle(targetCycle);
    }

    /// <summary>
    /// Remote 模式：确保指定设备存在 Runtime（不存在则按设备配置创建）。
    /// 供 KanbanDataClient 快照灌入前调用，避免与 UI 线程的 Add/Clear/Remove 并发。
    /// </summary>
    public DeviceRuntime EnsureRuntime(Device device)
    {
        lock (_collectionLock)
        {
            if (RuntimeMap.TryGetValue(device.Id, out var existing))
                return existing;
            return AddRuntimeLocked(device);
        }
    }

    /// <summary>
    /// 获取 Devices 的线程安全快照副本。供后台采集线程枚举使用，
    /// 避免与 UI 线程的 Add/Clear/Remove 并发导致 InvalidOperationException。
    /// </summary>
    public List<Device> GetDevicesSnapshot()
    {
        lock (_collectionLock)
            return Devices.ToList();
    }

    /// <summary>
    /// 按 Id 查找单个设备（DeviceMap 索引 O(1)，无锁、无快照拷贝分配）。
    /// 供高频路径使用（如 RemoteRuntimeSink 每 500ms×每设备一次）——索引与 Devices 在
    /// LoadAll/ReplaceAll 内同步维护。
    /// </summary>
    public Device? GetDeviceById(string deviceId)
        => DeviceMap.TryGetValue(deviceId, out var device) ? device : null;

    /// <summary>
    /// 获取 Runtimes 的线程安全快照副本。供后台采集线程枚举使用。
    /// </summary>
    public List<DeviceRuntime> GetRuntimesSnapshot()
    {
        lock (_collectionLock)
            return Runtimes.ToList();
    }

    private void NormalizeAndValidate(IList<Device> devices, bool migrateLegacy)
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var device in devices)
        {
            if (string.IsNullOrWhiteSpace(device.Id))
                device.Id = Guid.NewGuid().ToString("N");
            if (!ids.Add(device.Id))
                throw new InvalidDataException(ServerText.Format("Sv_Dev_IdDuplicate", "设备 Id 重复：{0}", device.Id));

            if (string.IsNullOrWhiteSpace(device.ConnectionProfileId))
                device.ConnectionProfileId = ConnectionProfile.DefaultId;
            else
                device.ConnectionProfileId = device.ConnectionProfileId.Trim();

            if (migrateLegacy)
            {
                foreach (var source in device.Sources)
                {
                    try
                    {
                        var hadLegacy = source.Values.Count == 0 && source.ExtensionData?.ContainsKey("PlcAddress") == true;
                        source.MigrateLegacySingleValue();
                        if (hadLegacy)
                            Log.Information("数据源 {Source}（设备 {Device}）已从旧版单值格式迁移为值项格式，值项默认名「值1」", source.Name, device.Name);
                    }
                    catch (Exception ex) when (ex is FormatException or InvalidOperationException or KeyNotFoundException)
                    {
                        throw new InvalidDataException(ServerText.Format("Dev_DataSourceLegacyMigrateFailed", "数据源「{0}」旧版字段迁移失败", source.Name), ex);
                    }
                }
            }

            NormalizeChildIds(device);
            if (migrateLegacy)
            {
                /* migration is performed above before child validation */
            }
        }
    }

    private static void NormalizeChildIds(Device device)
    {
        var alarmIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var alarm in device.Alarms)
        {
            alarm.DeviceId = device.Id;
            if (string.IsNullOrWhiteSpace(alarm.Id))
                alarm.Id = !string.IsNullOrWhiteSpace(alarm.PlcAddress)
                    ? $"{device.Id}_{alarm.PlcAddress}"
                    : Guid.NewGuid().ToString("N");
            if (!alarmIds.Add(alarm.Id))
                throw new InvalidDataException(ServerText.Format("Dev_AlarmIdInvalid", "设备「{0}」报警 Id 无效或重复", device.Name));
        }

        ValidateChildIds(device.Defects, isCounterAlarm: false, device.Name, x => x.Id = Guid.NewGuid().ToString("N"), x => x.DeviceId = device.Id);
        ValidateChildIds(device.CounterAlarms, isCounterAlarm: true, device.Name, x => x.Id = Guid.NewGuid().ToString("N"), x => x.DeviceId = device.Id);

        var sourceIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in device.Sources)
        {
            source.DeviceId = device.Id;
            if (string.IsNullOrWhiteSpace(source.Id)) source.Id = Guid.NewGuid().ToString("N");
            if (!sourceIds.Add(source.Id))
                throw new InvalidDataException(ServerText.Format("Dev_SourceIdInvalid", "设备「{0}」采集源 Id 无效或重复", device.Name));
            var valueIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var value in source.Values)
            {
                if (string.IsNullOrWhiteSpace(value.Id)) value.Id = Guid.NewGuid().ToString("N");
                if (!valueIds.Add(value.Id))
                    throw new InvalidDataException(ServerText.Format("Dev_SourceValueIdInvalid", "采集源「{0}」值项 Id 无效或重复", source.Name));
            }
        }
    }

    private static void ValidateChildIds<T>(IEnumerable<T> items, bool isCounterAlarm, string deviceName, Action<T> assignId, Action<T> assignDevice)
        where T : class
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            assignDevice(item);
            var id = item switch
            {
                Defect d => d.Id,
                CounterAlarm c => c.Id,
                _ => string.Empty
            };
            if (string.IsNullOrWhiteSpace(id))
            {
                assignId(item);
                id = item switch { Defect d => d.Id, CounterAlarm c => c.Id, _ => string.Empty };
            }
            if (!ids.Add(id))
            {
                var kind = isCounterAlarm
                    ? ServerText.Get("Dev_KindCounterAlarm", "计数报警")
                    : ServerText.Get("Dev_KindDefect", "缺陷");
                throw new InvalidDataException(ServerText.Format("Dev_ChildIdInvalid", "设备「{0}」{1} Id 无效或重复", deviceName, kind));
            }
        }
    }

    private void ReplaceStateLocked(IList<Device> devices)
    {
        Devices.Clear();
        DeviceMap.Clear();
        Runtimes.Clear();
        RuntimeMap.Clear();
        // 设备/报警/缺陷地址整体变更：失效 PLC 地址解析缓存，避免旧地址结果被热路径沿用
        PlcAddressParser.ClearCache();
        foreach (var device in devices)
        {
            Devices.Add(device);
            DeviceMap[device.Id] = device;
            AddRuntimeLocked(device);
        }
    }

    private DeviceRuntime AddRuntimeLocked(Device device)
    {
        var runtime = new DeviceRuntime(device);
        Runtimes.Add(runtime);
        RuntimeMap[device.Id] = runtime;
        return runtime;
    }

    /// <summary>
    /// 深拷贝全部设备：序列化在 <see cref="_collectionLock"/> 内执行（对 Devices 对象图的原子快照），
    /// 反序列化是纯 CPU 且不触碰 Devices，留在锁外执行。
    /// 审查修复 2026-09-02（P0-3）：原实现锁内仅 ToList() 浅拷引用、锁外序列化——采集线程 /
    /// RemoteRuntimeSink 正在写的 Device 子集合（Alarms/Defects/Sources）会被并发遍历，
    /// 轻则抛 "Collection was modified"，重则产出半新半旧的 JSON 经 SaveAllAsync 写成 Collector
    /// 权威配置。保存是低频操作，锁内一次序列化（数十 ms）完全可接受，正确性优先。
    /// </summary>
    private List<Device> CreateDeepSnapshot()
    {
        string json;
        lock (_collectionLock)
        {
            foreach (var device in Devices)
                NormalizeChildIds(device);
            json = JsonSerializer.Serialize(Devices, JsonOptions);
        }
        return JsonSerializer.Deserialize<List<Device>>(json, JsonOptions)
               ?? new List<Device>();
    }

    private void HandleCorruptFile(Exception ex)
    {
        Log.Warning(ex, "devices.json 解析或结构校验失败，将备份原文件");
        var corruptPath = FilePath + ".corrupt";
        var backedUp = false;
        try
        {
            if (File.Exists(corruptPath)) File.Delete(corruptPath);
            File.Move(FilePath, corruptPath);
            backedUp = true;
        }
        catch (Exception backupEx)
        {
            Log.Warning(backupEx, "devices.json 备份为 .corrupt 失败，原文件保留原位");
        }

        LoadErrorMessage = backedUp
            ? ServerText.Format("Sv_Dev_ConfigInvalid", "设备配置文件 devices.json 无效（{0}），已备份为 devices.json.corrupt。当前内存配置未改变。", ex.Message)
            : ServerText.Format("Sv_Dev_ConfigInvalidBackupFailed", "设备配置文件 devices.json 无效（{0}），备份失败，原文件已保留。当前内存配置未改变。", ex.Message);
    }
}

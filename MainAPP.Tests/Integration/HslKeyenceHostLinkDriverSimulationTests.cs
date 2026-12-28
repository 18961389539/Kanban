using HslCommunication.Profinet.Keyence;
using Kanban.Collector.Core.Models;
using Kanban.Collector.Core.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace MainAPP.Tests.Integration;

/// <summary>
/// HslKeyenceHostLinkDriver 端到端仿真测试：使用 HslCommunication 自带的 KeyenceNanoServer
/// 作为虚拟 KV 上位链路服务器，让真实 HostLink 驱动通过 TCP 回环连接，
/// 验证连接 / 读写 / 批量读写 / 断线 / 配置切换 / 释放等完整契约。
/// </summary>
[Trait("Category", "Simulation")]
[Trait("Speed", "Slow")]
[Trait("Requires", "Network")]
public sealed class HslKeyenceHostLinkDriverSimulationTests : PlcDriverContractTestBase<KeyenceNanoServer>
{
    protected override PlcBrand Brand => PlcBrand.KeyenceHostLink;
    protected override IPlcDriver CreateDriver(PlcConfig config) =>
        new HslKeyenceHostLinkDriver(config, NullLogger<HslKeyenceHostLinkDriver>.Instance);
    protected override PlcConfig BuildLiveConfig() => new()
    {
        Brand = PlcBrand.KeyenceHostLink,
        IpAddress = "127.0.0.1",
        Port = Port,
        TimeoutMs = 3000,
    };

    protected override string Int32Address => "DM100";
    protected override string UInt16Address => "DM200";
    protected override string BoolAddress => "MR10";
    protected override int Int32BatchBaseOffset => 300;
    protected override int Int32AddressStride => 2;
    protected override string Int32BatchAddressTemplate => "DM{0}";
    protected override string BoolBatchStartAddress => "MR10";
    protected override string FormatBoolBitAddress(int index) => $"MR{index + 10}";
    protected override string StringAddress => "DM500";

    protected override BatchReadCapabilities GetDriverBatchCapabilities(PlcConfig config) =>
        PlcBrandDescriptors.CreateDefault().Resolve(Brand).GetBatchReadCapabilities(config);
}

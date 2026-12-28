using HslCommunication;
using HslCommunication.Profinet.Keyence;
using Kanban.Collector.Core.Models;
using Microsoft.Extensions.Logging;

namespace Kanban.Collector.Core.Services;

/// <summary>
/// 基恩士 KV 上位链路（HostLink）ASCII 协议驱动：使用 RD/WR 文本指令，
/// 默认端口 8501，支持 DM/MR 等 Keyence 原生地址与 D/M 兼容地址。
/// 与 <see cref="HslKeyenceMcDriver"/>（MC 3E 二进制协议）并存，按 <see cref="PlcBrand"/> 选择。
/// </summary>
internal sealed class HslKeyenceHostLinkDriver : HslNetworkPlcDriver<KeyenceNanoSerialOverTcp>
{
    public HslKeyenceHostLinkDriver(PlcConfig config, ILogger<HslKeyenceHostLinkDriver> logger)
        : base(config, logger)
    {
    }

    protected override KeyenceNanoSerialOverTcp CreateClient(PlcConfig config) => new(config.IpAddress, config.Port)
    {
        ConnectTimeOut = Math.Max(1, config.TimeoutMs),
        ReceiveTimeOut = Math.Max(1, config.TimeoutMs),
    };

    protected override OperateResult ConnectCore(KeyenceNanoSerialOverTcp client) => client.ConnectServer();
    protected override OperateResult DisconnectCore(KeyenceNanoSerialOverTcp client) => client.ConnectClose();
    protected override OperateResult<ushort> ReadUInt16Core(KeyenceNanoSerialOverTcp client, string address) => client.ReadUInt16(address);
    protected override OperateResult<int> ReadInt32Core(KeyenceNanoSerialOverTcp client, string address) => client.ReadInt32(address);
    protected override OperateResult<int[]> ReadInt32BatchCore(KeyenceNanoSerialOverTcp client, string address, ushort length) => client.ReadInt32(address, length);
    protected override OperateResult<bool> ReadBoolCore(KeyenceNanoSerialOverTcp client, string address) => client.ReadBool(address);
    protected override OperateResult<bool[]> ReadBoolBatchCore(KeyenceNanoSerialOverTcp client, string address, ushort length) => client.ReadBool(address, length);
    protected override OperateResult<float> ReadFloatCore(KeyenceNanoSerialOverTcp client, string address) => client.ReadFloat(address);
    protected override OperateResult<float[]> ReadFloatBatchCore(KeyenceNanoSerialOverTcp client, string address, ushort length) => client.ReadFloat(address, length);
    protected override OperateResult<string> ReadStringCore(KeyenceNanoSerialOverTcp client, string address, ushort length) => client.ReadString(address, length);
    protected override OperateResult WriteUInt16Core(KeyenceNanoSerialOverTcp client, string address, ushort value) => client.Write(address, value);
    protected override OperateResult WriteInt32Core(KeyenceNanoSerialOverTcp client, string address, int value) => client.Write(address, value);
    protected override OperateResult WriteBoolCore(KeyenceNanoSerialOverTcp client, string address, bool value) => client.Write(address, value);
    protected override OperateResult WriteFloatCore(KeyenceNanoSerialOverTcp client, string address, float value) => client.Write(address, value);
    protected override OperateResult WriteStringCore(KeyenceNanoSerialOverTcp client, string address, string value) => client.Write(address, value);
}

using HslCommunication;
using HslCommunication.Profinet.Siemens;
using Kanban.Collector.Core.Models;
using Microsoft.Extensions.Logging;
using Kanban.Collector.Core.Localization;

namespace Kanban.Collector.Core.Services;

internal sealed class HslSiemensPlcDriver : HslNetworkPlcDriver<SiemensS7Net>
{
    public HslSiemensPlcDriver(PlcConfig config, ILogger<HslSiemensPlcDriver> logger) : base(config, logger) { }

    protected override SiemensS7Net CreateClient(PlcConfig config)
    {
        var plc = new SiemensS7Net(ParseModel(config.Siemens.Model), config.IpAddress)
        {
            Port = config.Port,
            Rack = config.Siemens.Rack,
            Slot = config.Siemens.Slot,
            ConnectTimeOut = Math.Max(1, config.TimeoutMs),
        };
        plc.ByteTransform.DataFormat = HslDataFormatMapper.ToHsl(config.Siemens.DataFormat);
        return plc;
    }

    protected override OperateResult ConnectCore(SiemensS7Net client) => client.ConnectServer();
    protected override OperateResult DisconnectCore(SiemensS7Net client) => client.ConnectClose();
    protected override OperateResult<ushort> ReadUInt16Core(SiemensS7Net client, string address) => client.ReadUInt16(address);
    protected override OperateResult<int> ReadInt32Core(SiemensS7Net client, string address) => client.ReadInt32(address);
    protected override OperateResult<int[]> ReadInt32BatchCore(SiemensS7Net client, string address, ushort length) => client.ReadInt32(address, length);
    protected override OperateResult<bool> ReadBoolCore(SiemensS7Net client, string address) => client.ReadBool(address);
    protected override OperateResult<bool[]> ReadBoolBatchCore(SiemensS7Net client, string address, ushort length) => client.ReadBool(address, length);
    protected override OperateResult<float> ReadFloatCore(SiemensS7Net client, string address) => client.ReadFloat(address);
    protected override OperateResult<float[]> ReadFloatBatchCore(SiemensS7Net client, string address, ushort length) => client.ReadFloat(address, length);
    protected override OperateResult<string> ReadStringCore(SiemensS7Net client, string address, ushort length) => client.ReadString(address, length);
    protected override OperateResult WriteUInt16Core(SiemensS7Net client, string address, ushort value) => client.Write(address, value);
    protected override OperateResult WriteInt32Core(SiemensS7Net client, string address, int value) => client.Write(address, value);
    protected override OperateResult WriteBoolCore(SiemensS7Net client, string address, bool value) => client.Write(address, value);
    protected override OperateResult WriteFloatCore(SiemensS7Net client, string address, float value) => client.Write(address, value);
    protected override OperateResult WriteStringCore(SiemensS7Net client, string address, string value) => client.Write(address, value);

    private static SiemensPLCS ParseModel(string model) => model.ToUpperInvariant() switch
    {
        "S1200" => SiemensPLCS.S1200,
        "S1500" => SiemensPLCS.S1500,
        "S300" => SiemensPLCS.S300,
        "S400" => SiemensPLCS.S400,
        "S200SMART" => SiemensPLCS.S200Smart,
        "S200" => SiemensPLCS.S200,
        _ => throw new InvalidOperationException(ServerText.Format("Plc_SiemensModelUnsupported", "不支持的 Siemens 型号：{0}", model)),
    };
}

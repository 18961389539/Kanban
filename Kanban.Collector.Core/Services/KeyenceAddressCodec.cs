using System.Globalization;
using System.Text.RegularExpressions;
using Kanban.Collector.Core.Localization;
using Kanban.Collector.Core.Models;

namespace Kanban.Collector.Core.Services;

/// <summary>
/// Keyence MC-3E 地址编解码器。
/// 支持 Keyence 原生字区 DM/EM/FM/ZF/CM/TN/CN/W、位区 MR/LR/CR/TS/CS/R/B，
/// 并兼容三菱 D/M 地址。W、B 和 ZR 使用十六进制，其余区域使用十进制。
/// </summary>
internal class KeyenceAddressCodec : IPlcAddressCodec
{
    private readonly PlcBrand _brand;

    public KeyenceAddressCodec(PlcBrand brand = PlcBrand.Keyence) => _brand = brand;

    public PlcBrand Brand => _brand;

    private static readonly Regex AddressPattern = new(
        @"^(?<area>DM|EM|FM|ZF|CM|TN|CN|MR|LR|CR|TS|CS|ZR|SM|SD|D|M|R|B|L|W|X|Y)(?<offset>[0-9A-F]+)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly HashSet<string> WordAreas = new(StringComparer.OrdinalIgnoreCase)
    {
        "DM", "EM", "FM", "ZF", "CM", "TN", "CN", "D", "SD", "ZR", "W",
    };

    private static readonly HashSet<string> HexAreas = new(StringComparer.OrdinalIgnoreCase)
    {
        "B", "W", "ZR", "X", "Y",
    };

    // 解析是纯函数且不依赖实例状态，静态缓存避免热路径重复正则。
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, PlcAddressParseResult> ParseCache =
        new(System.StringComparer.Ordinal);

    public PlcAddressParseResult Parse(string? address)
    {
        if (string.IsNullOrWhiteSpace(address))
            return PlcAddressParseResult.Invalid(address ?? string.Empty, ServerText.Get("Sv_Addr_Empty", "地址不能为空"));
        return ParseCache.GetOrAdd(address, static raw => ParseCore(raw));
    }

    /// <summary>清空解析缓存（配置变更时由 <see cref="PlcAddressParser.ClearCache"/> 聚合调用）。</summary>
    internal static void ClearParseCache() => ParseCache.Clear();

    private static PlcAddressParseResult ParseCore(string address)
    {
        var original = address.Trim().ToUpperInvariant();
        var match = AddressPattern.Match(original);
        if (!match.Success)
            return PlcAddressParseResult.Invalid(original, ServerText.Format("Sv_Addr_KeyenceInvalid", "不是有效的 Keyence MC 地址（如 DM100/MR100/D100/M100）: {0}", address));

        var area = match.Groups["area"].Value.ToUpperInvariant();
        var numericText = match.Groups["offset"].Value;
        var radix = HexAreas.Contains(area) ? 16 : 10;
        if (!TryParseOffset(numericText, radix, out var offset))
            return PlcAddressParseResult.Invalid(original, ServerText.Format("Sv_Addr_KeyenceOutOfRange", "Keyence 地址超出有效范围: {0}", address));

        var type = WordAreas.Contains(area) ? PlcAddressType.DWord : PlcAddressType.MBit;
        var stride = type == PlcAddressType.DWord ? 2 : 1;
        return PlcAddressParseResult.Valid(original, type, offset, stride, area);
    }

    public string Normalize(string? address)
    {
        var parsed = Parse(address);
        return parsed.IsValid ? parsed.Original : string.Empty;
    }

    public string ToTransportAddress(string address) => Normalize(address);

    public bool CanRead(PlcAddressParseResult address) => address.IsValid;

    public bool CanWrite(PlcAddressParseResult address) => address.IsValid
        && !string.Equals(address.AddressGroup, "X", StringComparison.OrdinalIgnoreCase);

    public string Add(string address, int logicalOffset)
    {
        var parsed = Parse(address);
        if (!parsed.IsValid) throw new FormatException(parsed.ErrorMessage);

        var nextOffset = checked(parsed.AddressOffset + logicalOffset * parsed.AddressStride);
        if (nextOffset < 0) throw new ArgumentOutOfRangeException(nameof(logicalOffset));

        var numeric = HexAreas.Contains(parsed.AddressGroup)
            ? nextOffset.ToString("X", CultureInfo.InvariantCulture)
            : nextOffset.ToString(CultureInfo.InvariantCulture);
        return parsed.AddressGroup + numeric;
    }

    private static bool TryParseOffset(string value, int radix, out int offset)
    {
        try
        {
            offset = Convert.ToInt32(value, radix);
            return offset >= 0;
        }
        catch (Exception ex) when (ex is FormatException or OverflowException or ArgumentException)
        {
            offset = 0;
            return false;
        }
    }
}

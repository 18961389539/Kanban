using Kanban.Collector.Core.Models;
using MainAPP.Models;
using Kanban.Collector.Core.Services;
using MainAPP.Services;
using Xunit;
using Microsoft.Extensions.Logging.Abstractions;

namespace MainAPP.Tests.Unit;


[Trait("Category","Unit")]
[Trait("Speed","Fast")]
[Trait("Requires","None")]
public sealed class SharedPlcDriverFactoryTests
{
    [Theory]
    [InlineData(PlcBrand.Mitsubishi, "HslPlcDriver")]
    [InlineData(PlcBrand.Siemens, "HslSiemensPlcDriver")]
    [InlineData(PlcBrand.ModbusTcp, "HslModbusTcpDriver")]
    [InlineData(PlcBrand.Omron, "HslOmronFinsDriver")]
    [InlineData(PlcBrand.Keyence, "HslKeyenceMcDriver")]
    [InlineData(PlcBrand.Inovance, "HslInovanceTcpDriver")]
    [InlineData(PlcBrand.AllenBradley, "HslAllenBradleyDriver")]
    [InlineData(PlcBrand.KeyenceHostLink, "HslKeyenceHostLinkDriver")]
    public void Create_SelectsSharedDriverByBrand(PlcBrand brand, string expectedTypeName)
    {
        var factory = new HslSharedPlcDriverFactory(NullLoggerFactory.Instance);
        using var driver = factory.Create(new PlcConfig { Brand = brand });

        Assert.Equal(expectedTypeName, driver.GetType().Name);
    }
}

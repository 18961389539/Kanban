using System.Globalization;
using System.Text.RegularExpressions;
using MainAPP.Services;
using Xunit;

namespace MainAPP.Tests.Unit;

/// <summary>多语言残留 P1 回归：激活文案跟随 UI 文化、示例数据在非中文界面不落中文。</summary>
[Trait("Category", "Unit")]
[Trait("Speed", "Fast")]
[Trait("Requires", "None")]
public sealed class LocalizationP1Tests
{
    private static readonly Regex Han = new(@"[\u4e00-\u9fff]", RegexOptions.Compiled);

    [Fact]
    public void LicStrings_Follow_CurrentUiCulture()
    {
        var original = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            Assert.Equal("Software Activation", LicenseManager.Localization.LicStrings.Title);
            Assert.Equal("Activate", LicenseManager.Localization.LicStrings.Activate);
            Assert.Contains("5", LicenseManager.Localization.LicStrings.LockoutSeconds(5));
            Assert.False(Han.IsMatch(LicenseManager.Localization.LicStrings.InvalidKey));
            Assert.False(Han.IsMatch(LicenseManager.Localization.LicStrings.SigningKeyMissing("x")));
            Assert.False(Han.IsMatch(LicenseManager.Localization.LicStrings.SigningKeyMismatch));
            Assert.False(Han.IsMatch(LicenseManager.Localization.LicStrings.SigningKeyLoadFailed("x")));
        }
        finally
        {
            CultureInfo.CurrentUICulture = original;
        }
    }

    [Fact]
    public void SampleData_NonChineseUi_ContainsNoChineseText()
    {
        var original = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");

            var devices = SampleDeviceBuilder.BuildSampleDevices();
            Assert.NotEmpty(devices);
            foreach (var device in devices)
            {
                AssertNoHan(device.Name, device.RecipeName);
                foreach (var alarm in device.Alarms) AssertNoHan(alarm.Name, alarm.Description);
                foreach (var defect in device.Defects) AssertNoHan(defect.Name);
                foreach (var counter in device.CounterAlarms) AssertNoHan(counter.Name, counter.Unit, counter.Description);
            }

            var orders = WorkOrderSampleBuilder.BuildSampleWorkOrders(devices);
            Assert.NotEmpty(orders);
            foreach (var order in orders)
                AssertNoHan(order.ProductName, order.Remark);

            var quality = SampleDataSeeder.BuildSampleQualityData([("dev-1", devices[0].Name)]);
            Assert.NotEmpty(quality.Inspections);
            foreach (var bundle in quality.Inspections)
            {
                AssertNoHan(bundle.Inspection.Inspector, bundle.Inspection.Remark);
                foreach (var item in bundle.Inspection.Items) AssertNoHan(item.ItemName);
                foreach (var ncr in bundle.Ncrs)
                    AssertNoHan(ncr.ItemName, ncr.DefectName, ncr.Description, ncr.Owner, ncr.RootCause, ncr.Action, ncr.CreatedBy);
            }
            foreach (var ncr in quality.StandaloneNcrs)
                AssertNoHan(ncr.ItemName, ncr.DefectName, ncr.Description, ncr.Owner, ncr.RootCause, ncr.Action, ncr.CreatedBy);
        }
        finally
        {
            CultureInfo.CurrentUICulture = original;
        }
    }

    private static void AssertNoHan(params string?[] values)
    {
        foreach (var value in values)
        {
            if (value is null) continue;
            Assert.False(Han.IsMatch(value), $"unexpected Chinese sample text: {value}");
        }
    }
}

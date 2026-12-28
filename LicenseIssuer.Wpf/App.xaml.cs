using System.Globalization;
using System.Windows;

namespace LicenseIssuer.Wpf;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        var culture = (CultureInfo)CultureInfo.CurrentCulture.Clone();
        var format = culture.DateTimeFormat;
        format.AMDesignator = string.Empty;
        format.PMDesignator = string.Empty;
        format.ShortTimePattern = "HH:mm";
        format.LongTimePattern = "HH:mm:ss";
        format.FullDateTimePattern = $"{format.ShortDatePattern} HH:mm:ss";
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.CurrentCulture = culture;

        base.OnStartup(e);
    }
}

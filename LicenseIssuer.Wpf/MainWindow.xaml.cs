using System;
using System.Windows.Controls;
using System.Windows;
using System.Windows.Media;
using LicenseManager.Crypto;
using LicenseIssuer.Wpf.Localization;

namespace LicenseIssuer.Wpf;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        // 默认永久授权：禁用日期选择
        ExpirePicker.IsEnabled = false;
    }

    private void PermanentCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        ExpirePicker.IsEnabled = PermanentCheckBox.IsChecked != true;
    }

    private void Generate_Click(object sender, RoutedEventArgs e)
    {
        var machineInput = MachineCodeBox.Text.Trim();

        // 1. 校验机器码格式（8 字符 Base32：A-Z 2-7）
        if (machineInput.Length != 8)
        {
            ShowStatus(IssuerStrings.ErrMachineCodeLength(machineInput.Length), false);
            return;
        }
        if (!ProductKeyCodec.TryDecodeMachineCode(machineInput, out var machineHashBytes))
        {
            ShowStatus(IssuerStrings.ErrMachineCodeFormat, false);
            return;
        }
        var machine = Base32.Encode(machineHashBytes);

        // 2. 计算过期日期（UTC，到当天结束）
        DateTime? expireUtc = null;
        if (PermanentCheckBox.IsChecked != true)
        {
            if (ExpirePicker.SelectedDate == null)
            {
                ShowStatus(IssuerStrings.ErrExpireRequired, false);
                return;
            }
            expireUtc = ExpirePicker.SelectedDate.Value.Date.AddDays(1); // 本地"次日零点"，编码时向上取整到天，避免提前失效
        }

        // 3. 使用签发端私钥生成激活码；客户端只需内置公钥即可验证。
        try
        {
            var productKey = ProductKeyCodec.EncodeSigned(machineHashBytes, expireUtc);

            var record = new IssuedRecord
            {
                MachineCode = machine,
                ExpireDate = expireUtc,
                IsPermanent = !expireUtc.HasValue,
                ProductKey = productKey,
                IssuedAt = DateTime.UtcNow,
            };
            var savedPath = IssuerStore.Save(record);

            ActivationCodeBox.Text = productKey;
            CopyButton.IsEnabled = true;

            var typeText = expireUtc.HasValue
                ? IssuerStrings.TypeLimited($"{ExpirePicker.SelectedDate:yyyy-MM-dd}")
                : IssuerStrings.Permanent;
            var copied = TryCopyToClipboard(productKey);
            ShowStatus(
                copied
                    ? IssuerStrings.GeneratedCopied(typeText, savedPath)
                    : IssuerStrings.GeneratedNotCopied(typeText, savedPath),
                true);
        }
        catch (Exception ex)
        {
            ShowStatus(IssuerStrings.GeneratedFailed(ex.Message), false);
        }
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(ActivationCodeBox.Text)) return;
        if (TryCopyToClipboard(ActivationCodeBox.Text))
        {
            ShowStatus(IssuerStrings.Copied, true);
        }
        else
        {
            ShowStatus(IssuerStrings.CopyUnavailable, false);
        }
    }

    private static bool TryCopyToClipboard(string text)
    {
        try
        {
            Clipboard.SetText(text);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private void ShowStatus(string message, bool ok)
    {
        StatusText.Text = message;
        StatusText.Foreground = ok
            ? new SolidColorBrush(Color.FromRgb(0x34, 0xD3, 0x99))   // #34D399 绿
            : new SolidColorBrush(Color.FromRgb(0xF8, 0x71, 0x71));   // #F87171 红
    }
}

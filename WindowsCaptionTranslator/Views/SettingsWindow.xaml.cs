using System.Globalization;
using System.Windows;
using WindowsCaptionTranslator.Models;

namespace WindowsCaptionTranslator.Views;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _current;
    private readonly Func<AppSettings, string, Task> _save;
    private readonly Func<AppSettings, string, CancellationToken, Task> _test;
    private readonly Func<CancellationToken, Task<string>> _diagnose;

    public SettingsWindow(
        AppSettings current,
        string apiKey,
        CaptionSourceStatus sourceStatus,
        Func<AppSettings, string, Task> save,
        Func<AppSettings, string, CancellationToken, Task> test,
        Func<CancellationToken, Task<string>> diagnose)
    {
        InitializeComponent();
        _current = current;
        _save = save;
        _test = test;
        _diagnose = diagnose;
        BaseUrlBox.Text = current.BaseUrl;
        ApiKeyBox.Password = apiKey;
        ModelBox.Text = current.Model;
        FontSizeBox.Text = current.FontSize.ToString(CultureInfo.InvariantCulture);
        TextColorBox.Text = current.TextColor;
        BackgroundColorBox.Text = current.BackgroundColor;
        OpacityBox.Text = current.BackgroundOpacity.ToString(CultureInfo.InvariantCulture);
        CaptionSourceStatusText.Text = sourceStatus.Message;
    }

    public void UpdateCaptionSourceStatus(CaptionSourceStatus status) =>
        CaptionSourceStatusText.Text = status.Message;

    private async void OnSave(object sender, RoutedEventArgs eventArgs)
    {
        if (!TryBuildSettings(out var settings))
        {
            return;
        }

        try
        {
            await _save(settings, ApiKeyBox.Password);
            Close();
        }
        catch (Exception exception)
        {
            OperationStatusText.Text = $"保存失败：{exception.Message}";
        }
    }

    private async void OnTestConnection(object sender, RoutedEventArgs eventArgs)
    {
        if (!TryBuildSettings(out var settings))
        {
            return;
        }

        TestButton.IsEnabled = false;
        OperationStatusText.Text = "正在测试连接…";
        try
        {
            await _test(settings, ApiKeyBox.Password, CancellationToken.None);
            OperationStatusText.Text = "连接成功。";
        }
        catch (Exception exception)
        {
            OperationStatusText.Text = $"连接失败：{exception.Message}";
        }
        finally
        {
            TestButton.IsEnabled = true;
        }
    }

    private async void OnDiagnose(object sender, RoutedEventArgs eventArgs)
    {
        DiagnosticButton.IsEnabled = false;
        OperationStatusText.Text = "正在读取控件树…";
        try
        {
            var diagnostic = await _diagnose(CancellationToken.None);
            new DiagnosticWindow(diagnostic) { Owner = this }.ShowDialog();
            OperationStatusText.Text = "诊断完成。";
        }
        catch (Exception exception)
        {
            OperationStatusText.Text = $"诊断失败：{exception.Message}";
        }
        finally
        {
            DiagnosticButton.IsEnabled = true;
        }
    }

    private bool TryBuildSettings(out AppSettings settings)
    {
        settings = _current;
        if (!Uri.TryCreate(BaseUrlBox.Text.Trim(), UriKind.Absolute, out var baseUri) ||
            baseUri.Scheme is not ("http" or "https"))
        {
            OperationStatusText.Text = "Base URL 必须是有效的 HTTP/HTTPS 地址。";
            return false;
        }

        if (string.IsNullOrWhiteSpace(ModelBox.Text) ||
            !double.TryParse(FontSizeBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var fontSize) ||
            !double.TryParse(OpacityBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var opacity))
        {
            OperationStatusText.Text = "请检查模型、字号和透明度。";
            return false;
        }

        settings = new AppSettings
        {
            BaseUrl = BaseUrlBox.Text.Trim(),
            Model = ModelBox.Text.Trim(),
            FontSize = fontSize,
            TextColor = TextColorBox.Text.Trim(),
            BackgroundColor = BackgroundColorBox.Text.Trim(),
            BackgroundOpacity = opacity,
            WindowLeft = _current.WindowLeft,
            WindowTop = _current.WindowTop,
            WindowWidth = _current.WindowWidth,
            IsLocked = _current.IsLocked,
            PauseHotkey = _current.PauseHotkey,
            VisibilityHotkey = _current.VisibilityHotkey
        };
        settings.Normalize();
        return true;
    }

    private void OnClose(object sender, RoutedEventArgs eventArgs) => Close();
}

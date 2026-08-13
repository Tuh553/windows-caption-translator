using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using WindowsCaptionTranslator.Interop;
using WindowsCaptionTranslator.Models;

namespace WindowsCaptionTranslator.Views;

public partial class OverlayWindow : Window
{
    private AppSettings _settings;
    private bool _allowClose;

    public OverlayWindow(AppSettings settings)
    {
        InitializeComponent();
        _settings = settings;
        Loaded += OnLoaded;
        LocationChanged += OnLocationChanged;
        Closing += OnClosing;
        SourceInitialized += (_, _) => ApplyClickThrough();
        ApplySettings(settings);
    }

    public bool IsLocked => _settings.IsLocked;

    public void SetTranslation(string translatedText) => CaptionText.Text = translatedText;

    public void ApplySettings(AppSettings settings)
    {
        _settings = settings;
        Width = settings.WindowWidth;
        CaptionText.FontSize = settings.FontSize;
        CaptionText.LineHeight = settings.FontSize * 1.3;
        CaptionText.Foreground = ParseBrush(settings.TextColor, Colors.White);
        var background = ParseBrush(settings.BackgroundColor, Colors.Black);
        background.Opacity = settings.BackgroundOpacity;
        CaptionBackground.Background = background;
        ApplyClickThrough();
    }

    public void SetLocked(bool locked)
    {
        _settings.IsLocked = locked;
        ApplyClickThrough();
    }

    public void ClosePermanently()
    {
        _allowClose = true;
        Close();
    }

    private void OnLoaded(object sender, RoutedEventArgs eventArgs)
    {
        if (double.IsFinite(_settings.WindowLeft) && double.IsFinite(_settings.WindowTop))
        {
            Left = _settings.WindowLeft;
            Top = _settings.WindowTop;
            return;
        }

        var workArea = SystemParameters.WorkArea;
        Left = workArea.Left + (workArea.Width - ActualWidth) / 2;
        Top = workArea.Bottom - ActualHeight - 60;
    }

    private void OnLocationChanged(object? sender, EventArgs eventArgs)
    {
        if (!IsLoaded)
        {
            return;
        }

        _settings.WindowLeft = Left;
        _settings.WindowTop = Top;
        _settings.WindowWidth = Width;
    }

    private void OnClosing(object? sender, CancelEventArgs eventArgs)
    {
        if (_allowClose)
        {
            return;
        }

        eventArgs.Cancel = true;
        Hide();
    }

    private void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs eventArgs)
    {
        if (!_settings.IsLocked && eventArgs.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void ApplyClickThrough()
    {
        if (!IsInitialized)
        {
            return;
        }

        var handle = new WindowInteropHelper(this).Handle;
        var extendedStyle = NativeMethods.GetWindowLong(handle, NativeMethods.GwlExStyle);
        if (_settings.IsLocked)
        {
            extendedStyle |= NativeMethods.WsExTransparent | NativeMethods.WsExNoActivate;
        }
        else
        {
            extendedStyle &= ~(NativeMethods.WsExTransparent | NativeMethods.WsExNoActivate);
        }

        NativeMethods.SetWindowLong(handle, NativeMethods.GwlExStyle, extendedStyle);
    }

    private static SolidColorBrush ParseBrush(string value, System.Windows.Media.Color fallback)
    {
        try
        {
            return new SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(value));
        }
        catch (FormatException)
        {
            return new SolidColorBrush(fallback);
        }
    }
}

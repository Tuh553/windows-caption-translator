using System.Security.Cryptography;
using System.Net.Http;
using System.Windows;
using WindowsCaptionTranslator.Interop;
using WindowsCaptionTranslator.Models;
using WindowsCaptionTranslator.Services;
using WindowsCaptionTranslator.Views;

namespace WindowsCaptionTranslator;

public partial class App : System.Windows.Application
{
    private readonly HttpClient _httpClient = new();
    private SettingsStore? _settingsStore;
    private SecretStore? _secretStore;
    private FileAppLogger? _logger;
    private AppSettings _settings = AppSettings.CreateDefault();
    private string? _apiKey;
    private LiveCaptionLifecycleService? _liveCaptionLifecycle;
    private WindowsLiveCaptionSource? _captionSource;
    private TranslationHistory? _history;
    private TranslationCoordinator? _coordinator;
    private OverlayWindow? _overlay;
    private TrayController? _tray;
    private GlobalHotKeyManager? _hotKeys;
    private SettingsWindow? _settingsWindow;
    private HistoryWindow? _historyWindow;
    private int _shutdownStarted;

    protected override async void OnStartup(StartupEventArgs eventArgs)
    {
        base.OnStartup(eventArgs);
        if (eventArgs.Args.Contains("--smoke-test", StringComparer.OrdinalIgnoreCase))
        {
            var smokeWindow = new OverlayWindow(AppSettings.CreateDefault());
            MainWindow = smokeWindow;
            smokeWindow.Show();
            smokeWindow.ClosePermanently();
            Shutdown(0);
            return;
        }

        try
        {
            _settingsStore = new SettingsStore();
            _secretStore = new SecretStore(_settingsStore.RootDirectory);
            _logger = new FileAppLogger(_settingsStore.RootDirectory);
            var loadResult = _settingsStore.Load();
            _settings = loadResult.Settings;

            string? secretWarning = null;
            try
            {
                _apiKey = _secretStore.LoadApiKey();
            }
            catch (Exception exception) when (exception is CryptographicException or IOException)
            {
                secretWarning = "API Key 无法解密，请在设置中重新输入。";
                _logger.Error("secret_load_failed", exception, new Dictionary<string, object?>
                {
                    ["operation"] = "secret_load"
                });
            }

            _liveCaptionLifecycle = new LiveCaptionLifecycleService(_logger);
            _liveCaptionLifecycle.LiveCaptionsClosed += OnLiveCaptionsClosed;
            await _liveCaptionLifecycle.StartAsync();

            _captionSource = new WindowsLiveCaptionSource(_logger);
            _history = new TranslationHistory();
            var translationService = new OpenAiTranslationService(
                _httpClient,
                () => _settings,
                () => _apiKey,
                _logger);
            _coordinator = new TranslationCoordinator(
                _captionSource,
                translationService,
                _history,
                _logger);

            _overlay = new OverlayWindow(_settings);
            MainWindow = _overlay;
            _overlay.Show();

            _tray = new TrayController(
                TogglePause,
                ToggleOverlayVisibility,
                ToggleLock,
                ShowHistory,
                ShowSettings,
                () => _ = ShutdownAsync());
            _tray.SetLocked(_settings.IsLocked);
            _tray.SetOverlayVisible(true);

            _hotKeys = new GlobalHotKeyManager(_overlay);
            _hotKeys.PausePressed += (_, _) => TogglePause();
            _hotKeys.VisibilityPressed += (_, _) => ToggleOverlayVisibility();
            var conflicts = _hotKeys.RegisterDefaults();
            if (conflicts.Count > 0)
            {
                _tray.ShowWarning(
                    "全局快捷键注册冲突",
                    $"无法注册 {string.Join("、", conflicts)}。托盘菜单仍可正常使用。");
            }

            _captionSource.StatusChanged += OnCaptionSourceStatusChanged;
            _coordinator.TranslationCompleted += OnTranslationCompleted;
            _coordinator.StatusChanged += OnPipelineStatusChanged;
            await _coordinator.StartAsync();

            var warning = string.Join(
                Environment.NewLine,
                new[] { loadResult.Warning, secretWarning }.Where(item => !string.IsNullOrWhiteSpace(item)));
            if (warning.Length > 0)
            {
                _tray.ShowWarning("配置提示", warning);
            }

            if (string.IsNullOrWhiteSpace(_apiKey))
            {
                ShowSettings();
            }
        }
        catch (Exception exception)
        {
            System.Windows.MessageBox.Show(
                $"程序启动失败：{exception.Message}",
                "Windows 实时字幕翻译",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            await ShutdownAsync(-1);
        }
    }

    private void OnTranslationCompleted(object? sender, TranslationResult result) =>
        Dispatcher.BeginInvoke(() => _overlay?.SetTranslation(result.TranslatedText));

    private void OnPipelineStatusChanged(object? sender, PipelineStatus status) =>
        Dispatcher.BeginInvoke(() =>
        {
            _tray?.SetStatus(status.Message);
            if (status.State == PipelineState.Error)
            {
                _tray?.ShowWarning("翻译失败", status.Message + " 上一条有效译文已保留。");
            }
        });

    private void OnCaptionSourceStatusChanged(object? sender, CaptionSourceStatus status) =>
        Dispatcher.BeginInvoke(() =>
        {
            _tray?.SetStatus(status.Message);
            _settingsWindow?.UpdateCaptionSourceStatus(status);
            if (status.State is CaptionSourceState.Incompatible or CaptionSourceState.Error)
            {
                _tray?.ShowWarning("字幕源异常", status.Message);
            }
        });

    private void OnLiveCaptionsClosed(object? sender, EventArgs eventArgs) =>
        Dispatcher.BeginInvoke(() => _ = ShutdownAsync());

    private void TogglePause()
    {
        if (_coordinator is null)
        {
            return;
        }

        _coordinator.SetPaused(!_coordinator.IsPaused);
        _tray?.SetPaused(_coordinator.IsPaused);
    }

    private void ToggleOverlayVisibility()
    {
        if (_overlay is null)
        {
            return;
        }

        if (_overlay.IsVisible)
        {
            _overlay.Hide();
        }
        else
        {
            _overlay.Show();
        }

        _tray?.SetOverlayVisible(_overlay.IsVisible);
    }

    private void ToggleLock()
    {
        if (_overlay is null)
        {
            return;
        }

        _overlay.SetLocked(!_overlay.IsLocked);
        _tray?.SetLocked(_overlay.IsLocked);
    }

    private void ShowHistory()
    {
        if (_history is null)
        {
            return;
        }

        if (_historyWindow is null)
        {
            _historyWindow = new HistoryWindow(_history);
            _historyWindow.Closed += (_, _) => _historyWindow = null;
        }

        _historyWindow.Show();
        _historyWindow.Activate();
    }

    private void ShowSettings()
    {
        if (_settingsWindow is not null)
        {
            _settingsWindow.Activate();
            return;
        }

        if (_logger is null || _captionSource is null)
        {
            return;
        }

        _settingsWindow = new SettingsWindow(
            _settings,
            _apiKey ?? string.Empty,
            _captionSource.CurrentStatus,
            SaveSettingsAsync,
            TestConnectionAsync,
            _captionSource.DiagnoseAsync);
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    private Task SaveSettingsAsync(AppSettings settings, string apiKey)
    {
        _settingsStore!.Save(settings);
        _secretStore!.SaveApiKey(apiKey);
        _settings = settings;
        _apiKey = string.IsNullOrWhiteSpace(apiKey) ? null : apiKey.Trim();
        _overlay?.ApplySettings(settings);
        _tray?.SetLocked(settings.IsLocked);
        return Task.CompletedTask;
    }

    private async Task TestConnectionAsync(
        AppSettings settings,
        string apiKey,
        CancellationToken cancellationToken)
    {
        var service = new OpenAiTranslationService(
            _httpClient,
            () => settings,
            () => apiKey,
            _logger!);
        await service.TestConnectionAsync(cancellationToken);
    }

    private async Task ShutdownAsync(int exitCode = 0)
    {
        if (Interlocked.Exchange(ref _shutdownStarted, 1) != 0)
        {
            return;
        }

        if (_liveCaptionLifecycle is not null)
        {
            try
            {
                await _liveCaptionLifecycle.StopAsync(closeLiveCaptions: true);
            }
            catch (Exception exception)
            {
                _logger?.Error("live_captions_close_failed", exception, new Dictionary<string, object?>
                {
                    ["operation"] = "close_live_captions"
                });
                _tray?.ShowWarning("关闭实时字幕失败", "本程序将退出，但 Windows 实时字幕未能自动关闭。");
            }
        }

        if (_coordinator is not null)
        {
            await _coordinator.DisposeAsync();
        }

        _settingsStore?.Save(_settings);
        _hotKeys?.Dispose();
        _tray?.Dispose();
        _historyWindow?.Close();
        _settingsWindow?.Close();
        _overlay?.ClosePermanently();
        _httpClient.Dispose();
        Shutdown(exitCode);
    }
}

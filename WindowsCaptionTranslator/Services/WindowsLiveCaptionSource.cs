using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using WindowsCaptionTranslator.Abstractions;
using WindowsCaptionTranslator.Models;

namespace WindowsCaptionTranslator.Services;

public sealed class WindowsLiveCaptionSource : ICaptionSource
{
    private const string ProcessName = "LiveCaptions";
    private const string CaptionsTextAutomationId = "CaptionsTextBlock";

    /// <summary>
    /// 轮询而非订阅 UI Automation 事件：实时字幕整段文本每次变化都会触发 Subtree 事件，
    /// 而单次跨进程属性读取就要 10-20 ms，事件驱动反而更贵也更难限流。
    /// </summary>
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan ReconnectInterval = TimeSpan.FromSeconds(1);

    /// <summary>连续找不到字幕控件多少次后判定当前 Windows 构建不兼容，约合 5 秒。</summary>
    private const int MissingTextBlockThreshold = 5;

    private readonly CaptionAggregator _aggregator = new();
    private readonly IAppLogger? _logger;
    private readonly object _sync = new();
    private CancellationTokenSource? _lifetimeSource;
    private Task? _worker;
    private AutomationElement? _window;
    private AutomationElement? _captionsTextBlock;
    private long _version;
    private int _missingTextBlockCount;

    public event EventHandler<CaptionSnapshot>? CaptionChanged;

    public event EventHandler<CaptionSourceStatus>? StatusChanged;

    public CaptionSourceStatus CurrentStatus { get; private set; } =
        new(CaptionSourceState.Stopped, "字幕源未启动");

    public WindowsLiveCaptionSource(IAppLogger? logger = null)
    {
        _logger = logger;
    }

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            if (_worker is not null)
            {
                return Task.CompletedTask;
            }

            _lifetimeSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _worker = Task.Run(() => MonitorAsync(_lifetimeSource.Token), _lifetimeSource.Token);
        }

        SetStatus(CaptionSourceState.WaitingForWindow, "等待 Windows 实时字幕");
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        Task? worker;
        lock (_sync)
        {
            worker = _worker;
            _lifetimeSource?.Cancel();
        }

        if (worker is not null)
        {
            try
            {
                await worker.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        lock (_sync)
        {
            _worker = null;
            _lifetimeSource?.Dispose();
            _lifetimeSource = null;
        }

        Invalidate();
        _aggregator.Reset();
        SetStatus(CaptionSourceState.Stopped, "字幕源已停止");
    }

    public Task<string> DiagnoseAsync(CancellationToken cancellationToken = default) =>
        Task.Run(() => BuildDiagnostic(cancellationToken), cancellationToken);

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

    private async Task MonitorAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var interval = PollInterval;
            try
            {
                interval = PollOnce() ? PollInterval : ReconnectInterval;
            }
            catch (ElementNotAvailableException)
            {
                Invalidate();
                SetStatus(CaptionSourceState.WaitingForWindow, "实时字幕窗口已关闭，正在等待重新打开");
                interval = ReconnectInterval;
            }
            catch (Exception exception) when (exception is InvalidOperationException or COMException)
            {
                Invalidate();
                SetStatus(CaptionSourceState.Error, $"读取实时字幕失败：{exception.GetType().Name}");
                interval = ReconnectInterval;
            }

            try
            {
                await Task.Delay(interval, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    /// <summary>读取一次字幕文本。返回 <c>false</c> 表示尚未连上，需要放慢重试节奏。</summary>
    private bool PollOnce()
    {
        var textBlock = EnsureCaptionsTextBlock();
        if (textBlock is null)
        {
            return false;
        }

        // 字幕控件是 XAML TextBlock，全部文本都在 Name 属性上，不支持 TextPattern。
        var rawText = textBlock.Current.Name ?? string.Empty;
        if (string.IsNullOrWhiteSpace(rawText))
        {
            SetStatus(CaptionSourceState.Connected, "Windows 实时字幕已就绪，正在等待语音");
            return true;
        }

        SetStatus(CaptionSourceState.Connected, "已连接 Windows 实时字幕");
        var update = _aggregator.Ingest(rawText);
        if (update is not null)
        {
            Publish(update);
        }

        return true;
    }

    private void Publish(CaptionUpdate update)
    {
        var version = Interlocked.Increment(ref _version);
        _logger?.Info("caption_sentence_published", new Dictionary<string, object?>
        {
            ["version"] = version,
            ["textLength"] = update.Text.Length,
            ["isComplete"] = update.IsComplete
        });
        CaptionChanged?.Invoke(
            this,
            new CaptionSnapshot(version, update.Text, DateTimeOffset.Now, update.IsComplete));
    }

    /// <summary>取回缓存的字幕控件，必要时重新定位窗口和控件。</summary>
    private AutomationElement? EnsureCaptionsTextBlock()
    {
        if (_captionsTextBlock is not null)
        {
            return _captionsTextBlock;
        }

        _window ??= FindLiveCaptionWindow();
        if (_window is null)
        {
            _missingTextBlockCount = 0;
            SetStatus(CaptionSourceState.WaitingForWindow, "正在等待 Windows 实时字幕窗口就绪");
            return null;
        }

        _captionsTextBlock = _window.FindFirst(
            TreeScope.Descendants,
            new PropertyCondition(AutomationElement.AutomationIdProperty, CaptionsTextAutomationId));
        if (_captionsTextBlock is null)
        {
            // 实时字幕可能仍在初始化；持续找不到才判定为构建不兼容。
            _window = null;
            if (++_missingTextBlockCount >= MissingTextBlockThreshold)
            {
                SetStatus(
                    CaptionSourceState.Incompatible,
                    $"已找到实时字幕窗口，但其中没有 {CaptionsTextAutomationId} 控件。请运行控件树诊断。");
            }

            return null;
        }

        _missingTextBlockCount = 0;
        return _captionsTextBlock;
    }

    private void Invalidate()
    {
        _window = null;
        _captionsTextBlock = null;
    }

    /// <summary>
    /// 按进程定位实时字幕窗口。不能靠窗口标题匹配——浏览器标签页或本程序自己的窗口
    /// 都可能带有“实时字幕”字样。
    /// </summary>
    private static AutomationElement? FindLiveCaptionWindow()
    {
        var processes = Process.GetProcessesByName(ProcessName);
        try
        {
            foreach (var process in processes)
            {
                var window = AutomationElement.RootElement.FindFirst(
                    TreeScope.Children,
                    new PropertyCondition(AutomationElement.ProcessIdProperty, process.Id));
                if (window is not null)
                {
                    return window;
                }
            }
        }
        catch (ElementNotAvailableException)
        {
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }

        return null;
    }

    private string BuildDiagnostic(CancellationToken cancellationToken)
    {
        var window = FindLiveCaptionWindow();
        if (window is null)
        {
            return "未找到 Windows 实时字幕窗口。实时字幕可能仍在启动，或当前 Windows 构建不兼容。";
        }

        var builder = new StringBuilder();
        builder.AppendLine("Windows 实时字幕 UI Automation 控件树");
        builder.AppendLine($"生成时间：{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}");
        builder.AppendLine($"字幕控件应为 AutomationId={CaptionsTextAutomationId}，文本读自其 Name 属性。");
        builder.AppendLine("注意：诊断内容可能包含当前字幕，请自行确认后再分享。");
        builder.AppendLine();
        var walker = TreeWalker.ControlViewWalker;
        var count = 0;
        AppendElement(window, 0);
        return builder.ToString();

        void AppendElement(AutomationElement element, int depth)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (count++ >= 300)
            {
                builder.AppendLine("... 已达到 300 个控件的诊断上限 ...");
                return;
            }

            try
            {
                var current = element.Current;
                builder.Append(' ', depth * 2)
                    .Append("- Type=").Append(current.ControlType?.ProgrammaticName ?? "unknown")
                    .Append(" Name=").Append(Quote(current.Name))
                    .Append(" AutomationId=").Append(Quote(current.AutomationId))
                    .Append(" Class=").Append(Quote(current.ClassName))
                    .Append(" Framework=").Append(Quote(current.FrameworkId))
                    .Append(" Offscreen=").Append(current.IsOffscreen)
                    .AppendLine();

                for (var child = walker.GetFirstChild(element);
                     child is not null && count < 300;
                     child = walker.GetNextSibling(child))
                {
                    AppendElement(child, depth + 1);
                }
            }
            catch (ElementNotAvailableException)
            {
                builder.Append(' ', depth * 2).AppendLine("- <控件已失效>");
            }
        }
    }

    private static string Quote(string? value) =>
        string.IsNullOrEmpty(value) ? "\"\"" : $"\"{value.Replace("\r", " ").Replace("\n", " ") }\"";

    private void SetStatus(CaptionSourceState state, string message)
    {
        var next = new CaptionSourceStatus(state, message);
        if (next == CurrentStatus)
        {
            return;
        }

        CurrentStatus = next;
        StatusChanged?.Invoke(this, next);
    }
}

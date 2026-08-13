using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using WindowsCaptionTranslator.Abstractions;

namespace WindowsCaptionTranslator.Services;

internal sealed class SystemLiveCaptionProcessGateway : ILiveCaptionProcessGateway
{
    private const string ProcessName = "LiveCaptions";
    private static readonly TimeSpan GracefulCloseTimeout = TimeSpan.FromSeconds(3);

    public bool IsRunning()
    {
        var processes = Process.GetProcessesByName(ProcessName);
        try
        {
            return processes.Length > 0;
        }
        finally
        {
            DisposeAll(processes);
        }
    }

    public void Start()
    {
        if (IsRunning())
        {
            return;
        }

        var executablePath = Path.Combine(Environment.SystemDirectory, "LiveCaptions.exe");
        if (!File.Exists(executablePath))
        {
            throw new FileNotFoundException("当前系统未找到 Windows 实时字幕程序。", executablePath);
        }

        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = executablePath,
            UseShellExecute = true
        }) ?? throw new InvalidOperationException("Windows 实时字幕进程未能启动。");
    }

    public async Task CloseAsync(CancellationToken cancellationToken)
    {
        var processes = Process.GetProcessesByName(ProcessName);
        if (processes.Length == 0)
        {
            return;
        }

        try
        {
            CloseAutomationWindows(processes.Select(process => process.Id).ToHashSet());
            foreach (var process in processes)
            {
                try
                {
                    if (!process.HasExited)
                    {
                        process.CloseMainWindow();
                    }
                }
                catch (InvalidOperationException)
                {
                }
            }

            var deadline = DateTimeOffset.UtcNow + GracefulCloseTimeout;
            while (DateTimeOffset.UtcNow < deadline)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!IsRunning())
                {
                    return;
                }

                await Task.Delay(100, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            DisposeAll(processes);
        }

        processes = Process.GetProcessesByName(ProcessName);
        try
        {
            foreach (var process in processes)
            {
                try
                {
                    if (!process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                    }
                }
                catch (InvalidOperationException)
                {
                }
            }
        }
        finally
        {
            DisposeAll(processes);
        }
    }

    private static void CloseAutomationWindows(IReadOnlySet<int> processIds)
    {
        var windows = AutomationElement.RootElement.FindAll(TreeScope.Children, Condition.TrueCondition);
        foreach (AutomationElement window in windows)
        {
            try
            {
                if (!processIds.Contains(window.Current.ProcessId) ||
                    !window.TryGetCurrentPattern(WindowPattern.Pattern, out var pattern) ||
                    pattern is not WindowPattern windowPattern)
                {
                    continue;
                }

                windowPattern.Close();
            }
            catch (ElementNotAvailableException)
            {
            }
            catch (InvalidOperationException)
            {
            }
            catch (COMException)
            {
            }
        }
    }

    private static void DisposeAll(IEnumerable<Process> processes)
    {
        foreach (var process in processes)
        {
            process.Dispose();
        }
    }
}

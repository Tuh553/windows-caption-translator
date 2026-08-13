using System.Windows.Input;
using System.Windows.Interop;

namespace WindowsCaptionTranslator.Interop;

public sealed class GlobalHotKeyManager : IDisposable
{
    private const int PauseId = 0x5A01;
    private const int VisibilityId = 0x5A02;
    private readonly HwndSource _source;
    private readonly IntPtr _windowHandle;
    private bool _pauseRegistered;
    private bool _visibilityRegistered;

    public GlobalHotKeyManager(System.Windows.Window owner)
    {
        _windowHandle = new WindowInteropHelper(owner).Handle;
        _source = HwndSource.FromHwnd(_windowHandle)
            ?? throw new InvalidOperationException("无法获取快捷键窗口句柄。");
        _source.AddHook(WindowProcedure);
    }

    public event EventHandler? PausePressed;

    public event EventHandler? VisibilityPressed;

    public IReadOnlyList<string> RegisterDefaults()
    {
        UnregisterAll();
        var conflicts = new List<string>();
        _pauseRegistered = NativeMethods.RegisterHotKey(
            _windowHandle,
            PauseId,
            NativeMethods.ModControl | NativeMethods.ModAlt | NativeMethods.ModNoRepeat,
            (uint)KeyInterop.VirtualKeyFromKey(Key.Space));
        if (!_pauseRegistered)
        {
            conflicts.Add("Ctrl+Alt+Space");
        }

        _visibilityRegistered = NativeMethods.RegisterHotKey(
            _windowHandle,
            VisibilityId,
            NativeMethods.ModControl | NativeMethods.ModAlt | NativeMethods.ModNoRepeat,
            (uint)KeyInterop.VirtualKeyFromKey(Key.H));
        if (!_visibilityRegistered)
        {
            conflicts.Add("Ctrl+Alt+H");
        }

        return conflicts;
    }

    public void Dispose()
    {
        UnregisterAll();
        _source.RemoveHook(WindowProcedure);
    }

    private void UnregisterAll()
    {
        if (_pauseRegistered)
        {
            NativeMethods.UnregisterHotKey(_windowHandle, PauseId);
            _pauseRegistered = false;
        }

        if (_visibilityRegistered)
        {
            NativeMethods.UnregisterHotKey(_windowHandle, VisibilityId);
            _visibilityRegistered = false;
        }
    }

    private IntPtr WindowProcedure(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != NativeMethods.WmHotkey)
        {
            return IntPtr.Zero;
        }

        switch (wParam.ToInt32())
        {
            case PauseId:
                PausePressed?.Invoke(this, EventArgs.Empty);
                handled = true;
                break;
            case VisibilityId:
                VisibilityPressed?.Invoke(this, EventArgs.Empty);
                handled = true;
                break;
        }

        return IntPtr.Zero;
    }
}

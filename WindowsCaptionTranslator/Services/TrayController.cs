using System.Drawing;
using System.Windows.Forms;

namespace WindowsCaptionTranslator.Services;

public sealed class TrayController : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ToolStripMenuItem _pauseItem;
    private readonly ToolStripMenuItem _visibilityItem;
    private readonly ToolStripMenuItem _lockItem;

    public TrayController(
        Action togglePause,
        Action toggleVisibility,
        Action toggleLock,
        Action showHistory,
        Action showSettings,
        Action exit)
    {
        _pauseItem = new ToolStripMenuItem("暂停翻译", null, (_, _) => togglePause());
        _visibilityItem = new ToolStripMenuItem("隐藏悬浮窗", null, (_, _) => toggleVisibility());
        _lockItem = new ToolStripMenuItem("锁定并鼠标穿透", null, (_, _) => toggleLock());
        var menu = new ContextMenuStrip();
        menu.Items.AddRange(new ToolStripItem[]
        {
            _pauseItem,
            _visibilityItem,
            _lockItem,
            new ToolStripSeparator(),
            new ToolStripMenuItem("历史记录", null, (_, _) => showHistory()),
            new ToolStripMenuItem("设置", null, (_, _) => showSettings()),
            new ToolStripSeparator(),
            new ToolStripMenuItem("退出", null, (_, _) => exit())
        });

        _notifyIcon = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "实时字幕翻译",
            ContextMenuStrip = menu,
            Visible = true
        };
        _notifyIcon.DoubleClick += (_, _) => toggleVisibility();
    }

    public void SetPaused(bool paused) => _pauseItem.Text = paused ? "继续翻译" : "暂停翻译";

    public void SetOverlayVisible(bool visible) => _visibilityItem.Text = visible ? "隐藏悬浮窗" : "显示悬浮窗";

    public void SetLocked(bool locked) => _lockItem.Checked = locked;

    public void SetStatus(string status)
    {
        var text = $"实时字幕翻译 - {status}";
        _notifyIcon.Text = text.Length <= 63 ? text : text[..63];
    }

    public void ShowWarning(string title, string message)
    {
        _notifyIcon.BalloonTipTitle = title;
        _notifyIcon.BalloonTipText = message;
        _notifyIcon.BalloonTipIcon = ToolTipIcon.Warning;
        _notifyIcon.ShowBalloonTip(5000);
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.ContextMenuStrip?.Dispose();
        _notifyIcon.Dispose();
    }
}

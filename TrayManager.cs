using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace ZapretGui;

/// <summary>Иконка в системном трее (System.Windows.Forms.NotifyIcon) с цветной индикацией статуса.</summary>
internal sealed class TrayManager : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _toggleItem;
    private readonly Icon _iconRunning;
    private readonly Icon _iconStopped;
    private readonly Icon _iconError;
    private bool _disposed;

    public event Action? OpenRequested;
    public event Action? ToggleRequested;
    public event Action? ExitRequested;

    public TrayManager()
    {
        _iconRunning = CreateIcon(Color.FromArgb(46, 160, 67));
        _iconStopped = CreateIcon(Color.FromArgb(120, 120, 120));
        _iconError = CreateIcon(Color.FromArgb(209, 52, 56));

        var menu = new ContextMenuStrip
        {
            Renderer = new ToolStripProfessionalRenderer(new DarkColorTable()),
            BackColor = Color.FromArgb(37, 37, 38),
            ForeColor = Color.FromArgb(230, 230, 230),
            ShowImageMargin = false
        };

        var openItem = new ToolStripMenuItem("Открыть");
        openItem.Click += (_, _) => OpenRequested?.Invoke();

        _toggleItem = new ToolStripMenuItem("Запустить");
        _toggleItem.Click += (_, _) => ToggleRequested?.Invoke();

        var exitItem = new ToolStripMenuItem("Выход");
        exitItem.Click += (_, _) => ExitRequested?.Invoke();

        menu.Items.Add(openItem);
        menu.Items.Add(_toggleItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(exitItem);

        _icon = new NotifyIcon
        {
            Icon = _iconStopped,
            Text = "Zapret GUI — остановлен",
            ContextMenuStrip = menu,
            Visible = true
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) OpenRequested?.Invoke();
        };
    }

    public void SetState(RunnerState state, string? detail)
    {
        if (_disposed) return;

        switch (state)
        {
            case RunnerState.Running:
                _icon.Icon = _iconRunning;
                _icon.Text = Trim("Zapret GUI — активен" + (string.IsNullOrEmpty(detail) ? "" : ": " + detail));
                _toggleItem.Text = "Остановить";
                break;
            case RunnerState.Error:
                _icon.Icon = _iconError;
                _icon.Text = "Zapret GUI — ошибка";
                _toggleItem.Text = "Запустить";
                break;
            default:
                _icon.Icon = _iconStopped;
                _icon.Text = "Zapret GUI — остановлен";
                _toggleItem.Text = "Запустить";
                break;
        }
    }

    public void Notify(string title, string text)
    {
        if (_disposed) return;
        _icon.ShowBalloonTip(3000, title, text, ToolTipIcon.Warning);
    }

    private static string Trim(string s) => s.Length <= 63 ? s : s[..63]; // лимит NotifyIcon.Text

    private static Icon CreateIcon(Color color)
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var brush = new SolidBrush(color);
            using var pen = new Pen(Color.FromArgb(230, 255, 255, 255), 2.5f);
            g.FillEllipse(brush, 3, 3, 26, 26);
            g.DrawEllipse(pen, 3, 3, 26, 26);
        }

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            NativeMethods.DestroyIcon(hIcon);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _icon.Visible = false;
        _icon.ContextMenuStrip?.Dispose();
        _icon.Dispose();
        _iconRunning.Dispose();
        _iconStopped.Dispose();
        _iconError.Dispose();
    }

    private sealed class DarkColorTable : ProfessionalColorTable
    {
        private static readonly Color Bg = Color.FromArgb(37, 37, 38);
        private static readonly Color Hover = Color.FromArgb(62, 62, 66);
        private static readonly Color Line = Color.FromArgb(60, 60, 60);

        public override Color ToolStripDropDownBackground => Bg;
        public override Color ImageMarginGradientBegin => Bg;
        public override Color ImageMarginGradientMiddle => Bg;
        public override Color ImageMarginGradientEnd => Bg;
        public override Color MenuBorder => Line;
        public override Color MenuItemBorder => Hover;
        public override Color MenuItemSelected => Hover;
        public override Color MenuItemSelectedGradientBegin => Hover;
        public override Color MenuItemSelectedGradientEnd => Hover;
        public override Color SeparatorDark => Line;
        public override Color SeparatorLight => Line;
    }
}

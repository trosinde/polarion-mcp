using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using PolarionMcp.Manager.Core.ViewModels;
using Forms = System.Windows.Forms;

namespace PolarionMcp.Manager.Tray;

/// <summary>Tray icon states, the same in every MCP server of the family.</summary>
public enum TrayState
{
    /// <summary>All connections OK.</summary>
    Running,

    /// <summary>Approval waiting or a token expires soon (yellow dot).</summary>
    Attention,

    /// <summary>A connection not usable or its token expired (red dot).</summary>
    Error,

    /// <summary>All server instances stopped (grey with pause bars).</summary>
    Stopped,
}

/// <summary>Notification-area icon; a click shows the menu, a double-click opens the Manager.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon = new();
    private Icon? _current;

    public TrayIcon()
    {
        _icon.Text = TrayViewModel.AppName;
        _icon.MouseUp += (_, e) =>
        {
            if (e.Button is Forms.MouseButtons.Right or Forms.MouseButtons.Left)
            {
                MenuRequested?.Invoke(this, EventArgs.Empty);
            }
        };
        _icon.MouseDoubleClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
            {
                OpenRequested?.Invoke(this, EventArgs.Empty);
            }
        };
        _icon.BalloonTipClicked += (_, _) => BalloonClicked?.Invoke(this, EventArgs.Empty);
        SetStatus(TrayState.Running, TrayViewModel.AppName);
        _icon.Visible = true;
    }

    public event EventHandler? OpenRequested;

    public event EventHandler? MenuRequested;

    public event EventHandler? BalloonClicked;

    /// <summary>Maps the view model to the icon state: stopped wins, then the worst level, then open approvals.</summary>
    public static TrayState StateOf(TrayViewModel tray) =>
        tray.IsStopped ? TrayState.Stopped
        : tray.OverallLevel == TrayLevel.Error ? TrayState.Error
        : tray.OverallLevel == TrayLevel.Warning || tray.HasOpenApprovals ? TrayState.Attention
        : TrayState.Running;

    public void SetStatus(TrayState state, string tooltip)
    {
        var old = _current;
        _current = CreateIcon(state, 32);
        _icon.Icon = _current;
        _icon.Text = tooltip.Length > 63 ? tooltip[..63] : tooltip;
        if (old is not null)
        {
            DestroyIcon(old.Handle);
            old.Dispose();
        }
    }

    public void ShowBalloon(string title, string text, bool warning) =>
        _icon.ShowBalloonTip(8000, title, text, warning ? Forms.ToolTipIcon.Warning : Forms.ToolTipIcon.Info);

    /// <summary>
    /// The Polarion MCP glyph (two squares and a node joined by lines) in white on a blue tile, with a status dot
    /// (yellow, red) top right, or grey with pause bars when stopped.
    /// </summary>
    public static Icon CreateIcon(TrayState state, int size)
    {
        using var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            var s = size / 24f;
            var tile = state == TrayState.Stopped ? Color.FromArgb(0x8A, 0x8A, 0x8A) : Color.FromArgb(0x00, 0x5F, 0xB8);
            using (var bg = new SolidBrush(tile))
            using (var path = Rounded(1 * s, 1 * s, 22 * s, 22 * s, 5 * s))
            {
                g.FillPath(bg, path);
            }

            using var white = new SolidBrush(Color.White);
            using var faint = new SolidBrush(Color.FromArgb(204, Color.White));
            void Cell(Brush b, float x, float y)
            {
                using var p = Rounded(x * s, y * s, 5 * s, 5 * s, 1 * s);
                g.FillPath(b, p);
            }

            if (state == TrayState.Stopped)
            {
                Cell(white, 4.5f, 4.5f);
                Cell(faint, 4.5f, 14.5f);
                g.FillRectangle(white, 13 * s, 12 * s, 2 * s, 7 * s);
                g.FillRectangle(white, 17 * s, 12 * s, 2 * s, 7 * s);
            }
            else
            {
                using var line = new Pen(Color.FromArgb(179, Color.White), 1.8f * s);
                g.DrawLine(line, 7 * s, 7 * s, 17 * s, 12 * s);
                g.DrawLine(line, 7 * s, 7 * s, 7 * s, 17 * s);
                g.DrawLine(line, 7 * s, 17 * s, 17 * s, 12 * s);
                Cell(white, 4.5f, 4.5f);
                Cell(faint, 4.5f, 14.5f);
                g.FillEllipse(white, 14 * s, 9 * s, 6 * s, 6 * s);
            }

            if (state is TrayState.Attention or TrayState.Error)
            {
                var color = state == TrayState.Attention ? Color.FromArgb(0xE3, 0xB1, 0x00) : Color.FromArgb(0xC4, 0x2B, 0x1C);
                using var dot = new SolidBrush(color);
                using var ring = new Pen(Color.White, 1.2f * s);
                g.FillEllipse(dot, 16 * s, 0, 8 * s, 8 * s);
                g.DrawEllipse(ring, 16 * s, 0, 8 * s, 8 * s);
            }
        }

        return Icon.FromHandle(bmp.GetHicon());
    }

    private static GraphicsPath Rounded(float x, float y, float w, float h, float r)
    {
        var p = new GraphicsPath();
        p.AddArc(x, y, 2 * r, 2 * r, 180, 90);
        p.AddArc(x + w - 2 * r, y, 2 * r, 2 * r, 270, 90);
        p.AddArc(x + w - 2 * r, y + h - 2 * r, 2 * r, 2 * r, 0, 90);
        p.AddArc(x, y + h - 2 * r, 2 * r, 2 * r, 90, 90);
        p.CloseFigure();
        return p;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr handle);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        if (_current is not null)
        {
            DestroyIcon(_current.Handle);
            _current.Dispose();
        }
    }
}

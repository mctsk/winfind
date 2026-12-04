using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using WinFind.Interop;

namespace WinFind.Services;

public sealed class TrayIconService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly Icon _customIcon;
    private bool _disposed;

    public event Action? OpenRequested;
    public event Action? RefreshIndexRequested;
    public event Action? ExitRequested;

    public TrayIconService()
    {
        _customIcon = CreateSpotlightIcon();

        var menu = new ContextMenuStrip();
        var openItem = new ToolStripMenuItem("Aramayı Aç (Win + Space)");
        openItem.Font = new Font(openItem.Font, FontStyle.Bold);
        openItem.Click += (_, _) => OpenRequested?.Invoke();

        var refreshItem = new ToolStripMenuItem("İndeksi Yenile");
        refreshItem.Click += (_, _) => RefreshIndexRequested?.Invoke();

        var startupItem = new ToolStripMenuItem("Windows Başlangıcında Çalıştır")
        {
            Checked = StartupHelper.IsStartupEnabled(),
            CheckOnClick = true
        };
        startupItem.CheckedChanged += (_, _) => StartupHelper.SetStartupEnabled(startupItem.Checked);

        var exitItem = new ToolStripMenuItem("Çıkış");
        exitItem.Click += (_, _) => ExitRequested?.Invoke();

        menu.Items.Add(openItem);
        menu.Items.Add(refreshItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(startupItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(exitItem);

        _notifyIcon = new NotifyIcon
        {
            Icon = _customIcon,
            Text = "WinFind — Spotlight Arama (Win + Space)",
            ContextMenuStrip = menu,
            Visible = true
        };

        _notifyIcon.DoubleClick += (_, _) => OpenRequested?.Invoke();
    }

    public static (double Left, double Top, double Width, double Height) GetActiveScreenWorkAreaDip(double dpiScaleX, double dpiScaleY)
    {
        Point cursor = Cursor.Position;
        Screen screen = Screen.FromPoint(cursor);
        Rectangle bounds = screen.WorkingArea;
        return (
            bounds.Left / dpiScaleX,
            bounds.Top / dpiScaleY,
            bounds.Width / dpiScaleX,
            bounds.Height / dpiScaleY
        );
    }

    private static Icon CreateSpotlightIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            // Glass rounded square background
            using var path = CreateRoundedRect(new RectangleF(2, 2, 28, 28), 8f);
            using var bgBrush = new LinearGradientBrush(
                new PointF(0, 0),
                new PointF(32, 32),
                Color.FromArgb(235, 56, 189, 248),
                Color.FromArgb(235, 59, 130, 246));
            g.FillPath(bgBrush, path);

            using var borderPen = new Pen(Color.FromArgb(180, 255, 255, 255), 1.2f);
            g.DrawPath(borderPen, path);

            // Magnifying glass lens & handle
            using var whitePen = new Pen(Color.White, 2.8f)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round
            };
            g.DrawEllipse(whitePen, 8.5f, 8.5f, 11f, 11f);
            g.DrawLine(whitePen, 18f, 18f, 23.5f, 23.5f);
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

    private static GraphicsPath CreateRoundedRect(RectangleF rect, float radius)
    {
        float d = radius * 2f;
        var path = new GraphicsPath();
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _customIcon.Dispose();
    }
}

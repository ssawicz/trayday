using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;
using System.Windows.Interop;

namespace CalendarFlyout.Win
{
    /// <summary>Globalny skrót klawiszowy podpięty pod uchwyt okna flyoutu.</summary>
    internal sealed class HotkeyManager : IDisposable
    {
        private const int HotkeyId = 0xB001;
        private readonly IntPtr _hwnd;
        private readonly HwndSource _source;
        private bool _registered;

        public event Action? Pressed;

        public HotkeyManager(System.Windows.Window window)
        {
            _hwnd = new WindowInteropHelper(window).EnsureHandle();
            _source = HwndSource.FromHwnd(_hwnd);
            _source.AddHook(Hook);
        }

        public bool Register(uint modifiers, uint virtualKey)
        {
            _registered = NativeMethods.RegisterHotKey(_hwnd, HotkeyId, modifiers | NativeMethods.MOD_NOREPEAT, virtualKey);
            return _registered;
        }

        private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == NativeMethods.WM_HOTKEY && wParam.ToInt32() == HotkeyId)
            {
                Pressed?.Invoke();
                handled = true;
            }
            return IntPtr.Zero;
        }

        public void Dispose()
        {
            if (_registered) NativeMethods.UnregisterHotKey(_hwnd, HotkeyId);
            _registered = false;
            _source.RemoveHook(Hook);
        }
    }

    /// <summary>Ikona w zasobniku z dzisiejszym numerem dnia.</summary>
    internal sealed class TrayIcon : IDisposable
    {
        private readonly NotifyIcon _icon;
        private IntPtr _hIcon = IntPtr.Zero;
        private Icon? _current;

        public event Action? ToggleRequested;
        public event Action? RefreshRequested;
        public event Action? SettingsRequested;
        public event Action? ExitRequested;

        public TrayIcon()
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add("Pokaż kalendarz", null, (_, _) => ToggleRequested?.Invoke());
            menu.Items.Add("Odśwież", null, (_, _) => RefreshRequested?.Invoke());
            menu.Items.Add("Ustawienia…", null, (_, _) => SettingsRequested?.Invoke());
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Zakończ", null, (_, _) => ExitRequested?.Invoke());

            _icon = new NotifyIcon
            {
                Text = "Kalendarz (Win+Shift+K)",
                ContextMenuStrip = menu,
                Visible = true,
            };
            _icon.MouseClick += (_, e) =>
            {
                if (e.Button == MouseButtons.Left) ToggleRequested?.Invoke();
            };
            SetDay(DateTime.Today);
        }

        public void SetDay(DateTime day)
        {
            using var bmp = new Bitmap(32, 32);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);

                using var body = RoundedRect(new Rectangle(1, 2, 30, 29), 5);
                using var bodyBrush = new SolidBrush(Color.FromArgb(255, 245, 245, 245));
                g.FillPath(bodyBrush, body);

                using var band = RoundedRect(new Rectangle(1, 2, 30, 10), 5);
                using var bandBrush = new SolidBrush(Color.FromArgb(255, 0, 120, 212));
                g.FillPath(bandBrush, band);
                g.FillRectangle(bandBrush, 1, 7, 30, 5);

                using var font = new Font("Segoe UI", 13f, FontStyle.Bold, GraphicsUnit.Pixel);
                using var textBrush = new SolidBrush(Color.FromArgb(255, 32, 32, 32));
                var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                g.DrawString(day.Day.ToString(), font, textBrush, new RectangleF(0, 11, 32, 21), fmt);
            }

            var newHandle = bmp.GetHicon();
            var newIcon = Icon.FromHandle(newHandle);
            _icon.Icon = newIcon;

            _current?.Dispose();
            if (_hIcon != IntPtr.Zero) NativeMethods.DestroyIcon(_hIcon);
            _current = newIcon;
            _hIcon = newHandle;
        }

        public void ShowBalloon(string title, string text) =>
            _icon.ShowBalloonTip(5000, title, text, ToolTipIcon.Info);

        private static GraphicsPath RoundedRect(Rectangle r, int radius)
        {
            var p = new GraphicsPath();
            int d = radius * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public void Dispose()
        {
            _icon.Visible = false;
            _icon.Dispose();
            _current?.Dispose();
            if (_hIcon != IntPtr.Zero) NativeMethods.DestroyIcon(_hIcon);
        }
    }
}

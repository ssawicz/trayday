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

    /// <summary>
    /// Ikona w zasobniku z dzisiejszym numerem dnia. Menu (prawy przycisk) rysuje aplikacja w WPF z motywem Fluent,
    /// a dymki służą jako powiadomienia Windows (Windows 10/11 pokazuje je jako zwykłe powiadomienia systemowe).
    /// </summary>
    internal sealed class TrayIcon : IDisposable
    {
        private readonly NotifyIcon _icon;
        private IntPtr _hIcon = IntPtr.Zero;
        private Icon? _current;
        private Action? _balloonClick;

        public event Action? ToggleRequested;
        /// <summary>Prawy przycisk: aplikacja pokazuje swoje menu przy kursorze.</summary>
        public event Action? MenuRequested;

        public TrayIcon()
        {
            _icon = new NotifyIcon
            {
                Text = "TrayDay (Win+Shift+K)",
                Visible = true,
            };
            _icon.MouseUp += (_, e) =>
            {
                if (e.Button == MouseButtons.Left) ToggleRequested?.Invoke();
                else if (e.Button == MouseButtons.Right) MenuRequested?.Invoke();
            };
            _icon.BalloonTipClicked += (_, _) => { var a = _balloonClick; _balloonClick = null; a?.Invoke(); };
            _icon.BalloonTipClosed += (_, _) => _balloonClick = null;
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

        /// <summary>Powiadomienie Windows; <paramref name="onClick"/> po kliknięciu w nie (np. otwarcie dnia w panelu).</summary>
        public void ShowBalloon(string title, string text, Action? onClick = null, int timeoutMs = 10000)
        {
            _balloonClick = onClick;
            // limity Windows: tytuł 63 znaki, treść 255
            _icon.ShowBalloonTip(timeoutMs, Trim(title, 63), Trim(text, 255), ToolTipIcon.None);
        }

        private static string Trim(string s, int max) => Core.TextSanitizer.Truncate(s, max); // bez rozcinania surogatów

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

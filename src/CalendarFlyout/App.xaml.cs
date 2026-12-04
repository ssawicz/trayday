using System;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using CalendarFlyout.Core;
using CalendarFlyout.UI;
using CalendarFlyout.Win;

namespace CalendarFlyout
{
    public partial class App : Application
    {
        private const string InstanceName = @"Local\CalendarFlyout.Instance";
        private const string ShowEventName = @"Local\CalendarFlyout.Show";
        private const uint VK_K = 0x4B;

        private Mutex? _mutex;
        private bool _ownsMutex;
        private EventWaitHandle? _showEvent;
        private RegisteredWaitHandle? _showWait;

        private SettingsStore _store = null!;
        private AppSettings _settings = null!;
        private DpapiFileCache _cache = null!;
        private HttpClient _http = null!;
        private CalendarService _svc = null!;
        private FlyoutWindow _flyout = null!;
        private TrayIcon _tray = null!;
        private HotkeyManager? _hotkey;
        private DispatcherTimer _timer = null!;
        private DateTime _iconDay;
        private SettingsWindow? _settingsWindow;
        private AddEventWindow? _addWindow;
        private GoogleHub _google = null!;
        private MicrosoftHub _microsoft = null!;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            // jedna instancja; druga tylko prosi pierwszą o pokazanie okna
            _mutex = new Mutex(true, InstanceName, out _ownsMutex);
            _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
            if (!_ownsMutex)
            {
                _showEvent.Set();
                Shutdown();
                return;
            }
            _showWait = ThreadPool.RegisterWaitForSingleObject(_showEvent,
                (_, _) => Dispatcher.BeginInvoke(new Action(() => _flyout.ShowFlyout())), null, -1, false);

            DispatcherUnhandledException += (_, ex) => { ErrorLog.Write(ex.Exception); ex.Handled = true; };
            TaskScheduler.UnobservedTaskException += (_, ex) => { ErrorLog.Write(ex.Exception); ex.SetObserved(); };

            _http = new HttpClient(new SocketsHttpHandler
            {
                AllowAutoRedirect = true,           // https -> http nie jest śledzone przez .NET
                MaxAutomaticRedirections = 5,
                PooledConnectionLifetime = TimeSpan.FromMinutes(10),
                AutomaticDecompression = System.Net.DecompressionMethods.All,
            })
            { Timeout = TimeSpan.FromSeconds(30) };
            _http.DefaultRequestHeaders.UserAgent.ParseAdd($"TrayDay/{AppVersion.Major}.{AppVersion.Minor}.{AppVersion.Patch}");

            _store = new SettingsStore();
            _settings = _store.Load();
            _cache = new DpapiFileCache();
            _svc = new CalendarService();
            _google = new GoogleHub(_settings, _store, _http, _cache);
            _microsoft = new MicrosoftHub(_settings, _store, _http, _cache);
            ApplySources();

            _flyout = new FlyoutWindow(_svc, _settings.AgendaDays);
            _flyout.SettingsRequested += OpenSettings;
            _flyout.RefreshRequested += () => _ = RefreshAsync();
            _flyout.AddRequested += OpenAddEvent;
            _flyout.SetCanAdd(_google.IsConnected && _google.WritableCalendars.Count > 0);
            new WindowInteropHelper(_flyout).EnsureHandle();

            _tray = new TrayIcon();
            _tray.ToggleRequested += () => _flyout.Toggle();
            _tray.RefreshRequested += () => _ = RefreshAsync();
            _tray.SettingsRequested += OpenSettings;
            _tray.ExitRequested += ExitApp;
            _tray.AboutRequested += ShowAbout;
            _tray.UpdateRequested += () => OpenUrl(UpdateCheck.ReleasesUrl);
            _iconDay = DateTime.Today;

            _hotkey = new HotkeyManager(_flyout);
            _hotkey.Pressed += () => _flyout.Toggle();
            if (!_hotkey.Register(NativeMethods.MOD_WIN | NativeMethods.MOD_SHIFT, VK_K))
                _tray.ShowBalloon("Kalendarz", "Skrót Win+Shift+K jest zajęty przez inny program. Użyj ikony w zasobniku.");

            _timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
            int minutes = 0;
            _timer.Tick += (_, _) =>
            {
                if (DateTime.Today != _iconDay) { _iconDay = DateTime.Today; _tray.SetDay(_iconDay); }
                if (++minutes >= Math.Max(1, _settings.RefreshMinutes)) { minutes = 0; _ = RefreshAsync(); }
                _ = CheckForUpdateAsync(); // pierwszy raz minutę po starcie, potem najwyżej raz na dobę
            };
            _timer.Start();

            _ = RefreshAsync();
            if (_settings.Calendars.Count == 0 && !_google.IsConnected && !_microsoft.IsConnected) OpenSettings();
        }

        private void ApplySources()
        {
            var ics = _settings.Calendars
                .Where(c => c.Enabled)
                .Select(c =>
                {
                    var protectedUrl = c.ProtectedUrl; // odszyfrowanie dopiero w chwili pobierania
                    return (ICalendarSource)new IcsCalendarSource(c.Id, c.Name, c.Color,
                        () => Dpapi.TryUnprotectString(protectedUrl), _cache, _http);
                });
            _svc.SetSources(ics.Concat(_google.CreateSources()).Concat(_microsoft.CreateSources()).ToList());
            _flyout?.SetCanAdd(_google.IsConnected && _google.WritableCalendars.Count > 0);
        }

        private void OpenAddEvent(DateTime day)
        {
            if (_addWindow != null) { _addWindow.Activate(); return; }
            _addWindow = new AddEventWindow(_google, day, RefreshAsync);
            _addWindow.Closed += (_, _) => _addWindow = null;
            _addWindow.Show();
            _addWindow.Activate();
        }

        private async Task RefreshAsync()
        {
            try { await _svc.RefreshAsync(CancellationToken.None); }
            catch (Exception ex) { ErrorLog.Write(ex); }
        }

        /// <summary>Wersja programu z atrybutu InformationalVersion (bez części „+commit”).</summary>
        internal static UpdateCheck.SemVer AppVersion { get; } =
            UpdateCheck.Parse(typeof(App).Assembly
                .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
                .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion)
            ?? new UpdateCheck.SemVer(0, 0, 0, Array.Empty<string>());

        private string? _newerVersion;
        private bool _checking;
        private DateTime _retryAfterUtc; // po udanym sprawdzeniu +24 h, po błędzie +1 h

        private async Task CheckForUpdateAsync()
        {
            if (!_settings.CheckUpdates || _checking || DateTime.UtcNow < _retryAfterUtc) return;
            _checking = true;
            try
            {
                var newer = await UpdateCheck.FetchNewerAsync(_http, AppVersion.ToString(), CancellationToken.None);
                _retryAfterUtc = DateTime.UtcNow.AddHours(24);
                // to samo wydanie ogłaszamy raz na uruchomienie programu
                if (newer != null && newer != _newerVersion)
                {
                    _newerVersion = newer;
                    _tray.ShowUpdate(newer);
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or FormatException or System.Text.Json.JsonException)
            {
                // brak sieci albo limit zapytań GitHuba: kolejna próba za godzinę, bez komunikatu
                _retryAfterUtc = DateTime.UtcNow.AddHours(1);
            }
            finally { _checking = false; }
        }

        private void ShowAbout()
        {
            var update = _newerVersion != null ? $"\n\nDostępna jest nowsza wersja: {_newerVersion}." : "";
            var text = $"TrayDay {AppVersion}\n\nKalendarz w zasobniku Windows: iCal, Google Calendar i Outlook.\nLicencja MIT, kod źródłowy: {UpdateCheck.ProjectUrl}{update}\n\nOtworzyć stronę projektu?";
            if (MessageBox.Show(text, "O programie", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
                OpenUrl(_newerVersion != null ? UpdateCheck.ReleasesUrl : UpdateCheck.ProjectUrl);
        }

        /// <summary>Otwiera wyłącznie stałe adresy projektu (nie treść z sieci) w domyślnej przeglądarce.</summary>
        private static void OpenUrl(string url)
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception ex) { ErrorLog.Write(ex); }
        }

        private void OpenSettings()
        {
            if (_settingsWindow != null) { _settingsWindow.Activate(); return; }
            _flyout.HideFlyout();
            _settingsWindow = new SettingsWindow(_settings, _store, _cache, _http, _google, _microsoft, async () =>
            {
                ApplySources();
                await RefreshAsync();
            });
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
            _settingsWindow.Show();
            _settingsWindow.Activate();
        }

        private void ExitApp()
        {
            _timer?.Stop();
            _hotkey?.Dispose();
            _tray?.Dispose();
            Shutdown();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            _showWait?.Unregister(null);
            _showEvent?.Dispose();
            if (_ownsMutex) { try { _mutex?.ReleaseMutex(); } catch { } }
            _mutex?.Dispose();
            _http?.Dispose();
            base.OnExit(e);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using CalendarFlyout.Core;
using CalendarFlyout.UI;
using CalendarFlyout.Win;

namespace CalendarFlyout
{
    public partial class App : Application
    {
        private const uint VK_K = 0x4B;

        private Mutex? _mutex;
        private bool _ownsMutex;
        private EventWaitHandle? _showEvent;
        private RegisteredWaitHandle? _showWait;

        private SettingsStore _store = null!;
        private AppSettings _settings = null!;
        private DpapiFileCache _cache = null!;
        private HttpClient _http = null!;
        /// <summary>Osobny klient dla adresów iCal: bez automatycznych przekierowań i ciasteczek (SEC-15).</summary>
        private HttpClient _icsHttp = null!;
        private CalendarService _svc = null!;
        private FlyoutWindow _flyout = null!;
        private TrayIcon _tray = null!;
        private HotkeyManager? _hotkey;
        private DispatcherTimer _timer = null!;
        private DateTime _iconDay;
        private SettingsWindow? _settingsWindow;
        private AddEventWindow? _addWindow;
        private EventDetailsWindow? _detailsWindow;
        private GoogleHub _google = null!;
        private MicrosoftHub _microsoft = null!;

        private OpenFilePipe? _openPipe;

        /// <summary>Wywołanie z deinstalatora: unieważnij i usuń sekrety, bez ikony i okien.</summary>
        internal const string PurgeSecretsSwitch = "--purge-secrets";
        /// <summary>Otwarcie pliku .ics (dwuklik, „Otwórz za pomocą”): <c>--open "ścieżka"</c>.</summary>
        internal const string OpenSwitch = "--open";

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            // Handlery przed czymkolwiek, co może rzucić: inaczej błąd przy starcie kończy proces bez wpisu w error.log (SEC-26).
            AppDomain.CurrentDomain.UnhandledException += (_, ex) => { if (ex.ExceptionObject is Exception err) ErrorLog.Write(err); };
            DispatcherUnhandledException += (_, ex) => { ErrorLog.Write(ex.Exception); ex.Handled = true; };
            TaskScheduler.UnobservedTaskException += (_, ex) => { ErrorLog.Write(ex.Exception); ex.SetObserved(); };

            if (e.Args.Any(a => string.Equals(a, PurgeSecretsSwitch, StringComparison.OrdinalIgnoreCase)))
            {
                _ = PurgeSecretsAndExitAsync();
                return;
            }

            // Program przetwarza zaproszenia i pliki iCal od obcych osób, więc nie działa z pełnym tokenem
            // administratora (np. uruchomiony przez instalator „Jako administrator”) (SEC-23).
            if (IsElevated())
            {
                MessageBox.Show("Uruchom TrayDay bez uprawnień administratora (zwykłym dwuklikiem albo z menu Start).",
                    "TrayDay", MessageBoxButton.OK, MessageBoxImage.Warning);
                Shutdown(1);
                return;
            }

            string? openPath = OpenArgument(e.Args);

            // Jedna instancja; druga tylko prosi pierwszą o pokazanie okna albo przekazuje jej plik .ics. Nazwy z SID
            // użytkownika, żeby obiekt o stałej nazwie, założony przez inny proces lub konto w tej sesji, nie blokował programu (SEC-26).
            var (instanceName, showEventName, openPipeName) = InstanceObjectNames();
            try
            {
                _mutex = new Mutex(true, instanceName, out _ownsMutex);
                _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, showEventName);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or WaitHandleCannotBeOpenedException or System.IO.IOException)
            {
                ErrorLog.Write(ex);
                StartupBlocked();
                return;
            }
            if (!_ownsMutex)
            {
                if (!OtherInstanceRunning())
                {
                    // mutex trzyma ktoś inny niż TrayDay: nie kończymy się po cichu
                    ErrorLog.Write(new InvalidOperationException("Obiekt pojedynczej instancji jest zajęty, a TrayDay nie działa w tej sesji."));
                    StartupBlocked();
                    return;
                }
                if (openPath == null) _showEvent.Set();
                else if (!OpenFilePipe.Send(openPipeName, openPath))
                    MessageBox.Show("TrayDay działa, ale nie przyjął pliku .ics. Spróbuj otworzyć go jeszcze raz za chwilę.",
                        "TrayDay", MessageBoxButton.OK, MessageBoxImage.Warning);
                Shutdown();
                return;
            }
            _showWait = ThreadPool.RegisterWaitForSingleObject(_showEvent,
                (_, _) => Dispatcher.BeginInvoke(new Action(() => _flyout.ShowFlyout())), null, -1, false);

            _http = CreateHttpClient();
            _icsHttp = CreateIcsHttpClient();

            _store = new SettingsStore();
            _settings = _store.Load();
            _cache = new DpapiFileCache();
            DpapiFileCache.RemoveLegacyFiles();
            _svc = new CalendarService();
            _google = new GoogleHub(_settings, _store, _http, _cache);
            _microsoft = new MicrosoftHub(_settings, _store, _http, _cache);
            ApplySources();

            _flyout = new FlyoutWindow(_svc, _settings.AgendaDays);
            _flyout.SettingsRequested += OpenSettings;
            _flyout.RefreshRequested += () => _ = RefreshAsync();
            _flyout.AddRequested += OpenAddEvent;
            _flyout.EventRequested += OpenEventDetails;
            _flyout.Hidden += () => _detailsWindow?.Close(); // panel szczegółów znika razem z kalendarzem
            _flyout.SetCanAdd(_google.IsConnected && _google.WritableCalendars.Count > 0);
            new WindowInteropHelper(_flyout).EnsureHandle();

            _tray = new TrayIcon();
            _tray.ToggleRequested += () => _flyout.Toggle();
            _tray.MenuRequested += ShowTrayMenu;
            _iconDay = DateTime.Today;

            _openPipe = new OpenFilePipe(openPipeName, p => Dispatcher.BeginInvoke(new Action(() => _ = OpenIcsFileAsync(p))));
            _openPipe.Start();

            // przypomnienia działają od pierwszego uruchomienia tej wersji; wcześniejszych terminów nie nadrabiamy.
            // Stare klucze (jawny UID/tytuł, dowolna długość) są usuwane; RemindersSince = teraz, żeby
            // pokazane już przypomnienia nie wróciły pod nowym kluczem.
            bool droppedLegacy = ReminderPlanner.DropLegacyKeys(_settings.ShownReminders);
            if (_settings.RemindersSince == null || droppedLegacy)
            {
                _settings.RemindersSince = DateTime.Now;
                try { _store.SaveIfLoaded(_settings); } catch (Exception ex) { ErrorLog.Write(ex); }
            }
            if (_store.LoadFailed)
                _tray.ShowBalloon("Nie udało się wczytać ustawień",
                    "Plik ustawień jest uszkodzony i nie został nadpisany." + (_store.BrokenCopyPath != null ? " Kopia: " + _store.BrokenCopyPath : ""));
            else if (_store.RestoredFromBackup)
                _tray.ShowBalloon("Ustawienia wczytane z kopii zapasowej",
                    "Plik ustawień był uszkodzony, więc program użył ostatniej kopii. Ostatnia zmiana mogła zostać utracona.");

            _hotkey = new HotkeyManager(_flyout);
            _hotkey.Pressed += () => _flyout.Toggle();
            if (!_hotkey.Register(NativeMethods.MOD_WIN | NativeMethods.MOD_SHIFT, VK_K))
                _tray.ShowBalloon("Skrót Win+Shift+K jest zajęty", "Inny program używa tego skrótu. Kalendarz otworzysz kliknięciem ikony w zasobniku.");

            _timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
            int minutes = 0;
            _timer.Tick += (_, _) =>
            {
                if (DateTime.Today != _iconDay) { _iconDay = DateTime.Today; _tray.SetDay(_iconDay); }
                if (++minutes >= Math.Max(1, _settings.RefreshMinutes)) { minutes = 0; _ = RefreshAsync(); }
                _ = CheckForUpdateAsync(); // pierwszy raz minutę po starcie, potem najwyżej raz na dobę
                CheckReminders();
            };
            _timer.Start();

            _ = RefreshAsync();
            if (openPath != null) _ = OpenIcsFileAsync(openPath);
            else if (_settings.Calendars.Count == 0 && !_google.IsConnected && !_microsoft.IsConnected) OpenSettings();
        }

        /// <summary>Ścieżka po <see cref="OpenSwitch"/> albo null. Inne argumenty są ignorowane.</summary>
        private static string? OpenArgument(string[] args)
        {
            for (int i = 0; i + 1 < args.Length; i++)
                if (string.Equals(args[i], OpenSwitch, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            return null;
        }

        // ------------------------------------------------------------ pliki .ics

        private IcsPreviewWindow? _previewWindow;

        /// <summary>
        /// Podgląd pliku .ics z dysku. Nic nie jest dodawane samo: „Dodaj do Google…” otwiera okno nowego
        /// wydarzenia wypełnione danymi z pliku, które użytkownik sprawdza i zapisuje.
        /// </summary>
        private async Task OpenIcsFileAsync(string rawPath)
        {
            try
            {
                if (!IcsFile.TryValidatePath(rawPath, out var fullPath, out var error)) { IcsFileError(error); return; }
                IcsFilePreview preview;
                try { preview = await Task.Run(() => IcsFile.Load(fullPath)); }
                catch (SourceException ex) { IcsFileError(ex.Message); return; }

                _flyout.HideFlyout();
                _previewWindow?.Close();
                _previewWindow = new IcsPreviewWindow(System.IO.Path.GetFileName(fullPath), preview,
                    _google.IsConnected && _google.WritableCalendars.Count > 0,
                    item => OpenAddEvent(item.Start.Date, item.ToNewEvent()));
                _previewWindow.Closed += (_, _) => _previewWindow = null;
                _previewWindow.Show();
                _previewWindow.Activate();
            }
            catch (Exception ex)
            {
                ErrorLog.Write(ex);
                IcsFileError("błąd: " + ex.GetType().Name);
            }
        }

        private static void IcsFileError(string reason) =>
            MessageBox.Show("Nie można otworzyć pliku .ics: " + reason + ".", "TrayDay", MessageBoxButton.OK, MessageBoxImage.Warning);

        private void PickIcsFile()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Otwórz plik .ics",
                Filter = "Kalendarz iCal (*.ics)|*.ics",
                CheckFileExists = true,
            };
            if (dlg.ShowDialog() == true) _ = OpenIcsFileAsync(dlg.FileName);
        }

        private static HttpClient CreateHttpClient()
        {
            // Google, Microsoft, endpointy tokenów i GitHub (SEC-34): bez ciasteczek, mało przekierowań,
            // ograniczony bufor odpowiedzi (64 MB mieści stronę 2500 wydarzeń Google).
            var http = new HttpClient(new SocketsHttpHandler
            {
                UseCookies = false,
                AllowAutoRedirect = true,           // https -> http nie jest śledzone przez .NET
                MaxAutomaticRedirections = 3,
                PooledConnectionLifetime = TimeSpan.FromMinutes(10),
                ConnectTimeout = TimeSpan.FromSeconds(15),
                AutomaticDecompression = System.Net.DecompressionMethods.GZip | System.Net.DecompressionMethods.Deflate | System.Net.DecompressionMethods.Brotli,
            })
            { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = 64L * 1024 * 1024 };
            // Bez numeru wersji (SEC-37); wersję dostaje tylko zapytanie o aktualizacje (UpdateCheck).
            http.DefaultRequestHeaders.UserAgent.ParseAdd("TrayDay");
            return http;
        }

        /// <summary>
        /// Klient dla subskrypcji iCal. Przekierowania obsługuje IcsCalendarSource ręcznie (bez przejścia
        /// z adresu publicznego na lokalny), a ciasteczka od obcych serwerów nie są zapamiętywane.
        /// ConnectCallback łączy się tylko z adresem, który sam sprawdził (bez DNS rebinding).
        /// </summary>
        private static HttpClient CreateIcsHttpClient()
        {
            var http = new HttpClient(new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                ConnectCallback = IcsCalendarSource.ConnectAsync,
                UseCookies = false,
                PooledConnectionLifetime = TimeSpan.FromMinutes(10),
                ConnectTimeout = TimeSpan.FromSeconds(15),
                AutomaticDecompression = System.Net.DecompressionMethods.All,
            })
            { Timeout = TimeSpan.FromSeconds(30) };
            // Serwer kalendarza nie dowiaduje się, którą wersję programu ma subskrybent (SEC-37).
            http.DefaultRequestHeaders.UserAgent.ParseAdd("TrayDay");
            return http;
        }

        /// <summary>
        /// Deinstalacja (SEC-14): unieważnia token Google, usuwa tokeny Google i Microsoft, dane klienta OAuth,
        /// tajne adresy iCal, pamięć podręczną i kopie ustawień. Preferencje (nazwy kalendarzy, kolory) zostają,
        /// jeśli użytkownik nie wybrał usunięcia ustawień.
        /// </summary>
        private async Task PurgeSecretsAndExitAsync()
        {
            try
            {
                using var http = CreateHttpClient();
                var store = new SettingsStore();
                var settings = store.Load();
                var cache = new DpapiFileCache();
                if (!store.LoadFailed)
                {
                    try { await new GoogleHub(settings, store, http, cache).DisconnectAsync(); } catch (Exception ex) { ErrorLog.Write(ex); }
                    try { new MicrosoftHub(settings, store, http, cache).Disconnect(); } catch (Exception ex) { ErrorLog.Write(ex); }
                    if (settings.Google != null) settings.Google.ProtectedClient = "";
                    foreach (var c in settings.Calendars) c.ProtectedUrl = "";
                    store.Save(settings);
                }
                store.PurgeBackups();
                try { System.IO.Directory.Delete(AppPaths.Cache, recursive: true); } catch (Exception ex) { ErrorLog.Write(ex); }
            }
            catch (Exception ex) { ErrorLog.Write(ex); }
            finally { Shutdown(); }
        }

        private void ApplySources()
        {
            var ics = _settings.Calendars
                .Where(c => c.Enabled)
                .Select(c =>
                {
                    var protectedUrl = c.ProtectedUrl; // odszyfrowanie dopiero w chwili pobierania
                    return (ICalendarSource)new IcsCalendarSource(c.Id, c.Name, c.Color,
                        () => Dpapi.TryUnprotectString(protectedUrl), _cache, _icsHttp);
                });
            _svc.SetSources(ics.Concat(_google.CreateSources()).Concat(_microsoft.CreateSources()).ToList());
            _flyout?.SetCanAdd(_google.IsConnected && _google.WritableCalendars.Count > 0);
        }

        private void OpenAddEvent(DateTime day) => OpenAddEvent(day, null);

        private void OpenAddEvent(DateTime day, NewEvent? prefill)
        {
            if (_addWindow != null) { _addWindow.Activate(); return; }
            _addWindow = new AddEventWindow(_google, day, RefreshAsync, prefill);
            _addWindow.Closed += (_, _) => _addWindow = null;
            _addWindow.Show();
            _addWindow.Activate();
        }

        /// <summary>
        /// Panel szczegółów obok kalendarza; kalendarz zostaje otwarty. Jeden naraz: kliknięcie innego wydarzenia
        /// zastępuje poprzedni. Kliknięcie poza oboma panelami chowa oba.
        /// </summary>
        private void OpenEventDetails(CalEvent ev)
        {
            var old = _detailsWindow;
            var w = new EventDetailsWindow(ev, _google, OpenEditEvent, RefreshAsync);
            w.Closed += (_, _) =>
            {
                if (_detailsWindow != w) return; // zastąpiony innym panelem
                _detailsWindow = null;
                _flyout.Companion = null;
            };
            w.Deactivated += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(_flyout.HideUnlessActiveWithin));
            _detailsWindow = w;
            _flyout.Companion = w;
            w.PlaceBeside(_flyout);
            w.Show();
            w.Activate();
            old?.Close();
        }

        private void OpenEditEvent(CalEvent ev)
        {
            _flyout.HideFlyout();
            if (_addWindow != null) { _addWindow.Activate(); return; }
            _addWindow = new AddEventWindow(_google, ev, RefreshAsync);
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
                    _tray.ShowBalloon($"TrayDay {newer} jest dostępny",
                        "Kliknij, żeby otworzyć stronę wydania. Program niczego nie pobiera sam.",
                        () => OpenUrl(UpdateCheck.ReleasesUrl));
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or FormatException or System.Text.Json.JsonException)
            {
                // brak sieci albo limit zapytań GitHuba: kolejna próba za godzinę, bez komunikatu
                _retryAfterUtc = DateTime.UtcNow.AddHours(1);
            }
            finally { _checking = false; }
        }

        /// <summary>Ręczne sprawdzenie z ustawień: nowsza wersja albo null; błąd sieci przechodzi dalej.</summary>
        private async Task<string?> CheckForUpdateNowAsync()
        {
            var newer = await UpdateCheck.FetchNewerAsync(_http, AppVersion.ToString(), CancellationToken.None);
            _retryAfterUtc = DateTime.UtcNow.AddHours(24);
            if (newer != null) _newerVersion = newer;
            return newer;
        }

        // ------------------------------------------------------------ przypomnienia

        private void CheckReminders()
        {
            try
            {
                var s = _settings.Reminders;
                var now = DateTime.Now;
                if (!s.Enabled || !ReminderPlanner.IsWorkTime(now, s) || _svc.LastRefresh == null) return;
                var events = _svc.GetEvents(now.Date, now.Date.AddDays(9));
                var shown = new HashSet<string>(_settings.ShownReminders);
                var due = ReminderPlanner.Due(events, now, s, shown, _settings.RemindersSince);
                if (due.Count == 0) return;
                // zbiorczy dymek najwyżej co 15 minut; zaległe przypomnienia nie są gubione, tylko czekają
                if (due.Count > 1 && now - _lastReminderBalloon < TimeSpan.FromMinutes(15)) return;
                _lastReminderBalloon = now;

                _settings.ShownReminders.AddRange(due.Select(d => d.Key));
                PruneShownReminders(now);
                _store.SaveIfLoaded(_settings);
                ShowReminders(due, now);
            }
            catch (Exception ex) { ErrorLog.Write(ex); }
        }

        private DateTime _lastReminderBalloon = DateTime.MinValue;

        /// <summary>Usuwa klucze wydarzeń, które już minęły (klucz zawiera początek wydarzenia yyyyMMddHHmm).</summary>
        private void PruneShownReminders(DateTime now) => ReminderPlanner.Prune(_settings.ShownReminders, now);

        private void ShowReminders(IReadOnlyList<DueReminder> due, DateTime now)
        {
            var first = due[0].Event;
            Action open = () => _flyout.ShowFlyout(first.Start.Date);
            if (due.Count == 1)
            {
                var e = first;
                var details = ReminderPlanner.WhenText(e, now);
                if (!e.AllDay && e.End > e.Start) details += "–" + e.End.ToString("H:mm", CultureInfo.InvariantCulture);
                details += " · " + e.CalendarName;
                if (!string.IsNullOrWhiteSpace(e.Location) && !LinkExtractor.LooksLikeUrl(e.Location)) details += "\n" + e.Location;
                if (e.JoinUrl != null) details += "\nSpotkanie online: przycisk „Dołącz” w kalendarzu";
                // stały prefiks: tytuł wydarzenia od obcej osoby nie udaje komunikatu programu
                _tray.ShowBalloon("Przypomnienie: " + e.Title, details, open);
                return;
            }
            // kilka naraz: jedno powiadomienie z listą zamiast serii dymków
            var lines = due.Take(4).Select(d => ReminderPlanner.WhenText(d.Event, now) + " · " + d.Event.Title).ToList();
            if (due.Count > 4) lines.Add($"i jeszcze {due.Count - 4}");
            _tray.ShowBalloon($"Nadchodzące wydarzenia: {due.Count}", string.Join("\n", lines), open);
        }

        private void ShowTestReminder()
        {
            var now = DateTime.Now;
            var next = _svc.GetEvents(now, now.AddDays(30)).FirstOrDefault(e => e.Start > now);
            if (next != null) ShowReminders(new[] { new DueReminder(next, ReminderKind.DayBefore, next.Start, "") }, now);
            else _tray.ShowBalloon("Tak wygląda przypomnienie", "W ciągu 30 dni nie ma żadnego wydarzenia, więc to tylko przykład.");
        }

        // ------------------------------------------------------------ menu ikony

        private Window? _menuHost;

        /// <summary>
        /// Menu przy ikonie w zasobniku w stylu Windows 11 (ContextMenu z motywem Fluent). Pomocnicze, niewidoczne okno
        /// dostaje fokus, żeby menu zamykało się po kliknięciu obok, jak menu systemowe.
        /// </summary>
        private void ShowTrayMenu()
        {
            _flyout.HideFlyout();
            _menuHost ??= new Window
            {
                WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = System.Windows.Media.Brushes.Transparent,
                ShowInTaskbar = false, Topmost = true, Width = 1, Height = 1, ResizeMode = ResizeMode.NoResize,
            };
            var p = System.Windows.Forms.Control.MousePosition;
            _menuHost.Left = p.X; _menuHost.Top = p.Y; // tylko do aktywacji; menu i tak staje przy kursorze
            _menuHost.Show();
            _menuHost.Activate();
            NativeMethods.SetForegroundWindow(new WindowInteropHelper(_menuHost).Handle);

            var menu = new ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint, PlacementTarget = _menuHost };
            if (_newerVersion != null)
            {
                menu.Items.Add(TrayItem($"Pobierz wersję {_newerVersion}", "", () => OpenUrl(UpdateCheck.ReleasesUrl), bold: true));
                menu.Items.Add(new Separator());
            }
            menu.Items.Add(TrayItem("Pokaż kalendarz", "", () => _flyout.ShowFlyout()));
            menu.Items.Add(TrayItem("Odśwież", "", () => _ = RefreshAsync()));
            menu.Items.Add(TrayItem("Otwórz plik .ics…", "", PickIcsFile));
            menu.Items.Add(new Separator());
            menu.Items.Add(TrayItem("Ustawienia", "", () => OpenSettings()));
            menu.Items.Add(TrayItem("O programie", "", () => OpenSettings(SettingsPage.About)));
            menu.Items.Add(new Separator());
            menu.Items.Add(TrayItem("Zakończ", "", ExitApp));
            menu.Closed += (_, _) => _menuHost?.Hide();
            menu.IsOpen = true;
        }

        private static MenuItem TrayItem(string text, string glyph, Action onClick, bool bold = false)
        {
            var item = new MenuItem
            {
                Header = text,
                FontWeight = bold ? FontWeights.Medium : FontWeights.Normal,
                Icon = new TextBlock { Text = glyph, FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 16 },
            };
            item.Click += (_, _) => onClick();
            return item;
        }

        /// <summary>Otwiera wyłącznie stałe adresy projektu (nie treść z sieci) w domyślnej przeglądarce.</summary>
        internal static void OpenUrl(string url)
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception ex) { ErrorLog.Write(ex); }
        }

        private void OpenSettings() => OpenSettings(SettingsPage.General);

        private void OpenSettings(SettingsPage page)
        {
            if (_settingsWindow != null) { _settingsWindow.ShowPage(page); _settingsWindow.Activate(); return; }
            _flyout.HideFlyout();
            var actions = new SettingsActions
            {
                OnSourcesChanged = async () => { ApplySources(); await RefreshAsync(); },
                CheckForUpdate = CheckForUpdateNowAsync,
                NewerVersion = () => _newerVersion,
                ShowTestReminder = ShowTestReminder,
                Version = AppVersion.ToString(),
            };
            _settingsWindow = new SettingsWindow(_settings, _store, _cache, _icsHttp, _google, _microsoft, actions);
            _settingsWindow.ShowPage(page);
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
            _settingsWindow.Show();
            _settingsWindow.Activate();
        }

        /// <summary>
        /// Nazwy mutexu i zdarzenia „pokaż panel” w przestrzeni Local oraz potoku do przekazania pliku .ics,
        /// z SID bieżącego użytkownika.
        /// </summary>
        private static (string Instance, string Show, string OpenPipe) InstanceObjectNames()
        {
            string sid;
            try { sid = System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value ?? "nosid"; }
            catch { sid = "nosid"; }
            return ($@"Local\TrayDay.{sid}.Instance", $@"Local\TrayDay.{sid}.Show", $"TrayDay.{sid}.Open");
        }

        private static bool IsElevated()
        {
            try
            {
                using var id = System.Security.Principal.WindowsIdentity.GetCurrent();
                return new System.Security.Principal.WindowsPrincipal(id).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        /// <summary>Czy w tej sesji działa inny proces TrayDay (ten sam plik wykonywalny).</summary>
        private static bool OtherInstanceRunning()
        {
            try
            {
                using var self = System.Diagnostics.Process.GetCurrentProcess();
                var others = System.Diagnostics.Process.GetProcessesByName(self.ProcessName);
                try { return others.Any(p => p.Id != self.Id && p.SessionId == self.SessionId); }
                finally { foreach (var p in others) p.Dispose(); }
            }
            catch { return true; } // w razie wątpliwości zachowujemy się jak dotąd
        }

        private void StartupBlocked()
        {
            MessageBox.Show("Nie można uruchomić TrayDay: obiekt synchronizacji jest zajęty przez inny proces.\n\nSzczegóły są w pliku error.log.",
                "TrayDay", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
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
            _openPipe?.Dispose();
            _showWait?.Unregister(null);
            _showEvent?.Dispose();
            if (_ownsMutex) { try { _mutex?.ReleaseMutex(); } catch { } }
            _mutex?.Dispose();
            _http?.Dispose();
            _icsHttp?.Dispose();
            base.OnExit(e);
        }
    }
}

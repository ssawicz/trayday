using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using CalendarFlyout.Core;

namespace CalendarFlyout.Win
{
    /// <summary>
    /// Konto Google w aplikacji: dane klienta OAuth i refresh token trzymane wyłącznie zaszyfrowane DPAPI w ustawieniach.
    /// </summary>
    internal sealed class GoogleHub
    {
        private readonly AppSettings _settings;
        private readonly SettingsStore _store;
        private readonly HttpClient _http;
        private readonly ITextCache _cache;
        private GoogleCalendarClient? _client;
        /// <summary>Zmiana konta unieważnia operacje w tle rozpoczęte wcześniej (SEC-13).</summary>
        private readonly AccountGeneration _gen = new();

        public GoogleHub(AppSettings settings, SettingsStore store, HttpClient http, ITextCache cache)
        {
            _settings = settings;
            _store = store;
            _http = http;
            _cache = cache;
        }

        private GoogleAccountConfig Account => _settings.Google ??= new GoogleAccountConfig();

        public bool HasClient => !string.IsNullOrEmpty(_settings.Google?.ProtectedClient) && LoadClient() != null;
        public bool IsConnected => HasClient && !string.IsNullOrEmpty(_settings.Google?.ProtectedRefreshToken);
        public string? AccountName => _settings.Google?.AccountName;
        public IReadOnlyList<GoogleCalendarSelection> Calendars => _settings.Google?.Calendars ?? new List<GoogleCalendarSelection>();
        public IReadOnlyList<GoogleCalendarSelection> WritableCalendars => Calendars.Where(c => c.CanWrite).ToList();

        public void ImportClientJson(string json)
        {
            var info = GoogleClientInfo.Parse(json); // FormatException z czytelnym komunikatem
            var acc = Account;
            acc.ProtectedClient = Dpapi.ProtectString(info.ToJson());
            acc.ProtectedRefreshToken = "";   // nowy klient = trzeba się zalogować od nowa
            acc.AccountName = null;
            _client = null;
            _store.Save(_settings);
        }

        private GoogleClientInfo? LoadClient()
        {
            var json = Dpapi.TryUnprotectString(_settings.Google?.ProtectedClient);
            if (json == null) return null;
            try { return GoogleClientInfo.Parse(json); } catch { return null; }
        }

        private GoogleCalendarClient Client
        {
            get
            {
                if (_client != null) return _client;
                var info = LoadClient() ?? throw new GoogleAuthException("brak danych klienta OAuth", needsReconnect: true);
                var gen = _gen.Current;
                var auth = new GoogleAuth(info, _http, () => _gen.IsCurrent(gen) ? Dpapi.TryUnprotectString(_settings.Google?.ProtectedRefreshToken) : null);
                return _client = new GoogleCalendarClient(auth, _http);
            }
        }

        public async Task ConnectAsync(CancellationToken ct)
        {
            var info = LoadClient() ?? throw new GoogleAuthException("Najpierw wczytaj plik klienta OAuth.");
            var refresh = await GoogleAuth.AuthorizeInteractiveAsync(info, _http, OpenAuthPage, ct);
            _gen.Change(() =>
            {
                Account.ProtectedRefreshToken = Dpapi.ProtectString(refresh);
                _client = null;
            });
            _store.Save(_settings);
            await SyncCalendarListAsync(ct);
        }

        /// <summary>Pobiera listę kalendarzy; zachowuje wybór użytkownika, nowe kalendarze włącza tak jak w Google.</summary>
        public async Task SyncCalendarListAsync(CancellationToken ct)
        {
            var list = await Client.ListCalendarsAsync(ct);
            var acc = Account;
            var old = acc.Calendars.ToDictionary(c => c.Id);
            acc.Calendars = list.Select(c => new GoogleCalendarSelection
            {
                Id = c.Id,
                Name = c.Name,
                Color = old.TryGetValue(c.Id, out var o) && !string.IsNullOrEmpty(o.Color) ? o.Color : NormalizeColor(c.Color),
                Enabled = old.TryGetValue(c.Id, out var o2) ? o2.Enabled : c.Selected || c.Primary,
                CanWrite = c.CanWrite,
            }).ToList();
            acc.AccountName = list.FirstOrDefault(c => c.Primary)?.Id ?? acc.AccountName;
            foreach (var gone in old.Keys.Except(acc.Calendars.Select(c => c.Id))) _cache.Delete("g:" + gone);
            _store.Save(_settings);
        }

        public void SetEnabled(string calendarId, bool enabled)
        {
            var c = Account.Calendars.FirstOrDefault(x => x.Id == calendarId);
            if (c == null) return;
            c.Enabled = enabled;
            if (!enabled) _cache.Delete("g:" + calendarId);
            _store.Save(_settings);
        }

        public IEnumerable<ICalendarSource> CreateSources()
        {
            if (!IsConnected) yield break;
            GoogleCalendarClient client;
            try { client = Client; } catch { yield break; }
            var isCurrent = _gen.Snapshot();
            foreach (var c in Calendars.Where(c => c.Enabled))
                yield return new GoogleCalendarSource(c.Id, c.Name, c.Color, client, _cache, isCurrent);
        }

        public Task CreateEventAsync(string calendarId, NewEvent e, CancellationToken ct) => Client.CreateEventAsync(calendarId, e, ct);

        /// <summary>Unieważnia token w Google i usuwa go lokalnie razem z cache. Dane klienta OAuth zostają.</summary>
        public async Task DisconnectAsync()
        {
            var refresh = Dpapi.TryUnprotectString(_settings.Google?.ProtectedRefreshToken);
            if (refresh != null)
            {
                try
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                    await GoogleAuth.RevokeAsync(_http, refresh, cts.Token);
                }
                catch (Exception ex) { ErrorLog.Write(ex); }
            }
            var acc = Account;
            // nowa generacja: trwające odświeżanie nie odtworzy już pamięci podręcznej
            _gen.Change(() => ClearLocalData(acc));
            // klucze pokazanych przypomnień też dotyczą wydarzeń tego konta
            _settings.ShownReminders.Clear();
            _settings.RemindersSince = DateTime.Now;
            _store.Save(_settings);
            _store.PurgeBackups();
        }

        /// <summary>Usuwa z komputera token, listę kalendarzy i pobrane wydarzenia konta. Wołane pod blokadą generacji.</summary>
        private void ClearLocalData(GoogleAccountConfig acc)
        {
            foreach (var c in acc.Calendars) _cache.Delete("g:" + c.Id);
            if (_cache is DpapiFileCache files) files.DeleteSource('g'); // także pliki kalendarzy spoza bieżącej listy
            acc.ProtectedRefreshToken = "";
            acc.AccountName = null;
            acc.Calendars.Clear();
            _client = null;
        }

        private static void OpenAuthPage(string url)
        {
            // otwieramy wyłącznie zbudowany przez nas adres logowania Google
            if (!url.StartsWith("https://accounts.google.com/", StringComparison.Ordinal)) throw new InvalidOperationException();
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }

        private static string NormalizeColor(string c) =>
            c.Length == 7 && c[0] == '#' ? c.ToUpperInvariant() : "#039BE5";
    }
}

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

        /// <summary>
        /// Zapisuje nowego klienta OAuth. Poprzednie połączenie jest najpierw rozłączane (unieważnienie tokenu
        /// w Google, usunięcie kalendarzy i pamięci podręcznej), bo nowy klient i tak wymaga ponownego logowania.
        /// Zwraca false, gdy Google nie potwierdził unieważnienia starego tokenu.
        /// </summary>
        public async Task<bool> ImportClientJsonAsync(string json)
        {
            var info = GoogleClientInfo.Parse(json); // FormatException z czytelnym komunikatem; zły plik niczego nie rusza
            bool revoked = true;
            var acc = Account;
            if (!string.IsNullOrEmpty(acc.ProtectedRefreshToken) || acc.Calendars.Count > 0)
                revoked = await DisconnectAsync();
            _gen.Change(() =>
            {
                acc.ProtectedClient = Dpapi.ProtectString(info.ToJson());
                acc.ProtectedRefreshToken = "";
                acc.AccountName = null;
                _client = null;
            });
            _store.Save(_settings);
            return revoked;
        }

        /// <summary>Unieważnia token w Google z limitem 15 s. true = potwierdzone albo nie było czego unieważniać.</summary>
        private async Task<bool> TryRevokeAsync(string? refresh)
        {
            if (refresh == null) return true;
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                return await GoogleAuth.RevokeAsync(_http, refresh, cts.Token);
            }
            catch (Exception ex)
            {
                ErrorLog.Write(ex);
                return false;
            }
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
            // „Połącz ponownie”: stary token nie może zostać ważny w Google po wymianie na nowy
            var old = Dpapi.TryUnprotectString(_settings.Google?.ProtectedRefreshToken);
            if (old != null)
            {
                await TryRevokeAsync(old); // błąd tylko w logu: nowe logowanie i tak unieważnia lokalny token
                _gen.Change(() =>
                {
                    Account.ProtectedRefreshToken = "";
                    _client = null;
                });
                _store.Save(_settings);
            }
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

        /// <summary>
        /// Wydarzenie z połączonego konta Google, w kalendarzu z prawem zapisu, którego ten kalendarz jest organizatorem.
        /// Zaproszeń od innych nie zmieniamy (Google i tak zapisałby zmianę tylko w kopii uczestnika).
        /// </summary>
        public bool CanEdit(CalEvent e) => IsConnected && !string.IsNullOrEmpty(e.Uid) && e.IsOrganizer && CalendarOf(e) != null;

        public Task UpdateEventAsync(CalEvent original, NewEvent edited, CancellationToken ct)
        {
            var cal = CalendarOf(original) ?? throw new InvalidOperationException("Kalendarz nie jest już dostępny do zapisu.");
            var patch = GoogleCalendarClient.BuildPatch(original, edited);
            return Client.UpdateEventAsync(cal.Id, original.Uid!, patch, original.HasGuests, ct);
        }

        public Task DeleteEventAsync(CalEvent e, CancellationToken ct)
        {
            var cal = CalendarOf(e) ?? throw new InvalidOperationException("Kalendarz nie jest już dostępny do zapisu.");
            return Client.DeleteEventAsync(cal.Id, e.Uid!, e.HasGuests, ct);
        }

        private GoogleCalendarSelection? CalendarOf(CalEvent e) =>
            WritableCalendars.FirstOrDefault(c => GoogleCalendarSource.IdPrefix + c.Id == e.CalendarId);

        /// <summary>
        /// Unieważnia token w Google i usuwa go lokalnie razem z cache. Dane klienta OAuth zostają.
        /// Zwraca false, gdy Google nie potwierdził unieważnienia (brak sieci, błąd serwera); dane lokalne są usuwane zawsze.
        /// </summary>
        public async Task<bool> DisconnectAsync()
        {
            bool revoked = await TryRevokeAsync(Dpapi.TryUnprotectString(_settings.Google?.ProtectedRefreshToken));
            var acc = Account;
            // nowa generacja: trwające odświeżanie nie odtworzy już pamięci podręcznej
            _gen.Change(() => ClearLocalData(acc));
            // klucze pokazanych przypomnień też dotyczą wydarzeń tego konta
            _settings.ShownReminders.Clear();
            _settings.RemindersSince = DateTime.Now;
            _store.Save(_settings);
            _store.PurgeBackups();
            return revoked;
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

        private static string NormalizeColor(string c) => SafeColor.Normalize(c);
    }
}

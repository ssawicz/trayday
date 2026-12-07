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
    /// Konto Microsoft (Outlook, Teams) w aplikacji: tylko odczyt kalendarzy przez Microsoft Graph.
    /// Refresh token trzymany wyłącznie zaszyfrowany DPAPI w ustawieniach.
    /// </summary>
    internal sealed class MicrosoftHub
    {
        private readonly AppSettings _settings;
        private readonly SettingsStore _store;
        private readonly HttpClient _http;
        private readonly ITextCache _cache;
        private MicrosoftCalendarClient? _client;
        /// <summary>Zmiana konta unieważnia operacje w tle rozpoczęte wcześniej (SEC-06, SEC-13).</summary>
        private readonly AccountGeneration _gen = new();

        public MicrosoftHub(AppSettings settings, SettingsStore store, HttpClient http, ITextCache cache)
        {
            _settings = settings;
            _store = store;
            _http = http;
            _cache = cache;
        }

        private MicrosoftAccountConfig Account => _settings.Microsoft ??= new MicrosoftAccountConfig();

        /// <summary>Identyfikator aplikacji: podany przez użytkownika albo wbudowany (gdy autor go uzupełnił).</summary>
        public string ClientId => _settings.Microsoft?.ClientId is { Length: > 0 } own ? own : MicrosoftAuth.DefaultClientId;
        public bool HasBuiltInClientId => MicrosoftAuth.IsValidClientId(MicrosoftAuth.DefaultClientId);
        public bool IsConnected => MicrosoftAuth.IsValidClientId(ClientId) && !string.IsNullOrEmpty(_settings.Microsoft?.ProtectedRefreshToken);
        public string? AccountName => _settings.Microsoft?.AccountName;
        /// <summary>Typ konta do wyboru strony odbierania zgody (SEC-31).</summary>
        public bool? IsPersonal => _settings.Microsoft?.IsPersonal;
        public IReadOnlyList<GoogleCalendarSelection> Calendars => _settings.Microsoft?.Calendars ?? new List<GoogleCalendarSelection>();

        /// <summary>Zapamiętuje własny identyfikator aplikacji (pusty = wbudowany). Zmiana wymaga ponownego logowania.</summary>
        public void SetClientId(string? clientId)
        {
            var id = string.IsNullOrWhiteSpace(clientId) ? null : clientId.Trim();
            if (id != null && !MicrosoftAuth.IsValidClientId(id)) throw new FormatException("Identyfikator aplikacji ma postać GUID, np. 00000000-0000-0000-0000-000000000000.");
            if (id == MicrosoftAuth.DefaultClientId) id = null;
            if (id == _settings.Microsoft?.ClientId) return;
            var acc = Account;
            _gen.Change(() =>
            {
                acc.ClientId = id;
                ClearLocalData(acc); // token, kalendarze i pamięć podręczna starego konta
            });
            _store.Save(_settings);
        }

        /// <summary>Usuwa z komputera token, listę kalendarzy i pobrane wydarzenia konta. Wołane pod blokadą generacji.</summary>
        private void ClearLocalData(MicrosoftAccountConfig acc)
        {
            foreach (var c in acc.Calendars) _cache.Delete("m:" + c.Id);
            if (_cache is DpapiFileCache files) files.DeleteSource('m'); // także pliki kalendarzy spoza bieżącej listy
            acc.ProtectedRefreshToken = "";
            acc.AccountName = null;
            acc.IsPersonal = null;
            acc.Calendars.Clear();
            _client = null;
        }

        private MicrosoftCalendarClient Client
        {
            get
            {
                if (_client != null) return _client;
                if (!MicrosoftAuth.IsValidClientId(ClientId)) throw new MicrosoftAuthException("brak identyfikatora aplikacji Microsoft", needsReconnect: true);
                var gen = _gen.Current;
                var auth = new MicrosoftAuth(ClientId, _http,
                    () => _gen.IsCurrent(gen) ? Dpapi.TryUnprotectString(_settings.Microsoft?.ProtectedRefreshToken) : null,
                    (oldRt, newRt) => SaveRotatedRefreshToken(gen, oldRt, newRt));
                return _client = new MicrosoftCalendarClient(auth, _http);
            }
        }

        /// <summary>
        /// Wołane z wątku w tle po rotacji tokenu. Token trafia do ustawień tylko z bieżącej generacji konta
        /// (nie po „Rozłącz” ani po zalogowaniu innym kontem), a sam zapis pliku idzie przez wątek UI,
        /// żeby serializacja ustawień nie ścigała się ze zmianami list w UI.
        /// </summary>
        private void SaveRotatedRefreshToken(int gen, string oldRt, string newRt)
        {
            try
            {
                bool applied = _gen.TryRotate(gen,
                    () => Dpapi.TryUnprotectString(_settings.Microsoft?.ProtectedRefreshToken),
                    oldRt,
                    () => _settings.Microsoft!.ProtectedRefreshToken = Dpapi.ProtectString(newRt));
                if (!applied) return;
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
                {
                    try { _store.SaveIfLoaded(_settings); } catch (Exception ex) { ErrorLog.Write(ex); }
                }));
            }
            catch (Exception ex) { ErrorLog.Write(ex); }
        }

        public async Task ConnectAsync(CancellationToken ct)
        {
            var signIn = await MicrosoftAuth.AuthorizeInteractiveAsync(ClientId, _http, OpenAuthPage, ct);
            var acc = Account;
            _gen.Change(() =>
            {
                acc.ProtectedRefreshToken = Dpapi.ProtectString(signIn.RefreshToken);
                acc.AccountName = signIn.AccountName;
                acc.IsPersonal = signIn.IsPersonal;
                _client = null;
            });
            _store.Save(_settings);
            await SyncCalendarListAsync(ct);
        }

        /// <summary>Pobiera listę kalendarzy; zachowuje wybór użytkownika. Nowe: włączony tylko kalendarz domyślny.</summary>
        public async Task SyncCalendarListAsync(CancellationToken ct)
        {
            var list = await Client.ListCalendarsAsync(ct);
            var acc = Account;
            var old = acc.Calendars.ToDictionary(c => c.Id);
            acc.Calendars = list.Select(c => new GoogleCalendarSelection
            {
                Id = c.Id,
                Name = c.Name,
                Color = old.TryGetValue(c.Id, out var o) && !string.IsNullOrEmpty(o.Color) ? o.Color : c.Color,
                Enabled = old.TryGetValue(c.Id, out var o2) ? o2.Enabled : c.IsDefault,
                CanWrite = c.CanEdit,
            }).ToList();
            foreach (var gone in old.Keys.Except(acc.Calendars.Select(c => c.Id))) _cache.Delete("m:" + gone);
            _store.Save(_settings);
        }

        public void SetEnabled(string calendarId, bool enabled)
        {
            var c = Account.Calendars.FirstOrDefault(x => x.Id == calendarId);
            if (c == null) return;
            c.Enabled = enabled;
            if (!enabled) _cache.Delete("m:" + calendarId);
            _store.Save(_settings);
        }

        public IEnumerable<ICalendarSource> CreateSources()
        {
            if (!IsConnected) yield break;
            MicrosoftCalendarClient client;
            try { client = Client; } catch { yield break; }
            var isCurrent = _gen.Snapshot();
            foreach (var c in Calendars.Where(c => c.Enabled))
                yield return new MicrosoftCalendarSource(c.Id, c.Name, c.Color, client, _cache, isCurrent);
        }

        /// <summary>
        /// Usuwa token i pamięć podręczną z komputera. Microsoft nie ma publicznego unieważniania tokenu dla
        /// aplikacji desktopowych; dostęp aplikacji odbiera się na stronie konta (opis w ustawieniach i README).
        /// </summary>
        public void Disconnect()
        {
            var acc = Account;
            // nowa generacja: trwające odświeżanie nie zapisze już tokenu ani pamięci podręcznej
            _gen.Change(() => ClearLocalData(acc));
            // klucze pokazanych przypomnień też dotyczą wydarzeń tego konta
            _settings.ShownReminders.Clear();
            _settings.RemindersSince = DateTime.Now;
            _store.Save(_settings);
            _store.PurgeBackups();
        }

        private static void OpenAuthPage(string url)
        {
            // otwieramy wyłącznie zbudowany przez nas adres logowania Microsoft
            if (!url.StartsWith("https://login.microsoftonline.com/", StringComparison.Ordinal)) throw new InvalidOperationException();
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
    }
}

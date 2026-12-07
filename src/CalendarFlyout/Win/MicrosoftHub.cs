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
        public IReadOnlyList<GoogleCalendarSelection> Calendars => _settings.Microsoft?.Calendars ?? new List<GoogleCalendarSelection>();

        /// <summary>Zapamiętuje własny identyfikator aplikacji (pusty = wbudowany). Zmiana wymaga ponownego logowania.</summary>
        public void SetClientId(string? clientId)
        {
            var id = string.IsNullOrWhiteSpace(clientId) ? null : clientId.Trim();
            if (id != null && !MicrosoftAuth.IsValidClientId(id)) throw new FormatException("Identyfikator aplikacji ma postać GUID, np. 00000000-0000-0000-0000-000000000000.");
            if (id == MicrosoftAuth.DefaultClientId) id = null;
            if (id == _settings.Microsoft?.ClientId) return;
            var acc = Account;
            acc.ClientId = id;
            acc.ProtectedRefreshToken = "";
            acc.AccountName = null;
            _client = null;
            _store.Save(_settings);
        }

        private MicrosoftCalendarClient Client
        {
            get
            {
                if (_client != null) return _client;
                if (!MicrosoftAuth.IsValidClientId(ClientId)) throw new MicrosoftAuthException("brak identyfikatora aplikacji Microsoft", needsReconnect: true);
                var auth = new MicrosoftAuth(ClientId, _http,
                    () => Dpapi.TryUnprotectString(_settings.Microsoft?.ProtectedRefreshToken),
                    SaveRotatedRefreshToken);
                return _client = new MicrosoftCalendarClient(auth, _http);
            }
        }

        private void SaveRotatedRefreshToken(string refresh)
        {
            try
            {
                Account.ProtectedRefreshToken = Dpapi.ProtectString(refresh);
                _store.SaveIfLoaded(_settings);
            }
            catch (Exception ex) { ErrorLog.Write(ex); }
        }

        public async Task ConnectAsync(CancellationToken ct)
        {
            var signIn = await MicrosoftAuth.AuthorizeInteractiveAsync(ClientId, _http, OpenAuthPage, ct);
            var acc = Account;
            acc.ProtectedRefreshToken = Dpapi.ProtectString(signIn.RefreshToken);
            acc.AccountName = signIn.AccountName;
            _client = null;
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
            _store.Save(_settings);
        }

        public IEnumerable<ICalendarSource> CreateSources()
        {
            if (!IsConnected) yield break;
            MicrosoftCalendarClient client;
            try { client = Client; } catch { yield break; }
            foreach (var c in Calendars.Where(c => c.Enabled))
                yield return new MicrosoftCalendarSource(c.Id, c.Name, c.Color, client, _cache);
        }

        /// <summary>
        /// Usuwa token i pamięć podręczną z komputera. Microsoft nie ma publicznego unieważniania tokenu dla
        /// aplikacji desktopowych; dostęp aplikacji odbiera się na stronie konta (opis w ustawieniach i README).
        /// </summary>
        public void Disconnect()
        {
            var acc = Account;
            foreach (var c in acc.Calendars) _cache.Delete("m:" + c.Id);
            acc.ProtectedRefreshToken = "";
            acc.AccountName = null;
            acc.Calendars.Clear();
            _client = null;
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

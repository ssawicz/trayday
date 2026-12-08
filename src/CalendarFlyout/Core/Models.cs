using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace CalendarFlyout.Core
{
    /// <summary>Jedno wystąpienie wydarzenia, już w czasie lokalnym.</summary>
    public sealed class CalEvent
    {
        public string Title { get; init; } = "";
        public DateTime Start { get; init; }
        /// <summary>Koniec wyłączny (dla całodniowych: północ dnia następnego).</summary>
        public DateTime End { get; init; }
        public bool AllDay { get; init; }
        public string? Location { get; init; }
        public string? Description { get; init; }
        public string? JoinUrl { get; init; }
        /// <summary>Link do spotkania znaleziony w tekście wpisanym przez organizatora (miejsce, opis), a nie w polu usługi.</summary>
        public bool JoinUrlFromText { get; init; }
        public string? Uid { get; init; }

        /// <summary>Strona wydarzenia w serwisie (Google Kalendarz, Outlook w przeglądarce). Otwierana tylko po EventLinks.NormalizeWebLink.</summary>
        public string? WebLink { get; init; }
        /// <summary>Wystąpienie wydarzenia cyklicznego: zmiana i usunięcie dotyczą tylko tego wystąpienia.</summary>
        public bool Recurring { get; init; }
        /// <summary>Wydarzenie należy do tego kalendarza (Google: organizer.self). Tylko takie program pozwala zmienić.</summary>
        public bool IsOrganizer { get; init; }
        /// <summary>Wydarzenie ma gości: zmiana i usunięcie wysyłają im powiadomienie.</summary>
        public bool HasGuests { get; init; }
        /// <summary>Opis to zwykły tekst bez strat (bez HTML, nieprzycięty, nieoczyszczony), więc można go zmienić i zapisać z powrotem.</summary>
        public bool DescriptionEditable { get; init; }

        public string CalendarId { get; set; } = "";
        public string CalendarName { get; set; } = "";
        public string Color { get; set; } = "#039BE5";

        public bool OccursOn(DateTime day)
        {
            var d0 = day.Date;
            var d1 = d0.AddDays(1);
            if (End <= Start) return Start >= d0 && Start < d1;
            return Start < d1 && End > d0;
        }
    }

    /// <summary>Dane jednego kalendarza po pobraniu, rozwijane na żądanie dla zakresu dat.</summary>
    public interface IEventProvider
    {
        string? CalendarName { get; }
        IReadOnlyList<CalEvent> GetEvents(DateTime from, DateTime to);
    }

    /// <summary>
    /// Źródło kalendarza. Dziś: tajny adres iCal (IcsCalendarSource).
    /// Później można dodać np. GoogleApiCalendarSource bez zmian w UI.
    /// </summary>
    public interface ICalendarSource
    {
        string Id { get; }
        string Name { get; }
        string Color { get; }
        string? LastError { get; }
        bool FromCache { get; }
        Task<IEventProvider> LoadAsync(CancellationToken ct);
    }

    /// <summary>Pamięć podręczna surowych danych (implementacja Windows szyfruje DPAPI).</summary>
    public interface ITextCache
    {
        string? Read(string key);
        void Write(string key, string text);
        void Delete(string key);
    }

    public sealed class NullTextCache : ITextCache
    {
        public static readonly NullTextCache Instance = new();
        public string? Read(string key) => null;
        public void Write(string key, string text) { }
        public void Delete(string key) { }
    }

    public sealed class CalendarConfig
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; } = "";
        public string Color { get; set; } = "#039BE5";
        /// <summary>Adres iCal zaszyfrowany DPAPI (Base64). Nigdy nie zapisujemy go jawnie.</summary>
        [JsonIgnore] // sekret: tylko w %LOCALAPPDATA%\CalendarFlyout\secrets.json (SEC-10)
        public string ProtectedUrl { get; set; } = "";
        public bool Enabled { get; set; } = true;
    }

    public sealed class GoogleCalendarSelection
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Color { get; set; } = "#039BE5";
        public bool Enabled { get; set; }
        public bool CanWrite { get; set; }
    }

    public sealed class GoogleAccountConfig
    {
        /// <summary>client_id + client_secret zaszyfrowane DPAPI (Base64).</summary>
        [JsonIgnore] // sekret: tylko w %LOCALAPPDATA%\CalendarFlyout\secrets.json (SEC-10)
        public string ProtectedClient { get; set; } = "";
        /// <summary>Refresh token zaszyfrowany DPAPI (Base64).</summary>
        [JsonIgnore] // sekret: tylko w %LOCALAPPDATA%\CalendarFlyout\secrets.json (SEC-10)
        public string ProtectedRefreshToken { get; set; } = "";
        public string? AccountName { get; set; }
        public List<GoogleCalendarSelection> Calendars { get; set; } = new();
    }

    public sealed class MicrosoftAccountConfig
    {
        /// <summary>Identyfikator aplikacji (klienta) z Microsoft Entra, gdy użytkownik podał własny. Nie jest tajny.</summary>
        public string? ClientId { get; set; }
        /// <summary>Refresh token zaszyfrowany DPAPI (Base64). Microsoft wymienia go przy każdym odświeżeniu.</summary>
        [JsonIgnore] // sekret: tylko w %LOCALAPPDATA%\CalendarFlyout\secrets.json (SEC-10)
        public string ProtectedRefreshToken { get; set; } = "";
        public string? AccountName { get; set; }
        /// <summary>Konto prywatne (true) albo służbowe/szkolne (false); null, gdy nieznane (połączone przed 1.4).</summary>
        public bool? IsPersonal { get; set; }
        /// <summary>Wybór kalendarzy; ten sam kształt co dla Google (Id, Name, Color, Enabled, CanWrite).</summary>
        public List<GoogleCalendarSelection> Calendars { get; set; } = new();
    }

    public sealed class AppSettings
    {
        public List<CalendarConfig> Calendars { get; set; } = new();
        public GoogleAccountConfig? Google { get; set; }
        public MicrosoftAccountConfig? Microsoft { get; set; }
        public int RefreshMinutes { get; set; } = 5;
        public int AgendaDays { get; set; } = 7;
        /// <summary>Po starcie i potem raz na dobę pytaj GitHuba, czy jest nowsza wersja (tylko powiadomienie, bez pobierania).</summary>
        public bool CheckUpdates { get; set; } = true;
        /// <summary>Powiadomienia Windows o zbliżających się wydarzeniach.</summary>
        public ReminderSettings Reminders { get; set; } = new();
        /// <summary>Klucze już pokazanych przypomnień (żeby nie powtarzać ich po ponownym uruchomieniu).</summary>
        public List<string> ShownReminders { get; set; } = new();
        /// <summary>Od kiedy przypomnienia są włączone: starsze terminy nie są nadrabiane (bez lawiny po aktualizacji).</summary>
        public DateTime? RemindersSince { get; set; }
    }
}

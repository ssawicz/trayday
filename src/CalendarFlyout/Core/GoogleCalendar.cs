using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace CalendarFlyout.Core
{
    public sealed class GoogleCalendarInfo
    {
        public string Id { get; init; } = "";
        public string Name { get; init; } = "";
        public string Color { get; init; } = "#039BE5";
        public string AccessRole { get; init; } = "reader";
        public bool Primary { get; init; }
        public bool Selected { get; init; }
        public bool CanWrite => AccessRole is "owner" or "writer";
    }

    public sealed class NewEvent
    {
        public string Title { get; init; } = "";
        public DateTime Start { get; init; }
        /// <summary>Dla całodniowych: dzień końcowy WŁĄCZNIE (zamieniany na wyłączny przy wysyłce).</summary>
        public DateTime End { get; init; }
        public bool AllDay { get; init; }
        public string? Location { get; init; }
        public string? Description { get; init; }
    }

    public sealed class GoogleApiException : Exception
    {
        public int Status { get; }
        public GoogleApiException(int status, string message) : base(message) { Status = status; }
    }

    /// <summary>Minimalny klient REST Google Calendar API v3 (bez bibliotek Google).</summary>
    public sealed class GoogleCalendarClient
    {
        internal const string Base = "https://www.googleapis.com/calendar/v3";
        internal const int MaxCalendarListPages = 10;
        private readonly GoogleAuth _auth;
        private readonly HttpClient _http;

        public GoogleCalendarClient(GoogleAuth auth, HttpClient http)
        {
            _auth = auth;
            _http = http;
        }

        public async Task<List<GoogleCalendarInfo>> ListCalendarsAsync(CancellationToken ct)
        {
            var result = new List<GoogleCalendarInfo>();
            string? page = null;
            int pages = 0; // najwyżej 10 stron po 250 kalendarzy, nawet gdy serwer w kółko zwraca nextPageToken (SEC-34)
            do
            {
                var url = Base + "/users/me/calendarList?maxResults=250" +
                          "&fields=" + Uri.EscapeDataString("items(id,summary,summaryOverride,backgroundColor,accessRole,primary,selected),nextPageToken") +
                          (page != null ? "&pageToken=" + Uri.EscapeDataString(page) : "");
                using var doc = await GetJsonAsync(url, ct).ConfigureAwait(false);
                if (doc.RootElement.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
                {
                    foreach (var it in items.EnumerateArray())
                    {
                        if (it.ValueKind != JsonValueKind.Object) continue;
                        result.Add(new GoogleCalendarInfo
                        {
                            Id = Str(it, "id") ?? "",
                            Name = Str(it, "summaryOverride") ?? Str(it, "summary") ?? "(bez nazwy)",
                            Color = Str(it, "backgroundColor") ?? "#039BE5",
                            AccessRole = Str(it, "accessRole") ?? "reader",
                            Primary = Bool(it, "primary"),
                            Selected = Bool(it, "selected"),
                        });
                    }
                }
                page = Str(doc.RootElement, "nextPageToken");
            } while (page != null && ++pages < MaxCalendarListPages);
            return result.Where(c => c.Id.Length > 0).OrderByDescending(c => c.Primary).ThenBy(c => c.Name, StringComparer.CurrentCulture).ToList();
        }

        public async Task<List<CalEvent>> ListEventsAsync(string calendarId, DateTime from, DateTime to, CancellationToken ct)
        {
            var result = new List<CalEvent>();
            string? page = null;
            int pages = 0;
            do
            {
                var url = Base + "/calendars/" + Uri.EscapeDataString(calendarId) + "/events" +
                          "?singleEvents=true&orderBy=startTime&maxResults=2500" +
                          "&timeMin=" + Uri.EscapeDataString(Rfc3339(from)) +
                          "&timeMax=" + Uri.EscapeDataString(Rfc3339(to)) +
                          "&fields=" + Uri.EscapeDataString("items(id,status,summary,location,description,start,end,hangoutLink,conferenceData(entryPoints(entryPointType,uri)),htmlLink,recurringEventId,organizer(self),attendees(self)),nextPageToken") +
                          (page != null ? "&pageToken=" + Uri.EscapeDataString(page) : "");
                using var doc = await GetJsonAsync(url, ct).ConfigureAwait(false);
                // jedno nietypowe wydarzenie nie może zatrzymać synchronizacji całego kalendarza
                if (doc.RootElement.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
                    foreach (var it in items.EnumerateArray())
                    {
                        if (it.ValueKind != JsonValueKind.Object) continue;
                        try { if (ParseEvent(it) is { } e) result.Add(e); }
                        catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException) { }
                    }
                page = Str(doc.RootElement, "nextPageToken");
            } while (page != null && ++pages < 20);
            return result;
        }

        public async Task CreateEventAsync(string calendarId, NewEvent e, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(e.Title)) throw new ArgumentException("Podaj tytuł.");
            var body = new Dictionary<string, object?>
            {
                ["summary"] = e.Title.Trim(),
            };
            if (!string.IsNullOrWhiteSpace(e.Location)) body["location"] = e.Location.Trim();
            if (!string.IsNullOrWhiteSpace(e.Description)) body["description"] = e.Description.Trim();
            AddTimes(body, e, forPatch: false);

            var url = Base + "/calendars/" + Uri.EscapeDataString(calendarId) + "/events";
            var json = JsonSerializer.Serialize(body);
            using var resp = await SendAsync(() => new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            }, ct).ConfigureAwait(false);
        }

        /// <summary>
        /// Zmienia jedno wydarzenie (albo jedno wystąpienie cyklicznego) metodą PATCH. <paramref name="patch"/> z BuildPatch:
        /// tylko zmienione pola, więc niezmieniony opis z HTML-em albo dłuższy niż okno edycji nie jest nadpisywany.
        /// Gdy wydarzenie ma gości, Google wysyła im powiadomienie (sendUpdates=all), jak przy zmianie w przeglądarce.
        /// </summary>
        public async Task UpdateEventAsync(string calendarId, string eventId, Dictionary<string, object?> patch, bool notifyGuests, CancellationToken ct)
        {
            if (string.IsNullOrEmpty(eventId)) throw new ArgumentException("Brak identyfikatora wydarzenia.");
            if (patch.Count == 0) return;
            var json = JsonSerializer.Serialize(patch);
            using var resp = await SendAsync(() => new HttpRequestMessage(HttpMethod.Patch, EventUrl(calendarId, eventId, notifyGuests))
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            }, ct).ConfigureAwait(false);
        }

        /// <summary>Usuwa wydarzenie albo jedno wystąpienie cyklicznego. Już usunięte (404/410) liczy się jako sukces.</summary>
        public async Task DeleteEventAsync(string calendarId, string eventId, bool notifyGuests, CancellationToken ct)
        {
            if (string.IsNullOrEmpty(eventId)) throw new ArgumentException("Brak identyfikatora wydarzenia.");
            try
            {
                using var resp = await SendAsync(() => new HttpRequestMessage(HttpMethod.Delete, EventUrl(calendarId, eventId, notifyGuests)), ct).ConfigureAwait(false);
            }
            catch (GoogleApiException ex) when (ex.Status is 404 or 410) { }
        }

        private static string EventUrl(string calendarId, string eventId, bool notifyGuests) =>
            Base + "/calendars/" + Uri.EscapeDataString(calendarId) + "/events/" + Uri.EscapeDataString(eventId) +
            "?sendUpdates=" + (notifyGuests ? "all" : "none");

        /// <summary>
        /// Pola do PATCH: tylko te, które użytkownik zmienił względem <paramref name="original"/>. Opis trafia do niego
        /// tylko, gdy original.DescriptionEditable (inaczej okno pokazuje go tylko do odczytu).
        /// </summary>
        internal static Dictionary<string, object?> BuildPatch(CalEvent original, NewEvent edited)
        {
            if (string.IsNullOrWhiteSpace(edited.Title)) throw new ArgumentException("Podaj tytuł.");
            var patch = new Dictionary<string, object?>();

            var title = edited.Title.Trim();
            if (title != original.Title) patch["summary"] = title;
            var location = (edited.Location ?? "").Trim();
            if (location != (original.Location ?? "")) patch["location"] = location;
            if (original.DescriptionEditable)
            {
                var description = Plain(edited.Description);
                if (description != Plain(original.Description)) patch["description"] = description;
            }

            // NewEvent ma koniec całodniowych WŁĄCZNIE, CalEvent wyłącznie
            var originalEnd = original.AllDay ? original.End.Date.AddDays(-1) : original.End;
            bool timesChanged = edited.AllDay != original.AllDay
                || (edited.AllDay ? edited.Start.Date != original.Start.Date || edited.End.Date != originalEnd.Date
                                  : edited.Start != original.Start || edited.End != originalEnd);
            if (timesChanged) AddTimes(patch, edited, forPatch: true);
            return patch;
        }

        /// <summary>Tekst z okna (CRLF) i z serwisu (LF) w jednej postaci do porównania.</summary>
        private static string Plain(string? s) => (s ?? "").Replace("\r\n", "\n").Trim();

        /// <summary>
        /// Pola start/end. PATCH scala obiekty, więc przy zmianie całodniowe ↔ z godziną drugie pole jest jawnie
        /// zerowane (inaczej Google dostaje jednocześnie date i dateTime i odrzuca zmianę).
        /// </summary>
        private static void AddTimes(Dictionary<string, object?> body, NewEvent e, bool forPatch)
        {
            if (e.AllDay)
            {
                if (e.End.Date < e.Start.Date) throw new ArgumentException("Data końca jest wcześniejsza niż początek.");
                body["start"] = DateField(e.Start.Date, forPatch);
                body["end"] = DateField(e.End.Date.AddDays(1), forPatch);
            }
            else
            {
                if (e.End <= e.Start) throw new ArgumentException("Koniec musi być po początku.");
                body["start"] = DateTimeField(e.Start, forPatch);
                body["end"] = DateTimeField(e.End, forPatch);
            }
        }

        private static Dictionary<string, string?> DateField(DateTime d, bool forPatch)
        {
            var f = new Dictionary<string, string?> { ["date"] = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };
            if (forPatch) { f["dateTime"] = null; f["timeZone"] = null; }
            return f;
        }

        private static Dictionary<string, string?> DateTimeField(DateTime local, bool forPatch)
        {
            var f = new Dictionary<string, string?> { ["dateTime"] = Rfc3339(local) };
            if (forPatch) f["date"] = null;
            return f;
        }

        // ------------------------------------------------------------------ HTTP

        private async Task<JsonDocument> GetJsonAsync(string url, CancellationToken ct)
        {
            using var resp = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, url), ct).ConfigureAwait(false);
            var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            return await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
        }

        private async Task<HttpResponseMessage> SendAsync(Func<HttpRequestMessage> factory, CancellationToken ct)
        {
            for (int attempt = 0; ; attempt++)
            {
                using var req = factory();
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await _auth.GetAccessTokenAsync(ct).ConfigureAwait(false));
                var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
                if (resp.IsSuccessStatusCode) return resp;

                var status = (int)resp.StatusCode;
                var text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                resp.Dispose();
                if (status == 401 && attempt == 0) { _auth.Invalidate(); continue; }
                throw new GoogleApiException(status, $"HTTP {status}" + (ApiMessage(text) is { } m ? ": " + m : ""));
            }
        }

        private static string? ApiMessage(string json)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.Object && e.TryGetProperty("message", out var m))
                {
                    var s = m.GetString();
                    return s is { Length: > 200 } ? s[..200] : s;
                }
            }
            catch (JsonException) { }
            return null;
        }

        // ------------------------------------------------------------------ parsing

        internal static CalEvent? ParseEvent(JsonElement it)
        {
            if (Str(it, "status") == "cancelled") return null;
            if (!it.TryGetProperty("start", out var s) || !it.TryGetProperty("end", out var en)) return null;
            if (s.ValueKind != JsonValueKind.Object || en.ValueKind != JsonValueKind.Object) return null;

            bool allDay = Str(s, "date") != null;
            DateTime start, end;
            if (allDay)
            {
                if (!TryDate(Str(s, "date"), out start)) return null;
                if (Str(en, "date") is { } ed) { if (!TryDate(ed, out end)) return null; }
                else end = start.AddDays(1);
            }
            else
            {
                var sdt = Str(s, "dateTime");
                var edt = Str(en, "dateTime");
                if (sdt == null || !TryToLocal(sdt, out start)) return null;
                if (edt == null) end = start;
                else if (!TryToLocal(edt, out end)) return null;
                if (end < start) end = start;
            }

            string? video = null;
            if (it.TryGetProperty("conferenceData", out var cd) && cd.ValueKind == JsonValueKind.Object
                && cd.TryGetProperty("entryPoints", out var eps) && eps.ValueKind == JsonValueKind.Array)
                foreach (var ep in eps.EnumerateArray())
                    if (Str(ep, "entryPointType") == "video") { video = Str(ep, "uri"); break; }

            var location = Str(it, "location");
            var description = Str(it, "description");
            var title = TextSanitizer.Clean(Str(it, "summary"), singleLine: true);
            // Meet i konferencja z pól usługi mają pierwszeństwo przed linkiem z tekstu organizatora
            var trusted = LinkExtractor.FindJoinUrl(Str(it, "hangoutLink"), video);
            var fromText = trusted == null ? LinkExtractor.FindJoinUrl(location, description) : null;
            var cleanDescription = TextSanitizer.Clean(LinkExtractor.StripHtml(description), singleLine: false);

            // organizer.self: wydarzenie należy do tego kalendarza (nie jest kopią zaproszenia od kogoś innego)
            bool isOrganizer = it.TryGetProperty("organizer", out var org) && org.ValueKind == JsonValueKind.Object && Bool(org, "self");
            bool hasGuests = it.TryGetProperty("attendees", out var att) && att.ValueKind == JsonValueKind.Array
                             && att.EnumerateArray().Any(a => a.ValueKind == JsonValueKind.Object && !Bool(a, "self"));
            return new CalEvent
            {
                Title = string.IsNullOrWhiteSpace(title) ? "(bez tytułu)" : title,
                Start = start,
                End = end,
                AllDay = allDay,
                Location = TextSanitizer.Clean(location, singleLine: true),
                Description = cleanDescription,
                JoinUrl = trusted ?? fromText,
                JoinUrlFromText = fromText != null,
                Uid = Str(it, "id"),
                WebLink = EventLinks.NormalizeWebLink(Str(it, "htmlLink")),
                Recurring = Str(it, "recurringEventId") != null,
                IsOrganizer = isOrganizer,
                HasGuests = hasGuests,
                // edytowalny tylko opis, który po oczyszczeniu jest taki sam jak w Google (bez HTML-a, znaków sterujących, przycięcia)
                DescriptionEditable = string.IsNullOrWhiteSpace(description) || description.Replace("\r\n", "\n").Trim() == cleanDescription,
            };
        }

        private static bool TryDate(string? s, out DateTime d) =>
            DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d);

        private static bool TryToLocal(string rfc3339, out DateTime local)
        {
            local = default;
            if (!DateTimeOffset.TryParse(rfc3339, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dto)) return false;
            try
            {
                local = DateTime.SpecifyKind(TimeZoneInfo.ConvertTime(dto, TimeZoneInfo.Local).DateTime, DateTimeKind.Unspecified);
                return true;
            }
            catch (ArgumentOutOfRangeException) { return false; } // poza zakresem DateTime po przesunięciu strefy
        }

        /// <summary>Czas lokalny komputera → RFC 3339 z przesunięciem (np. 2026-11-03T10:00:00+01:00).</summary>
        internal static string Rfc3339(DateTime local)
        {
            var offset = TimeZoneInfo.Local.GetUtcOffset(DateTime.SpecifyKind(local, DateTimeKind.Unspecified));
            return new DateTimeOffset(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), offset).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);
        }

        private static string? Str(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        private static bool Bool(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
    }

    /// <summary>Jeden kalendarz z konta Google jako źródło widżetu. Pobiera okno: poprzedni miesiąc … +6 miesięcy.</summary>
    public sealed class GoogleCalendarSource : ICalendarSource
    {
        private readonly string _calendarId;
        private readonly GoogleCalendarClient _client;
        private readonly ITextCache _cache;
        private readonly Func<bool> _isCurrent;

        /// <summary>Przedrostek Id źródła (i CalEvent.CalendarId) dla kalendarzy Google.</summary>
        public const string IdPrefix = "g:";

        public string Id { get; }
        public string Name { get; }
        public string Color { get; }
        public string? LastError { get; private set; }
        public bool FromCache { get; private set; }

        public GoogleCalendarSource(string calendarId, string name, string color, GoogleCalendarClient client, ITextCache cache, Func<bool>? isCurrent = null)
        {
            _calendarId = calendarId;
            Id = IdPrefix + calendarId;
            Name = name;
            Color = color;
            _client = client;
            _cache = cache;
            _isCurrent = isCurrent ?? (() => true);
        }

        public async Task<IEventProvider> LoadAsync(CancellationToken ct)
        {
            var today = DateTime.Today;
            var from = new DateTime(today.Year, today.Month, 1).AddMonths(-1);
            var to = from.AddMonths(8);
            try
            {
                var events = await _client.ListEventsAsync(_calendarId, from, to, ct).ConfigureAwait(false);
                // konto rozłączone w trakcie pobierania: nie odtwarzamy pamięci podręcznej
                if (_isCurrent()) { try { _cache.Write(Id, JsonSerializer.Serialize(events)); } catch { } }
                if (!_isCurrent()) _cache.Delete(Id); // domknięcie wyścigu z rozłączeniem
                LastError = null;
                FromCache = false;
                return new ListEventProvider(events);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                LastError = ex switch
                {
                    GoogleAuthException a => a.Message,
                    GoogleApiException g => g.Message,
                    TaskCanceledException => "przekroczono czas",
                    HttpRequestException => "brak połączenia",
                    _ => "błąd: " + ex.GetType().Name,
                };
                List<CalEvent>? cached = null;
                try { if (_cache.Read(Id) is { } txt) cached = JsonSerializer.Deserialize<List<CalEvent>>(txt); } catch { }
                FromCache = cached != null;
                return new ListEventProvider(cached ?? new List<CalEvent>());
            }
        }
    }

    public sealed class ListEventProvider : IEventProvider
    {
        private readonly List<CalEvent> _events;
        public ListEventProvider(List<CalEvent> events) => _events = events;
        public string? CalendarName => null;

        public IReadOnlyList<CalEvent> GetEvents(DateTime from, DateTime to) =>
            _events.Where(e => e.End > e.Start ? e.Start < to && e.End > from : e.Start >= from && e.Start < to).ToList();
    }
}

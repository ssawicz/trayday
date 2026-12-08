using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace CalendarFlyout.Core
{
    public sealed class MicrosoftCalendarInfo
    {
        public string Id { get; init; } = "";
        public string Name { get; init; } = "";
        public string Color { get; init; } = MicrosoftCalendarClient.DefaultColor;
        public bool CanEdit { get; init; }
        public bool IsDefault { get; init; }
    }

    public sealed class MicrosoftApiException : Exception
    {
        public int Status { get; }
        public MicrosoftApiException(int status, string message) : base(message) { Status = status; }
    }

    /// <summary>Minimalny klient Microsoft Graph v1.0 do odczytu kalendarzy Outlooka (bez bibliotek Microsoft).</summary>
    public sealed class MicrosoftCalendarClient
    {
        internal const string Base = "https://graph.microsoft.com/v1.0";
        /// <summary>Najdłuższy przechowywany opis: treść zaproszeń Teams bywa długa, a trafia do szyfrowanej pamięci podręcznej.</summary>
        internal const int MaxDescription = 8000;
        public const string DefaultColor = "#0078D4";
        private readonly MicrosoftAuth _auth;
        private readonly HttpClient _http;

        public MicrosoftCalendarClient(MicrosoftAuth auth, HttpClient http)
        {
            _auth = auth;
            _http = http;
        }

        public async Task<List<MicrosoftCalendarInfo>> ListCalendarsAsync(CancellationToken ct)
        {
            var result = new List<MicrosoftCalendarInfo>();
            string? url = Base + "/me/calendars?$top=100&$select=" + Uri.EscapeDataString("id,name,color,hexColor,canEdit,isDefaultCalendar");
            for (int pages = 0; url != null && pages < 10; pages++)
            {
                using var doc = await GetJsonAsync(url, ct).ConfigureAwait(false);
                if (doc.RootElement.TryGetProperty("value", out var items) && items.ValueKind == JsonValueKind.Array)
                {
                    foreach (var it in items.EnumerateArray())
                    {
                        result.Add(new MicrosoftCalendarInfo
                        {
                            Id = Str(it, "id") ?? "",
                            Name = Str(it, "name") is { Length: > 0 } n ? n : "(bez nazwy)",
                            Color = ColorOf(Str(it, "hexColor"), Str(it, "color")),
                            CanEdit = Bool(it, "canEdit"),
                            IsDefault = Bool(it, "isDefaultCalendar"),
                        });
                    }
                }
                url = NextLink(doc.RootElement);
            }
            return result.Where(c => c.Id.Length > 0).OrderByDescending(c => c.IsDefault).ThenBy(c => c.Name, StringComparer.CurrentCulture).ToList();
        }

        /// <summary>Wystąpienia w oknie czasu; wydarzenia cykliczne rozwija serwer (calendarView).</summary>
        public async Task<List<CalEvent>> ListEventsAsync(string calendarId, DateTime from, DateTime to, CancellationToken ct)
        {
            var result = new List<CalEvent>();
            string? url = Base + "/me/calendars/" + Uri.EscapeDataString(calendarId) + "/calendarView" +
                          "?startDateTime=" + Uri.EscapeDataString(Utc(from)) +
                          "&endDateTime=" + Uri.EscapeDataString(Utc(to)) +
                          "&$top=250" +
                          "&$select=" + Uri.EscapeDataString("id,subject,start,end,isAllDay,isCancelled,location,bodyPreview,body,onlineMeeting,onlineMeetingUrl,webLink,type");
            for (int pages = 0; url != null && pages < 20; pages++)
            {
                using var doc = await GetJsonAsync(url, ct).ConfigureAwait(false);
                if (doc.RootElement.TryGetProperty("value", out var items) && items.ValueKind == JsonValueKind.Array)
                    foreach (var it in items.EnumerateArray())
                        if (ParseEvent(it) is { } e) result.Add(e);
                url = NextLink(doc.RootElement);
            }
            return result;
        }

        // ------------------------------------------------------------------ HTTP

        private async Task<JsonDocument> GetJsonAsync(string url, CancellationToken ct)
        {
            for (int attempt = 0; ; attempt++)
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await _auth.GetAccessTokenAsync(ct).ConfigureAwait(false));
                // wszystkie czasy w UTC; zamiana na czas lokalny komputera po naszej stronie
                req.Headers.TryAddWithoutValidation("Prefer", "outlook.timezone=\"UTC\"");
                // treść wydarzenia jako zwykły tekst (bez HTML-a z zaproszeń Outlooka)
                req.Headers.TryAddWithoutValidation("Prefer", "outlook.body-content-type=\"text\"");
                using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
                if (resp.IsSuccessStatusCode)
                {
                    var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                    return await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
                }
                var status = (int)resp.StatusCode;
                var text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                if (status == 401 && attempt == 0) { _auth.Invalidate(); continue; }
                throw new MicrosoftApiException(status, $"HTTP {status}" + (ApiMessage(text) is { } m ? ": " + m : ""));
            }
        }

        /// <summary>Kolejna strona wyników; tylko adresy Graph, żeby odpowiedź nie mogła skierować tokenu gdzie indziej.</summary>
        private static string? NextLink(JsonElement root)
        {
            var next = Str(root, "@odata.nextLink");
            return next != null && next.StartsWith(Base + "/", StringComparison.Ordinal) ? next : null;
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
            if (Bool(it, "isCancelled")) return null;
            if (!it.TryGetProperty("start", out var s) || !it.TryGetProperty("end", out var en)) return null;
            var sdt = Str(s, "dateTime");
            var edt = Str(en, "dateTime");
            if (sdt == null || !TryParseGraphTime(sdt, out var startUtc)) return null;
            if (edt == null || !TryParseGraphTime(edt, out var endUtc)) endUtc = startUtc;

            bool allDay = Bool(it, "isAllDay");
            DateTime start, end;
            if (allDay)
            {
                // wydarzenia całodniowe nie mają strefy: liczy się sama data
                start = startUtc.Date;
                end = endUtc.Date > start ? endUtc.Date : start.AddDays(1);
            }
            else
            {
                start = ToLocal(startUtc);
                end = ToLocal(endUtc);
                if (end < start) end = start;
            }

            string? joinUrl = null;
            if (it.TryGetProperty("onlineMeeting", out var om) && om.ValueKind == JsonValueKind.Object) joinUrl = Str(om, "joinUrl");
            string? location = null;
            if (it.TryGetProperty("location", out var loc) && loc.ValueKind == JsonValueKind.Object) location = Str(loc, "displayName");
            if (string.IsNullOrWhiteSpace(location)) location = null;
            var preview = Str(it, "bodyPreview");
            // pełna treść (tekst dzięki nagłówkowi Prefer); bodyPreview, gdy jej brak albo przyszła jako HTML
            string? body = null;
            if (it.TryGetProperty("body", out var b) && b.ValueKind == JsonValueKind.Object)
                body = Str(b, "contentType") == "html" ? LinkExtractor.StripHtml(Str(b, "content")) : Str(b, "content");
            var text = string.IsNullOrWhiteSpace(body) ? preview : body;

            var title = TextSanitizer.Clean(Str(it, "subject"), singleLine: true);
            // link z pól usługi (spotkanie Teams) ma pierwszeństwo przed linkiem z tekstu organizatora
            var trusted = LinkExtractor.FindJoinUrl(joinUrl, Str(it, "onlineMeetingUrl"));
            var fromText = trusted == null ? LinkExtractor.FindJoinUrl(location, text) : null;
            return new CalEvent
            {
                Title = string.IsNullOrWhiteSpace(title) ? "(bez tytułu)" : title,
                Start = start,
                End = end,
                AllDay = allDay,
                Location = TextSanitizer.Clean(location, singleLine: true),
                Description = string.IsNullOrWhiteSpace(text) ? null : TextSanitizer.Clean(text.Trim(), singleLine: false, max: MaxDescription),
                JoinUrl = trusted ?? fromText,
                JoinUrlFromText = fromText != null,
                Uid = Str(it, "id"),
                WebLink = EventLinks.NormalizeWebLink(Str(it, "webLink")),
                Recurring = Str(it, "type") is "occurrence" or "exception",
            };
        }

        private static bool TryParseGraphTime(string s, out DateTime utc)
        {
            // np. "2026-11-13T11:00:00.0000000" (z nagłówkiem Prefer w UTC)
            var ok = DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out utc);
            return ok;
        }

        private static DateTime ToLocal(DateTime utc) =>
            DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), TimeZoneInfo.Local), DateTimeKind.Unspecified);

        /// <summary>Czas lokalny komputera → UTC w formacie ISO 8601 dla parametrów calendarView.</summary>
        internal static string Utc(DateTime local) =>
            TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), TimeZoneInfo.Local)
                .ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

        /// <summary>Kolor kalendarza: hexColor, a gdy pusty, kolor z palety Outlooka.</summary>
        internal static string ColorOf(string? hex, string? named)
        {
            if (SafeColor.Normalize(hex, "") is { Length: > 0 } ok) return ok;
            return named switch
            {
                "lightBlue" => "#0078D4",
                "lightGreen" => "#4CAF50",
                "lightOrange" => "#F7630C",
                "lightGray" => "#7A7574",
                "lightYellow" => "#E3B505",
                "lightTeal" => "#038387",
                "lightPink" => "#E3008C",
                "lightBrown" => "#8E562E",
                "lightRed" => "#D13438",
                _ => DefaultColor,
            };
        }

        private static string? Str(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        private static bool Bool(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
    }

    /// <summary>Jeden kalendarz z konta Microsoft jako źródło panelu. Pobiera okno: poprzedni miesiąc … +7 miesięcy.</summary>
    public sealed class MicrosoftCalendarSource : ICalendarSource
    {
        private readonly string _calendarId;
        private readonly MicrosoftCalendarClient _client;
        private readonly ITextCache _cache;
        private readonly Func<bool> _isCurrent;

        public string Id { get; }
        public string Name { get; }
        public string Color { get; }
        public string? LastError { get; private set; }
        public bool FromCache { get; private set; }

        public MicrosoftCalendarSource(string calendarId, string name, string color, MicrosoftCalendarClient client, ITextCache cache, Func<bool>? isCurrent = null)
        {
            _calendarId = calendarId;
            Id = "m:" + calendarId;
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
                    MicrosoftAuthException a => a.Message,
                    MicrosoftApiException g => g.Message,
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
}

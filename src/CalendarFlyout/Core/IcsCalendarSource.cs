using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Web;
using System.Threading;
using System.Threading.Tasks;

namespace CalendarFlyout.Core
{
    /// <summary>
    /// Kalendarz z (tajnego) adresu iCal. Adres pobierany przez delegata w chwili użycia,
    /// nie jest trzymany w polach ani nigdzie logowany.
    /// </summary>
    public sealed class IcsCalendarSource : ICalendarSource
    {
        private const int MaxChars = 20 * 1024 * 1024;
        /// <summary>Twardy limit całego pobrania (HttpClient.Timeout przy ResponseHeadersRead obejmuje tylko nagłówki).</summary>
        internal static readonly TimeSpan DefaultTotalTimeout = TimeSpan.FromSeconds(60);
        private readonly TimeSpan _totalTimeout;

        private readonly Func<string?> _urlProvider;
        private readonly ITextCache _cache;
        private readonly HttpClient _http;

        public string Id { get; }
        public string Name { get; }
        public string Color { get; }
        public string? LastError { get; private set; }
        public bool FromCache { get; private set; }

        public IcsCalendarSource(string id, string name, string color, Func<string?> urlProvider, ITextCache cache, HttpClient http, TimeSpan? totalTimeout = null)
        {
            Id = id; Name = name; Color = color;
            _urlProvider = urlProvider; _cache = cache; _http = http;
            _totalTimeout = totalTimeout ?? DefaultTotalTimeout;
        }

        /// <summary>
        /// Akceptuje tylko https:// (webcal:// zamieniane na https://).
        /// Rozpoznaje też publiczny kalendarz Google podany jako: link „embed”, kod &lt;iframe&gt;,
        /// link z ?cid= albo sam identyfikator (xxx@group.calendar.google.com) i zamienia go
        /// na publiczny adres iCal …/public/basic.ics.
        /// </summary>
        public static string NormalizeUrl(string url)
        {
            var u = url.Trim();
            var google = TryGooglePublicIcs(u);
            if (google != null) return google;
            if (u.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase)) u = "https://" + u["webcal://".Length..];
            if (!Uri.TryCreate(u, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
                throw new ArgumentException("Dozwolone są tylko adresy https:// (lub webcal://).");
            return uri.AbsoluteUri;
        }

        private static readonly Regex IframeSrcRx = new(@"src\s*=\s*[""']([^""']+)[""']", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex GoogleIdRx = new(
            @"^[A-Za-z0-9._%+\-#]+@(group\.calendar\.google\.com|group\.v\.calendar\.google\.com|import\.calendar\.google\.com|gmail\.com|googlemail\.com|[A-Za-z0-9.\-]+\.[A-Za-z]{2,})$",
            RegexOptions.CultureInvariant);

        public static string? TryGooglePublicIcs(string input)
        {
            var s = input.Trim();

            // kod do umieszczenia na stronie: <iframe src="https://calendar.google.com/calendar/embed?src=...">
            var m = IframeSrcRx.Match(s);
            if (m.Success) s = WebUtility.HtmlDecode(m.Groups[1].Value).Trim();

            if (Uri.TryCreate(s, UriKind.Absolute, out var uri))
            {
                var host = uri.Host.ToLowerInvariant();
                if (host != "calendar.google.com" && host != "www.google.com") return null;
                if (uri.AbsolutePath.Contains("/ical/", StringComparison.OrdinalIgnoreCase)) return null; // już adres iCal

                var q = HttpUtility.ParseQueryString(uri.Query);
                var id = q.GetValues("src")?.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
                if (id == null && q["cid"] is { Length: > 0 } cid) id = DecodeCid(cid);
                return id != null && GoogleIdRx.IsMatch(id.Trim()) ? BuildGooglePublicIcs(id.Trim()) : null;
            }

            // sam identyfikator kalendarza
            return s.Contains('@') && !s.Contains(' ') && GoogleIdRx.IsMatch(s) ? BuildGooglePublicIcs(s) : null;
        }

        public static string BuildGooglePublicIcs(string calendarId) =>
            $"https://calendar.google.com/calendar/ical/{Uri.EscapeDataString(calendarId)}/public/basic.ics";

        /// <summary>Linki „Dodaj do Kalendarza Google” mają cid jako base64url identyfikatora albo jawny identyfikator.</summary>
        private static string? DecodeCid(string cid)
        {
            if (cid.Contains('@')) return cid;
            try
            {
                var b64 = cid.Replace('-', '+').Replace('_', '/');
                b64 = b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '=');
                var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(b64));
                return decoded.Contains('@') ? decoded : null;
            }
            catch (FormatException) { return null; }
        }

        public async Task<IEventProvider> LoadAsync(CancellationToken ct)
        {
            try
            {
                var raw = _urlProvider();
                if (string.IsNullOrWhiteSpace(raw)) throw new SourceException("brak adresu");
                // serwer, który po nagłówkach sączy dane albo milczy, nie może zablokować odświeżania
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(_totalTimeout);
                var text = await DownloadAsync(NormalizeUrl(raw), cts.Token).ConfigureAwait(false);
                var cal = IcsCalendar.Parse(text);
                _cache.Write(Id, text);
                LastError = null;
                FromCache = false;
                return cal;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                LastError = Describe(ex);
                var cached = SafeReadCache();
                FromCache = cached != null;
                return cached != null ? IcsCalendar.Parse(cached) : IcsCalendar.Empty;
            }
        }

        private string? SafeReadCache()
        {
            try { return _cache.Read(Id); } catch { return null; }
        }

        private async Task<string> DownloadAsync(string url, CancellationToken ct)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) throw new SourceException($"HTTP {(int)resp.StatusCode}");
            if (resp.Content.Headers.ContentLength is long len && len > MaxChars * 2L) throw new SourceException("plik za duży");

            await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var sb = new StringBuilder();
            var buf = new char[16384];
            int n;
            while ((n = await reader.ReadAsync(buf.AsMemory(), ct).ConfigureAwait(false)) > 0)
            {
                sb.Append(buf, 0, n);
                if (sb.Length > MaxChars) throw new SourceException("plik za duży");
            }
            var text = sb.ToString();
            if (!text.TrimStart('﻿', ' ', '\r', '\n', '\t').StartsWith("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase))
                throw new SourceException("to nie jest plik iCal");
            return text;
        }

        /// <summary>Opis błędu bez adresu URL (adres to sekret).</summary>
        private static string Describe(Exception ex) => ex switch
        {
            SourceException s => s.Message,
            ArgumentException => "nieprawidłowy adres",
            OperationCanceledException => "przekroczono czas",
            HttpRequestException => "brak połączenia",
            _ => "błąd: " + ex.GetType().Name,
        };
    }

    public sealed class SourceException : Exception
    {
        public SourceException(string message) : base(message) { }
    }
}

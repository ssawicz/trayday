using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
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
        /// <summary>Limit tekstu po dekompresji (normalny kalendarz ma od kilku KB do 1–2 MB).</summary>
        internal const int MaxChars = 5 * 1024 * 1024;
        internal const int MaxRedirects = 5;

        /// <summary>Rozwiązywanie nazw dla sprawdzenia przekierowań (podmieniane w testach).</summary>
        internal static Func<string, CancellationToken, Task<IPAddress[]>> ResolveHost = (h, ct) => Dns.GetHostAddressesAsync(h, ct);
        /// <summary>Żądanie, którego połączenie wolno otworzyć tylko z adresem publicznym (zob. <see cref="ConnectAsync"/>).</summary>
        public static readonly HttpRequestOptionsKey<bool> PublicOnlyKey = new("TrayDay.PublicOnly");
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

        /// <summary>
        /// Pobranie z ręczną obsługą przekierowań (HttpClient dla ICS ma AllowAutoRedirect = false): tylko https,
        /// najwyżej <see cref="MaxRedirects"/>, a z adresu publicznego nie wolno przejść na adres prywatny
        /// ani lokalny (blind SSRF do sieci użytkownika). Adres wpisany przez użytkownika nie jest blokowany.
        /// </summary>
        private async Task<string> DownloadAsync(string url, CancellationToken ct)
        {
            var current = new Uri(url);
            // Tylko adres, który na pewno jest lokalny, zdejmuje blokadę. Nieudane albo mieszane rozwiązanie
            // nazwy liczy się jako start publiczny, inaczej serwer z jednym rekordem prywatnym wyłączałby kontrolę.
            bool startPublic = !await IsUserPrivateStartAsync(current, ct).ConfigureAwait(false);
            for (int hop = 0; hop <= MaxRedirects; hop++)
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, current);
                req.Options.Set(PublicOnlyKey, startPublic);
                // Połączenie otwarte bez filtra adresów nie wraca do puli, więc późniejsze żądanie z PublicOnlyKey
                // do tej samej nazwy nie użyje połączenia z adresem lokalnym (filtr działa tylko przy łączeniu).
                if (!startPublic) req.Headers.ConnectionClose = true;
                using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if ((int)resp.StatusCode is >= 300 and < 400 && resp.Headers.Location is Uri loc)
                {
                    var next = loc.IsAbsoluteUri ? loc : new Uri(current, loc);
                    if (next.Scheme != Uri.UriSchemeHttps) throw new SourceException("przekierowanie poza https");
                    if (startPublic && await IsPrivateHostAsync(next, ct).ConfigureAwait(false)) throw new SourceException("przekierowanie na adres lokalny");
                    current = next;
                    continue;
                }
                return await ReadBodyAsync(resp, ct).ConfigureAwait(false);
            }
            throw new SourceException("za dużo przekierowań");
        }

        private static async Task<string> ReadBodyAsync(HttpResponseMessage resp, CancellationToken ct)
        {
            if (!resp.IsSuccessStatusCode) throw new SourceException($"HTTP {(int)resp.StatusCode}");
            if (resp.Content.Headers.ContentLength is long len && len > MaxChars * 2L) throw new SourceException("plik za duży");

            await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var sb = new StringBuilder();
            var buf = new char[16384];
            int n;
            bool headerChecked = false;
            while ((n = await reader.ReadAsync(buf.AsMemory(), ct).ConfigureAwait(false)) > 0)
            {
                sb.Append(buf, 0, n);
                // nagłówek sprawdzany od razu: duży plik, który nie jest iCal (np. HTML), nie jest buforowany w całości
                if (!headerChecked && sb.Length >= 64)
                {
                    if (!LooksLikeIcs(sb.ToString(0, Math.Min(sb.Length, 512)))) throw new SourceException("to nie jest plik iCal");
                    headerChecked = true;
                }
                if (sb.Length > MaxChars) throw new SourceException("plik za duży");
            }
            var text = sb.ToString();
            if (!headerChecked && !LooksLikeIcs(text)) throw new SourceException("to nie jest plik iCal");
            return text;
        }

        private static bool LooksLikeIcs(string s) =>
            s.TrimStart('﻿', ' ', '\r', '\n', '\t').StartsWith("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase);

        /// <summary>Host lokalny albo w sieci prywatnej (po rozwiązaniu nazwy). Nieudane rozwiązanie = prywatny (ostrożnie).</summary>
        internal static async Task<bool> IsPrivateHostAsync(Uri uri, CancellationToken ct)
        {
            if (uri.IsLoopback) return true;
            IPAddress[] addrs;
            if (IPAddress.TryParse(uri.DnsSafeHost, out var literal)) addrs = new[] { literal };
            else
            {
                try { addrs = await ResolveHost(uri.DnsSafeHost, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { throw; }
                catch (Exception) { return true; }
            }
            return addrs.Length == 0 || addrs.Any(IsPrivateAddress);
        }

        /// <summary>
        /// Adres startowy, który użytkownik na pewno wpisał jako lokalny: localhost, literał IP z sieci lokalnej
        /// albo nazwa, której wszystkie adresy są w sieci lokalnej (<see cref="IsClearlyLocalAddress"/>).
        /// Nieudane, puste albo mieszane rozwiązanie = nie.
        /// </summary>
        internal static async Task<bool> IsUserPrivateStartAsync(Uri uri, CancellationToken ct)
        {
            if (uri.IsLoopback) return true;
            if (IPAddress.TryParse(uri.DnsSafeHost, out var literal)) return IsClearlyLocalAddress(literal);
            IPAddress[] addrs;
            try { addrs = await ResolveHost(uri.DnsSafeHost, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { throw; }
            catch (Exception) { return false; }
            return addrs.Length > 0 && addrs.All(IsClearlyLocalAddress);
        }

        /// <summary>
        /// Jednoznacznie lokalny adres, który zdejmuje blokadę przekierowań: pętla zwrotna, sieci prywatne IPv4
        /// (10/8, 172.16/12, 192.168/16), link-local i ULA IPv6. Inaczej niż <see cref="IsPrivateAddress"/>
        /// (lista celów, do których nie wolno się połączyć, domyślnie „nie”) zakresy specjalne, tłumaczone
        /// i zarezerwowane (Teredo, NAT64, CGNAT, dokumentacja) nie dają tu zaufania.
        /// </summary>
        internal static bool IsClearlyLocalAddress(IPAddress a)
        {
            if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
            if (IPAddress.IsLoopback(a)) return true;
            var b = a.GetAddressBytes();
            if (a.AddressFamily == AddressFamily.InterNetworkV6)
                return a.IsIPv6LinkLocal || (b[0] & 0xFE) == 0xFC; // fe80::/10, ULA fc00::/7
            return b[0] == 10
                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                || (b[0] == 192 && b[1] == 168)
                || (b[0] == 169 && b[1] == 254);
        }

        /// <summary>
        /// ConnectCallback klienta ICS. Przy żądaniu z <see cref="PublicOnlyKey"/> łączy się tylko z adresami publicznymi
        /// z tego samego rozwiązania nazwy, które sprawdza, więc DNS rebinding (publiczny przy sprawdzeniu przekierowania,
        /// prywatny przy łączeniu) nie dociera do sieci lokalnej. Połączenie przez serwer proxy nie jest ograniczane:
        /// nazwę celu rozwiązuje wtedy proxy.
        /// </summary>
        public static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext ctx, CancellationToken ct)
        {
            var ep = ctx.DnsEndPoint;
            var req = ctx.InitialRequestMessage;
            bool publicOnly = req.Options.TryGetValue(PublicOnlyKey, out var p) && p
                && string.Equals(ep.Host, req.RequestUri?.IdnHost, StringComparison.OrdinalIgnoreCase);
            IPAddress[] addrs = IPAddress.TryParse(ep.Host, out var literal)
                ? new[] { literal }
                : await ResolveHost(ep.Host, ct).ConfigureAwait(false);
            if (publicOnly) addrs = addrs.Where(a => !IsPrivateAddress(a)).ToArray();
            if (addrs.Length == 0) throw new SourceException(publicOnly ? "połączenie z adresem lokalnym zablokowane" : "brak adresu serwera");

            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(addrs, ep.Port, ct).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }

        internal static bool IsPrivateAddress(IPAddress a)
        {
            if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
            if (IPAddress.IsLoopback(a)) return true;
            if (a.AddressFamily == AddressFamily.InterNetworkV6)
            {
                var b6 = a.GetAddressBytes();
                // Adresy z osadzonym IPv4 ocenia się po tym IPv4: zgodny z IPv4 ::/96, NAT64 64:ff9b::/96, 6to4 2002::/16
                if (b6.AsSpan(0, 12).IndexOfAnyExcept((byte)0) < 0)
                    return IsPrivateAddress(new IPAddress(b6.AsSpan(12, 4)));
                if (b6[0] == 0x00 && b6[1] == 0x64 && b6[2] == 0xFF && b6[3] == 0x9B && b6.AsSpan(4, 8).IndexOfAnyExcept((byte)0) < 0)
                    return IsPrivateAddress(new IPAddress(b6.AsSpan(12, 4)));
                if (b6[0] == 0x20 && b6[1] == 0x02)
                    return IsPrivateAddress(new IPAddress(b6.AsSpan(2, 4)));
                // Domyślnie lokalny: publiczne są tylko globalne adresy unicast 2000::/3 (bez ULA, link-local, multicast,
                // lokalnego NAT64 64:ff9b:1::/48 i innych) poza zakresami specjalnymi niżej.
                if ((b6[0] & 0xE0) != 0x20) return true;
                if (b6[0] == 0x20 && b6[1] == 0x01 && b6[2] < 0x02) return true;                       // 2001::/23, z Teredo 2001::/32
                if (b6[0] == 0x20 && b6[1] == 0x01 && b6[2] == 0x0D && b6[3] == 0xB8) return true;   // dokumentacja 2001:db8::/32
                if (b6[0] == 0x3F && b6[1] == 0xFF && (b6[2] & 0xF0) == 0) return true;                // dokumentacja 3fff::/20
                return false;
            }
            var b = a.GetAddressBytes();
            return b[0] == 10 || b[0] == 127 || b[0] == 0
                || b[0] >= 224 // multicast i zarezerwowane, z 255.255.255.255
                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                || (b[0] == 192 && b[1] == 168)
                || (b[0] == 169 && b[1] == 254)
                || (b[0] == 198 && (b[1] == 18 || b[1] == 19)) // 198.18/15
                || (b[0] == 100 && b[1] >= 64 && b[1] <= 127); // CGNAT 100.64/10
        }

        /// <summary>Opis błędu bez adresu URL (adres to sekret).</summary>
        private static string Describe(Exception ex) => ex switch
        {
            SourceException s => s.Message,
            HttpRequestException { InnerException: SourceException s } => s.Message,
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

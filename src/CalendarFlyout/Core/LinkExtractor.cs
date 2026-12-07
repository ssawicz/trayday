using System;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace CalendarFlyout.Core
{
    /// <summary>
    /// Wyszukuje link do spotkania online. Zwraca wyłącznie https:// na znanych hostach,
    /// żeby treść kalendarza (pisana przez innych) nie mogła uruchomić dowolnego adresu/protokołu.
    /// </summary>
    public static class LinkExtractor
    {
        // Treść pochodzi od obcych osób: każdy wzorzec ma limit czasu, a wejście jest przycinane,
        // żeby długi opis nie zawiesił wątku UI.
        private static readonly TimeSpan RxTimeout = TimeSpan.FromMilliseconds(250);
        internal const int MaxInput = 32 * 1024;

        private static readonly Regex UrlRx = new(@"https://[^\s""'<>\)\]]+", RegexOptions.IgnoreCase | RegexOptions.Compiled, RxTimeout);

        /// <summary>Hosty przyjmowane tylko dokładnie (subdomeny nie należą do kont klientów).</summary>
        private static readonly string[] ExactHosts =
        {
            "teams.microsoft.com", "teams.live.com", "meet.google.com", "meet.jit.si",
            "whereby.com", "gotomeeting.com", "global.gotomeeting.com",
        };

        /// <summary>Serwisy, w których konto klienta ma własną subdomenę (np. firma.zoom.us).</summary>
        private static readonly string[] TenantHosts = { "zoom.us", "webex.com", "clickmeeting.com" };

        public static string? FindJoinUrl(params string?[] texts)
        {
            foreach (var t in texts)
            {
                if (string.IsNullOrWhiteSpace(t)) continue;
                var decoded = WebUtility.HtmlDecode(Cap(t));
                try
                {
                    foreach (Match m in UrlRx.Matches(decoded))
                    {
                        var url = NormalizeMeetingUrl(m.Value.TrimEnd('.', ',', ';', ':'));
                        if (url != null) return url;
                    }
                }
                catch (RegexMatchTimeoutException) { }
            }
            return null;
        }

        public static bool IsAllowedMeetingUrl(string? url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return false;
            if (u.Scheme != Uri.UriSchemeHttps) return false;
            if (!string.IsNullOrEmpty(u.UserInfo) || !u.IsDefaultPort) return false; // user@host, niestandardowy port
            var host = u.Host.ToLowerInvariant();
            return ExactHosts.Contains(host)
                || TenantHosts.Any(h => host == h || host.EndsWith("." + h, StringComparison.Ordinal));
        }

        /// <summary>Adres w postaci znormalizowanej (Uri.AbsoluteUri) albo null, gdy nie jest dozwolonym linkiem spotkania.</summary>
        public static string? NormalizeMeetingUrl(string? url) =>
            Uri.TryCreate(url, UriKind.Absolute, out var u) && IsAllowedMeetingUrl(u.AbsoluteUri) ? u.AbsoluteUri : null;

        public static bool LooksLikeUrl(string? s) =>
            !string.IsNullOrWhiteSpace(s) && (s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || s.StartsWith("https://", StringComparison.OrdinalIgnoreCase));

        private static readonly Regex BreakRx = new(@"<\s*(br|/p|/div|/li)\s*/?>", RegexOptions.IgnoreCase | RegexOptions.Compiled, RxTimeout);
        // [^<>] zamiast [^>]: tekst z wieloma '<' bez '>' nie daje czasu kwadratowego
        private static readonly Regex TagRx = new(@"<[^<>]*>", RegexOptions.Compiled, RxTimeout);
        private static readonly Regex BlankLinesRx = new(@"\n\s*\n+", RegexOptions.Compiled, RxTimeout);

        private static string Cap(string s) => s.Length > MaxInput ? s[..MaxInput] : s;

        public static string? StripHtml(string? s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            s = Cap(s);
            string t;
            try
            {
                t = BreakRx.Replace(s, "\n");
                t = TagRx.Replace(t, "");
                t = WebUtility.HtmlDecode(t);
                t = BlankLinesRx.Replace(t.Replace("\r", ""), "\n").Trim();
            }
            catch (RegexMatchTimeoutException)
            {
                t = s.Trim(); // przycięty surowy tekst zamiast zawieszenia wątku UI
            }
            return t.Length == 0 ? null : t;
        }
    }
}

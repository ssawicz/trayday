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
        private static readonly Regex UrlRx = new(@"https://[^\s""'<>\)\]]+", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly string[] MeetingHosts =
        {
            "teams.microsoft.com", "teams.live.com", "meet.google.com", "zoom.us",
            "clickmeeting.com", "webex.com", "whereby.com", "meet.jit.si", "gotomeeting.com",
        };

        public static string? FindJoinUrl(params string?[] texts)
        {
            foreach (var t in texts)
            {
                if (string.IsNullOrWhiteSpace(t)) continue;
                var decoded = WebUtility.HtmlDecode(t);
                foreach (Match m in UrlRx.Matches(decoded))
                {
                    var url = m.Value.TrimEnd('.', ',', ';', ':');
                    if (IsAllowedMeetingUrl(url)) return url;
                }
            }
            return null;
        }

        public static bool IsAllowedMeetingUrl(string? url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return false;
            if (u.Scheme != Uri.UriSchemeHttps) return false;
            var host = u.Host.ToLowerInvariant();
            return MeetingHosts.Any(h => host == h || host.EndsWith("." + h, StringComparison.Ordinal));
        }

        public static bool LooksLikeUrl(string? s) =>
            !string.IsNullOrWhiteSpace(s) && (s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || s.StartsWith("https://", StringComparison.OrdinalIgnoreCase));

        private static readonly Regex BreakRx = new(@"<\s*(br|/p|/div|/li)\s*/?>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex TagRx = new(@"<[^>]+>", RegexOptions.Compiled);
        private static readonly Regex BlankLinesRx = new(@"\n\s*\n+", RegexOptions.Compiled);

        public static string? StripHtml(string? s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            var t = BreakRx.Replace(s, "\n");
            t = TagRx.Replace(t, "");
            t = WebUtility.HtmlDecode(t);
            t = BlankLinesRx.Replace(t.Replace("\r", ""), "\n").Trim();
            return t.Length == 0 ? null : t;
        }
    }
}

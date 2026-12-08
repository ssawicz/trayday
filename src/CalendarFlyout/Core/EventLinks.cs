using System;
using System.Linq;

namespace CalendarFlyout.Core
{
    /// <summary>
    /// Link „Otwórz w Google Kalendarzu / w Outlooku” z odpowiedzi API. Otwierany w przeglądarce, więc przyjmujemy
    /// tylko https na stronach kalendarzy Google i Microsoft, bez danych logowania i niestandardowego portu.
    /// </summary>
    public static class EventLinks
    {
        private static readonly string[] GoogleHosts = { "www.google.com", "calendar.google.com" };
        private static readonly string[] OutlookHosts = { "outlook.live.com", "outlook.office.com", "outlook.office365.com" };

        /// <summary>Adres w postaci znormalizowanej (Uri.AbsoluteUri) albo null, gdy to nie strona wydarzenia Google/Outlook.</summary>
        public static string? NormalizeWebLink(string? url)
        {
            if (string.IsNullOrWhiteSpace(url) || url.Length > 4096) return null;
            if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return null;
            if (u.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(u.UserInfo) || !u.IsDefaultPort) return null;
            var host = u.Host.ToLowerInvariant();
            if (GoogleHosts.Contains(host))
                return u.AbsolutePath.StartsWith("/calendar/", StringComparison.Ordinal) || host == "calendar.google.com" ? u.AbsoluteUri : null;
            return OutlookHosts.Contains(host) ? u.AbsoluteUri : null;
        }

        /// <summary>Nazwa serwisu na przycisku.</summary>
        public static string ServiceName(string webLink) =>
            Uri.TryCreate(webLink, UriKind.Absolute, out var u) && OutlookHosts.Contains(u.Host.ToLowerInvariant())
                ? "Outlooku" : "Google Kalendarzu";
    }
}

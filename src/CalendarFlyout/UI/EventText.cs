using System;
using System.Globalization;

namespace CalendarFlyout.UI
{
    /// <summary>Wspólne opisy terminu dla podglądu pliku .ics i okna szczegółów wydarzenia.</summary>
    internal static class EventText
    {
        internal static readonly CultureInfo Pl = CultureInfo.GetCultureInfo("pl-PL");

        /// <summary>Np. „pt. 13 listopada 2026, 12:00–13:30” albo „pt. 6 listopada 2026 – niedz. 8 listopada 2026, cały dzień”.</summary>
        /// <param name="end">Koniec wyłączny (dla całodniowych: północ dnia następnego).</param>
        internal static string When(DateTime start, DateTime end, bool allDay)
        {
            if (allDay)
            {
                var last = end.Date > start.Date ? end.Date.AddDays(-1) : start.Date;
                var first = start.ToString("ddd d MMMM yyyy", Pl);
                return last == start.Date ? first + ", cały dzień" : first + " – " + last.ToString("ddd d MMMM yyyy", Pl) + ", cały dzień";
            }
            var s = start.ToString("ddd d MMMM yyyy, H:mm", Pl);
            if (end <= start) return s;
            return end.Date == start.Date
                ? s + "–" + end.ToString("H:mm", Pl)
                : s + " – " + end.ToString("ddd d MMMM yyyy, H:mm", Pl);
        }

        /// <summary>Sam host linku do spotkania (tekst do pokazania, nie do klikania).</summary>
        internal static string? Host(string? url) =>
            url != null && Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : null;
    }
}

using System;
using System.Text.RegularExpressions;

namespace CalendarFlyout.Core
{
    /// <summary>
    /// Kolory kalendarzy tylko w postaci #RRGGBB. Pełna składnia WPF (ColorConverter) przyjmuje też
    /// „ContextColor &lt;uri&gt; …”, które wczytuje profil ICC spod adresu, także UNC (SEC-36).
    /// </summary>
    public static class SafeColor
    {
        public const string Default = "#039BE5";

        private static readonly Regex Hex6 = new("^#[0-9A-Fa-f]{6}$", RegexOptions.CultureInvariant);

        /// <summary>#RRGGBB wielkimi literami albo <paramref name="fallback"/>.</summary>
        public static string Normalize(string? hex, string fallback = Default) =>
            hex != null && Hex6.IsMatch(hex) ? hex.ToUpperInvariant() : fallback;

        /// <summary>Składowe RGB koloru po <see cref="Normalize"/>.</summary>
        public static (byte R, byte G, byte B) Rgb(string? hex, string fallback = Default)
        {
            int v = Convert.ToInt32(Normalize(hex, fallback)[1..], 16);
            return ((byte)(v >> 16), (byte)(v >> 8), (byte)v);
        }

        /// <summary>Kolory wszystkich kalendarzy z ustawień (wartości z settings.json nie były sprawdzane przy odczycie).</summary>
        public static void NormalizeAll(AppSettings s)
        {
            foreach (var c in s.Calendars) c.Color = Normalize(c.Color);
            if (s.Google != null) foreach (var c in s.Google.Calendars) c.Color = Normalize(c.Color);
            if (s.Microsoft != null) foreach (var c in s.Microsoft.Calendars) c.Color = Normalize(c.Color);
        }
    }
}

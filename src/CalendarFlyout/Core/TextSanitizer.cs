using System;
using System.Globalization;
using System.Text;

namespace CalendarFlyout.Core
{
    /// <summary>
    /// Czyści teksty od obcych osób (tytuł, miejsce, opis, nazwa kalendarza) przed pokazaniem w panelu,
    /// ustawieniach i powiadomieniach: bez znaków sterujących, bidi i niewidocznych, a teksty jednoliniowe
    /// bez nowych linii. Inaczej tytuł mógłby dorysować w agendzie fałszywe wiersze albo „komunikat programu”.
    /// </summary>
    public static class TextSanitizer
    {
        public static string? Clean(string? s, bool singleLine, int max = int.MaxValue)
        {
            if (s == null) return null;
            var sb = new StringBuilder(Math.Min(s.Length, 4096));
            foreach (var r in s.EnumerateRunes())
            {
                int v = r.Value;
                if (v == '\r') continue;
                if (v is '\n' or '\t') { sb.Append(singleLine ? ' ' : (char)v); continue; }
                var cat = Rune.GetUnicodeCategory(r);
                // U+2028 i U+2029: WPF łamie na nich wiersz tak samo jak na \n
                if (cat is UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator) { sb.Append(singleLine ? ' ' : '\n'); continue; }
                if (cat == UnicodeCategory.Control) continue;
                if (cat == UnicodeCategory.Format && !KeptFormat(v)) continue;
                sb.Append(r.ToString());
            }
            var result = sb.ToString().Trim();
            return Truncate(result, max);
        }

        /// <summary>
        /// Ze znaków formatujących (kategoria Cf: bidi, U+200B, U+FEFF, U+00AD, znaczniki U+E00xx i inne) zostają
        /// tylko ZWJ (U+200D, emoji złożone) i ZWNJ (U+200C, pisma, które go wymagają).
        /// </summary>
        private static bool KeptFormat(int v) => v is 0x200D or 0x200C;

        /// <summary>Przycina do <paramref name="max"/> znaków (z „…”), nie rozcinając pary surogatów.</summary>
        public static string Truncate(string s, int max)
        {
            if (max < 1 || s.Length <= max) return s;
            int cut = max - 1;
            if (cut > 0 && char.IsHighSurrogate(s[cut - 1])) cut--;
            return s[..cut] + "…";
        }
    }
}

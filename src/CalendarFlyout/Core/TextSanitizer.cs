using System;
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
            foreach (var ch in s)
            {
                if (ch == '\r') continue;
                if (ch is '\n' or '\t') { sb.Append(singleLine ? ' ' : ch); continue; }
                if (char.IsControl(ch)) continue;
                if (IsInvisibleFormat(ch)) continue;
                sb.Append(ch);
            }
            var r = sb.ToString().Trim();
            return Truncate(r, max);
        }

        /// <summary>Znaki bidi (U+202A–U+202E, U+2066–U+2069, U+200E/F, U+061C) i niewidoczne (U+200B, U+FEFF). ZWJ (U+200D) zostaje dla emoji.</summary>
        private static bool IsInvisibleFormat(char ch) =>
            ch is >= '‪' and <= '‮'
            or >= '⁦' and <= '⁩'
            or '​' or '‎' or '‏' or '؜' or '﻿';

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

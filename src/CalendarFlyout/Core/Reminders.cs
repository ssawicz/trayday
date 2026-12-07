using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace CalendarFlyout.Core
{
    /// <summary>Ustawienia przypomnień o wydarzeniach.</summary>
    public sealed class ReminderSettings
    {
        public bool Enabled { get; set; } = true;
        /// <summary>Przypomnienie 7 dni przed wydarzeniem.</summary>
        public bool WeekBefore { get; set; } = true;
        /// <summary>Przypomnienie 24 godziny przed wydarzeniem.</summary>
        public bool DayBefore { get; set; } = true;
        /// <summary>Godziny pracy, w których mogą się pojawiać powiadomienia (HH:mm).</summary>
        public string WorkStart { get; set; } = "07:30";
        public string WorkEnd { get; set; } = "15:30";
        /// <summary>Powiadomienia tylko od poniedziałku do piątku.</summary>
        public bool WorkdaysOnly { get; set; } = true;

        public TimeSpan Start => ParseTime(WorkStart, new TimeSpan(7, 30, 0));
        public TimeSpan End => ParseTime(WorkEnd, new TimeSpan(15, 30, 0));

        internal static TimeSpan ParseTime(string? s, TimeSpan fallback) =>
            TimeSpan.TryParseExact(s, @"h\:mm", CultureInfo.InvariantCulture, out var t) && t >= TimeSpan.Zero && t < TimeSpan.FromDays(1) ? t : fallback;
    }

    public enum ReminderKind { WeekBefore, DayBefore }

    /// <summary>Jedno przypomnienie do pokazania.</summary>
    public sealed record DueReminder(CalEvent Event, ReminderKind Kind, DateTime EventStart, string Key);

    /// <summary>
    /// Kiedy pokazać przypomnienia. Zasady:
    /// <list type="bullet">
    /// <item>moment przypomnienia to początek wydarzenia minus 7 dni albo minus 24 godziny
    /// (wydarzenie całodniowe liczy się od początku godzin pracy tego dnia);</item>
    /// <item>gdy ten moment wypada poza godzinami pracy (albo w weekend), przesuwa się na ostatni moment pracy
    /// PRZED nim, więc przypomnienie nigdy nie przychodzi później niż obiecane „24 godziny przed”;</item>
    /// <item>przypomnienie pokazuje się tylko w godzinach pracy; zaległe (komputer był wyłączony) pokaże się
    /// w najbliższych godzinach pracy, o ile wydarzenie jeszcze się nie zaczęło, i tylko raz;</item>
    /// <item>zaległe „7 dni przed” nie pokazuje się, gdy już należy się „24 godziny przed”.</item>
    /// </list>
    /// </summary>
    public static class ReminderPlanner
    {
        public static bool IsWorkTime(DateTime t, ReminderSettings s) =>
            IsWorkday(t, s) && t.TimeOfDay >= s.Start && t.TimeOfDay < s.End;

        private static bool IsWorkday(DateTime t, ReminderSettings s) =>
            !s.WorkdaysOnly || (t.DayOfWeek != DayOfWeek.Saturday && t.DayOfWeek != DayOfWeek.Sunday);

        /// <summary>Ostatni moment godzin pracy nie późniejszy niż <paramref name="target"/>.</summary>
        public static DateTime LatestWorkMomentAtOrBefore(DateTime target, ReminderSettings s)
        {
            if (s.End <= s.Start) return target; // źle ustawione godziny: bez przesuwania
            if (IsWorkTime(target, s)) return target;
            // po godzinach w dzień roboczy: koniec pracy tego dnia; inaczej koniec pracy poprzedniego dnia roboczego
            // (ostatnia pełna minuta przed końcem, bo o samej 15:30 godziny pracy już się skończyły)
            var day = IsWorkday(target, s) && target.TimeOfDay >= s.End ? target.Date : target.Date.AddDays(-1);
            for (int i = 0; i < 7 && !IsWorkday(day, s); i++) day = day.AddDays(-1);
            return day + s.End - TimeSpan.FromMinutes(1);
        }

        public static DateTime EffectiveStart(CalEvent e, ReminderSettings s) => e.AllDay ? e.Start.Date + s.Start : e.Start;

        /// <summary>
        /// Klucz przypomnienia: to samo wydarzenie i rodzaj nie pokażą się drugi raz. Tożsamość wydarzenia
        /// (UID albo tytuł + kalendarz) jest skrótem o stałej długości: settings.json nie rośnie od długich
        /// UID z obcych .ics i nie zawiera jawnych tytułów. Data jest na przedostatniej pozycji (czyszczenie).
        /// </summary>
        public static string KeyOf(CalEvent e, ReminderKind kind)
        {
            var id = System.Text.Encoding.UTF8.GetBytes((e.Uid ?? e.Title) + "\n" + e.CalendarId);
            var h = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(id), 0, 16);
            return $"{h}|{e.Start.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture)}|{(kind == ReminderKind.WeekBefore ? "7d" : "24h")}";
        }

        /// <summary>Najdłuższy poprawny klucz z <see cref="KeyOf"/> (32 + 1 + 12 + 1 + 3).</summary>
        public const int MaxKeyLength = 64;

        /// <summary>Klucz w starym formacie (jawny UID/tytuł) albo za długi.</summary>
        public static bool IsLegacyKey(string k) => k.Length > MaxKeyLength || k.Split('|').Length != 3;

        /// <summary>
        /// Usuwa klucze w starym formacie. Zwraca true, gdy coś usunięto: wtedy wywołujący przesuwa
        /// RemindersSince na „teraz”, żeby już pokazane przypomnienia nie pojawiły się drugi raz.
        /// </summary>
        public static bool DropLegacyKeys(List<string> shown) => shown.RemoveAll(IsLegacyKey) > 0;

        /// <summary>Najwięcej wydarzeń sprawdzanych w jednym <see cref="Due"/> (obce .ics z tysiącami wydarzeń).</summary>
        public const int MaxEventsPerCheck = 5000;
        /// <summary>Najwięcej zapamiętanych kluczy pokazanych przypomnień.</summary>
        public const int MaxShownKeys = 20000;

        /// <summary>
        /// Czyści listę pokazanych przypomnień: klucze wydarzeń sprzed 2 dni, klucze za długie, a przy przekroczeniu
        /// limitu najstarsze według daty wydarzenia (nie według kolejności dodania, więc świeże klucze zostają).
        /// </summary>
        public static void Prune(List<string> shown, DateTime now)
        {
            var cutoff = now.AddDays(-2).ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture);
            shown.RemoveAll(k =>
            {
                if (k.Length > MaxKeyLength) return true;
                var parts = k.Split('|');
                return parts.Length >= 3 && string.CompareOrdinal(parts[^2], cutoff) < 0;
            });
            if (shown.Count > MaxShownKeys)
            {
                var keep = shown
                    .OrderByDescending(k => k.Split('|') is { Length: >= 3 } p ? p[^2] : "", StringComparer.Ordinal)
                    .Take(MaxShownKeys).ToList();
                shown.Clear();
                shown.AddRange(keep);
            }
        }

        /// <summary>
        /// Przypomnienia, które należy pokazać teraz (bez już pokazanych). Terminy wcześniejsze niż
        /// <paramref name="since"/> (np. sprzed włączenia przypomnień) nie są nadrabiane.
        /// </summary>
        public static List<DueReminder> Due(IEnumerable<CalEvent> events, DateTime now, ReminderSettings s, ISet<string> shown, DateTime? since = null)
        {
            var result = new List<DueReminder>();
            if (!s.Enabled || !IsWorkTime(now, s)) return result;
            foreach (var e in events.Take(MaxEventsPerCheck))
            {
                var start = EffectiveStart(e, s);
                if (start <= now) continue;

                if (s.DayBefore)
                {
                    var fire = LatestWorkMomentAtOrBefore(start.AddHours(-24), s);
                    var key = KeyOf(e, ReminderKind.DayBefore);
                    if (fire <= now && (since == null || fire >= since) && !shown.Contains(key))
                    {
                        result.Add(new DueReminder(e, ReminderKind.DayBefore, start, key));
                        continue; // „7 dni przed” w tej chwili byłoby już nieaktualne
                    }
                }
                if (s.WeekBefore)
                {
                    var fire = LatestWorkMomentAtOrBefore(start.AddDays(-7), s);
                    var key = KeyOf(e, ReminderKind.WeekBefore);
                    // zaległe „7 dni przed” ma sens tylko, dopóki nie należy się „24 godziny przed”
                    var dayFire = s.DayBefore ? LatestWorkMomentAtOrBefore(start.AddHours(-24), s) : start;
                    if (fire <= now && now < dayFire && (since == null || fire >= since) && !shown.Contains(key))
                        result.Add(new DueReminder(e, ReminderKind.WeekBefore, start, key));
                }
            }
            return result.OrderBy(r => r.EventStart).ToList();
        }

        private static readonly CultureInfo Pl = new("pl-PL");

        /// <summary>Kiedy jest wydarzenie, względem teraz: „Dziś o 14:00”, „Jutro o 9:30”, „Za 7 dni, wtorek 15 grudnia, 10:00”.</summary>
        public static string WhenText(CalEvent e, DateTime now)
        {
            int days = (e.Start.Date - now.Date).Days;
            string time = e.AllDay ? "cały dzień" : e.Start.ToString("H:mm", Pl);
            string at = e.AllDay ? "cały dzień" : "o " + time;
            return days switch
            {
                0 => "Dziś " + at,
                1 => "Jutro " + at,
                2 => "Pojutrze " + at,
                _ => $"Za {days} dni, {e.Start.ToString("dddd d MMMM", Pl)}, {time}",
            };
        }
    }
}

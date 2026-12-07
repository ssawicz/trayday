using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace CalendarFlyout.Core
{
    /// <summary>Podzbiór RRULE z RFC 5545 wystarczający dla Google/Outlook/USOS.</summary>
    public sealed class RRule
    {
        public string Freq { get; private set; } = "DAILY";
        public int Interval { get; private set; } = 1;
        public int? Count { get; private set; }
        public string? Until { get; private set; }
        public List<(int Ord, DayOfWeek Day)> ByDay { get; } = new();
        public List<int> ByMonthDay { get; } = new();
        public List<int> ByMonth { get; } = new();
        public List<int> BySetPos { get; } = new();

        private const int MaxPeriods = 20000;

        public static RRule Parse(string s)
        {
            var r = new RRule();
            foreach (var part in s.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var eq = part.IndexOf('=');
                if (eq <= 0) continue;
                var key = part[..eq].Trim().ToUpperInvariant();
                var val = part[(eq + 1)..].Trim();
                switch (key)
                {
                    case "FREQ": r.Freq = val.ToUpperInvariant(); break;
                    // Treść .ics może pochodzić od obcych osób: zepsute liczby nie rzucają wyjątków,
                    // a listy BY* są ograniczone do sensownych wartości (bez duplikatów), żeby nie mnożyć pracy.
                    case "INTERVAL": r.Interval = TryParseInt(val, out var iv) && iv >= 1 ? iv : 1; break;
                    case "COUNT": r.Count = TryParseInt(val, out var cv) ? Math.Max(0, cv) : null; break;
                    case "UNTIL": r.Until = val; break;
                    case "BYDAY":
                        foreach (var d in val.Split(',', StringSplitOptions.RemoveEmptyEntries))
                            // ordinal liczony w obrębie miesiąca: |n| > 5 nigdy nie trafia, a mnożyłby pracę
                            if (TryParseByDay(d.Trim(), out var bd) && bd.Item1 is >= -5 and <= 5 && !r.ByDay.Contains(bd)) r.ByDay.Add(bd);
                        break;
                    case "BYMONTHDAY": AddList(r.ByMonthDay, val, 31); break;
                    case "BYMONTH": AddList(r.ByMonth, val, 12, allowNegative: false); break;
                    case "BYSETPOS": AddList(r.BySetPos, val, 366); break;
                }
            }
            return r;
        }

        private static bool TryParseInt(string s, out int v) =>
            int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out v);

        private static void AddList(List<int> target, string s, int max, bool allowNegative = true)
        {
            foreach (var x in s.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                if (!TryParseInt(x.Trim(), out var v) || v == 0 || v > max || v < (allowNegative ? -max : 1)) continue;
                if (!target.Contains(v)) target.Add(v);
            }
        }

        private static bool TryParseByDay(string s, out (int, DayOfWeek) result)
        {
            result = default;
            if (s.Length < 2) return false;
            var code = s[^2..].ToUpperInvariant();
            DayOfWeek day;
            switch (code)
            {
                case "MO": day = DayOfWeek.Monday; break;
                case "TU": day = DayOfWeek.Tuesday; break;
                case "WE": day = DayOfWeek.Wednesday; break;
                case "TH": day = DayOfWeek.Thursday; break;
                case "FR": day = DayOfWeek.Friday; break;
                case "SA": day = DayOfWeek.Saturday; break;
                case "SU": day = DayOfWeek.Sunday; break;
                default: return false;
            }
            int ord = 0;
            var num = s[..^2];
            if (num.Length > 0 && !int.TryParse(num, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out ord)) return false;
            result = (ord, day);
            return true;
        }

        public bool IsSupported => Freq is "DAILY" or "WEEKLY" or "MONTHLY" or "YEARLY";

        /// <summary>
        /// Kolejne wystąpienia (czas „ścienny” w strefie DTSTART), rosnąco, z uwzględnieniem COUNT.
        /// Kończy się, gdy początek okresu przekroczy <paramref name="stopAfterWall"/> (także gdy reguła
        /// nic nie generuje) albo gdy wyczerpie się wspólny <paramref name="budget"/> pracy.
        /// </summary>
        public IEnumerable<DateTime> Occurrences(DateTime start, DateTime? stopAfterWall = null, WorkBudget? budget = null)
        {
            if (!IsSupported) yield break; // np. HOURLY: nie krążymy po pustych okresach
            var time = start.TimeOfDay;
            int produced = 0;
            for (int k = 0; k < MaxPeriods; k++)
            {
                List<DateTime> days;
                DateTime periodStart;
                try { days = Candidates(k, start, out periodStart); }
                catch (ArgumentOutOfRangeException) { yield break; } // poza zakresem DateTime
                if (stopAfterWall != null && periodStart > stopAfterWall.Value) yield break;
                if (budget != null && !budget.Spend(1 + days.Count)) yield break;

                days.Sort();
                if (BySetPos.Count > 0) days = ApplySetPos(days);

                foreach (var d in days)
                {
                    var dt = d.Date + time;
                    if (dt < start) continue;
                    if (Count.HasValue && produced >= Count.Value) yield break;
                    produced++;
                    yield return dt;
                }
                if (Count.HasValue && produced >= Count.Value) yield break;
            }
        }

        private List<DateTime> ApplySetPos(List<DateTime> days)
        {
            var res = new List<DateTime>();
            foreach (var p in BySetPos)
            {
                int idx = p > 0 ? p - 1 : days.Count + p;
                if (idx >= 0 && idx < days.Count) res.Add(days[idx]);
            }
            return res.Distinct().OrderBy(x => x).ToList();
        }

        private static int MondayIndex(DayOfWeek d) => ((int)d + 6) % 7;

        private List<DateTime> Candidates(int k, DateTime start, out DateTime periodStart)
        {
            var list = new List<DateTime>();
            periodStart = start.Date;
            switch (Freq)
            {
                case "DAILY":
                {
                    var d = start.Date.AddDays((long)k * Interval);
                    periodStart = d;
                    if (ByMonth.Count > 0 && !ByMonth.Contains(d.Month)) break;
                    if (ByMonthDay.Count > 0 && !MatchesMonthDay(d)) break;
                    if (ByDay.Count > 0 && !ByDay.Any(b => b.Day == d.DayOfWeek)) break;
                    list.Add(d);
                    break;
                }
                case "WEEKLY":
                {
                    var weekStart = start.Date.AddDays(-MondayIndex(start.DayOfWeek)).AddDays(7L * k * Interval);
                    periodStart = weekStart;
                    var dows = ByDay.Count > 0 ? ByDay.Select(b => b.Day).Distinct() : new[] { start.DayOfWeek };
                    foreach (var dow in dows)
                    {
                        var d = weekStart.AddDays(MondayIndex(dow));
                        if (ByMonth.Count > 0 && !ByMonth.Contains(d.Month)) continue;
                        list.Add(d);
                    }
                    break;
                }
                case "MONTHLY":
                {
                    var m = new DateTime(start.Year, start.Month, 1).AddMonths(k * Interval);
                    periodStart = m;
                    if (ByMonth.Count > 0 && !ByMonth.Contains(m.Month)) break;
                    list.AddRange(DaysInMonth(m, start.Day));
                    break;
                }
                case "YEARLY":
                {
                    int y = start.Year + k * Interval;
                    if (y > 9998) throw new ArgumentOutOfRangeException(nameof(k));
                    periodStart = new DateTime(y, 1, 1);
                    var months = ByMonth.Count > 0 ? ByMonth : new List<int> { start.Month };
                    foreach (var mo in months.Where(x => x is >= 1 and <= 12))
                        list.AddRange(DaysInMonth(new DateTime(y, mo, 1), start.Day));
                    break;
                }
            }
            return list;
        }

        private bool MatchesMonthDay(DateTime d)
        {
            int dim = DateTime.DaysInMonth(d.Year, d.Month);
            return ByMonthDay.Any(md => (md > 0 ? md : dim + md + 1) == d.Day);
        }

        private IEnumerable<DateTime> DaysInMonth(DateTime firstOfMonth, int defaultDay)
        {
            int dim = DateTime.DaysInMonth(firstOfMonth.Year, firstOfMonth.Month);
            var res = new List<DateTime>();

            if (ByMonthDay.Count > 0)
            {
                foreach (var md in ByMonthDay)
                {
                    int day = md > 0 ? md : dim + md + 1;
                    if (day < 1 || day > dim) continue;
                    var d = firstOfMonth.AddDays(day - 1);
                    if (ByDay.Count > 0 && !ByDay.Any(b => b.Day == d.DayOfWeek)) continue;
                    res.Add(d);
                }
            }
            else if (ByDay.Count > 0)
            {
                // listy dni tygodnia budowane raz na miesiąc, nie dla każdego wpisu BYDAY
                var byDow = new List<DateTime>[7];
                for (int i = 0; i < 7; i++) byDow[i] = new List<DateTime>(5);
                for (int i = 0; i < dim; i++) { var d = firstOfMonth.AddDays(i); byDow[(int)d.DayOfWeek].Add(d); }
                foreach (var (ord, dow) in ByDay)
                {
                    var all = byDow[(int)dow];
                    if (ord == 0) res.AddRange(all);
                    else if (ord > 0 && ord <= all.Count) res.Add(all[ord - 1]);
                    else if (ord < 0 && -ord <= all.Count) res.Add(all[all.Count + ord]);
                }
            }
            else if (defaultDay <= dim)
            {
                res.Add(firstOfMonth.AddDays(defaultDay - 1));
            }
            return res.Distinct();
        }
    }

    /// <summary>Wspólny limit pracy przy rozwijaniu reguł w jednym wywołaniu GetEvents.</summary>
    public sealed class WorkBudget
    {
        public long Left { get; private set; }
        public WorkBudget(long units) => Left = units;
        public bool Exhausted => Left <= 0;
        public bool Spend(long units)
        {
            if (Left <= 0) return false;
            Left -= units;
            return true;
        }
    }
}

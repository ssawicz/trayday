using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace CalendarFlyout.Core
{
    /// <summary>Czas z pliku iCal: „ścienny” czas + strefa (albo UTC / data / czas pływający).</summary>
    public readonly struct IcsTime
    {
        public DateTime Wall { get; }
        public TimeZoneInfo? Zone { get; }
        public bool IsUtc { get; }
        public bool IsDate { get; }

        public IcsTime(DateTime wall, TimeZoneInfo? zone, bool isUtc, bool isDate)
        {
            Wall = DateTime.SpecifyKind(wall, DateTimeKind.Unspecified);
            Zone = zone;
            IsUtc = isUtc;
            IsDate = isDate;
        }

        public IcsTime WithWall(DateTime wall) => new(wall, Zone, IsUtc, IsDate);

        /// <summary>Czas lokalny komputera (Kind = Unspecified, żeby porównania były spójne).</summary>
        public DateTime ToLocal()
        {
            if (IsDate) return Wall.Date;
            DateTime local;
            if (IsUtc)
            {
                local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(Wall, DateTimeKind.Utc), TimeZoneInfo.Local);
            }
            else if (Zone != null)
            {
                try
                {
                    local = TimeZoneInfo.ConvertTime(Wall, Zone, TimeZoneInfo.Local);
                }
                catch (ArgumentException)
                {
                    // godzina nie istnieje (przestawienie zegara wiosną) – przesuwamy o godzinę
                    local = TimeZoneInfo.ConvertTime(Wall.AddHours(1), Zone, TimeZoneInfo.Local);
                }
            }
            else
            {
                local = Wall; // czas pływający = lokalny
            }
            return DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        }
    }

    public sealed class IcsEvent
    {
        public string? Uid;
        public string Summary = "";
        public string? Location;
        public string? Description;
        public string? Url;
        public string? Status;
        public IcsTime Start;
        public bool HasStart;
        public IcsTime? End;
        public TimeSpan? Duration;
        public string? RRule;
        public readonly List<IcsTime> ExDates = new();
        public readonly List<IcsTime> RDates = new();
        public IcsTime? RecurrenceId;

        // Pola pochodne liczone raz przy parsowaniu (w tle), a nie przy każdym GetEvents na wątku UI.
        public string? CleanDescription;
        public string? JoinUrl;
        public RRule? ParsedRule;

        internal void ComputeDerived()
        {
            CleanDescription = TextSanitizer.Clean(LinkExtractor.StripHtml(Description), singleLine: false);
            JoinUrl = LinkExtractor.FindJoinUrl(Location, Url, Description);
            ParsedRule = RRule != null ? CalendarFlyout.Core.RRule.Parse(RRule) : null;
        }
    }

    /// <summary>
    /// Parser iCalendar (RFC 5545) bez zależności zewnętrznych.
    /// Obsługuje: zawijanie linii, escapowanie, TZID/UTC/daty, DURATION,
    /// RRULE (DAILY/WEEKLY/MONTHLY/YEARLY, INTERVAL, COUNT, UNTIL, BYDAY, BYMONTHDAY, BYMONTH, BYSETPOS),
    /// EXDATE, RDATE, RECURRENCE-ID (zmienione/odwołane wystąpienia), STATUS:CANCELLED.
    /// </summary>
    public sealed class IcsCalendar : IEventProvider
    {
        public string? CalendarName { get; private set; }
        public List<IcsEvent> Events { get; } = new();

        public static IcsCalendar Empty => new();

        // Limity dla treści od obcych osób (subskrypcje ICS): długie pola i listy nie mogą zawiesić panelu.
        internal const int MaxShortText = 1024;   // UID, SUMMARY, LOCATION
        internal const int MaxUrlText = 2048;     // URL
        internal const int MaxDescription = 32_000;
        internal const int MaxDateList = 1000;    // EXDATE / RDATE na wydarzenie
        internal const int MaxEvents = 50_000;    // VEVENT na kalendarz
        internal const int MaxResults = 10_000;   // wystąpień z jednego GetEvents
        internal const long WorkUnits = 2_000_000; // budżet rozwijania reguł na jedno GetEvents

        private static string? Cap(string? s, int max) => s == null || s.Length <= max ? s : s[..max];

        // ------------------------------------------------------------------ parsing

        public static IcsCalendar Parse(string text)
        {
            var cal = new IcsCalendar();
            TimeZoneInfo? defaultZone = null;
            // nieznane TZID pamiętane tylko na czas tego parsowania (nie rosną w statycznym cache)
            var misses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var stack = new Stack<string>();
            IcsEvent? cur = null;

            foreach (var line in Unfold(text))
            {
                if (line.Length == 0) continue;
                if (!TryParseLine(line, out var name, out var prm, out var value)) continue;

                if (name == "BEGIN")
                {
                    var comp = value.Trim().ToUpperInvariant();
                    stack.Push(comp);
                    if (comp == "VEVENT") cur = new IcsEvent();
                    continue;
                }
                if (name == "END")
                {
                    var comp = value.Trim().ToUpperInvariant();
                    if (stack.Count > 0) stack.Pop();
                    if (comp == "VEVENT" && cur != null)
                    {
                        if (cur.HasStart && cal.Events.Count < MaxEvents)
                        {
                            cur.ComputeDerived();
                            cal.Events.Add(cur);
                        }
                        cur = null;
                    }
                    continue;
                }

                var top = stack.Count > 0 ? stack.Peek() : "";
                if (top == "VCALENDAR")
                {
                    if (name == "X-WR-CALNAME") cal.CalendarName = TextSanitizer.Clean(Cap(Unescape(value), MaxShortText), singleLine: true);
                    else if (name == "X-WR-TIMEZONE") defaultZone = ResolveZone(value, misses);
                    continue;
                }
                if (top != "VEVENT" || cur == null) continue; // VALARM, VTIMEZONE itd.

                try
                {
                    switch (name)
                    {
                        case "UID": cur.Uid = Cap(value.Trim(), MaxShortText); break;
                        case "SUMMARY": cur.Summary = TextSanitizer.Clean(Cap(Unescape(value), MaxShortText), singleLine: true)!; break;
                        case "LOCATION": cur.Location = TextSanitizer.Clean(Cap(Unescape(value), MaxShortText), singleLine: true); break;
                        case "DESCRIPTION": cur.Description = Cap(Unescape(value), MaxDescription); break;
                        case "URL": cur.Url = Cap(value.Trim(), MaxUrlText); break;
                        case "STATUS": cur.Status = value.Trim().ToUpperInvariant(); break;
                        case "DTSTART":
                            cur.Start = ParseTime(value, prm, defaultZone, misses);
                            cur.HasStart = true;
                            break;
                        case "DTEND": cur.End = ParseTime(value, prm, defaultZone, misses); break;
                        case "DURATION": cur.Duration = ParseDuration(value); break;
                        case "RRULE": cur.RRule = value.Trim(); break;
                        case "EXDATE":
                            foreach (var part in value.Split(',', StringSplitOptions.RemoveEmptyEntries))
                            {
                                if (cur.ExDates.Count >= MaxDateList) break;
                                cur.ExDates.Add(ParseTime(part, prm, defaultZone, misses));
                            }
                            break;
                        case "RDATE":
                            if (prm.TryGetValue("VALUE", out var vt) && vt.Equals("PERIOD", StringComparison.OrdinalIgnoreCase)) break;
                            foreach (var part in value.Split(',', StringSplitOptions.RemoveEmptyEntries))
                            {
                                if (cur.RDates.Count >= MaxDateList) break;
                                cur.RDates.Add(ParseTime(part, prm, defaultZone, misses));
                            }
                            break;
                        case "RECURRENCE-ID": cur.RecurrenceId = ParseTime(value, prm, defaultZone, misses); break;
                    }
                }
                catch (Exception ex) when (ex is FormatException or OverflowException or ArgumentException)
                {
                    // pojedyncza uszkodzona właściwość nie może wywrócić całego kalendarza
                }
            }
            return cal;
        }

        internal static IEnumerable<string> Unfold(string text)
        {
            var result = new List<string>();
            var sb = new StringBuilder();
            bool has = false;
            foreach (var raw in text.Split('\n'))
            {
                var l = raw.TrimEnd('\r');
                if (l.Length > 0 && (l[0] == ' ' || l[0] == '\t'))
                {
                    if (has) sb.Append(l, 1, l.Length - 1);
                    continue;
                }
                if (has) result.Add(sb.ToString());
                sb.Clear();
                sb.Append(l);
                has = true;
            }
            if (has) result.Add(sb.ToString());
            return result;
        }

        internal static bool TryParseLine(string line, out string name, out Dictionary<string, string> prm, out string value)
        {
            prm = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            name = "";
            value = "";
            bool inQuote = false;
            int colon = -1;
            for (int i = 0; i < line.Length; i++)
            {
                if (line[i] == '"') inQuote = !inQuote;
                else if (line[i] == ':' && !inQuote) { colon = i; break; }
            }
            if (colon <= 0) return false;

            value = line[(colon + 1)..];
            var head = line[..colon];
            var parts = new List<string>();
            var sb = new StringBuilder();
            inQuote = false;
            foreach (var c in head)
            {
                if (c == '"') inQuote = !inQuote;
                if (c == ';' && !inQuote) { parts.Add(sb.ToString()); sb.Clear(); }
                else sb.Append(c);
            }
            parts.Add(sb.ToString());

            name = parts[0].Trim().ToUpperInvariant();
            for (int i = 1; i < parts.Count; i++)
            {
                var eq = parts[i].IndexOf('=');
                if (eq <= 0) continue;
                prm[parts[i][..eq].Trim()] = parts[i][(eq + 1)..].Trim().Trim('"');
            }
            return true;
        }

        internal static string Unescape(string s)
        {
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '\\' && i + 1 < s.Length)
                {
                    var n = s[++i];
                    sb.Append(n switch { 'n' or 'N' => '\n', _ => n });
                }
                else sb.Append(s[i]);
            }
            return sb.ToString().Trim();
        }

        private static readonly Dictionary<string, TimeZoneInfo?> ZoneCache = new(StringComparer.OrdinalIgnoreCase);

        private const int MaxZoneCache = 1024;

        /// <summary>Liczba stref w statycznym cache (dla testów).</summary>
        internal static int ZoneCacheCount { get { lock (ZoneCache) return ZoneCache.Count; } }

        /// <summary>
        /// Strefa z TZID. Statyczny cache trzyma tylko znalezione strefy (najwyżej 1024), a nieznane TZID
        /// z obcego pliku trafiają do <paramref name="misses"/> na czas jednego parsowania.
        /// </summary>
        internal static TimeZoneInfo? ResolveZone(string id, HashSet<string>? misses = null)
        {
            id = id.Trim().Trim('"').TrimStart('/');
            if (id.Length is 0 or > 128) return null;
            lock (ZoneCache)
                if (ZoneCache.TryGetValue(id, out var cached)) return cached;
            if (misses != null && misses.Contains(id)) return null;

            TimeZoneInfo? tz = null;
            if (TimeZoneInfo.TryFindSystemTimeZoneById(id, out var a)) tz = a;
            else if (TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out var win) && TimeZoneInfo.TryFindSystemTimeZoneById(win, out var b)) tz = b;
            else if (TimeZoneInfo.TryConvertWindowsIdToIanaId(id, out var iana) && TimeZoneInfo.TryFindSystemTimeZoneById(iana, out var c)) tz = c;

            if (tz != null)
            {
                lock (ZoneCache)
                {
                    if (ZoneCache.Count >= MaxZoneCache) ZoneCache.Clear();
                    ZoneCache[id] = tz;
                }
            }
            else misses?.Add(id);
            return tz;
        }

        private static readonly string[] DateTimeFormats = { "yyyyMMdd'T'HHmmss", "yyyyMMdd'T'HHmm" };

        internal static IcsTime ParseTime(string value, Dictionary<string, string> prm, TimeZoneInfo? defaultZone, HashSet<string>? misses = null)
        {
            var v = value.Trim();
            bool isDate = (prm.TryGetValue("VALUE", out var vt) && vt.Equals("DATE", StringComparison.OrdinalIgnoreCase)) || v.Length == 8;
            if (isDate)
            {
                var d = DateTime.ParseExact(v[..8], "yyyyMMdd", CultureInfo.InvariantCulture);
                return new IcsTime(d, null, false, true);
            }
            bool utc = v.EndsWith("Z", StringComparison.OrdinalIgnoreCase);
            var core = utc ? v[..^1] : v;
            var dt = DateTime.ParseExact(core, DateTimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None);
            if (utc) return new IcsTime(dt, null, true, false);
            var zone = prm.TryGetValue("TZID", out var tzid) ? ResolveZone(tzid, misses) : defaultZone;
            return new IcsTime(dt, zone, false, false);
        }

        private static readonly Regex DurationRx = new(
            @"^([+-])?P(?:(\d+)W)?(?:(\d+)D)?(?:T(?:(\d+)H)?(?:(\d+)M)?(?:(\d+)S)?)?$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        internal static TimeSpan ParseDuration(string value)
        {
            var m = DurationRx.Match(value.Trim().ToUpperInvariant());
            if (!m.Success) throw new FormatException("DURATION");
            // long + limit: obce .ics z gigantyczną wartością nie może wywołać przepełnienia
            long G(int i) => !m.Groups[i].Success ? 0
                : long.TryParse(m.Groups[i].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var v) && v <= MaxDurationSeconds ? v
                : throw new FormatException("DURATION");
            long seconds = (G(2) * 7 + G(3)) * 86400 + G(4) * 3600 + G(5) * 60 + G(6);
            if (seconds > MaxDurationSeconds) throw new FormatException("DURATION");
            var ts = TimeSpan.FromSeconds(seconds);
            return m.Groups[1].Value == "-" ? -ts : ts;
        }

        // ------------------------------------------------------------------ expansion

        private const int MaxOccurrencesPerEvent = 5000;
        internal const long MaxDurationSeconds = 3660L * 86400; // ok. 10 lat
        private static readonly TimeSpan MaxSpan = TimeSpan.FromSeconds(MaxDurationSeconds);

        public IReadOnlyList<CalEvent> GetEvents(DateTime from, DateTime to)
        {
            var result = new List<CalEvent>();

            // wystąpienia nadpisane przez osobne VEVENT z RECURRENCE-ID
            var overridden = new Dictionary<string, HashSet<long>>();
            foreach (var ev in Events)
            {
                if (ev.RecurrenceId is { } rid && ev.Uid != null)
                {
                    if (!overridden.TryGetValue(ev.Uid, out var set)) overridden[ev.Uid] = set = new HashSet<long>();
                    set.Add(Key(rid.ToLocal()));
                }
            }

            var budget = new WorkBudget(WorkUnits);
            foreach (var ev in Events)
            {
                if (result.Count >= MaxResults) break;
                try { ExpandEvent(ev, overridden, result, from, to, budget); }
                catch (Exception ex) when (ex is ArgumentException or OverflowException or FormatException or RegexMatchTimeoutException)
                {
                    // wydarzenie z datami poza zakresem itp. pomijamy, reszta kalendarza działa
                }
            }

            result.Sort((a, b) =>
            {
                int c = a.Start.Date.CompareTo(b.Start.Date);
                if (c != 0) return c;
                if (a.AllDay != b.AllDay) return a.AllDay ? -1 : 1;
                c = a.Start.CompareTo(b.Start);
                return c != 0 ? c : string.Compare(a.Title, b.Title, StringComparison.CurrentCulture);
            });
            return result;
        }

        private static void ExpandEvent(IcsEvent ev, Dictionary<string, HashSet<long>> overridden, List<CalEvent> result, DateTime from, DateTime to, WorkBudget budget)
        {
            {
                bool cancelled = ev.Status == "CANCELLED";
                var startLocal = ev.Start.ToLocal();
                var endLocal = ComputeEnd(ev, startLocal);
                var length = endLocal - startLocal;

                if (ev.RecurrenceId != null || (ev.RRule == null && ev.RDates.Count == 0))
                {
                    if (!cancelled) AddIfOverlaps(result, ev, startLocal, startLocal + length, from, to);
                    return;
                }
                if (cancelled) return;

                var excluded = new HashSet<long>(ev.ExDates.Select(x => Key(x.ToLocal())));
                if (ev.Uid != null && overridden.TryGetValue(ev.Uid, out var ov)) excluded.UnionWith(ov);

                if (ev.RRule != null)
                {
                    var rule = ev.ParsedRule ?? RRule.Parse(ev.RRule);
                    DateTime? untilLocal = null;
                    bool untilIsDate = false;
                    if (rule.Until != null)
                    {
                        try
                        {
                            var u = ParseTime(rule.Until, new Dictionary<string, string>(), null);
                            if (u.IsDate) { untilLocal = u.Wall.Date.AddDays(1); untilIsDate = true; }
                            else if (u.IsUtc) untilLocal = u.ToLocal();
                            else untilLocal = new IcsTime(u.Wall, ev.Start.Zone, false, false).ToLocal();
                        }
                        catch (FormatException) { }
                    }

                    int n = 0;
                    // +1 dzień zapasu: „to” jest w czasie lokalnym, a reguła w czasie ściennym strefy DTSTART
                    foreach (var wall in rule.Occurrences(ev.Start.Wall, to.AddDays(1), budget))
                    {
                        if (++n > MaxOccurrencesPerEvent * 10 || result.Count >= MaxResults) break;
                        var occLocal = ev.Start.WithWall(wall).ToLocal();
                        if (untilLocal != null && (untilIsDate ? occLocal >= untilLocal : occLocal > untilLocal)) break;
                        if (occLocal >= to) break;
                        if (excluded.Contains(Key(occLocal))) continue;
                        AddIfOverlaps(result, ev, occLocal, occLocal + length, from, to);
                    }
                }

                var seen = new HashSet<long>();
                foreach (var r in ev.RDates)
                {
                    if (result.Count >= MaxResults || !budget.Spend(1)) break;
                    var occLocal = r.ToLocal();
                    if (excluded.Contains(Key(occLocal)) || !seen.Add(Key(occLocal))) continue;
                    AddIfOverlaps(result, ev, occLocal, occLocal + length, from, to);
                }
            }
        }

        private static long Key(DateTime local) => local.Ticks / TimeSpan.TicksPerMinute;

        internal static DateTime ComputeEnd(IcsEvent ev, DateTime startLocal)
        {
            if (ev.End is { } e)
            {
                var endLocal = e.ToLocal();
                if (endLocal < startLocal) return startLocal;
                // DTEND od obcych bez limitu (np. rok 1 – 9999) zawieszałby rysowanie miesiąca
                return endLocal - startLocal > MaxSpan ? startLocal.Add(MaxSpan) : endLocal;
            }
            if (ev.Duration is { } d && d > TimeSpan.Zero) return startLocal + d;
            return ev.Start.IsDate ? startLocal.AddDays(1) : startLocal;
        }

        private static void AddIfOverlaps(List<CalEvent> list, IcsEvent ev, DateTime start, DateTime end, DateTime from, DateTime to)
        {
            bool overlaps = end > start ? (start < to && end > from) : (start >= from && start < to);
            if (!overlaps) return;
            list.Add(new CalEvent
            {
                Title = string.IsNullOrWhiteSpace(ev.Summary) ? "(bez tytułu)" : ev.Summary,
                Start = start,
                End = end,
                AllDay = ev.Start.IsDate,
                Location = ev.Location,
                Description = ev.CleanDescription,
                JoinUrl = ev.JoinUrl,
                JoinUrlFromText = ev.JoinUrl != null, // w .ics link zawsze pochodzi z tekstu
                Uid = ev.Uid,
            });
        }
    }
}

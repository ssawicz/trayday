using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using CalendarFlyout.Core;

// Uruchamiać z TZ=Europe/Warsaw (lokalna strefa jak na komputerze docelowym)
int fail = 0;
void Check(string name, bool ok, string? info = null)
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}{(info != null ? "  -> " + info : "")}");
    if (!ok) fail++;
}

// testy nie zależą od DNS: nazwy hostów rozwiązują się na publiczny adres testowy, „intranet.example” na prywatny
IcsCalendarSource.ResolveHost = (h, ct) => Task.FromResult(new[] { IPAddress.Parse(h == "intranet.example" ? "10.0.0.7" : "203.0.113.1") });

const string ics = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nX-WR-CALNAME:Praca\r\nX-WR-TIMEZONE:Europe/Warsaw\r\n" +
"BEGIN:VTIMEZONE\r\nTZID:Europe/Warsaw\r\nBEGIN:STANDARD\r\nDTSTART:19701025T030000\r\nTZOFFSETFROM:+0200\r\nTZOFFSETTO:+0100\r\nEND:STANDARD\r\nEND:VTIMEZONE\r\n" +
// cotygodniowe pn+śr 10:00 Europe/Warsaw, przez zmianę czasu, z EXDATE i nadpisaniem
"BEGIN:VEVENT\r\nUID:weekly1\r\nDTSTART;TZID=Europe/Warsaw:20261019T100000\r\nDTEND;TZID=Europe/Warsaw:20261019T113000\r\n" +
"RRULE:FREQ=WEEKLY;BYDAY=MO,WE;UNTIL=20261118T225959Z\r\nEXDATE;TZID=Europe/Warsaw:20261104T100000\r\nSUMMARY:Spotkanie\\, zespół\r\n" +
"DESCRIPTION:Dołącz: <a href=\"https://teams.microsoft.com/l/meetup-join/abc?x=1&amp;y=2\">link</a>\\nKod: 123\r\n" +
"BEGIN:VALARM\r\nACTION:DISPLAY\r\nDESCRIPTION:alarm nie może nadpisać opisu\r\nTRIGGER:-PT30M\r\nEND:VALARM\r\nEND:VEVENT\r\n" +
"BEGIN:VEVENT\r\nUID:weekly1\r\nRECURRENCE-ID;TZID=Europe/Warsaw:20261109T100000\r\nDTSTART;TZID=Europe/Warsaw:20261109T140000\r\nDTEND;TZID=Europe/Warsaw:20261109T150000\r\nSUMMARY:Spotkanie (przeniesione)\r\nEND:VEVENT\r\n" +
"BEGIN:VEVENT\r\nUID:weekly1\r\nRECURRENCE-ID;TZID=Europe/Warsaw:20261111T100000\r\nDTSTART;TZID=Europe/Warsaw:20261111T100000\r\nSTATUS:CANCELLED\r\nSUMMARY:x\r\nEND:VEVENT\r\n" +
// całodniowe 3 dni (zjazd)
"BEGIN:VEVENT\r\nUID:zjazd\r\nDTSTART;VALUE=DATE:20261106\r\nDTEND;VALUE=DATE:20261109\r\nSUMMARY:Zjazd\r\nEND:VEVENT\r\n" +
// UTC + zawinięta linia + lokalizacja ClickMeeting
"BEGIN:VEVENT\r\nUID:utc1\r\nDTSTART:20261103T090000Z\r\nDTEND:20261103T111000Z\r\nSUMMARY:Monitorowanie i wykrywanie inc\r\n ydentów w IT/OT\r\nLOCATION:https://cyfragov.clickmeeting.com/monitorowanie?r=abc\r\nEND:VEVENT\r\n" +
// miesięczne: ostatni piątek, COUNT=3
"BEGIN:VEVENT\r\nUID:monthly\r\nDTSTART;TZID=Europe/Warsaw:20261030T080000\r\nDURATION:PT1H\r\nRRULE:FREQ=MONTHLY;BYDAY=-1FR;COUNT=3\r\nSUMMARY:Raport\r\nEND:VEVENT\r\n" +
// roczne urodziny całodniowe
"BEGIN:VEVENT\r\nUID:bday\r\nDTSTART;VALUE=DATE:20150215\r\nRRULE:FREQ=YEARLY\r\nSUMMARY:Urodziny\r\nEND:VEVENT\r\n" +
// odwołane pojedyncze
"BEGIN:VEVENT\r\nUID:canc\r\nDTSTART:20261105T100000Z\r\nDTEND:20261105T110000Z\r\nSTATUS:CANCELLED\r\nSUMMARY:Odwołane\r\nEND:VEVENT\r\n" +
// strefa Windows (Outlook) i niepoprawna data (ma być pominięta, nie wywrócić parsera)
"BEGIN:VEVENT\r\nUID:win\r\nDTSTART;TZID=\"Central European Standard Time\":20261112T120000\r\nDTEND;TZID=\"Central European Standard Time\":20261112T130000\r\nSUMMARY:EZD RP\r\nEND:VEVENT\r\n" +
"BEGIN:VEVENT\r\nUID:bad\r\nDTSTART:2026XX01\r\nSUMMARY:zepsute\r\nEND:VEVENT\r\n" +
// codzienne od 2016 bez końca – wydajność
"BEGIN:VEVENT\r\nUID:daily\r\nDTSTART;TZID=Europe/Warsaw:20160101T070000\r\nDTEND;TZID=Europe/Warsaw:20160101T071500\r\nRRULE:FREQ=DAILY;INTERVAL=2\r\nSUMMARY:Co 2 dni\r\nEND:VEVENT\r\n" +
"END:VCALENDAR\r\n";

var cal = IcsCalendar.Parse(ics);
Check("nazwa kalendarza", cal.CalendarName == "Praca");
Check("liczba VEVENT (bez zepsutego)", cal.Events.Count == 10, cal.Events.Count.ToString());

var nov = cal.GetEvents(new DateTime(2026, 11, 1), new DateTime(2026, 12, 1));
string Dump(System.Collections.Generic.IEnumerable<CalEvent> es) => string.Join(" | ", es.Select(e => $"{e.Start:MM-dd HH:mm}-{e.End:MM-dd HH:mm} {e.Title}"));

var weekly = nov.Where(e => e.Uid == "weekly1").ToList();
// listopad: pn 2, śr 4(EXDATE), pn 9 (przeniesione 14:00), śr 11 (odwołane), pn 16, śr 18 (UNTIL 18.11 23:59:59Z -> obejmuje)
Check("weekly: daty", Dump(weekly) == "11-02 10:00-11-02 11:30 Spotkanie, zespół | 11-09 14:00-11-09 15:00 Spotkanie (przeniesione) | 11-16 10:00-11-16 11:30 Spotkanie, zespół | 11-18 10:00-11-18 11:30 Spotkanie, zespół", Dump(weekly));
Check("weekly: 10:00 po zmianie czasu (CET)", weekly[0].Start.Hour == 10);
Check("weekly: link Teams z HTML", weekly[0].JoinUrl == "https://teams.microsoft.com/l/meetup-join/abc?x=1&y=2", weekly[0].JoinUrl);
Check("weekly: opis bez HTML, VALARM nie nadpisał", weekly[0].Description == "Dołącz: link\nKod: 123", weekly[0].Description);

var oct = cal.GetEvents(new DateTime(2026, 10, 19), new DateTime(2026, 10, 22)).Where(e => e.Uid == "weekly1").ToList();
Check("weekly: październik CEST 10:00", Dump(oct) == "10-19 10:00-10-19 11:30 Spotkanie, zespół | 10-21 10:00-10-21 11:30 Spotkanie, zespół", Dump(oct));

var zjazd = nov.Single(e => e.Uid == "zjazd");
Check("zjazd całodniowy 6-8.11", zjazd.AllDay && zjazd.Start == new DateTime(2026, 11, 6) && zjazd.End == new DateTime(2026, 11, 9));
Check("zjazd OccursOn 8.11 tak, 9.11 nie", zjazd.OccursOn(new DateTime(2026, 11, 8)) && !zjazd.OccursOn(new DateTime(2026, 11, 9)));
var zjazd2 = cal.GetEvents(new DateTime(2026, 11, 7), new DateTime(2026, 11, 8)).Any(e => e.Uid == "zjazd");
Check("zjazd widoczny w środku zakresu", zjazd2);

var utc = nov.Single(e => e.Uid == "utc1");
Check("UTC -> 10:00 lokalnie + zawinięta linia", utc.Start == new DateTime(2026, 11, 3, 10, 0, 0) && utc.Title == "Monitorowanie i wykrywanie incydentów w IT/OT", $"{utc.Start} {utc.Title}");
Check("ClickMeeting w LOCATION", utc.JoinUrl == "https://cyfragov.clickmeeting.com/monitorowanie?r=abc", utc.JoinUrl);

var monthly = cal.GetEvents(new DateTime(2026, 10, 1), new DateTime(2027, 6, 1)).Where(e => e.Uid == "monthly").ToList();
Check("monthly -1FR COUNT=3", Dump(monthly) == "10-30 08:00-10-30 09:00 Raport | 11-27 08:00-11-27 09:00 Raport | 12-25 08:00-12-25 09:00 Raport", Dump(monthly));

var bday = cal.GetEvents(new DateTime(2027, 1, 1), new DateTime(2027, 12, 31)).Where(e => e.Uid == "bday").ToList();
Check("urodziny roczne", bday.Count == 1 && bday[0].Start == new DateTime(2027, 2, 15));

Check("odwołane pominięte", !nov.Any(e => e.Uid == "canc"));
var win = nov.SingleOrDefault(e => e.Uid == "win");
Check("strefa Windows", win != null && win.Start == new DateTime(2026, 11, 12, 12, 0, 0), win?.Start.ToString());

var sw = System.Diagnostics.Stopwatch.StartNew();
var daily = cal.GetEvents(new DateTime(2026, 11, 1), new DateTime(2026, 11, 8)).Where(e => e.Uid == "daily").ToList();
sw.Stop();
// 2016-01-01 + co 2 dni: 2026-11-01 -> dni od startu = 3957 (nieparzyste) => 2.11, 4.11, 6.11
Check("codzienne INTERVAL=2 od 2016", Dump(daily) == "11-02 07:00-11-02 07:15 Co 2 dni | 11-04 07:00-11-04 07:15 Co 2 dni | 11-06 07:00-11-06 07:15 Co 2 dni", Dump(daily) + $" ({sw.ElapsedMilliseconds} ms)");

// linki: tylko https i znane hosty
Check("link: http odrzucony", LinkExtractor.FindJoinUrl("http://teams.microsoft.com/x") == null);
Check("link: obcy host odrzucony", LinkExtractor.FindJoinUrl("https://teams.microsoft.com.evil.example/x") == null);
Check("link: meet", LinkExtractor.FindJoinUrl("Dołącz: https://meet.google.com/abc-defg-hij.") == "https://meet.google.com/abc-defg-hij");

// URL: tylko https
Check("url webcal->https", IcsCalendarSource.NormalizeUrl("webcal://calendar.google.com/x/basic.ics") == "https://calendar.google.com/x/basic.ics");
bool threw = false; try { IcsCalendarSource.NormalizeUrl("file:///C:/x.ics"); } catch (ArgumentException) { threw = true; }
Check("url file:// odrzucony", threw);

// publiczny kalendarz Google: embed, iframe, cid, sam identyfikator
const string pubIcs = "https://calendar.google.com/calendar/ical/abc123%40group.calendar.google.com/public/basic.ics";
Check("google: link embed", IcsCalendarSource.NormalizeUrl("https://calendar.google.com/calendar/embed?src=abc123%40group.calendar.google.com&ctz=Europe%2FWarsaw") == pubIcs);
Check("google: kod iframe",
    IcsCalendarSource.NormalizeUrl("<iframe src=\"https://calendar.google.com/calendar/embed?height=600&amp;wkst=2&amp;ctz=Europe%2FWarsaw&amp;src=abc123%40group.calendar.google.com&amp;src=pl.polish%23holiday%40group.v.calendar.google.com&amp;color=%23039BE5\" style=\"border:solid 1px #777\" width=\"800\" height=\"600\" frameborder=\"0\" scrolling=\"no\"></iframe>") == pubIcs,
    IcsCalendarSource.TryGooglePublicIcs("<iframe src=\"https://calendar.google.com/calendar/embed?src=abc123%40group.calendar.google.com\"></iframe>"));
Check("google: cid base64", IcsCalendarSource.NormalizeUrl("https://calendar.google.com/calendar/u/0?cid=" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("abc123@group.calendar.google.com")).TrimEnd('=')) == pubIcs);
Check("google: sam identyfikator", IcsCalendarSource.NormalizeUrl("abc123@group.calendar.google.com") == pubIcs);
Check("google: święta (#)", IcsCalendarSource.NormalizeUrl("pl.polish#holiday@group.v.calendar.google.com") == "https://calendar.google.com/calendar/ical/pl.polish%23holiday%40group.v.calendar.google.com/public/basic.ics");
Check("google: adres ical bez zmian", IcsCalendarSource.NormalizeUrl("https://calendar.google.com/calendar/ical/x%40gmail.com/private-abc/basic.ics") == "https://calendar.google.com/calendar/ical/x%40gmail.com/private-abc/basic.ics");
Check("obcy iframe nie jest Google", IcsCalendarSource.TryGooglePublicIcs("<iframe src=\"https://example.com/embed?src=a@b.com\"></iframe>") == null);

// źródło: błąd sieci -> cache, komunikat bez adresu
var cache = new MemCache();
var http = new HttpClient(new StubHandler(ics)) { Timeout = TimeSpan.FromSeconds(5) };
var src = new IcsCalendarSource("a", "Praca", "#D50000", () => "https://calendar.google.com/calendar/ical/SECRET/basic.ics", cache, http);
var p1 = await src.LoadAsync(CancellationToken.None);
Check("źródło: pobrano", src.LastError == null && p1.GetEvents(new DateTime(2026, 11, 1), new DateTime(2026, 12, 1)).Count > 0);
var bad = new IcsCalendarSource("a", "Praca", "#D50000", () => "https://calendar.google.com/calendar/ical/SECRET/basic.ics", cache, new HttpClient(new StubHandler(null)));
var p2 = await bad.LoadAsync(CancellationToken.None);
Check("źródło: 404 -> dane z cache", bad.FromCache && p2.GetEvents(new DateTime(2026, 11, 1), new DateTime(2026, 12, 1)).Count > 0, bad.LastError);
Check("błąd nie zawiera sekretu", bad.LastError != null && !bad.LastError.Contains("SECRET"));

var svc = new CalendarService();
svc.SetSources(new[] { src });
await svc.RefreshAsync(CancellationToken.None);
var merged = svc.GetEvents(new DateTime(2026, 11, 2), new DateTime(2026, 11, 3));
Check("serwis: kolor i nazwa", merged.Count > 0 && merged.All(e => e.Color == "#D50000" && e.CalendarName == "Praca"));

// zepsute / złośliwe .ics z obcego kalendarza: nic nie może wywrócić reszty ani zawiesić panelu
var hostileDays = string.Join(",", Enumerable.Range(0, 5000).Select(i => $"{(i % 5) + 1}MO"));
var hostileMd = string.Join(",", Enumerable.Range(0, 5000).Select(i => (i % 28) + 1));
const string okEvent = "BEGIN:VEVENT\r\nUID:ok\r\nDTSTART:20261110T090000Z\r\nDTEND:20261110T100000Z\r\nSUMMARY:Dobre\r\nEND:VEVENT\r\n";
var hostile = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\n" + okEvent +
"BEGIN:VEVENT\r\nUID:h1\r\nDTSTART:20261101T090000Z\r\nRRULE:FREQ=DAILY;INTERVAL=abc;COUNT=99999999999\r\nSUMMARY:Zly interval\r\nEND:VEVENT\r\n" +
"BEGIN:VEVENT\r\nUID:h2\r\nDTSTART:20261101T090000Z\r\nDURATION:P99999999999999999999D\r\nSUMMARY:Ogromny czas\r\nEND:VEVENT\r\n" +
"BEGIN:VEVENT\r\nUID:h3\r\nDTSTART:99991231T230000Z\r\nDURATION:P3000D\r\nSUMMARY:Koniec swiata\r\nEND:VEVENT\r\n" +
$"BEGIN:VEVENT\r\nUID:h4\r\nDTSTART:00010101T090000Z\r\nRRULE:FREQ=MONTHLY;BYDAY={hostileDays};BYMONTHDAY={hostileMd};BYSETPOS={hostileMd}\r\nSUMMARY:Lista\r\nEND:VEVENT\r\n" +
"END:VCALENDAR\r\n";
var hostileSw = System.Diagnostics.Stopwatch.StartNew();
System.Collections.Generic.IReadOnlyList<CalEvent>? hostileEvents = null;
string? hostileError = null;
try { hostileEvents = IcsCalendar.Parse(hostile).GetEvents(new DateTime(2026, 11, 1), new DateTime(2026, 12, 1)); }
catch (Exception ex) { hostileError = ex.GetType().Name + ": " + ex.Message; }
hostileSw.Stop();
Check("złośliwe .ics: bez wyjątku", hostileError == null, hostileError);
Check("złośliwe .ics: dobre wydarzenie nadal widać", hostileEvents?.Any(e => e.Title == "Dobre") == true);
Check("złośliwe .ics: zły INTERVAL = 1", hostileEvents?.Count(e => e.Title == "Zly interval") == 30, hostileEvents?.Count(e => e.Title == "Zly interval").ToString());
Check("złośliwe .ics: szybko (< 3 s)", hostileSw.ElapsedMilliseconds < 3000, hostileSw.ElapsedMilliseconds + " ms");

// przypomnienia: 7 dni i 24 godziny przed, tylko w godzinach pracy 7:30–15:30, pn–pt
// (grudzień 2026: 4 = piątek, 7 = poniedziałek, 15 = wtorek)
var rs = new ReminderSettings();
var noneShown = new HashSet<string>();
CalEvent Ev(string uid, DateTime start, bool allDay = false) => new CalEvent { Uid = uid, Title = uid, Start = start, End = allDay ? start.AddDays(1) : start.AddHours(1), AllDay = allDay, CalendarId = "c" };
string Kinds(IEnumerable<DueReminder> d) => string.Join(",", d.Select(r => r.Event.Uid + ":" + (r.Kind == ReminderKind.DayBefore ? "24h" : "7d")));

Check("przypomnienia: 24 h przed w godzinach pracy -> ten sam moment",
    ReminderPlanner.LatestWorkMomentAtOrBefore(new DateTime(2026, 12, 14, 10, 0, 0), rs) == new DateTime(2026, 12, 14, 10, 0, 0));
Check("przypomnienia: po 15:30 -> 15:29 tego dnia",
    ReminderPlanner.LatestWorkMomentAtOrBefore(new DateTime(2026, 12, 14, 18, 0, 0), rs) == new DateTime(2026, 12, 14, 15, 29, 0));
Check("przypomnienia: przed 7:30 -> 15:29 poprzedniego dnia roboczego (pn -> pt)",
    ReminderPlanner.LatestWorkMomentAtOrBefore(new DateTime(2026, 12, 14, 6, 0, 0), rs) == new DateTime(2026, 12, 11, 15, 29, 0));
Check("przypomnienia: niedziela -> piątek 15:29",
    ReminderPlanner.LatestWorkMomentAtOrBefore(new DateTime(2026, 12, 13, 8, 0, 0), rs) == new DateTime(2026, 12, 11, 15, 29, 0));
Check("przypomnienia: dokładnie 15:30 -> 15:29",
    ReminderPlanner.LatestWorkMomentAtOrBefore(new DateTime(2026, 12, 14, 15, 30, 0), rs) == new DateTime(2026, 12, 14, 15, 29, 0));

var tue10 = Ev("wt10", new DateTime(2026, 12, 15, 10, 0, 0));
var tue18 = Ev("wt18", new DateTime(2026, 12, 15, 18, 0, 0));
var mon8 = Ev("pn8", new DateTime(2026, 12, 14, 8, 0, 0));
var wedAll = Ev("srCaly", new DateTime(2026, 12, 16), allDay: true);
var all4 = new[] { tue10, tue18, mon8, wedAll };
var shownWeek = new HashSet<string>(all4.Select(e => ReminderPlanner.KeyOf(e, ReminderKind.WeekBefore)));

Check("przypomnienia: pon 9:59 -> nic dla wt 10:00 (7 dni już pokazane)",
    !ReminderPlanner.Due(new[] { tue10 }, new DateTime(2026, 12, 14, 9, 59, 0), rs, shownWeek).Any());
Check("przypomnienia: pon 10:00 -> 24 h przed wt 10:00",
    Kinds(ReminderPlanner.Due(new[] { tue10 }, new DateTime(2026, 12, 14, 10, 0, 0), rs, shownWeek)) == "wt10:24h");
Check("przypomnienia: wt 18:00 -> pon 15:29, nie wieczorem",
    Kinds(ReminderPlanner.Due(new[] { tue18 }, new DateTime(2026, 12, 14, 15, 29, 0), rs, shownWeek)) == "wt18:24h"
    && !ReminderPlanner.Due(new[] { tue18 }, new DateTime(2026, 12, 14, 15, 28, 0), rs, shownWeek).Any());
Check("przypomnienia: pon 8:00 -> piątek 15:29",
    Kinds(ReminderPlanner.Due(new[] { mon8 }, new DateTime(2026, 12, 11, 15, 29, 0), rs, shownWeek)) == "pn8:24h");
Check("przypomnienia: całodniowe w środę -> wtorek 7:30",
    Kinds(ReminderPlanner.Due(new[] { wedAll }, new DateTime(2026, 12, 15, 7, 30, 0), rs, shownWeek)) == "srCaly:24h"
    && !ReminderPlanner.Due(new[] { wedAll }, new DateTime(2026, 12, 15, 7, 29, 0), rs, shownWeek).Any());
Check("przypomnienia: poza godzinami pracy nic (pon 16:00, sobota)",
    !ReminderPlanner.Due(all4, new DateTime(2026, 12, 14, 16, 0, 0), rs, noneShown).Any() && !ReminderPlanner.Due(all4, new DateTime(2026, 12, 12, 10, 0, 0), rs, noneShown).Any());
Check("przypomnienia: 7 dni przed wt 10:00 -> wt 8 grudnia 10:00",
    Kinds(ReminderPlanner.Due(new[] { tue10 }, new DateTime(2026, 12, 8, 10, 0, 0), rs, noneShown)) == "wt10:7d"
    && !ReminderPlanner.Due(new[] { tue10 }, new DateTime(2026, 12, 8, 9, 59, 0), rs, noneShown).Any());
Check("przypomnienia: zaległe 7 dni nie razem z 24 h",
    Kinds(ReminderPlanner.Due(new[] { tue10 }, new DateTime(2026, 12, 14, 12, 0, 0), rs, noneShown)) == "wt10:24h");
var shownDay = new HashSet<string> { ReminderPlanner.KeyOf(tue10, ReminderKind.DayBefore) };
Check("przypomnienia: pokazane się nie powtarza, po początku wydarzenia nic",
    !ReminderPlanner.Due(new[] { tue10 }, new DateTime(2026, 12, 14, 12, 0, 0), rs, shownDay).Any()
    && !ReminderPlanner.Due(new[] { tue10 }, new DateTime(2026, 12, 15, 11, 0, 0), rs, noneShown).Any());
Check("przypomnienia: terminy sprzed włączenia nie są nadrabiane",
    !ReminderPlanner.Due(new[] { tue10 }, new DateTime(2026, 12, 14, 12, 0, 0), rs, noneShown, since: new DateTime(2026, 12, 14, 11, 0, 0)).Any()
    && Kinds(ReminderPlanner.Due(new[] { tue10 }, new DateTime(2026, 12, 14, 12, 0, 0), rs, noneShown, since: new DateTime(2026, 12, 14, 9, 0, 0))) == "wt10:24h");
Check("przypomnienia: wyłączone -> nic", !ReminderPlanner.Due(all4, new DateTime(2026, 12, 14, 10, 0, 0), new ReminderSettings { Enabled = false }, noneShown).Any());
Check("przypomnienia: własne godziny 9:00–17:00, także weekend",
    ReminderPlanner.LatestWorkMomentAtOrBefore(new DateTime(2026, 12, 13, 18, 0, 0), new ReminderSettings { WorkStart = "9:00", WorkEnd = "17:00", WorkdaysOnly = false }) == new DateTime(2026, 12, 13, 16, 59, 0));
Check("przypomnienia: tekst „Jutro o 10:00”", ReminderPlanner.WhenText(tue10, new DateTime(2026, 12, 14, 10, 0, 0)) == "Jutro o 10:00",
    ReminderPlanner.WhenText(tue10, new DateTime(2026, 12, 14, 10, 0, 0)));
Check("przypomnienia: tekst za 7 dni", ReminderPlanner.WhenText(tue10, new DateTime(2026, 12, 8, 10, 0, 0)) == "Za 7 dni, wtorek 15 grudnia, 10:00",
    ReminderPlanner.WhenText(tue10, new DateTime(2026, 12, 8, 10, 0, 0)));

// sprawdzanie aktualizacji: porządek wersji i wybór wydania z odpowiedzi API GitHuba
int Cmp(string a, string b) => Math.Sign(UpdateCheck.Compare(UpdateCheck.Parse(a)!.Value, UpdateCheck.Parse(b)!.Value));
Check("wersje: 1.0.1 > 1.0.0", Cmp("1.0.1", "1.0.0") == 1);
Check("wersje: 1.10.0 > 1.9.9", Cmp("1.10.0", "1.9.9") == 1);
Check("wersje: 1.0.0 > 1.0.0-rc1", Cmp("1.0.0", "1.0.0-rc1") == 1);
Check("wersje: rc10 > rc9", Cmp("1.0.0-rc10", "1.0.0-rc9") == 1);
Check("wersje: v1.2.3 == 1.2.3+abc", Cmp("v1.2.3", "1.2.3+abc") == 0);
Check("wersje: zły napis -> null", UpdateCheck.Parse("1.2") == null && UpdateCheck.Parse("latest") == null && UpdateCheck.Parse("99999999.0.0") == null);
const string releasesJson = "[" +
    "{\"tag_name\":\"v1.2.0-rc1\",\"prerelease\":true,\"draft\":false}," +
    "{\"tag_name\":\"v1.1.0\",\"prerelease\":false,\"draft\":false}," +
    "{\"tag_name\":\"v9.0.0\",\"prerelease\":false,\"draft\":true}," +
    "{\"tag_name\":\"nightly\",\"prerelease\":false,\"draft\":false}," +
    "{\"tag_name\":\"v1.0.0\",\"prerelease\":false,\"draft\":false}, 42, null]";
Check("aktualizacja: najnowsze stabilne, bez szkicu i wstępnych", UpdateCheck.NewerVersion("1.0.0", releasesJson) == "1.1.0", UpdateCheck.NewerVersion("1.0.0", releasesJson));
Check("aktualizacja: brak nowszej", UpdateCheck.NewerVersion("1.1.0", releasesJson) == null);
Check("aktualizacja: użytkownik wersji wstępnej widzi wstępne", UpdateCheck.NewerVersion("1.1.0-rc1", releasesJson) == "1.2.0-rc1");
bool badJson = false;
try { UpdateCheck.NewerVersion("1.0.0", "{\"message\":\"API rate limit exceeded\"}"); } catch (FormatException) { badJson = true; }
Check("aktualizacja: odpowiedź-błąd API -> FormatException", badJson);

// SEC-01: ReDoS w StripHtml, długie pola i listy dat z obcego .ics
var redosSw = System.Diagnostics.Stopwatch.StartNew();
LinkExtractor.StripHtml(new string('<', 200_000));
redosSw.Stop();
Check("SEC-01: StripHtml 200 000 x '<' < 200 ms", redosSw.ElapsedMilliseconds < 200, redosSw.ElapsedMilliseconds + " ms");
var longIcs = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nBEGIN:VEVENT\r\nUID:" + new string('u', 100_000) + "\r\nDTSTART:20261101T090000Z\r\nDTEND:20261101T100000Z\r\nRRULE:FREQ=DAILY\r\n" +
    "DESCRIPTION:" + new string('<', 2_000_000) + "\r\nSUMMARY:" + new string('x', 100_000) + "\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";
var longCal = IcsCalendar.Parse(longIcs);
var longSw = System.Diagnostics.Stopwatch.StartNew();
var longEvents = longCal.GetEvents(new DateTime(2026, 11, 1), new DateTime(2026, 12, 13));
longSw.Stop();
Check("SEC-01: opis 2 mln '<', GetEvents 42 dni < 1 s", longEvents.Count == 42 && longSw.ElapsedMilliseconds < 1000, $"{longEvents.Count} wyst., {longSw.ElapsedMilliseconds} ms");
Check("SEC-01: UID/SUMMARY/DESCRIPTION przycięte",
    longCal.Events[0].Summary.Length <= 1024 && longCal.Events[0].Uid!.Length <= 1024 && longCal.Events[0].Description!.Length <= 32_000);
var rdates = string.Join(",", Enumerable.Repeat("20261110T090000Z", 100_000));
var rdateCal = IcsCalendar.Parse("BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\nUID:rd\r\nDTSTART:20261101T090000Z\r\nRDATE:" + rdates + "\r\nSUMMARY:R\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n");
var rdateEvents = rdateCal.GetEvents(new DateTime(2026, 11, 5), new DateTime(2026, 11, 20));
Check("SEC-01: RDATE 100 000 x ta sama data -> 1 wystąpienie, lista <= 1000",
    rdateEvents.Count == 1 && rdateCal.Events[0].RDates.Count <= 1000, $"{rdateEvents.Count}, {rdateCal.Events[0].RDates.Count}");

// SEC-02: reguła z setkami BYDAY i nieobsługiwany FREQ nie mogą zawiesić rozwijania
var bigOrd = string.Join(",", new[] { "MO", "TU", "WE", "TH", "FR", "SA", "SU" }
    .SelectMany(d => Enumerable.Range(6, 48).SelectMany(o => new[] { $"{o}{d}", $"-{o}{d}" })));
var yearlyCal = IcsCalendar.Parse("BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\nUID:y\r\nDTSTART;VALUE=DATE:00010101\r\nRRULE:FREQ=YEARLY;BYMONTH=1,2,3,4,5,6,7,8,9,10,11,12;BYDAY=" + bigOrd + "\r\nSUMMARY:Y\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n");
var ySw = System.Diagnostics.Stopwatch.StartNew();
yearlyCal.GetEvents(new DateTime(2026, 11, 1), new DateTime(2026, 12, 13));
ySw.Stop();
Check("SEC-02: YEARLY z BYDAY 6..53 od roku 1, GetEvents 42 dni < 1 s", ySw.ElapsedMilliseconds < 1000, ySw.ElapsedMilliseconds + " ms");
var hourlyCal = IcsCalendar.Parse("BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\nUID:h\r\nDTSTART:19000101T090000Z\r\nRRULE:FREQ=HOURLY\r\nSUMMARY:H\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n");
var hSw = System.Diagnostics.Stopwatch.StartNew();
var hourly = hourlyCal.GetEvents(new DateTime(2026, 11, 1), new DateTime(2026, 12, 13));
hSw.Stop();
Check("SEC-02: FREQ=HOURLY od 1900 -> 0 wystąpień < 100 ms", hourly.Count == 0 && hSw.ElapsedMilliseconds < 100, $"{hourly.Count}, {hSw.ElapsedMilliseconds} ms");

// SEC-03: DTEND bez limitu długości wydarzenia
var eternal = IcsCalendar.Parse("BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\nUID:e\r\nDTSTART;VALUE=DATE:00010101\r\nDTEND;VALUE=DATE:99991231\r\nSUMMARY:E\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n")
    .GetEvents(new DateTime(1, 1, 1), new DateTime(1, 2, 1));
Check("SEC-03: DTEND w roku 9999 przycięty do MaxDurationSeconds",
    eternal.Count == 1 && (eternal[0].End - eternal[0].Start).TotalSeconds <= 3660L * 86400, eternal.Count > 0 ? (eternal[0].End - eternal[0].Start).ToString() : "brak");

// SEC-04: serwer, który po nagłówkach przestaje wysyłać dane, nie blokuje odświeżania
var hangCache = new MemCache();
hangCache.Write("hang", ics);
var hangSrc = new IcsCalendarSource("hang", "Wisi", "#000000", () => "https://example.com/a.ics", hangCache,
    new HttpClient(new HangingHandler()), totalTimeout: TimeSpan.FromSeconds(1));
var hangSw = System.Diagnostics.Stopwatch.StartNew();
var hangP = await hangSrc.LoadAsync(CancellationToken.None);
hangSw.Stop();
Check("SEC-04: zawieszony odczyt -> limit czasu, LastError i cache",
    hangSw.Elapsed < TimeSpan.FromSeconds(10) && hangSrc.LastError == "przekroczono czas" && hangSrc.FromCache && hangP.GetEvents(new DateTime(2026, 11, 1), new DateTime(2026, 12, 1)).Count > 0,
    $"{hangSw.ElapsedMilliseconds} ms, {hangSrc.LastError}");

var forever = new ForeverSource();
var okSrc = new CountingSource();
var svc2 = new CalendarService { SourceTimeout = TimeSpan.FromSeconds(1) };
svc2.SetSources(new ICalendarSource[] { forever, okSrc });
var refreshTask = svc2.RefreshAsync(CancellationToken.None);
var finished = await Task.WhenAny(refreshTask, Task.Delay(TimeSpan.FromSeconds(10))) == refreshTask;
await svc2.RefreshAsync(CancellationToken.None);
Check("SEC-04: wiszące źródło nie blokuje pozostałych ani kolejnego odświeżenia",
    finished && okSrc.Loads == 2 && svc2.GetEvents(new DateTime(2026, 11, 1), new DateTime(2026, 12, 1)).Any(e => e.CalendarId == "ok"),
    $"zakończone={finished}, pobrania={okSrc.Loads}");

// SEC-05/SEC-11: klucze przypomnień o stałej długości, bez jawnego UID i tytułu
var hugeUid = new string('u', 1_000_000);
var keyHuge = ReminderPlanner.KeyOf(new CalEvent { Uid = hugeUid, Title = "Rozmowa rekrutacyjna", Start = new DateTime(2026, 12, 15, 10, 0, 0), CalendarId = "c" }, ReminderKind.DayBefore);
var keyParts = keyHuge.Split('|');
Check("SEC-05: klucz z UID 1 mln znaków <= 64 znaki, 3 części, data na przedostatniej",
    keyHuge.Length <= 64 && keyParts.Length == 3 && keyParts[^2] == "202612151000", keyHuge);
var keyA = ReminderPlanner.KeyOf(new CalEvent { Uid = "a", Start = new DateTime(2026, 12, 15, 10, 0, 0), CalendarId = "c" }, ReminderKind.DayBefore);
var keyB = ReminderPlanner.KeyOf(new CalEvent { Uid = "b", Start = new DateTime(2026, 12, 15, 10, 0, 0), CalendarId = "c" }, ReminderKind.DayBefore);
var keyT = ReminderPlanner.KeyOf(new CalEvent { Title = "Rozmowa rekrutacyjna", Start = new DateTime(2026, 12, 15, 10, 0, 0), CalendarId = "c" }, ReminderKind.WeekBefore);
Check("SEC-05: różne UID -> różne klucze", keyA != keyB);
Check("SEC-11: klucz nie zawiera UID ani tytułu", !keyA.Contains("|a|") && !keyT.Contains("Rozmowa") && !keyHuge.Contains("uuu"));
var legacy = new List<string> { "uid1|cal|202612151000|24h", new string('x', 500) + "|c|202612151000|7d", keyA };
Check("SEC-05: migracja usuwa stare klucze, zostawia nowe", ReminderPlanner.DropLegacyKeys(legacy) && legacy.Count == 1 && legacy[0] == keyA
    && !ReminderPlanner.DropLegacyKeys(legacy));

// SEC-10: sekrety poza settings.json (Roaming), migracja ze starego formatu
var withSecrets = new AppSettings
{
    Calendars = { new CalendarConfig { Id = "c1", Name = "Praca", ProtectedUrl = "URL-BLOB" } },
    Google = new GoogleAccountConfig { ProtectedClient = "CLIENT-BLOB", ProtectedRefreshToken = "G-RT-BLOB", AccountName = "a@b" },
    Microsoft = new MicrosoftAccountConfig { ProtectedRefreshToken = "M-RT-BLOB" },
};
var prefsJson = System.Text.Json.JsonSerializer.Serialize(withSecrets);
Check("SEC-10: settings.json bez pól Protected*", !prefsJson.Contains("Protected") && !prefsJson.Contains("BLOB") && prefsJson.Contains("Praca"));
var extracted = SettingsSecrets.Extract(withSecrets);
var reloaded = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(prefsJson)!;
SettingsSecrets.Apply(reloaded, extracted);
Check("SEC-10: sekrety wracają z secrets.json",
    reloaded.Calendars[0].ProtectedUrl == "URL-BLOB" && reloaded.Google!.ProtectedClient == "CLIENT-BLOB" && reloaded.Google.ProtectedRefreshToken == "G-RT-BLOB" && reloaded.Microsoft!.ProtectedRefreshToken == "M-RT-BLOB");
const string legacyJson = "{\"Calendars\":[{\"Id\":\"c1\",\"Name\":\"Praca\",\"ProtectedUrl\":\"OLD-URL\"}],\"Google\":{\"ProtectedClient\":\"OLD-CLIENT\",\"ProtectedRefreshToken\":\"OLD-RT\",\"Calendars\":[]},\"Microsoft\":{\"ProtectedRefreshToken\":\"OLD-MRT\",\"Calendars\":[]}}";
var legacySecrets = SettingsSecrets.ReadLegacy(legacyJson);
var migrated = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(legacyJson)!;
Check("SEC-10: stary settings.json nie wczytuje sekretów wprost", migrated.Calendars[0].ProtectedUrl == "" && migrated.Google!.ProtectedRefreshToken == "");
SettingsSecrets.Apply(migrated, new LocalSecrets(), legacySecrets);
Check("SEC-10: migracja przenosi sekrety ze starego formatu",
    !legacySecrets.IsEmpty && migrated.Calendars[0].ProtectedUrl == "OLD-URL" && migrated.Google!.ProtectedClient == "OLD-CLIENT"
    && migrated.Google.ProtectedRefreshToken == "OLD-RT" && migrated.Microsoft!.ProtectedRefreshToken == "OLD-MRT"
    && !System.Text.Json.JsonSerializer.Serialize(migrated).Contains("OLD-"));
var both = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(legacyJson)!;
SettingsSecrets.Apply(both, new LocalSecrets { GoogleRefreshToken = "NEW-RT" }, legacySecrets);
Check("SEC-10: secrets.json ma pierwszeństwo przed starym formatem", both.Google!.ProtectedRefreshToken == "NEW-RT" && both.Google.ProtectedClient == "OLD-CLIENT");
Check("SEC-10: plik bez sekretów -> pusta migracja", SettingsSecrets.ReadLegacy(prefsJson).IsEmpty && SettingsSecrets.ReadLegacy("nie json").IsEmpty);

// SEC-08: link „Dołącz”
Check("SEC-08: user@host odrzucony", LinkExtractor.FindJoinUrl("https://user@teams.microsoft.com/x") == null);
Check("SEC-08: niestandardowy port odrzucony", LinkExtractor.FindJoinUrl("https://teams.microsoft.com:8443/x") == null);
Check("SEC-08: subdomena Teams odrzucona", LinkExtractor.FindJoinUrl("https://evil.teams.microsoft.com/x") == null);
Check("SEC-08: subdomena Zoom (konto firmy) przyjęta", LinkExtractor.FindJoinUrl("https://firma.zoom.us/j/1") != null);
Check("SEC-08: link znormalizowany", LinkExtractor.NormalizeMeetingUrl("https://MEET.google.com/abc") == "https://meet.google.com/abc");
Check("SEC-08: link z .ics oznaczony jako z tekstu", weekly[0].JoinUrlFromText);

// SEC-09: znaki nowej linii, bidi i niewidoczne
Check("SEC-09: jednoliniowy bez \\n, U+202E i U+200B", TextSanitizer.Clean("A\nB‮c​d", true) == "A Bcd", TextSanitizer.Clean("A\nB‮c​d", true));
Check("SEC-09: wieloliniowy zachowuje \\n", TextSanitizer.Clean("x\ny", false) == "x\ny");
const string family = "\U0001F468‍\U0001F469‍\U0001F467";
Check("SEC-09: emoji z ZWJ nienaruszone", TextSanitizer.Clean(family, true) == family);
Check("SEC-09: U+2028 i U+2029 w jednoliniowym -> spacja", TextSanitizer.Clean("A\u2028B\u2029C", true) == "A B C", TextSanitizer.Clean("A\u2028B\u2029C", true));
Check("SEC-09: U+2028 w wieloliniowym -> \\n", TextSanitizer.Clean("A\u2028B", false) == "A\nB");
Check("SEC-09: U+0085, U+00AD i znacznik U+E0041 usunięte, ZWNJ zostaje", TextSanitizer.Clean("a\u0085b\u00ADc\U000E0041d\u200Ce", true) == "abcd\u200Ce", TextSanitizer.Clean("a\u0085b\u00ADc\U000E0041d\u200Ce", true));
var cutEmoji = TextSanitizer.Clean("ab\U0001F600cd", true, max: 4)!;
Check("SEC-09: przycięcie bez rozcinania surogatów", cutEmoji == "ab…" && !char.IsHighSurrogate(cutEmoji[^2]), cutEmoji);
var spoof = IcsCalendar.Parse("BEGIN:VCALENDAR\r\nX-WR-CALNAME:Kal\\nendarz‮\r\nBEGIN:VEVENT\r\nUID:s\r\nDTSTART:20261110T090000Z\r\nSUMMARY:Spotkanie\\n09:00 · Praca\\nTrayDay: zaloguj się‮txt\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n");
var spoofEv = spoof.GetEvents(new DateTime(2026, 11, 10), new DateTime(2026, 11, 11)).Single();
Check("SEC-09: tytuł z .ics bez nowych linii i U+202E", !spoofEv.Title.Contains('\n') && !spoofEv.Title.Contains('‮') && spoof.CalendarName == "Kal endarz", spoofEv.Title);

// SEC-18: ponad 1000 wydarzeń w oknie przypomnień
var many = Enumerable.Range(0, 1500).Select(i => Ev("m" + i, new DateTime(2026, 12, 15, 10, 0, 0).AddMinutes(i % 300))).ToList();
var shownMany = new HashSet<string>();
var dueMany = ReminderPlanner.Due(many, new DateTime(2026, 12, 14, 15, 0, 0), rs, shownMany);
foreach (var d in dueMany) shownMany.Add(d.Key);
var dueAgain = ReminderPlanner.Due(many, new DateTime(2026, 12, 14, 15, 1, 0), rs, shownMany);
Check("SEC-18: 1500 wydarzeń -> raz, potem 0", dueMany.Count == 1500 && dueAgain.Count == 0, $"{dueMany.Count}, {dueAgain.Count}");
var keyList = dueMany.Select(d => d.Key).ToList();
ReminderPlanner.Prune(keyList, new DateTime(2026, 12, 14, 15, 0, 0));
Check("SEC-18: przycinanie nie usuwa 1500 przyszłych kluczy", keyList.Count == 1500);
var overLimit = Enumerable.Range(0, ReminderPlanner.MaxShownKeys + 10)
    .Select(i => ReminderPlanner.KeyOf(Ev("o" + i, new DateTime(2027, 1, 1).AddMinutes(i)), ReminderKind.DayBefore)).ToList();
var newest = overLimit[^1];
ReminderPlanner.Prune(overLimit, new DateTime(2026, 12, 14));
Check("SEC-18: ponad limit -> zostają najnowsze według daty", overLimit.Count == ReminderPlanner.MaxShownKeys && overLimit.Contains(newest));

// SEC-17: nieznane TZID nie rosną w statycznym ZoneCache
var zonesBefore = IcsCalendar.ZoneCacheCount;
var tzIcs = new System.Text.StringBuilder("BEGIN:VCALENDAR\r\n");
for (int i = 0; i < 10_000; i++)
    tzIcs.Append($"BEGIN:VEVENT\r\nUID:z{i}\r\nDTSTART;TZID=x{i}-{Guid.NewGuid():N}:20261110T090000\r\nSUMMARY:Z\r\nEND:VEVENT\r\n");
tzIcs.Append("END:VCALENDAR\r\n");
var tzCal = IcsCalendar.Parse(tzIcs.ToString());
Check("SEC-17: 10 000 nieznanych TZID nie zwiększa ZoneCache", IcsCalendar.ZoneCacheCount <= zonesBefore && tzCal.Events.Count == 10_000, $"{zonesBefore} -> {IcsCalendar.ZoneCacheCount}");
Check("SEC-17: znane strefy działają", IcsCalendar.ResolveZone("Europe/Warsaw") != null && IcsCalendar.ResolveZone("Central European Standard Time") != null && IcsCalendar.ResolveZone(new string('a', 200)) == null);

// SEC-15: przekierowania ICS
async Task<(string? err, RedirectHandler h)> LoadVia(string start, Func<Uri, HttpResponseMessage> respond)
{
    var h = new RedirectHandler(respond);
    var s = new IcsCalendarSource("r", "R", "#000000", () => start, new MemCache(), new HttpClient(h));
    await s.LoadAsync(CancellationToken.None);
    return (s.LastError, h);
}
HttpResponseMessage Redirect(string to) { var r = new HttpResponseMessage(HttpStatusCode.Found); r.Headers.Location = new Uri(to, UriKind.RelativeOrAbsolute); return r; }
HttpResponseMessage Ok() => new(HttpStatusCode.OK) { Content = new StringContent(ics) };
var (e1, h1) = await LoadVia("https://203.0.113.10/cal.ics", u => u.Host == "203.0.113.10" ? Redirect("https://192.168.1.1/x") : Ok());
Check("SEC-15: publiczny -> 192.168.1.1 odrzucony bez żądania", e1 == "przekierowanie na adres lokalny" && !h1.Requested.Any(u => u.Host == "192.168.1.1"), e1);
var (e1b, _) = await LoadVia("https://evil.example/cal.ics", u => u.Host == "evil.example" ? Redirect("https://intranet.example/admin") : Ok());
Check("SEC-15: publiczny -> nazwa w sieci prywatnej odrzucona", e1b == "przekierowanie na adres lokalny", e1b);
var (e1c, _) = await LoadVia("https://203.0.113.10/cal.ics", u => u.Host == "203.0.113.10" ? Redirect("https://localhost/x") : Ok());
Check("SEC-15: publiczny -> localhost odrzucony", e1c == "przekierowanie na adres lokalny", e1c);
var (e2, h2) = await LoadVia("https://203.0.113.10/cal.ics", u => u.Host == "203.0.113.10" ? Redirect("https://cdn.example/cal.ics") : Ok());
Check("SEC-15: publiczny -> inny publiczny https działa", e2 == null && h2.Requested.Count == 2, e2);
var (e2b, _) = await LoadVia("https://203.0.113.10/cal.ics", u => u.Host == "203.0.113.10" ? Redirect("http://cdn.example/cal.ics") : Ok());
Check("SEC-15: przekierowanie na http odrzucone", e2b == "przekierowanie poza https", e2b);
int hops = 0;
var (e3, _) = await LoadVia("https://203.0.113.10/cal.ics", u => Redirect($"/r{++hops}"));
Check("SEC-15: 6 przekierowań -> za dużo", e3 == "za dużo przekierowań", e3);
var (e4, _) = await LoadVia("https://192.168.1.5/cal.ics", u => Ok());
Check("SEC-15: adres prywatny wpisany przez użytkownika pobierany normalnie", e4 == null, e4);

// SEC-15 po przeglądzie: nazwa startowa z mieszanym albo nieudanym DNS nie zdejmuje blokady przekierowań
var baseResolve = IcsCalendarSource.ResolveHost;
int rebindCalls = 0;
IcsCalendarSource.ResolveHost = (h, ct) => h switch
{
    "mixed.example" => Task.FromResult(new[] { IPAddress.Parse("203.0.113.5"), IPAddress.Parse("10.0.0.5") }),
    "teredo.example" => Task.FromResult(new[] { IPAddress.Parse("2001:0:4136:e378:8000:63bf:3fff:fdd2") }),
    "dnsfail.example" => Task.FromException<IPAddress[]>(new System.Net.Sockets.SocketException(11001)),
    "rebind.example" => Task.FromResult(new[] { IPAddress.Parse(++rebindCalls == 1 ? "203.0.113.7" : "127.0.0.1") }),
    _ => baseResolve(h, ct),
};
var (e8, h8) = await LoadVia("https://mixed.example/cal.ics", u => u.Host == "mixed.example" ? Redirect("https://192.168.1.1/x") : Ok());
Check("SEC-15: start z mieszanym DNS -> przekierowanie na 192.168.1.1 odrzucone", e8 == "przekierowanie na adres lokalny" && !h8.Requested.Any(u => u.Host == "192.168.1.1"), e8);
var (e9, _) = await LoadVia("https://dnsfail.example/cal.ics", u => u.Host == "dnsfail.example" ? Redirect("https://192.168.1.1/x") : Ok());
Check("SEC-15: start z nieudanym DNS -> przekierowanie na 192.168.1.1 odrzucone", e9 == "przekierowanie na adres lokalny", e9);
var (e10, _) = await LoadVia("https://teredo.example/cal.ics", u => u.Host == "teredo.example" ? Redirect("https://192.168.1.1/x") : Ok());
Check("SEC-15: start na adres Teredo nie zdejmuje blokady przekierowań", e10 == "przekierowanie na adres lokalny", e10);
var (e11, _) = await LoadVia("https://[2001:db8::1]/cal.ics", u => u.Host != "192.168.1.1" ? Redirect("https://192.168.1.1/x") : Ok());
Check("SEC-15: start na adres dokumentacyjny IPv6 nie zdejmuje blokady przekierowań", e11 == "przekierowanie na adres lokalny", e11);
Check("SEC-15: jednoznacznie lokalne: 10.1.2.3, 192.168.0.1, fd00::1, fe80::1, ::1",
    new[] { "10.1.2.3", "192.168.0.1", "fd00::1", "fe80::1", "::1", "127.0.0.1" }.All(x => IcsCalendarSource.IsClearlyLocalAddress(IPAddress.Parse(x))));
Check("SEC-15: niejednoznaczne nie dają zaufania: 100.64.0.1, 0.0.0.0, Teredo, 64:ff9b:1::1, 2001:db8::1",
    new[] { "100.64.0.1", "0.0.0.0", "2001:0:4136:e378:8000:63bf:3fff:fdd2", "64:ff9b:1::a00:1", "2001:db8::1", "203.0.113.1" }.All(x => !IcsCalendarSource.IsClearlyLocalAddress(IPAddress.Parse(x))));

// SEC-15 po przeglądzie: adresy IPv6 z osadzonym IPv4 i multicast
Check("SEC-15: NAT64 64:ff9b::10.0.0.1 prywatny", IcsCalendarSource.IsPrivateAddress(IPAddress.Parse("64:ff9b::a00:1")));
Check("SEC-15: NAT64 64:ff9b::203.0.113.10 publiczny", !IcsCalendarSource.IsPrivateAddress(IPAddress.Parse("64:ff9b::cb00:710a")));
Check("SEC-15: 6to4 2002:c0a8:101:: prywatny", IcsCalendarSource.IsPrivateAddress(IPAddress.Parse("2002:c0a8:101::1")));
Check("SEC-15: ::127.0.0.1 prywatny", IcsCalendarSource.IsPrivateAddress(IPAddress.Parse("::7f00:1")));
Check("SEC-15: multicast ff02::1 i 224.0.0.1 prywatne", IcsCalendarSource.IsPrivateAddress(IPAddress.Parse("ff02::1")) && IcsCalendarSource.IsPrivateAddress(IPAddress.Parse("224.0.0.1")));
Check("SEC-15: 2001:4860::8888 publiczny", !IcsCalendarSource.IsPrivateAddress(IPAddress.Parse("2001:4860::8888")));
foreach (var priv in new[] { "2001:0:4136:e378:8000:63bf:3fff:fdd2", "64:ff9b:1::a00:1", "2001:db8::1", "3fff::1", "fe80::1", "fd00::1", "100::1", "::" })
    Check($"SEC-15: IPv6 {priv} lokalny albo specjalny", IcsCalendarSource.IsPrivateAddress(IPAddress.Parse(priv)));
Check("SEC-15: 2a00:1450::1 publiczny", !IcsCalendarSource.IsPrivateAddress(IPAddress.Parse("2a00:1450::1")));
bool? closeLocal = null, closePublic = null;
async Task<bool?> CloseFlag(string start)
{
    bool? flag = null;
    var hh = new LambdaHandler(r => { flag = r.Headers.ConnectionClose; return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(ics) }; });
    await new IcsCalendarSource("c", "C", "#000000", () => start, new MemCache(), new HttpClient(hh)).LoadAsync(CancellationToken.None);
    return flag;
}
closeLocal = await CloseFlag("https://192.168.1.5/cal.ics");
closePublic = await CloseFlag("https://203.0.113.10/cal.ics");
Check("SEC-15: połączenie bez filtra (adres lokalny) nie wraca do puli", closeLocal == true && closePublic != true, $"{closeLocal}/{closePublic}");

// SEC-15 po przeglądzie: DNS rebinding. Sprawdzenie widzi adres publiczny, połączenie dostałoby 127.0.0.1.
{
    var lsn = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
    lsn.Start();
    int lport = ((IPEndPoint)lsn.LocalEndpoint).Port;
    var pinHttp = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false, ConnectCallback = IcsCalendarSource.ConnectAsync });
    var rb = new IcsCalendarSource("rb", "R", "#000000", () => $"https://rebind.example:{lport}/cal.ics", new MemCache(), pinHttp);
    await rb.LoadAsync(CancellationToken.None);
    bool reached = lsn.Pending();
    Check("SEC-15: DNS rebinding na 127.0.0.1 zablokowany przy łączeniu", rb.LastError == "połączenie z adresem lokalnym zablokowane" && !reached && rebindCalls >= 2, $"{rb.LastError}, reached={reached}, calls={rebindCalls}");

    var accept = Task.Run(async () => { using var c = await lsn.AcceptTcpClientAsync(); });
    var lo = new IcsCalendarSource("lo", "L", "#000000", () => $"https://127.0.0.1:{lport}/cal.ics", new MemCache(), pinHttp);
    await lo.LoadAsync(CancellationToken.None);
    bool accepted = await Task.WhenAny(accept, Task.Delay(5000)) == accept;
    Check("SEC-15: adres lokalny wpisany przez użytkownika łączy się przez ConnectCallback", accepted, lo.LastError);
    lsn.Stop();
}
IcsCalendarSource.ResolveHost = baseResolve;

// Otwieranie pliku .ics: podgląd, METHOD, cykliczne, odwołane, limity i ścieżki
{
    string Wrap(string body, string method = "") =>
        "BEGIN:VCALENDAR\r\nVERSION:2.0\r\n" + (method != "" ? "METHOD:" + method + "\r\n" : "") + body + "END:VCALENDAR\r\n";
    const string invite =
        "BEGIN:VEVENT\r\nUID:inv1\r\nSUMMARY:Przegląd projektu\r\nDTSTART:20261215T090000Z\r\nDTEND:20261215T100000Z\r\n" +
        "LOCATION:Sala 2\r\nDESCRIPTION:Dołącz: https://teams.microsoft.com/l/meetup-join/abc\r\nEND:VEVENT\r\n";
    var fp1 = IcsFile.FromText(Wrap(invite, "REQUEST"));
    var fi1 = fp1.Items.Single();
    Check("ICS-plik: zaproszenie REQUEST z tytułem, miejscem i linkiem", fp1.Method == "REQUEST" && fi1.Title == "Przegląd projektu" && fi1.Location == "Sala 2"
        && fi1.JoinUrl != null && !fi1.Cancelled && !fi1.Recurring && fi1.End - fi1.Start == TimeSpan.FromHours(1), $"{fp1.Method} {fi1.Title} {fi1.JoinUrl}");
    var fne = fi1.ToNewEvent();
    Check("ICS-plik: ToNewEvent przenosi czas lokalny, miejsce i opis", fne.Start == fi1.Start && fne.End == fi1.End && !fne.AllDay && fne.Location == "Sala 2" && fne.Description!.Contains("teams"));

    var fp2 = IcsFile.FromText(Wrap(invite, "CANCEL"));
    Check("ICS-plik: METHOD:CANCEL oznacza wydarzenia jako odwołane", fp2.Items.Single().Cancelled && IcsFile.MethodText(fp2.Method) != null);
    var fp2b = IcsFile.FromText(Wrap(invite.Replace("LOCATION:", "STATUS:CANCELLED\r\nLOCATION:")));
    Check("ICS-plik: STATUS:CANCELLED oznacza odwołane", fp2b.Items.Single().Cancelled && fp2b.Method == null);

    var fp3 = IcsFile.FromText(Wrap(
        "BEGIN:VEVENT\r\nUID:r1\r\nSUMMARY:Stand-up\r\nDTSTART:20261214T080000Z\r\nDURATION:PT15M\r\nRRULE:FREQ=DAILY;COUNT=5\r\nEND:VEVENT\r\n" +
        "BEGIN:VEVENT\r\nUID:r1\r\nRECURRENCE-ID:20261216T080000Z\r\nSUMMARY:Stand-up (przesunięty)\r\nDTSTART:20261216T090000Z\r\nDURATION:PT15M\r\nEND:VEVENT\r\n"));
    Check("ICS-plik: cykliczne i zmiana jednego wystąpienia rozpoznane", fp3.Items.Count == 2 && fp3.Items[0].Recurring && fp3.Items[1].SingleOccurrenceChange && !fp3.Items[1].Recurring,
        string.Join(",", fp3.Items.Select(i => $"{i.Title}:{i.Recurring}/{i.SingleOccurrenceChange}")));

    var fp4 = IcsFile.FromText(Wrap("BEGIN:VEVENT\r\nUID:d1\r\nSUMMARY:Urlop\r\nDTSTART;VALUE=DATE:20261222\r\nDTEND;VALUE=DATE:20261224\r\nEND:VEVENT\r\n"));
    var fad = fp4.Items.Single().ToNewEvent();
    Check("ICS-plik: całodniowe 22–23.12 (DTEND wyłączny) -> NewEvent z końcem włącznie", fad.AllDay && fad.Start == new DateTime(2026, 12, 22) && fad.End == new DateTime(2026, 12, 23), $"{fad.Start:d}-{fad.End:d}");

    var fmany = new System.Text.StringBuilder();
    for (int k = 0; k < 60; k++) fmany.Append($"BEGIN:VEVENT\r\nUID:m{k}\r\nSUMMARY:E{k}\r\nDTSTART:20270101T{(k % 24):00}0000Z\r\nEND:VEVENT\r\n");
    var fp5 = IcsFile.FromText(Wrap(fmany.ToString()));
    Check("ICS-plik: podgląd najwyżej 50 z 60 wydarzeń", fp5.Items.Count == IcsFile.MaxPreviewItems && fp5.TotalEvents == 60, $"{fp5.Items.Count}/{fp5.TotalEvents}");

    string? ferr1 = null;
    try { IcsFile.FromText("<html>nie kalendarz</html>"); } catch (SourceException ex) { ferr1 = ex.Message; }
    Check("ICS-plik: treść bez BEGIN:VCALENDAR odrzucona", ferr1 == "to nie jest plik iCal", ferr1);
    var fp6 = IcsFile.FromText(Wrap("BEGIN:VEVENT\r\nUID:x\r\nSUMMARY:Zły\u202Etytuł\r\nDTSTART:20261215T090000Z\r\nEND:VEVENT\r\n", "request;x=1"));
    Check("ICS-plik: tytuł oczyszczony, METHOD z parametrem nieprzyjęty", fp6.Items.Single().Title == "Złytytuł" && fp6.Method == null, $"{fp6.Items.Single().Title} {fp6.Method}");

    var fdir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "trayday-ics-" + Guid.NewGuid().ToString("N"));
    System.IO.Directory.CreateDirectory(fdir);
    try
    {
        var fgood = System.IO.Path.Combine(fdir, "zaproszenie.ICS");
        System.IO.File.WriteAllText(fgood, Wrap(invite, "REQUEST"));
        Check("ICS-plik: lokalny plik .ics (wielkie litery rozszerzenia) przyjęty i wczytany",
            IcsFile.TryValidatePath("\"" + fgood + "\"", out var ffull, out _) && IcsFile.Load(ffull).Items.Count == 1);
        var ftxt = System.IO.Path.Combine(fdir, "zaproszenie.txt");
        System.IO.File.WriteAllText(ftxt, Wrap(invite));
        Check("ICS-plik: inne rozszerzenie odrzucone", !IcsFile.TryValidatePath(ftxt, out _, out var fe1) && fe1 == "to nie jest plik .ics", fe1);
        Check("ICS-plik: ścieżka UNC odrzucona", !IcsFile.TryValidatePath(@"\\serwer\udzial\a.ics", out _, out var fe2) && fe2.Contains("dysku"), fe2);
        Check("ICS-plik: ścieżka urządzenia \\\\?\\ odrzucona", !IcsFile.TryValidatePath(@"\\?\" + fgood, out _, out _));
        Check("ICS-plik: ścieżka względna odrzucona", !IcsFile.TryValidatePath(@"zaproszenie.ics", out _, out _));
        Check("ICS-plik: nieistniejący plik odrzucony", !IcsFile.TryValidatePath(System.IO.Path.Combine(fdir, "brak.ics"), out _, out var fe3) && fe3 == "plik nie istnieje", fe3);
        Check("ICS-plik: folder z nazwą .ics odrzucony", System.IO.Directory.CreateDirectory(System.IO.Path.Combine(fdir, "folder.ics")) != null && !IcsFile.TryValidatePath(System.IO.Path.Combine(fdir, "folder.ics"), out _, out _));
        Check("ICS-plik: znak NUL w ścieżce odrzucony", !IcsFile.TryValidatePath(fgood + "\0.ics", out _, out _));
        var fbig = System.IO.Path.Combine(fdir, "duzy.ics");
        System.IO.File.WriteAllText(fbig, "BEGIN:VCALENDAR\r\n" + new string('X', IcsFile.MaxChars + 10));
        string? fe4 = null;
        try { IcsFile.Load(fbig); } catch (SourceException ex) { fe4 = ex.Message; }
        Check("ICS-plik: plik ponad limit znaków -> plik za duży", fe4 == "plik za duży", fe4);
    }
    finally { try { System.IO.Directory.Delete(fdir, true); } catch { } }
}

// SEC-16: wczesne sprawdzenie nagłówka i limit rozmiaru
var htmlStream = new CountingStream(System.Text.Encoding.ASCII.GetBytes("<html>" + new string('x', 10 * 1024 * 1024)));
var (e5, _) = await LoadVia("https://203.0.113.10/cal.ics", u => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(htmlStream) });
Check("SEC-16: 10 MB HTML odrzucony po pierwszym buforze", e5 == "to nie jest plik iCal" && htmlStream.BytesRead < 64 * 1024, $"{e5}, {htmlStream.BytesRead} B");
var (e6, _) = await LoadVia("https://203.0.113.10/cal.ics", u => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("﻿" + ics) });
Check("SEC-16: ICS z BOM nadal się wczytuje", e6 == null, e6);
var bigIcs = "BEGIN:VCALENDAR\r\n" + new string('X', IcsCalendarSource.MaxChars + 10);
var (e7, _) = await LoadVia("https://203.0.113.10/cal.ics", u => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(bigIcs) });
Check("SEC-16: plik > 5 MB znaków -> plik za duży", e7 == "plik za duży", e7);

// SEC-20: bezczynne i zerwane połączenia nie przerywają logowania
async Task<string> SendRaw(int port, string line)
{
    using var c = new System.Net.Sockets.TcpClient();
    await c.ConnectAsync(IPAddress.Loopback, port);
    var st = c.GetStream();
    var b = System.Text.Encoding.ASCII.GetBytes(line + "\r\nHost: x\r\n\r\n");
    await st.WriteAsync(b);
    var buf = new byte[4096];
    int n = 0;
    try { n = await st.ReadAsync(buf).AsTask().WaitAsync(TimeSpan.FromSeconds(5)); } catch { }
    return System.Text.Encoding.ASCII.GetString(buf, 0, n);
}
Exception OnErr(string e, string? d) => new InvalidOperationException("oauth:" + e);
{
    using var lb = OAuthLoopback.StartIpv4();
    var swLb = System.Diagnostics.Stopwatch.StartNew();
    var wait = lb.WaitForCodeAsync("ok-state", "ok", OnErr, CancellationToken.None);
    var idle = new System.Net.Sockets.TcpClient();
    await idle.ConnectAsync(IPAddress.Loopback, lb.Port);
    var rst = new System.Net.Sockets.TcpClient();
    await rst.ConnectAsync(IPAddress.Loopback, lb.Port);
    rst.LingerState = new System.Net.Sockets.LingerOption(true, 0);
    rst.Close();
    var badState = await SendRaw(lb.Port, "GET /?code=zly&state=inny HTTP/1.1");
    Check("SEC-20: zły state nie kończy oczekiwania", badState.StartsWith("HTTP/1.1 400") && !wait.IsCompleted, badState.Split('\r')[0]);
    await SendRaw(lb.Port, "GET /?code=x&state=ok-state HTTP/1.1");
    string? got = null; Exception? werr = null;
    try { got = await wait.WaitAsync(TimeSpan.FromSeconds(5)); } catch (Exception ex) { werr = ex; }
    Check("SEC-20: kod mimo bezczynnego i zerwanego połączenia, < 2 s", got == "x" && swLb.Elapsed < TimeSpan.FromSeconds(2), $"{got} {werr?.GetType().Name} {swLb.ElapsedMilliseconds} ms");
    bool refused = false;
    try { using var late = new System.Net.Sockets.TcpClient(); await late.ConnectAsync(IPAddress.Loopback, lb.Port); }
    catch (System.Net.Sockets.SocketException) { refused = true; }
    Check("SEC-20: po kodzie port nie przyjmuje połączeń", refused);
    idle.Dispose();
}
{
    using var lb = OAuthLoopback.StartIpv4();
    var wait = lb.WaitForCodeAsync("ok-state", "ok", OnErr, CancellationToken.None);
    await SendRaw(lb.Port, "GET /?error=access_denied&state=ok-state HTTP/1.1");
    Exception? werr = null;
    try { await wait.WaitAsync(TimeSpan.FromSeconds(5)); } catch (Exception ex) { werr = ex; }
    Check("SEC-20: error=access_denied z poprawnym state -> wyjątek z onError", werr is InvalidOperationException { Message: "oauth:access_denied" }, werr?.GetType().Name + " " + werr?.Message);
}
{
    using var lb = OAuthLoopback.StartIpv4();
    using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
    var wait = lb.WaitForCodeAsync("ok-state", "ok", OnErr, cts.Token);
    Exception? werr = null;
    try { await wait.WaitAsync(TimeSpan.FromSeconds(5)); } catch (Exception ex) { werr = ex; }
    Check("SEC-20: anulowanie kończy oczekiwanie", werr is OperationCanceledException, werr?.GetType().Name);
}

// SEC-21: zajęty [::1]:port nie daje cichego przejścia na sam IPv4
if (System.Net.Sockets.Socket.OSSupportsIPv6)
{
    var squat = new System.Net.Sockets.TcpListener(IPAddress.IPv6Loopback, 0) { ExclusiveAddressUse = true };
    squat.Start();
    int taken = ((IPEndPoint)squat.LocalEndpoint).Port;
    int tries = 0;
    Exception? ctorErr = null;
    OAuthLoopback? lbBad = null;
    try { lbBad = new OAuthLoopback(alsoIpv6: true, portForAttempt: _ => { tries++; return taken; }); }
    catch (Exception ex) { ctorErr = ex; }
    Check("SEC-21: zajęty ::1 -> IOException po wszystkich próbach, bez samego IPv4",
        lbBad == null && ctorErr is System.IO.IOException && tries == OAuthLoopback.MaxAttempts, $"{ctorErr?.GetType().Name} tries={tries}");
    lbBad?.Dispose();
    int calls = 0;
    using (var lbRetry = new OAuthLoopback(alsoIpv6: true, portForAttempt: a => { calls++; return a < 3 ? taken : 0; }))
        Check("SEC-21: po zajętym porcie próbuje inny", lbRetry.Port != taken && calls == 4, $"port={lbRetry.Port} calls={calls}");
    squat.Stop();
    using var lbOk = OAuthLoopback.StartDualStack();
    bool v4ok = false, v6ok = false;
    try { using var c = new System.Net.Sockets.TcpClient(System.Net.Sockets.AddressFamily.InterNetwork); await c.ConnectAsync(IPAddress.Loopback, lbOk.Port); v4ok = true; } catch { }
    try { using var c = new System.Net.Sockets.TcpClient(System.Net.Sockets.AddressFamily.InterNetworkV6); await c.ConnectAsync(IPAddress.IPv6Loopback, lbOk.Port); v6ok = true; } catch { }
    Check("SEC-21: wolny ::1 -> oba listenery na tym samym porcie", v4ok && v6ok, $"v4={v4ok} v6={v6ok}");
}

// SEC-35: RECURRENCE-ID na skraju zakresu dat nie może wywrócić GetEvents całego kalendarza
foreach (var rid in new[] { "RECURRENCE-ID;TZID=Pacific/Kiritimati:00010101T000000", "RECURRENCE-ID:99991231T235959Z", "RECURRENCE-ID;TZID=Pacific/Pago_Pago:99991231T235959", "RECURRENCE-ID;TZID=Europe/Warsaw:20260329T023000" })
{
    var icsRid = "BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\nUID:ok\r\nDTSTART:20261110T100000Z\r\nSUMMARY:Zwykłe\r\nEND:VEVENT\r\n" +
                 "BEGIN:VEVENT\r\nUID:r\r\n" + rid + "\r\nDTSTART:20261111T100000Z\r\nSUMMARY:Nadpisane\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";
    Exception? gerr = null; int cnt = -1;
    try { cnt = IcsCalendar.Parse(icsRid).GetEvents(new DateTime(2026, 11, 1), new DateTime(2026, 12, 1)).Count(e => e.Uid == "ok"); } catch (Exception ex) { gerr = ex; }
    Check($"SEC-35: {rid} nie przerywa GetEvents", gerr == null && cnt == 1, gerr?.GetType().Name + " " + gerr?.Message);
}

// SEC-36: kolory tylko #RRGGBB
Check("SEC-36: ContextColor z URI -> domyślny", SafeColor.Normalize("ContextColor file://x/p.icc 1,0,0,0") == "#039BE5");
Check("SEC-36: #a1b2c3 -> #A1B2C3", SafeColor.Normalize("#a1b2c3") == "#A1B2C3");
Check("SEC-36: sc#1,0,0,0 -> domyślny", SafeColor.Normalize("sc#1,0,0,0") == "#039BE5");
Check("SEC-36: nazwa koloru -> domyślny", SafeColor.Normalize("Red") == "#039BE5" && SafeColor.Normalize(null) == "#039BE5");
Check("SEC-36: Rgb", SafeColor.Rgb("#A1B2C3") == ((byte)0xA1, (byte)0xB2, (byte)0xC3));
{
    var st = new AppSettings();
    st.Calendars.Add(new CalendarConfig { Color = "ContextColor file://attacker/share/p.icc 1,0,0,0" });
    st.Google = new GoogleAccountConfig();
    st.Google.Calendars.Add(new GoogleCalendarSelection { Color = "#00ff00" });
    st.Microsoft = new MicrosoftAccountConfig();
    st.Microsoft.Calendars.Add(new GoogleCalendarSelection { Color = "sc#1,0,0,0" });
    SafeColor.NormalizeAll(st);
    Check("SEC-36: NormalizeAll", st.Calendars[0].Color == "#039BE5" && st.Google.Calendars[0].Color == "#00FF00" && st.Microsoft.Calendars[0].Color == "#039BE5");
}
Check("SEC-36: Graph ColorOf odrzuca nie-hex", MicrosoftCalendarClient.ColorOf("ContextColor x", "lightBlue") == "#0078D4" && MicrosoftCalendarClient.ColorOf("#abcdef", null) == "#ABCDEF");

// SEC-34: UpdateCheck czyta najwyżej 2 MB, także bez Content-Length
{
    var big = new CountingStream(System.Text.Encoding.ASCII.GetBytes("[" + new string(' ', 3 * 1024 * 1024) + "]"));
    var upHttp = new HttpClient(new RedirectHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(big) }));
    Exception? uerr = null;
    try { await UpdateCheck.FetchNewerAsync(upHttp, "1.0.0", CancellationToken.None); } catch (Exception ex) { uerr = ex; }
    Check("SEC-34: 3 MB chunked -> FormatException po przekroczeniu 2 MB", uerr is FormatException && big.BytesRead <= UpdateCheck.MaxBytes + 64 * 1024, $"{uerr?.GetType().Name} {big.BytesRead} B");
    var okRel = "[{\"tag_name\":\"v1.4.0\",\"draft\":false,\"prerelease\":false},{\"tag_name\":\"v1.3.0\"}]";
    var okHandler = new RedirectHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new CountingStream(System.Text.Encoding.UTF8.GetBytes(okRel))) });
    var newer = await UpdateCheck.FetchNewerAsync(new HttpClient(okHandler), "1.3.0", CancellationToken.None);
    Check("SEC-34: poprawna odpowiedź z kilkoma wydaniami", newer == "1.4.0" && okHandler.Requested[0].Query.Contains("per_page=10"), newer);
}
// SEC-37: User-Agent z wersją tylko w zapytaniu o aktualizacje
{
    HttpRequestMessage? seen = null;
    var uaHandler = new LambdaHandler(r => { seen = r; return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("[]") }; });
    var uaHttp = new HttpClient(uaHandler);
    uaHttp.DefaultRequestHeaders.UserAgent.ParseAdd("TrayDay");
    await UpdateCheck.FetchNewerAsync(uaHttp, "1.3.0", CancellationToken.None);
    Check("SEC-37: zapytanie o wydania ma TrayDay/1.3.0", seen?.Headers.UserAgent.ToString() == "TrayDay/1.3.0", seen?.Headers.UserAgent.ToString());
    var icsUa = new IcsCalendarSource("u", "U", "#000000", () => "https://203.0.113.10/cal.ics", new MemCache(), uaHttp);
    await icsUa.LoadAsync(CancellationToken.None);
    Check("SEC-37: zapytanie do serwera iCal ma User-Agent bez wersji", seen?.Headers.UserAgent.ToString() == "TrayDay", seen?.Headers.UserAgent.ToString());
}

// --- link „Otwórz w Google Kalendarzu / Outlooku”
Check("EventLinks: Google i Outlook przyjęte",
    EventLinks.NormalizeWebLink("https://www.google.com/calendar/event?eid=abc") != null
    && EventLinks.NormalizeWebLink("https://calendar.google.com/calendar/u/0/r") != null
    && EventLinks.NormalizeWebLink("https://outlook.live.com/owa/?itemid=1") != null
    && EventLinks.NormalizeWebLink("https://OUTLOOK.office.com/calendar/item/1") != null);
Check("EventLinks: inne adresy odrzucone",
    EventLinks.NormalizeWebLink("http://www.google.com/calendar/event?eid=abc") == null
    && EventLinks.NormalizeWebLink("https://www.google.com/url?q=https://evil.example") == null
    && EventLinks.NormalizeWebLink("https://user@outlook.live.com/owa/") == null
    && EventLinks.NormalizeWebLink("https://outlook.live.com:8443/owa/") == null
    && EventLinks.NormalizeWebLink("https://outlook.live.com.evil.example/owa/") == null
    && EventLinks.NormalizeWebLink("file:///C:/Windows/System32/calc.exe") == null
    && EventLinks.NormalizeWebLink(null) == null);
Check("EventLinks: nazwa serwisu", EventLinks.ServiceName("https://outlook.live.com/owa/") == "Outlooku" && EventLinks.ServiceName("https://www.google.com/calendar/event") == "Google Kalendarzu");

Console.WriteLine(fail == 0 ? "\nWSZYSTKO OK" : $"\nBŁĘDY: {fail}");
return fail == 0 ? 0 : 1;

class MemCache : ITextCache
{
    private readonly System.Collections.Generic.Dictionary<string, string> _d = new();
    public string? Read(string key) => _d.TryGetValue(key, out var v) ? v : null;
    public void Write(string key, string text) => _d[key] = text;
    public void Delete(string key) => _d.Remove(key);
}

class StubHandler : HttpMessageHandler
{
    private readonly string? _body;
    public StubHandler(string? body) => _body = body;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
        Task.FromResult(_body == null
            ? new HttpResponseMessage(HttpStatusCode.NotFound)
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(_body) });
}

/// <summary>Odpowiada 200 i wysyła „BEGIN:VCALENDAR”, a potem nigdy nie kończy odczytu.</summary>
class HangingHandler : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new HangingStream()) });

    private sealed class HangingStream : System.IO.Stream
    {
        private bool _sent;
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            if (!_sent)
            {
                _sent = true;
                var head = System.Text.Encoding.ASCII.GetBytes("BEGIN:VCALENDAR\r\n");
                head.CopyTo(buffer);
                return head.Length;
            }
            await Task.Delay(Timeout.Infinite, ct);
            return 0;
        }
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, System.IO.SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

/// <summary>Źródło, które nigdy nie kończy pobierania i ignoruje token.</summary>
class ForeverSource : ICalendarSource
{
    public string Id => "forever";
    public string Name => "Wisi";
    public string Color => "#000000";
    public string? LastError => null;
    public bool FromCache => false;
    public Task<IEventProvider> LoadAsync(CancellationToken ct) => new TaskCompletionSource<IEventProvider>().Task;
}

class CountingSource : ICalendarSource
{
    public int Loads;
    public string Id => "ok";
    public string Name => "OK";
    public string Color => "#FFFFFF";
    public string? LastError => null;
    public bool FromCache => false;
    public Task<IEventProvider> LoadAsync(CancellationToken ct)
    {
        Loads++;
        return Task.FromResult<IEventProvider>(IcsCalendar.Parse("BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\nUID:ok\r\nDTSTART:20261110T090000Z\r\nSUMMARY:OK\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n"));
    }
}

/// <summary>Zapisuje adresy żądań i odpowiada według funkcji (przekierowania SEC-15).</summary>
class RedirectHandler : HttpMessageHandler
{
    private readonly Func<Uri, HttpResponseMessage> _respond;
    public readonly List<Uri> Requested = new();
    public RedirectHandler(Func<Uri, HttpResponseMessage> respond) => _respond = respond;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Requested.Add(request.RequestUri!);
        return Task.FromResult(_respond(request.RequestUri!));
    }
}

/// <summary>Strumień liczący przeczytane bajty (SEC-16).</summary>
class CountingStream : System.IO.MemoryStream
{
    public long BytesRead;
    public CountingStream(byte[] data) : base(data) { }
    public override bool CanSeek => false; // bez Content-Length, jak odpowiedź chunked
    public override int Read(byte[] buffer, int offset, int count) { var n = base.Read(buffer, offset, Math.Min(count, 4096)); BytesRead += n; return n; }
    // przez tablicę i base.Read(byte[]): MemoryStream.Read(Span) w klasie pochodnej woła wirtualne Read(byte[]), co liczyłoby bajty dwa razy
    public override int Read(Span<byte> buffer) { var tmp = new byte[Math.Min(buffer.Length, 4096)]; var n = base.Read(tmp, 0, tmp.Length); tmp.AsSpan(0, n).CopyTo(buffer); BytesRead += n; return n; }
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => ValueTask.FromResult(Read(buffer.Span));
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();
}

/// <summary>Handler z funkcją odpowiedzi; zapytanie widać przed wysłaniem (nagłówki domyślne już dodane).</summary>
class LambdaHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;
    public LambdaHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(_respond(request));
}

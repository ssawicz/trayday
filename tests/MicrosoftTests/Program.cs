using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using CalendarFlyout.Core;

// Uruchamiać w strefie Europe/Warsaw (CI przestawia na nią maszynę), tak jak pozostałe testy.

int fail = 0;
void Check(string name, bool ok, string? info = null)
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}{(info != null ? "  -> " + info : "")}");
    if (!ok) fail++;
}

const string ClientId = "11111111-2222-3333-4444-555555555555";
Check("identyfikator aplikacji: GUID", MicrosoftAuth.IsValidClientId(ClientId) && !MicrosoftAuth.IsValidClientId("123-abc.apps.googleusercontent.com") && !MicrosoftAuth.IsValidClientId(""));

// --- interaktywne logowanie: przeglądarka łączy się przez IPv6 (::1), jak Edge dla "localhost"
var stub = new MsStub();
var http = new HttpClient(stub);
string? authUrl = null;
var signIn = await MicrosoftAuth.AuthorizeInteractiveAsync(ClientId, http, url =>
{
    authUrl = url;
    _ = Task.Run(async () =>
    {
        var q = HttpUtility.ParseQueryString(new Uri(url).Query);
        var redirect = new Uri(q["redirect_uri"]!);
        await RawGet(IPAddress.IPv6Loopback, redirect.Port, "/favicon.ico");
        await RawGet(IPAddress.Loopback, redirect.Port, "/?code=EVIL&state=wrong");
        await RawGet(IPAddress.IPv6Loopback, redirect.Port, "/?code=GOODCODE&state=" + q["state"]);
    });
}, new CancellationTokenSource(10000).Token);
var aq = HttpUtility.ParseQueryString(new Uri(authUrl!).Query);
Check("auth url: endpoint common v2.0", authUrl!.StartsWith("https://login.microsoftonline.com/common/oauth2/v2.0/authorize?"));
Check("auth url: PKCE S256, zakresy tylko do odczytu", aq["code_challenge_method"] == "S256" && aq["code_challenge"]!.Length == 43 && aq["scope"] == MicrosoftAuth.Scopes && aq["scope"]!.Contains("Calendars.Read") && !aq["scope"]!.Contains("ReadWrite"));
Check("auth url: redirect na http://localhost:port", aq["redirect_uri"]!.StartsWith("http://localhost:") && aq["response_mode"] == "query" && aq["client_id"] == ClientId);
Check("logowanie: refresh token i nazwa konta z id_token", signIn.RefreshToken == "RT-1" && signIn.AccountName == "jan.kowalski@example.com", $"{signIn.RefreshToken} {signIn.AccountName}");
Check("wymiana kodu: dobry kod, code_verifier, bez sekretu", stub.LastTokenForm?["code"] == "GOODCODE" && stub.LastTokenForm?["code_verifier"]?.Length == 86
    && stub.LastTokenForm?["grant_type"] == "authorization_code" && !stub.LastTokenForm!.ContainsKey("client_secret"));

// --- organizacja wymaga zgody administratora: czytelny komunikat zamiast kodu AADSTS
string? consentMsg = null;
try
{
    await MicrosoftAuth.AuthorizeInteractiveAsync(ClientId, http, url =>
    {
        _ = Task.Run(async () =>
        {
            var q = HttpUtility.ParseQueryString(new Uri(url).Query);
            var port = new Uri(q["redirect_uri"]!).Port;
            await RawGet(IPAddress.Loopback, port, "/?error=access_denied&error_description=" + Uri.EscapeDataString("AADSTS65001: The user or administrator has not consented") + "&state=" + q["state"]);
        });
    }, new CancellationTokenSource(10000).Token);
}
catch (MicrosoftAuthException ex) { consentMsg = ex.Message; }
Check("zgoda administratora: komunikat", consentMsg?.Contains("zgody administratora") == true, consentMsg);

// --- odświeżanie: Microsoft wymienia refresh token, nowy musi zostać zapisany
string storedRefresh = "RT-1";
var rotated = new List<(string Old, string New)>();
var auth = new MicrosoftAuth(ClientId, http, () => storedRefresh, (o, r) => { rotated.Add((o, r)); storedRefresh = r; });
var api = new MicrosoftCalendarClient(auth, http);
var cals = await api.ListCalendarsAsync(CancellationToken.None);
Check("odświeżenie: nowy refresh token zapisany", storedRefresh == "RT-2", storedRefresh);
Check("lista kalendarzy: 2 strony, domyślny pierwszy", string.Join(",", cals.Select(c => c.Name)) == "Kalendarz,Praca,Urodziny", string.Join(",", cals.Select(c => c.Name)));
Check("kolory: hexColor albo paleta Outlooka", cals[0].Color == "#0078D4" && cals[1].Color == "#E3008C" && cals[2].Color == "#4CAF50", string.Join(",", cals.Select(c => c.Color)));
Check("nextLink spoza Graph ignorowany", !stub.FollowedForeignLink);

stub.ExpireTokenOnce = true; // pierwsze wywołanie -> 401: odświeżyć token i ponowić
var evs = await api.ListEventsAsync("AAMk=/x", new DateTime(2026, 11, 1), new DateTime(2026, 12, 1), CancellationToken.None);
Check("401 -> odświeżenie tokenu i ponowienie", stub.TokenRefreshes == 2, stub.TokenRefreshes.ToString());
Check("nagłówek Prefer: czasy w UTC", stub.LastPrefer == "outlook.timezone=\"UTC\"", stub.LastPrefer);
Check("okno czasu w UTC", stub.LastViewQuery?["startDateTime"] == "2026-10-31T23:00:00Z" && stub.LastViewQuery?["endDateTime"] == "2026-11-30T23:00:00Z", stub.LastViewQuery?["startDateTime"]);
Check("id kalendarza zakodowany w ścieżce", stub.LastViewPath == "/v1.0/me/calendars/AAMk%3D%2Fx/calendarView", stub.LastViewPath);
Check("wydarzenia: 3 (odwołane pominięte), druga strona pobrana", evs.Count == 3, string.Join(" | ", evs.Select(e => e.Title)));
var teams = evs.Single(e => e.Title == "Przegląd sprintu");
Check("UTC -> czas lokalny", teams.Start == new DateTime(2026, 11, 13, 12, 0, 0) && teams.End == new DateTime(2026, 11, 13, 13, 30, 0), $"{teams.Start} {teams.End}");
Check("link Teams z onlineMeeting", teams.JoinUrl?.StartsWith("https://teams.microsoft.com/l/meetup-join/") == true, teams.JoinUrl);
Check("miejsce z location.displayName", teams.Location == "Sala 2.14", teams.Location);
var allDay = evs.Single(e => e.AllDay);
Check("całodniowe: daty bez przesunięcia strefy", allDay.Start == new DateTime(2026, 11, 6) && allDay.End == new DateTime(2026, 11, 9), $"{allDay.Start} {allDay.End}");
var noTitle = evs.Single(e => e.Title == "(bez tytułu)");
Check("pusty tytuł", noTitle.JoinUrl == null);

// --- źródło + pamięć podręczna + odwołany dostęp
var cache = new MemCache();
var src = new MicrosoftCalendarSource("AAMk=/x", "Kalendarz", "#0078D4", api, cache);
var p = await src.LoadAsync(CancellationToken.None);
Check("źródło Microsoft", src.LastError == null && src.Id == "m:AAMk=/x" && p.GetEvents(new DateTime(2026, 11, 13), new DateTime(2026, 11, 14)).Count == 1);
var deadHttp = new HttpClient(new MsStub { RevokedRefresh = true });
var deadAuth = new MicrosoftAuth(ClientId, deadHttp, () => "RT-1", (_, _) => { });
var src2 = new MicrosoftCalendarSource("AAMk=/x", "Kalendarz", "#0078D4", new MicrosoftCalendarClient(deadAuth, deadHttp), cache);
var p2 = await src2.LoadAsync(CancellationToken.None);
Check("invalid_grant -> komunikat + dane z pamięci", src2.FromCache && src2.LastError!.Contains("połącz konto ponownie") && p2.GetEvents(new DateTime(2026, 11, 1), new DateTime(2026, 12, 1)).Count == 3, src2.LastError);

Check("id_token: zły format -> brak nazwy", MicrosoftAuth.AccountNameFromIdToken("abc") == null && MicrosoftAuth.AccountNameFromIdToken("a.!!!.c") == null);

// --- SEC-06: callback rotacji dostaje parę (stary, nowy); zapis tylko z bieżącej generacji konta
Check("SEC-06: callback rotacji z parą (stary, nowy)",
    rotated.Count >= 1 && rotated[0] == ("RT-1", "RT-2") && rotated.Zip(rotated.Skip(1)).All(p => p.Second.Old == p.First.New), string.Join(",", rotated));
var gen = new AccountGeneration();
string stored = "RT-1";
int g0 = gen.Current;
gen.Change(() => stored = ""); // „Rozłącz”
Check("SEC-06: po rozłączeniu stara generacja nie zapisuje tokenu",
    !gen.TryRotate(g0, () => stored, "RT-1", () => stored = "RT-2") && stored == "");
gen.Change(() => stored = "RT-B1"); // zalogowanie innym kontem
int g1 = gen.Current;
Check("SEC-06: token starego konta nie nadpisuje nowego",
    !gen.TryRotate(g0, () => stored, "RT-1", () => stored = "RT-A2") && stored == "RT-B1");
Check("SEC-06: bieżąca generacja i zgodny stary token -> zapis",
    gen.TryRotate(g1, () => stored, "RT-B1", () => stored = "RT-B2") && stored == "RT-B2");
Check("SEC-06: bieżąca generacja, ale zapisany token już inny -> bez zapisu",
    !gen.TryRotate(g1, () => stored, "RT-B1", () => stored = "RT-X") && stored == "RT-B2");

// --- SEC-08: link z onlineMeeting ma pierwszeństwo przed linkiem z tekstu organizatora
using (var doc = System.Text.Json.JsonDocument.Parse("{\"id\":\"x\",\"subject\":\"S\",\"start\":{\"dateTime\":\"2026-11-13T11:00:00.0000000\"},\"end\":{\"dateTime\":\"2026-11-13T12:00:00.0000000\"}," +
    "\"onlineMeeting\":{\"joinUrl\":\"https://teams.microsoft.com/l/meetup-join/ok\"},\"location\":{\"displayName\":\"https://firma.zoom.us/j/evil\"},\"bodyPreview\":\"\"}"))
{
    var ev = MicrosoftCalendarClient.ParseEvent(doc.RootElement)!;
    Check("SEC-08: joinUrl z onlineMeeting, nie z location", ev.JoinUrl == "https://teams.microsoft.com/l/meetup-join/ok" && !ev.JoinUrlFromText, ev.JoinUrl);
}
using (var doc = System.Text.Json.JsonDocument.Parse("{\"id\":\"y\",\"subject\":\"S\",\"start\":{\"dateTime\":\"2026-11-13T11:00:00.0000000\"},\"end\":{\"dateTime\":\"2026-11-13T12:00:00.0000000\"}," +
    "\"location\":{\"displayName\":\"https://firma.zoom.us/j/1\"},\"bodyPreview\":\"\"}"))
{
    var ev = MicrosoftCalendarClient.ParseEvent(doc.RootElement)!;
    Check("SEC-08: link tylko w location -> oznaczony jako z tekstu", ev.JoinUrl == "https://firma.zoom.us/j/1" && ev.JoinUrlFromText, ev.JoinUrl);
}

// --- szczegóły: pełna treść, link do Outlooka, wystąpienie cyklicznego
Check("nagłówek Prefer: treść jako tekst", stub.LastPreferAll?.Contains("outlook.body-content-type=\"text\"") == true, stub.LastPreferAll);
using (var doc = System.Text.Json.JsonDocument.Parse("{\"id\":\"z\",\"subject\":\"S\",\"type\":\"occurrence\",\"start\":{\"dateTime\":\"2026-11-13T11:00:00.0000000\"},\"end\":{\"dateTime\":\"2026-11-13T12:00:00.0000000\"}," +
    "\"bodyPreview\":\"Krótki\",\"body\":{\"contentType\":\"text\",\"content\":\"Pełna treść\\r\\nKod: 123\\r\\n\"},\"webLink\":\"https://outlook.office365.com/owa/?itemid=AAMk%2F1&exvsurl=1\"}"))
{
    var ev = MicrosoftCalendarClient.ParseEvent(doc.RootElement)!;
    Check("szczegóły: pełna treść zamiast bodyPreview", ev.Description == "Pełna treść\nKod: 123", ev.Description);
    Check("szczegóły: webLink Outlooka i wystąpienie cyklicznego", ev.WebLink?.StartsWith("https://outlook.office365.com/owa/") == true && ev.Recurring, ev.WebLink);
}
using (var doc = System.Text.Json.JsonDocument.Parse("{\"id\":\"h\",\"subject\":\"S\",\"type\":\"singleInstance\",\"start\":{\"dateTime\":\"2026-11-13T11:00:00.0000000\"},\"end\":{\"dateTime\":\"2026-11-13T12:00:00.0000000\"}," +
    "\"bodyPreview\":\"Krótki\",\"body\":{\"contentType\":\"html\",\"content\":\"<p>Ala<br>ma</p>\"},\"webLink\":\"https://evil.example.com/owa/?itemid=1\"}"))
{
    var ev = MicrosoftCalendarClient.ParseEvent(doc.RootElement)!;
    Check("szczegóły: treść HTML bez znaczników, link spoza Outlooka odrzucony", ev.Description == "Ala\nma" && ev.WebLink == null && !ev.Recurring, ev.Description);
}
using (var doc = System.Text.Json.JsonDocument.Parse("{\"id\":\"l\",\"subject\":\"S\",\"start\":{\"dateTime\":\"2026-11-13T11:00:00.0000000\"},\"end\":{\"dateTime\":\"2026-11-13T12:00:00.0000000\"}," +
    "\"body\":{\"contentType\":\"text\",\"content\":\"" + new string('a', 9000) + "\"}}"))
{
    var ev = MicrosoftCalendarClient.ParseEvent(doc.RootElement)!;
    Check("szczegóły: długa treść przycięta", ev.Description!.Length <= MicrosoftCalendarClient.MaxDescription && !ev.DescriptionEditable, ev.Description.Length.ToString());
}

// --- SEC-13: źródło po zmianie generacji nie odtwarza pamięci podręcznej
var spy = new SpyCache();
var stale = new AccountGeneration();
var staleSrc = new MicrosoftCalendarSource("AAMk=/x", "Kalendarz", "#0078D4", api, spy, () => false);
await staleSrc.LoadAsync(CancellationToken.None);
Check("SEC-13: rozłączone konto -> brak zapisu cache, plik usunięty", spy.Writes == 0 && spy.Deletes == 1, $"zapisy={spy.Writes}, usunięcia={spy.Deletes}");
var liveSpy = new SpyCache();
await new MicrosoftCalendarSource("AAMk=/x", "Kalendarz", "#0078D4", api, liveSpy, stale.Snapshot()).LoadAsync(CancellationToken.None);
Check("SEC-13: bieżące konto -> cache zapisany", liveSpy.Writes == 1 && liveSpy.Deletes == 0);

// SEC-31: typ konta z tid w id_tokenie i strona odbierania zgody
Check("SEC-31: tid kont prywatnych -> personal", MicrosoftAuth.IsPersonalFromIdToken(MsStub.IdToken("{\"tid\":\"9188040d-6c67-4c5b-b112-36a304b66dad\"}")) == true);
Check("SEC-31: inny tid -> work", MicrosoftAuth.IsPersonalFromIdToken(MsStub.IdToken("{\"tid\":\"72f988bf-86f1-41af-91ab-2d7cd011db47\"}")) == false);
Check("SEC-31: brak tid / zły token -> nieznany", MicrosoftAuth.IsPersonalFromIdToken(MsStub.IdToken("{\"name\":\"x\"}")) == null && MicrosoftAuth.IsPersonalFromIdToken("abc") == null);
Check("SEC-31: strony zgody", MicrosoftAuth.ConsentPageUrl(true) == "https://account.live.com/consent/Manage" && MicrosoftAuth.ConsentPageUrl(false) == "https://myapps.microsoft.com" && MicrosoftAuth.ConsentPageUrl(null) == null);

Console.WriteLine(fail == 0 ? "\nWSZYSTKO OK" : $"\nBŁĘDY: {fail}");
return fail == 0 ? 0 : 1;

static async Task RawGet(IPAddress address, int port, string path)
{
    using var tcp = new TcpClient(address.AddressFamily);
    await tcp.ConnectAsync(address, port);
    var s = tcp.GetStream();
    var req = Encoding.ASCII.GetBytes($"GET {path} HTTP/1.1\r\nHost: localhost:{port}\r\n\r\n");
    await s.WriteAsync(req);
    var buf = new byte[4096];
    while (await s.ReadAsync(buf) > 0) { }
}

class MemCache : ITextCache
{
    private readonly Dictionary<string, string> _d = new();
    public string? Read(string key) => _d.TryGetValue(key, out var v) ? v : null;
    public void Write(string key, string text) => _d[key] = text;
    public void Delete(string key) => _d.Remove(key);
}

class MsStub : HttpMessageHandler
{
    public Dictionary<string, string>? LastTokenForm;
    public System.Collections.Specialized.NameValueCollection? LastViewQuery;
    public string? LastViewPath;
    public string? LastPrefer;
    public string? LastPreferAll;
    public int TokenRefreshes;
    public bool ExpireTokenOnce;
    public bool RevokedRefresh;
    public bool FollowedForeignLink;
    private int _tokenNo;

    static HttpResponseMessage Json(string s, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(s, Encoding.UTF8, "application/json") };

    // gitleaks:allow - atrapa id_token z alg none (SEC-40)
    internal static string IdToken(string json) =>
        "eyJhbGciOiJub25lIn0." + Convert.ToBase64String(Encoding.UTF8.GetBytes(json)).TrimEnd('=').Replace('+', '-').Replace('/', '_') + ".sig";

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
    {
        var url = r.RequestUri!;
        if (url.Host != "graph.microsoft.com" && url.Host != "login.microsoftonline.com") { FollowedForeignLink = true; return Json("{}", HttpStatusCode.NotFound); }
        if (url.AbsoluteUri == "https://login.microsoftonline.com/common/oauth2/v2.0/token")
        {
            var form = HttpUtility.ParseQueryString(await r.Content!.ReadAsStringAsync(ct));
            var dict = form.AllKeys.ToDictionary(k => k!, k => form[k]!);
            if (dict["grant_type"] == "authorization_code")
            {
                LastTokenForm = dict;
                return Json("{\"access_token\":\"AT-0\",\"expires_in\":3599,\"refresh_token\":\"RT-1\",\"id_token\":\"" +
                            IdToken("{\"name\":\"Jan Kowalski\",\"preferred_username\":\"jan.kowalski@example.com\"}") + "\"}");
            }
            if (RevokedRefresh) return Json("{\"error\":\"invalid_grant\",\"error_description\":\"AADSTS70008: The refresh token has expired\"}", HttpStatusCode.BadRequest);
            TokenRefreshes++;
            _tokenNo++;
            return Json($"{{\"access_token\":\"AT-{_tokenNo}\",\"expires_in\":3599,\"refresh_token\":\"RT-{_tokenNo + 1}\"}}");
        }
        var bearer = r.Headers.Authorization?.Parameter;
        if (bearer == null || !bearer.StartsWith("AT-")) return Json("{}", HttpStatusCode.Unauthorized);

        if (url.AbsolutePath == "/v1.0/me/calendars")
        {
            var q = HttpUtility.ParseQueryString(url.Query);
            return q["$skiptoken"] == null
                ? Json("{\"value\":[{\"id\":\"c2\",\"name\":\"Praca\",\"color\":\"lightPink\",\"hexColor\":\"\",\"canEdit\":true},{\"id\":\"c1\",\"name\":\"Kalendarz\",\"color\":\"auto\",\"hexColor\":\"#0078d4\",\"canEdit\":true,\"isDefaultCalendar\":true}]," +
                       "\"@odata.nextLink\":\"https://graph.microsoft.com/v1.0/me/calendars?$skiptoken=P2\"}")
                : Json("{\"value\":[{\"id\":\"c3\",\"name\":\"Urodziny\",\"color\":\"lightGreen\",\"canEdit\":false}],\"@odata.nextLink\":\"https://evil.example.com/steal\"}");
        }
        if (url.AbsolutePath.EndsWith("/calendarView"))
        {
            if (ExpireTokenOnce) { ExpireTokenOnce = false; return Json("{\"error\":{\"code\":\"InvalidAuthenticationToken\",\"message\":\"Access token has expired\"}}", HttpStatusCode.Unauthorized); }
            LastPrefer = r.Headers.TryGetValues("Prefer", out var pv) ? pv.First() : null;
            LastPreferAll = pv == null ? null : string.Join(", ", pv);
            var q = HttpUtility.ParseQueryString(url.Query);
            if (q["$skiptoken"] == null)
            {
                LastViewQuery = q;
                LastViewPath = url.AbsolutePath;
                return Json(@"{""value"":[
                  {""id"":""1"",""subject"":""Przegląd sprintu"",""isAllDay"":false,""isCancelled"":false,""start"":{""dateTime"":""2026-11-13T11:00:00.0000000"",""timeZone"":""UTC""},""end"":{""dateTime"":""2026-11-13T12:30:00.0000000"",""timeZone"":""UTC""},""location"":{""displayName"":""Sala 2.14""},""onlineMeeting"":{""joinUrl"":""https://teams.microsoft.com/l/meetup-join/19%3ameeting_abc""}},
                  {""id"":""2"",""subject"":""Odwołane"",""isCancelled"":true,""start"":{""dateTime"":""2026-11-14T09:00:00.0000000""},""end"":{""dateTime"":""2026-11-14T10:00:00.0000000""}}
                ],""@odata.nextLink"":""https://graph.microsoft.com/v1.0/me/calendars/x/calendarView?$skiptoken=E2""}");
            }
            return Json(@"{""value"":[
              {""id"":""3"",""subject"":""Zjazd"",""isAllDay"":true,""start"":{""dateTime"":""2026-11-06T00:00:00.0000000"",""timeZone"":""UTC""},""end"":{""dateTime"":""2026-11-09T00:00:00.0000000"",""timeZone"":""UTC""},""location"":{""displayName"":""""}},
              {""id"":""4"",""subject"":"""",""start"":{""dateTime"":""2026-11-20T08:00:00.0000000""},""end"":{""dateTime"":""2026-11-20T08:30:00.0000000""},""onlineMeeting"":null}
            ]}");
        }
        return Json("{}", HttpStatusCode.NotFound);
    }
}

/// <summary>Atrapa pamięci podręcznej licząca zapisy i usunięcia.</summary>
class SpyCache : ITextCache
{
    public int Writes, Deletes;
    public string? Read(string key) => null;
    public void Write(string key, string text) => Writes++;
    public void Delete(string key) => Deletes++;
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using CalendarFlyout.Core;

int fail = 0;
void Check(string name, bool ok, string? info = null)
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}{(info != null ? "  -> " + info : "")}");
    if (!ok) fail++;
}

// --- client_secret.json
var client = GoogleClientInfo.Parse("{\"installed\":{\"client_id\":\"123-abc.apps.googleusercontent.com\",\"client_secret\":\"test-client-secret\",\"redirect_uris\":[\"http://localhost\"]}}");
Check("client json", client.ClientId == "123-abc.apps.googleusercontent.com" && client.ClientSecret == "test-client-secret");
bool webRejected = false; try { GoogleClientInfo.Parse("{\"web\":{\"client_id\":\"a.apps.googleusercontent.com\",\"client_secret\":\"b\"}}"); } catch (FormatException) { webRejected = true; }
Check("klient web odrzucony", webRejected);

// --- interaktywne logowanie: symulujemy przeglądarkę
var stub = new GoogleStub();
var http = new HttpClient(stub);
string? authUrl = null;
var refresh = await GoogleAuth.AuthorizeInteractiveAsync(client, http, url =>
{
    authUrl = url;
    _ = Task.Run(async () =>
    {
        var q = HttpUtility.ParseQueryString(new Uri(url).Query);
        var redirect = new Uri(q["redirect_uri"]!);
        // najpierw śmieciowe żądanie (favicon) i złe state – muszą być zignorowane
        await RawGet(redirect.Port, "/favicon.ico");
        await RawGet(redirect.Port, "/?code=EVIL&state=wrong");
        await RawGet(redirect.Port, "/?code=GOODCODE&state=" + q["state"]);
    });
}, new CancellationTokenSource(10000).Token);
var aq = HttpUtility.ParseQueryString(new Uri(authUrl!).Query);
Check("auth url: PKCE S256 + offline + zakresy", aq["code_challenge_method"] == "S256" && aq["code_challenge"]!.Length == 43 && aq["access_type"] == "offline" && aq["scope"] == GoogleAuth.Scopes);
Check("auth url: redirect na 127.0.0.1", aq["redirect_uri"]!.StartsWith("http://127.0.0.1:"));
Check("refresh token", refresh == "RT-1", refresh);
Check("wymiana kodu z code_verifier i dobrym kodem", stub.LastTokenForm?["code"] == "GOODCODE" && stub.LastTokenForm?["code_verifier"]?.Length == 86 && stub.LastTokenForm?["grant_type"] == "authorization_code");

// --- API
var auth = new GoogleAuth(client, http, () => "RT-1");
var api = new GoogleCalendarClient(auth, http);
var cals = await api.ListCalendarsAsync(CancellationToken.None);
Check("lista kalendarzy (2 strony, primary pierwszy)", string.Join(",", cals.Select(c => c.Name)) == "user@example.com,Praca,Święta w Polsce", string.Join(",", cals.Select(c => c.Name)));
Check("uprawnienia zapisu", cals[1].CanWrite && !cals[2].CanWrite);

stub.ExpireTokenOnce = true; // pierwsze wywołanie events -> 401, ma odświeżyć token i ponowić
var evs = await api.ListEventsAsync("ci@group.calendar.google.com", new DateTime(2026, 11, 1), new DateTime(2026, 12, 1), CancellationToken.None);
Check("401 -> odświeżenie tokenu i ponowienie", stub.TokenRefreshes == 2, stub.TokenRefreshes.ToString());
Check("events: 3 (odwołane pominięte)", evs.Count == 3, string.Join(" | ", evs.Select(e => e.Title)));
var ezd = evs.Single(e => e.Title == "Spotkanie inicjujące EZD RP");
Check("czas z offsetem -> lokalny", ezd.Start == new DateTime(2026, 11, 13, 12, 0, 0) && ezd.End == new DateTime(2026, 11, 13, 13, 30, 0), $"{ezd.Start} {ezd.End}");
Check("link Teams z location", ezd.JoinUrl?.StartsWith("https://teams.microsoft.com/") == true);
var meet = evs.Single(e => e.Title == "Meet");
Check("link Meet z conferenceData", meet.JoinUrl == "https://meet.google.com/abc-defg-hij", meet.JoinUrl);
var zj = evs.Single(e => e.AllDay);
Check("całodniowe", zj.Start == new DateTime(2026, 11, 6) && zj.End == new DateTime(2026, 11, 9));
Check("timeMin z offsetem +01:00", stub.LastEventsQuery?["timeMin"] == "2026-11-01T00:00:00+01:00" && stub.LastEventsQuery?["singleEvents"] == "true", stub.LastEventsQuery?["timeMin"]);
Check("id kalendarza zakodowany w ścieżce", stub.LastEventsPath == "/calendar/v3/calendars/ci%40group.calendar.google.com/events", stub.LastEventsPath);

await api.CreateEventAsync("ci@group.calendar.google.com", new NewEvent { Title = " Test ", Start = new DateTime(2026, 11, 5, 10, 0, 0), End = new DateTime(2026, 11, 5, 11, 30, 0), Location = "C113" }, CancellationToken.None);
var body = JsonDocument.Parse(stub.LastPostBody!).RootElement;
Check("create: czas z offsetem", body.GetProperty("start").GetProperty("dateTime").GetString() == "2026-11-05T10:00:00+01:00" && body.GetProperty("summary").GetString() == "Test", stub.LastPostBody);
await api.CreateEventAsync("x", new NewEvent { Title = "Urlop", Start = new DateTime(2026, 11, 6), End = new DateTime(2026, 11, 8), AllDay = true }, CancellationToken.None);
body = JsonDocument.Parse(stub.LastPostBody!).RootElement;
Check("create: całodniowe, koniec wyłączny", body.GetProperty("end").GetProperty("date").GetString() == "2026-11-09", stub.LastPostBody);
bool badRange = false; try { await api.CreateEventAsync("x", new NewEvent { Title = "a", Start = new DateTime(2026, 11, 5, 10, 0, 0), End = new DateTime(2026, 11, 5, 9, 0, 0) }, CancellationToken.None); } catch (ArgumentException) { badRange = true; }
Check("create: walidacja zakresu", badRange);

// źródło + cache + odwołany token
var cache = new MemCache();
var src = new GoogleCalendarSource("ci@group.calendar.google.com", "Praca", "#D50000", api, cache);
var p = await src.LoadAsync(CancellationToken.None);
Check("źródło Google", src.LastError == null && p.GetEvents(new DateTime(2026, 11, 13), new DateTime(2026, 11, 14)).Count == 1);
var deadAuth = new GoogleAuth(client, new HttpClient(new GoogleStub { RevokedRefresh = true }), () => "RT-1");
var src2 = new GoogleCalendarSource("ci@group.calendar.google.com", "Praca", "#D50000", new GoogleCalendarClient(deadAuth, new HttpClient(new GoogleStub { RevokedRefresh = true })), cache);
var p2 = await src2.LoadAsync(CancellationToken.None);
Check("invalid_grant -> komunikat + dane z cache", src2.FromCache && src2.LastError!.Contains("połącz konto ponownie") && p2.GetEvents(new DateTime(2026, 11, 1), new DateTime(2026, 12, 1)).Count == 3, src2.LastError);

// SEC-07: wynik unieważnienia tokenu w Google
async Task<bool> Revoke(HttpStatusCode code, string body) =>
    await GoogleAuth.RevokeAsync(new HttpClient(new FixedHandler(code, body)), "RT-1", CancellationToken.None);
Check("SEC-07: revoke 200 -> true", await Revoke(HttpStatusCode.OK, "{}"));
Check("SEC-07: revoke 400 invalid_token -> true (już nieważny)", await Revoke(HttpStatusCode.BadRequest, "{\"error\":\"invalid_token\"}"));
Check("SEC-07: revoke 503 -> false", !await Revoke(HttpStatusCode.ServiceUnavailable, ""));
Check("SEC-07: revoke 400 inny błąd -> false", !await Revoke(HttpStatusCode.BadRequest, "{\"error\":\"invalid_request\"}"));

// SEC-19: jedno nietypowe wydarzenie nie przerywa synchronizacji kalendarza
const string oddEvents = "{\"items\":[" +
    "{\"id\":\"ok\",\"summary\":\"Dobre\",\"start\":{\"dateTime\":\"2026-11-13T10:00:00+01:00\"},\"end\":{\"dateTime\":\"2026-11-13T11:00:00+01:00\"}}," +
    "{\"id\":\"badDate\",\"summary\":\"Zła data\",\"start\":{\"date\":\"2026-13-45\"},\"end\":{\"date\":\"2026-13-46\"}}," +
    "{\"id\":\"badStart\",\"summary\":\"Tekst\",\"start\":\"tekst\",\"end\":\"tekst\"}," +
    "{\"id\":\"edge\",\"summary\":\"Koniec świata\",\"start\":{\"dateTime\":\"2026-11-13T10:00:00+01:00\"},\"end\":{\"dateTime\":\"9999-12-31T23:59:59-14:00\"}}," +
    "42]}";
var oddApi = new GoogleCalendarClient(new GoogleAuth(client, new HttpClient(new EventsHandler(oddEvents)), () => "RT-1"), new HttpClient(new EventsHandler(oddEvents)));
List<CalEvent>? oddList = null;
string? oddErr = null;
try { oddList = await oddApi.ListEventsAsync("primary", new DateTime(2026, 11, 1), new DateTime(2026, 12, 1), CancellationToken.None); }
catch (Exception ex) { oddErr = ex.GetType().Name + ": " + ex.Message; }
Check("SEC-19: nietypowe elementy pominięte, poprawne zostaje", oddErr == null && oddList!.Count == 1 && oddList[0].Uid == "ok", oddErr ?? string.Join(",", oddList!.Select(e => e.Uid)));

// SEC-13: źródło rozłączonego konta nie odtwarza pamięci podręcznej
var spy = new SpyCache();
await new GoogleCalendarSource("ci@group.calendar.google.com", "Praca", "#D50000", api, spy, () => false).LoadAsync(CancellationToken.None);
Check("SEC-13: rozłączone konto -> brak zapisu cache, plik usunięty", spy.Writes == 0 && spy.Deletes == 1, $"zapisy={spy.Writes}, usunięcia={spy.Deletes}");

// SEC-34: lista kalendarzy z nextPageToken w kółko kończy się po 10 stronach
{
    var loopBody = "{\"items\":[{\"id\":\"c1\",\"summary\":\"K\",\"accessRole\":\"reader\"}],\"nextPageToken\":\"same\"}";
    var loopHandler = new CountingEventsHandler(loopBody);
    var loopHttp = new HttpClient(loopHandler);
    var loopApi = new GoogleCalendarClient(new GoogleAuth(client, loopHttp, () => "RT-1"), loopHttp);
    var loopTask = loopApi.ListCalendarsAsync(CancellationToken.None);
    var finished = await Task.WhenAny(loopTask, Task.Delay(10000)) == loopTask;
    Check("SEC-34: ListCalendarsAsync kończy się po 10 stronach", finished && loopHandler.ApiCalls == GoogleCalendarClient.MaxCalendarListPages && loopTask.Result.Count == 10,
        $"{finished} calls={loopHandler.ApiCalls}");
}

// SEC-32: dokładne sprawdzenie zakresu calendar.events
{
    var roStub = new GoogleStub { GrantedScope = "https://www.googleapis.com/auth/calendar.events.readonly https://www.googleapis.com/auth/calendar.calendarlist.readonly" };
    Exception? serr = null;
    try
    {
        await GoogleAuth.AuthorizeInteractiveAsync(client, new HttpClient(roStub), url =>
        {
            _ = Task.Run(async () =>
            {
                var q = HttpUtility.ParseQueryString(new Uri(url).Query);
                await RawGet(new Uri(q["redirect_uri"]!).Port, "/?code=GOODCODE&state=" + q["state"]);
            });
        }, new CancellationTokenSource(10000).Token);
    }
    catch (Exception ex) { serr = ex; }
    Check("SEC-32: tylko calendar.events.readonly -> GoogleAuthException", serr is GoogleAuthException, serr?.GetType().Name + " " + serr?.Message);
    bool okFull = true; try { GoogleAuth.RequireEventsScope("https://www.googleapis.com/auth/calendar.calendarlist.readonly https://www.googleapis.com/auth/calendar.events"); } catch { okFull = false; }
    bool badSub = false; try { GoogleAuth.RequireEventsScope("https://www.googleapis.com/auth/calendar.eventsX"); } catch (GoogleAuthException) { badSub = true; }
    Check("SEC-32: pełny zakres przechodzi, podciąg nie", okFull && badSub);
}

Console.WriteLine(fail == 0 ? "\nWSZYSTKO OK" : $"\nBŁĘDY: {fail}");
return fail == 0 ? 0 : 1;

static async Task RawGet(int port, string path)
{
    using var tcp = new TcpClient();
    await tcp.ConnectAsync(IPAddress.Loopback, port);
    var s = tcp.GetStream();
    var req = Encoding.ASCII.GetBytes($"GET {path} HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\n\r\n");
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

class GoogleStub : HttpMessageHandler
{
    public Dictionary<string, string>? LastTokenForm;
    public System.Collections.Specialized.NameValueCollection? LastEventsQuery;
    public string? LastEventsPath;
    public string? LastPostBody;
    public int TokenRefreshes;
    public bool ExpireTokenOnce;
    public bool RevokedRefresh;
    private int _tokenNo;
    public string GrantedScope = "https://www.googleapis.com/auth/calendar.events https://www.googleapis.com/auth/calendar.calendarlist.readonly";

    static HttpResponseMessage Json(string s, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(s, Encoding.UTF8, "application/json") };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
    {
        var url = r.RequestUri!;
        if (url.AbsoluteUri == "https://oauth2.googleapis.com/token")
        {
            var form = HttpUtility.ParseQueryString(await r.Content!.ReadAsStringAsync(ct));
            var dict = form.AllKeys.ToDictionary(k => k!, k => form[k]!);
            if (dict["grant_type"] == "authorization_code")
            {
                LastTokenForm = dict;
                return Json("{\"access_token\":\"AT-0\",\"expires_in\":3599,\"refresh_token\":\"RT-1\",\"scope\":\"" + GrantedScope + "\"}");
            }
            if (RevokedRefresh) return Json("{\"error\":\"invalid_grant\",\"error_description\":\"Token has been expired or revoked.\"}", HttpStatusCode.BadRequest);
            TokenRefreshes++;
            _tokenNo++;
            return Json($"{{\"access_token\":\"AT-{_tokenNo}\",\"expires_in\":3599}}");
        }
        var bearer = r.Headers.Authorization?.Parameter;
        if (bearer == null || !bearer.StartsWith("AT-")) return Json("{}", HttpStatusCode.Unauthorized);

        if (url.AbsolutePath == "/calendar/v3/users/me/calendarList")
        {
            var q = HttpUtility.ParseQueryString(url.Query);
            return q["pageToken"] == null
                ? Json("{\"items\":[{\"id\":\"pl.polish#holiday@group.v.calendar.google.com\",\"summary\":\"Święta w Polsce\",\"accessRole\":\"reader\",\"backgroundColor\":\"#16a765\"},{\"id\":\"ci@group.calendar.google.com\",\"summary\":\"Praca\",\"accessRole\":\"writer\",\"backgroundColor\":\"#f83a22\",\"selected\":true}],\"nextPageToken\":\"P2\"}")
                : Json("{\"items\":[{\"id\":\"user@example.com\",\"summary\":\"user@example.com\",\"accessRole\":\"owner\",\"primary\":true}]}");
        }
        if (url.AbsolutePath.EndsWith("/events") && r.Method == HttpMethod.Get)
        {
            if (ExpireTokenOnce) { ExpireTokenOnce = false; return Json("{\"error\":{\"code\":401,\"message\":\"Invalid Credentials\"}}", HttpStatusCode.Unauthorized); }
            LastEventsQuery = HttpUtility.ParseQueryString(url.Query);
            LastEventsPath = url.AbsolutePath == url.LocalPath ? url.AbsolutePath : url.AbsolutePath;
            return Json(@"{""items"":[
              {""id"":""1"",""status"":""confirmed"",""summary"":""Spotkanie inicjujące EZD RP"",""location"":""https://teams.microsoft.com/l/meetup-join/19%3ameeting"",""start"":{""dateTime"":""2026-11-13T11:00:00Z""},""end"":{""dateTime"":""2026-11-13T13:30:00+01:00""}},
              {""id"":""2"",""status"":""cancelled""},
              {""id"":""3"",""summary"":""Zjazd"",""start"":{""date"":""2026-11-06""},""end"":{""date"":""2026-11-09""}},
              {""id"":""4"",""summary"":""Meet"",""description"":""<b>opis</b>"",""start"":{""dateTime"":""2026-11-20T09:00:00+01:00""},""end"":{""dateTime"":""2026-11-20T09:30:00+01:00""},""conferenceData"":{""entryPoints"":[{""entryPointType"":""phone"",""uri"":""tel:+48""},{""entryPointType"":""video"",""uri"":""https://meet.google.com/abc-defg-hij""}]}}
            ]}");
        }
        if (url.AbsolutePath.EndsWith("/events") && r.Method == HttpMethod.Post)
        {
            LastPostBody = await r.Content!.ReadAsStringAsync(ct);
            return Json("{\"id\":\"new\"}");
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

/// <summary>Zawsze ta sama odpowiedź (np. endpoint revoke).</summary>
class FixedHandler : HttpMessageHandler
{
    private readonly HttpStatusCode _code;
    private readonly string _body;
    public FixedHandler(HttpStatusCode code, string body) { _code = code; _body = body; }
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) =>
        Task.FromResult(new HttpResponseMessage(_code) { Content = new StringContent(_body, Encoding.UTF8, "application/json") });
}

/// <summary>Token i jedna stała odpowiedź z listą wydarzeń (SEC-19).</summary>
class EventsHandler : HttpMessageHandler
{
    private readonly string _events;
    public EventsHandler(string events) => _events = events;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(r.RequestUri!.Host == "oauth2.googleapis.com" ? "{\"access_token\":\"AT\",\"expires_in\":3599}" : _events, Encoding.UTF8, "application/json"),
        });
}

/// <summary>EventsHandler, który liczy zapytania do API kalendarza (SEC-34).</summary>
class CountingEventsHandler : EventsHandler
{
    public int ApiCalls;
    public CountingEventsHandler(string events) : base(events) { }
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
    {
        if (r.RequestUri!.Host != "oauth2.googleapis.com") Interlocked.Increment(ref ApiCalls);
        return base.SendAsync(r, ct);
    }
}

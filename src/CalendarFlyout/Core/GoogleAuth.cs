using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Web;

namespace CalendarFlyout.Core
{
    /// <summary>Dane klienta OAuth typu „Aplikacja komputerowa” z pliku client_secret_….json.</summary>
    public sealed class GoogleClientInfo
    {
        public string ClientId { get; init; } = "";
        public string ClientSecret { get; init; } = "";

        public static GoogleClientInfo Parse(string json)
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("web", out _))
                throw new FormatException("To klient typu „Aplikacja internetowa”. Utwórz klienta typu „Aplikacja komputerowa”.");
            var node = root.TryGetProperty("installed", out var inst) ? inst : root;
            var id = node.TryGetProperty("client_id", out var a) ? a.GetString() : null;
            var secret = node.TryGetProperty("client_secret", out var b) ? b.GetString() : null;
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(secret) || !id.EndsWith(".apps.googleusercontent.com", StringComparison.Ordinal))
                throw new FormatException("Plik nie wygląda na client_secret z Google Cloud.");
            return new GoogleClientInfo { ClientId = id, ClientSecret = secret };
        }

        public string ToJson() => JsonSerializer.Serialize(new Dictionary<string, string> { ["client_id"] = ClientId, ["client_secret"] = ClientSecret });
    }

    public sealed class GoogleAuthException : Exception
    {
        public bool NeedsReconnect { get; }
        public GoogleAuthException(string message, bool needsReconnect = false) : base(message) { NeedsReconnect = needsReconnect; }
    }

    /// <summary>
    /// OAuth 2.0 dla aplikacji desktopowej: przekierowanie na 127.0.0.1 (losowy port) + PKCE (S256) + state.
    /// Przechowuje tylko access token w pamięci; refresh token czyta/zapisuje przez delegaty (DPAPI po stronie Windows).
    /// Zakresy minimalne: lista kalendarzy (tylko odczyt) + wydarzenia (odczyt/zapis). Bez dostępu do ustawień i udostępniania.
    /// </summary>
    public sealed class GoogleAuth
    {
        public const string Scopes =
            "https://www.googleapis.com/auth/calendar.calendarlist.readonly https://www.googleapis.com/auth/calendar.events";

        internal const string AuthEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";
        internal const string TokenEndpoint = "https://oauth2.googleapis.com/token";
        internal const string RevokeEndpoint = "https://oauth2.googleapis.com/revoke";

        private readonly GoogleClientInfo _client;
        private readonly HttpClient _http;
        private readonly Func<string?> _loadRefreshToken;
        private readonly SemaphoreSlim _lock = new(1, 1);
        private string? _accessToken;
        private DateTime _expiresUtc;

        public GoogleAuth(GoogleClientInfo client, HttpClient http, Func<string?> loadRefreshToken)
        {
            _client = client;
            _http = http;
            _loadRefreshToken = loadRefreshToken;
        }

        public void Invalidate() => _accessToken = null;

        public async Task<string> GetAccessTokenAsync(CancellationToken ct)
        {
            if (_accessToken != null && DateTime.UtcNow < _expiresUtc) return _accessToken;
            await _lock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (_accessToken != null && DateTime.UtcNow < _expiresUtc) return _accessToken;
                var refresh = _loadRefreshToken();
                if (string.IsNullOrEmpty(refresh)) throw new GoogleAuthException("konto Google nie jest połączone", needsReconnect: true);

                using var body = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["client_id"] = _client.ClientId,
                    ["client_secret"] = _client.ClientSecret,
                    ["refresh_token"] = refresh,
                    ["grant_type"] = "refresh_token",
                });
                using var resp = await _http.PostAsync(TokenEndpoint, body, ct).ConfigureAwait(false);
                var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    var err = ReadError(json);
                    throw err == "invalid_grant"
                        ? new GoogleAuthException("dostęp wygasł albo został odwołany, połącz konto ponownie", needsReconnect: true)
                        : new GoogleAuthException($"błąd logowania Google ({err ?? ((int)resp.StatusCode).ToString()})");
                }
                using var doc = JsonDocument.Parse(json);
                _accessToken = doc.RootElement.GetProperty("access_token").GetString();
                var expiresIn = doc.RootElement.TryGetProperty("expires_in", out var e) ? e.GetInt32() : 3600;
                _expiresUtc = DateTime.UtcNow.AddSeconds(Math.Max(60, expiresIn - 120));
                return _accessToken ?? throw new GoogleAuthException("brak tokenu dostępu");
            }
            finally
            {
                _lock.Release();
            }
        }

        /// <summary>Unieważnia refresh token po stronie Google (przy rozłączaniu konta).</summary>
        public static async Task RevokeAsync(HttpClient http, string refreshToken, CancellationToken ct)
        {
            using var body = new FormUrlEncodedContent(new Dictionary<string, string> { ["token"] = refreshToken });
            using var _ = await http.PostAsync(RevokeEndpoint, body, ct).ConfigureAwait(false);
        }

        /// <summary>
        /// Logowanie w przeglądarce. Zwraca refresh token. Nasłuch tylko na 127.0.0.1, jedna odpowiedź, sprawdzany state.
        /// </summary>
        public static async Task<string> AuthorizeInteractiveAsync(GoogleClientInfo client, HttpClient http, Action<string> openBrowser, CancellationToken ct)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                var redirect = $"http://127.0.0.1:{port}";
                var state = RandomToken(32);
                var verifier = RandomToken(64);
                var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

                var url = AuthEndpoint +
                          "?client_id=" + Uri.EscapeDataString(client.ClientId) +
                          "&redirect_uri=" + Uri.EscapeDataString(redirect) +
                          "&response_type=code" +
                          "&scope=" + Uri.EscapeDataString(Scopes) +
                          "&code_challenge=" + challenge +
                          "&code_challenge_method=S256" +
                          "&state=" + state +
                          "&access_type=offline&prompt=consent";
                openBrowser(url);

                string code = await WaitForCodeAsync(listener, state, ct).ConfigureAwait(false);

                using var body = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["code"] = code,
                    ["client_id"] = client.ClientId,
                    ["client_secret"] = client.ClientSecret,
                    ["redirect_uri"] = redirect,
                    ["grant_type"] = "authorization_code",
                    ["code_verifier"] = verifier,
                });
                using var resp = await http.PostAsync(TokenEndpoint, body, ct).ConfigureAwait(false);
                var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                    throw new GoogleAuthException($"Google odrzucił logowanie ({ReadError(json) ?? ((int)resp.StatusCode).ToString()}).");

                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("scope", out var sc))
                {
                    var granted = sc.GetString() ?? "";
                    if (!granted.Contains("calendar.events", StringComparison.Ordinal))
                        throw new GoogleAuthException("Nie zaznaczono dostępu do wydarzeń kalendarza. Połącz ponownie i zaznacz wszystkie pola.");
                }
                var refresh = doc.RootElement.TryGetProperty("refresh_token", out var r) ? r.GetString() : null;
                if (string.IsNullOrEmpty(refresh))
                    throw new GoogleAuthException("Google nie zwrócił tokenu odświeżania. Usuń dostęp aplikacji na myaccount.google.com/connections i połącz ponownie.");
                return refresh;
            }
            finally
            {
                listener.Stop();
            }
        }

        private static async Task<string> WaitForCodeAsync(TcpListener listener, string expectedState, CancellationToken ct)
        {
            while (true)
            {
                using var tcp = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                using var stream = tcp.GetStream();
                stream.ReadTimeout = 5000;
                var requestLine = await ReadRequestLineAsync(stream, ct).ConfigureAwait(false);

                // "GET /?code=...&state=... HTTP/1.1"
                var parts = requestLine.Split(' ');
                if (parts.Length < 2 || parts[0] != "GET")
                {
                    await RespondAsync(stream, 400, "Nieprawidłowe żądanie.", ct).ConfigureAwait(false);
                    continue;
                }
                var target = parts[1];
                var qIdx = target.IndexOf('?');
                if (qIdx < 0)
                {
                    await RespondAsync(stream, 404, "", ct).ConfigureAwait(false); // np. /favicon.ico
                    continue;
                }
                var q = HttpUtility.ParseQueryString(target[(qIdx + 1)..]);
                if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(q["state"] ?? ""), Encoding.ASCII.GetBytes(expectedState)))
                {
                    await RespondAsync(stream, 400, "Niezgodny parametr state. Zamknij to okno i spróbuj ponownie.", ct).ConfigureAwait(false);
                    continue;
                }
                if (q["error"] is { } error)
                {
                    await RespondAsync(stream, 200, "Logowanie anulowane. Możesz zamknąć to okno.", ct).ConfigureAwait(false);
                    throw new GoogleAuthException(error == "access_denied" ? "Odmówiono dostępu." : "Błąd logowania: " + error);
                }
                var code = q["code"];
                if (string.IsNullOrEmpty(code))
                {
                    await RespondAsync(stream, 400, "Brak kodu autoryzacji.", ct).ConfigureAwait(false);
                    continue;
                }
                await RespondAsync(stream, 200, "Połączono z Kalendarzem Google. Możesz zamknąć to okno i wrócić do programu.", ct).ConfigureAwait(false);
                return code;
            }
        }

        private static async Task<string> ReadRequestLineAsync(NetworkStream stream, CancellationToken ct)
        {
            var buf = new byte[8192];
            int total = 0;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            while (total < buf.Length)
            {
                int n = await stream.ReadAsync(buf.AsMemory(total, buf.Length - total), timeout.Token).ConfigureAwait(false);
                if (n == 0) break;
                total += n;
                var text = Encoding.ASCII.GetString(buf, 0, total);
                int eol = text.IndexOf("\r\n", StringComparison.Ordinal);
                if (eol >= 0) return text[..eol];
            }
            return Encoding.ASCII.GetString(buf, 0, total);
        }

        private static async Task RespondAsync(NetworkStream stream, int status, string message, CancellationToken ct)
        {
            var html = "<!doctype html><html lang=\"pl\"><head><meta charset=\"utf-8\"><title>Kalendarz</title></head>" +
                       "<body style=\"font-family:Segoe UI,sans-serif;background:#202020;color:#fff;padding:40px\">" +
                       "<h2>" + WebUtility.HtmlEncode(message) + "</h2></body></html>";
            var bytes = Encoding.UTF8.GetBytes(html);
            var reason = status == 200 ? "OK" : status == 404 ? "Not Found" : "Bad Request";
            var head = $"HTTP/1.1 {status} {reason}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {bytes.Length}\r\n" +
                       "Cache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(head), ct).ConfigureAwait(false);
            await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
        }

        private static string? ReadError(string json)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                return doc.RootElement.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
            }
            catch (JsonException) { return null; }
        }

        private static string RandomToken(int bytes) => Base64Url(RandomNumberGenerator.GetBytes(bytes));

        private static string Base64Url(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}

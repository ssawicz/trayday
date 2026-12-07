using System;
using System.Collections.Generic;
using System.Linq;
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

        /// <summary>
        /// Unieważnia refresh token po stronie Google (przy rozłączaniu konta). Zwraca true, gdy Google
        /// potwierdził unieważnienie albo token był już nieważny; false przy każdej innej odpowiedzi.
        /// Błędy sieci przechodzą dalej jako wyjątki.
        /// </summary>
        public static async Task<bool> RevokeAsync(HttpClient http, string refreshToken, CancellationToken ct)
        {
            using var body = new FormUrlEncodedContent(new Dictionary<string, string> { ["token"] = refreshToken });
            using var resp = await http.PostAsync(RevokeEndpoint, body, ct).ConfigureAwait(false);
            if (resp.IsSuccessStatusCode) return true;
            var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return resp.StatusCode == System.Net.HttpStatusCode.BadRequest && ReadError(json) == "invalid_token"; // już nieważny
        }

        /// <summary>
        /// Logowanie w przeglądarce. Zwraca refresh token. Nasłuch tylko na 127.0.0.1, jedna odpowiedź, sprawdzany state.
        /// </summary>
        public static async Task<string> AuthorizeInteractiveAsync(GoogleClientInfo client, HttpClient http, Action<string> openBrowser, CancellationToken ct)
        {
            using var loopback = OAuthLoopback.StartIpv4();
            {
                var redirect = $"http://127.0.0.1:{loopback.Port}";
                var state = OAuthLoopback.RandomToken(32);
                var verifier = OAuthLoopback.RandomToken(64);
                var challenge = OAuthLoopback.Challenge(verifier);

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

                string code = await loopback.WaitForCodeAsync(state,
                    "Połączono z Kalendarzem Google. Możesz zamknąć to okno i wrócić do programu.",
                    (error, _) => new GoogleAuthException(error == "access_denied" ? "Odmówiono dostępu." : "Błąd logowania: " + error),
                    ct).ConfigureAwait(false);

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
                    RequireEventsScope(sc.ValueKind == JsonValueKind.String ? sc.GetString() : null);
                var refresh = doc.RootElement.TryGetProperty("refresh_token", out var r) ? r.GetString() : null;
                if (string.IsNullOrEmpty(refresh))
                    throw new GoogleAuthException("Google nie zwrócił tokenu odświeżania. Usuń dostęp aplikacji na myaccount.google.com/connections i połącz ponownie.");
                return refresh;
            }
        }

        internal const string EventsScope = "https://www.googleapis.com/auth/calendar.events";

        /// <summary>
        /// Wymaga dokładnie zakresu calendar.events w odpowiedzi tokenowej. Sprawdzenie podciągu przepuściłoby
        /// np. calendar.events.readonly (SEC-32).
        /// </summary>
        internal static void RequireEventsScope(string? scope)
        {
            var set = (scope ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
            if (!set.Contains(EventsScope))
                throw new GoogleAuthException("Nie zaznaczono dostępu do wydarzeń kalendarza. Połącz ponownie i zaznacz wszystkie pola.");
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


    }
}

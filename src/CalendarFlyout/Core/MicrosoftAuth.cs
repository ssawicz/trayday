using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace CalendarFlyout.Core
{
    public sealed class MicrosoftAuthException : Exception
    {
        public bool NeedsReconnect { get; }
        public MicrosoftAuthException(string message, bool needsReconnect = false) : base(message) { NeedsReconnect = needsReconnect; }
    }

    /// <summary>Wynik logowania: refresh token i nazwa konta do pokazania w ustawieniach.</summary>
    public sealed record MicrosoftSignIn(string RefreshToken, string? AccountName);

    /// <summary>
    /// OAuth 2.0 z platformą tożsamości Microsoft (konta prywatne i służbowe/szkolne) dla aplikacji desktopowej:
    /// klient publiczny bez sekretu, PKCE (S256), state, przekierowanie na http://localhost z losowym portem.
    /// Zakres tylko do odczytu kalendarzy. Microsoft wymienia refresh token przy każdym odświeżeniu,
    /// więc nowy jest od razu zapisywany przez <c>saveRefreshToken</c> (po stronie Windows: DPAPI).
    /// </summary>
    public sealed class MicrosoftAuth
    {
        /// <summary>
        /// Identyfikator aplikacji TrayDay zarejestrowanej w Microsoft Entra (klient publiczny, nie jest tajny).
        /// Pusty, dopóki autor nie zarejestruje aplikacji; wtedy użytkownik podaje własny w ustawieniach.
        /// </summary>
        public const string DefaultClientId = "";

        public const string Scopes = "offline_access openid profile https://graph.microsoft.com/Calendars.Read";

        internal const string AuthEndpoint = "https://login.microsoftonline.com/common/oauth2/v2.0/authorize";
        internal const string TokenEndpoint = "https://login.microsoftonline.com/common/oauth2/v2.0/token";

        private static readonly Regex GuidRx = new("^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$");

        private readonly string _clientId;
        private readonly HttpClient _http;
        private readonly Func<string?> _loadRefreshToken;
        /// <summary>(stary, nowy) refresh token: zapisujący sprawdza, czy zapisany token to wciąż ten stary.</summary>
        private readonly Action<string, string> _saveRefreshToken;
        private readonly SemaphoreSlim _lock = new(1, 1);
        private string? _accessToken;
        private DateTime _expiresUtc;

        public MicrosoftAuth(string clientId, HttpClient http, Func<string?> loadRefreshToken, Action<string, string> saveRefreshToken)
        {
            _clientId = clientId;
            _http = http;
            _loadRefreshToken = loadRefreshToken;
            _saveRefreshToken = saveRefreshToken;
        }

        public static bool IsValidClientId(string? id) => id != null && GuidRx.IsMatch(id.Trim());

        public void Invalidate() => _accessToken = null;

        public async Task<string> GetAccessTokenAsync(CancellationToken ct)
        {
            if (_accessToken != null && DateTime.UtcNow < _expiresUtc) return _accessToken;
            await _lock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (_accessToken != null && DateTime.UtcNow < _expiresUtc) return _accessToken;
                var refresh = _loadRefreshToken();
                if (string.IsNullOrEmpty(refresh)) throw new MicrosoftAuthException("konto Microsoft nie jest połączone", needsReconnect: true);

                using var body = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["client_id"] = _clientId,
                    ["grant_type"] = "refresh_token",
                    ["refresh_token"] = refresh,
                    ["scope"] = Scopes,
                });
                using var resp = await _http.PostAsync(TokenEndpoint, body, ct).ConfigureAwait(false);
                var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    var (err, desc) = ReadError(json);
                    throw err is "invalid_grant" or "interaction_required" or "consent_required"
                        ? new MicrosoftAuthException(ConsentHint(desc) ?? "dostęp wygasł albo został odwołany, połącz konto ponownie", needsReconnect: true)
                        : new MicrosoftAuthException($"błąd logowania Microsoft ({err ?? ((int)resp.StatusCode).ToString()})");
                }
                using var doc = JsonDocument.Parse(json);
                _accessToken = doc.RootElement.GetProperty("access_token").GetString();
                var expiresIn = doc.RootElement.TryGetProperty("expires_in", out var e) && e.TryGetInt32(out var x) ? x : 3600;
                _expiresUtc = DateTime.UtcNow.AddSeconds(Math.Max(60, expiresIn - 120));
                // nowy refresh token zastępuje stary; bez zapisu następne uruchomienie użyłoby nieważnego
                if (doc.RootElement.TryGetProperty("refresh_token", out var r) && r.GetString() is { Length: > 0 } newRefresh && newRefresh != refresh)
                    _saveRefreshToken(refresh, newRefresh);
                return _accessToken ?? throw new MicrosoftAuthException("brak tokenu dostępu");
            }
            finally
            {
                _lock.Release();
            }
        }

        /// <summary>Logowanie w przeglądarce. Nasłuch na localhost (IPv4 i IPv6), jedna odpowiedź, sprawdzany state.</summary>
        public static async Task<MicrosoftSignIn> AuthorizeInteractiveAsync(string clientId, HttpClient http, Action<string> openBrowser, CancellationToken ct)
        {
            if (!IsValidClientId(clientId)) throw new MicrosoftAuthException("Podaj identyfikator aplikacji (klienta) z Microsoft Entra.");
            OAuthLoopback loopback;
            try { loopback = OAuthLoopback.StartDualStack(); }
            catch (System.IO.IOException)
            {
                throw new MicrosoftAuthException("Nie udało się otworzyć lokalnego portu do logowania. Spróbuj ponownie za chwilę.");
            }
            using var loopbackScope = loopback;
            var redirect = $"http://localhost:{loopback.Port}";
            var state = OAuthLoopback.RandomToken(32);
            var verifier = OAuthLoopback.RandomToken(64);

            var url = AuthEndpoint +
                      "?client_id=" + Uri.EscapeDataString(clientId) +
                      "&response_type=code" +
                      "&redirect_uri=" + Uri.EscapeDataString(redirect) +
                      "&response_mode=query" +
                      "&scope=" + Uri.EscapeDataString(Scopes) +
                      "&state=" + state +
                      "&code_challenge=" + OAuthLoopback.Challenge(verifier) +
                      "&code_challenge_method=S256" +
                      "&prompt=select_account";
            openBrowser(url);

            var code = await loopback.WaitForCodeAsync(state,
                "Połączono z kontem Microsoft. Możesz zamknąć to okno i wrócić do programu.",
                (error, desc) => new MicrosoftAuthException(ConsentHint(desc)
                    ?? (error == "access_denied" ? "Odmówiono dostępu." : "Błąd logowania: " + error)),
                ct).ConfigureAwait(false);

            using var body = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = clientId,
                ["grant_type"] = "authorization_code",
                ["code"] = code,
                ["redirect_uri"] = redirect,
                ["code_verifier"] = verifier,
                ["scope"] = Scopes,
            });
            using var resp = await http.PostAsync(TokenEndpoint, body, ct).ConfigureAwait(false);
            var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                var (err, desc) = ReadError(json);
                throw new MicrosoftAuthException(ConsentHint(desc) ?? RegistrationHint(desc)
                    ?? $"Microsoft odrzucił logowanie ({err ?? ((int)resp.StatusCode).ToString()}).");
            }

            using var doc = JsonDocument.Parse(json);
            var refresh = doc.RootElement.TryGetProperty("refresh_token", out var r) ? r.GetString() : null;
            if (string.IsNullOrEmpty(refresh))
                throw new MicrosoftAuthException("Microsoft nie zwrócił tokenu odświeżania. Połącz konto ponownie.");
            var name = doc.RootElement.TryGetProperty("id_token", out var idt) ? AccountNameFromIdToken(idt.GetString()) : null;
            return new MicrosoftSignIn(refresh, name);
        }

        /// <summary>
        /// Nazwa konta z id_tokenu (preferred_username albo name). Token przyszedł bezpośrednio z serwera
        /// Microsoft przez HTTPS i służy tylko do wyświetlenia nazwy, więc podpis nie jest sprawdzany.
        /// </summary>
        internal static string? AccountNameFromIdToken(string? idToken)
        {
            var parts = idToken?.Split('.');
            if (parts is not { Length: 3 }) return null;
            try
            {
                var payload = parts[1].Replace('-', '+').Replace('_', '/');
                payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
                using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
                foreach (var claim in new[] { "preferred_username", "email", "name" })
                    if (doc.RootElement.TryGetProperty(claim, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s)
                        return s.Length > 120 ? s[..120] : s;
            }
            catch (FormatException) { }
            catch (JsonException) { }
            return null;
        }

        /// <summary>Kody AADSTS oznaczające, że organizacja wymaga zgody administratora na aplikację.</summary>
        internal static string? ConsentHint(string? description)
        {
            if (description == null) return null;
            if (description.Contains("AADSTS65001", StringComparison.Ordinal) || description.Contains("AADSTS90094", StringComparison.Ordinal) ||
                description.Contains("AADSTS90008", StringComparison.Ordinal) || description.Contains("AADSTS65004", StringComparison.Ordinal) ||
                description.Contains("admin", StringComparison.OrdinalIgnoreCase))
                return "Twoja organizacja wymaga zgody administratora na dostęp aplikacji do kalendarza. " +
                       "Poproś administratora o zgodę albo dodaj kalendarz jako link ICS opublikowany w Outlooku.";
            return null;
        }

        /// <summary>Typowe błędy złej rejestracji aplikacji w Entra.</summary>
        internal static string? RegistrationHint(string? description)
        {
            if (description == null) return null;
            if (description.Contains("AADSTS7000218", StringComparison.Ordinal))
                return "Aplikacja w Microsoft Entra jest zarejestrowana jako „Sieć Web”. Adres http://localhost musi być na platformie „Aplikacje mobilne i klasyczne”.";
            if (description.Contains("AADSTS50011", StringComparison.Ordinal))
                return "W rejestracji aplikacji brakuje adresu przekierowania http://localhost (platforma „Aplikacje mobilne i klasyczne”).";
            if (description.Contains("AADSTS700016", StringComparison.Ordinal))
                return "Nie znaleziono aplikacji o tym identyfikatorze. Sprawdź identyfikator aplikacji (klienta).";
            return null;
        }

        private static (string? Error, string? Description) ReadError(string json)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                string? S(string n) => doc.RootElement.TryGetProperty(n, out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
                return (S("error"), S("error_description"));
            }
            catch (JsonException) { return (null, null); }
        }
    }
}

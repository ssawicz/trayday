using System;
using System.Collections.Generic;
using System.Text.Json;

namespace CalendarFlyout.Core
{
    /// <summary>
    /// Sekrety (bloby DPAPI) trzymane tylko na tym komputerze (%LOCALAPPDATA%), osobno od preferencji
    /// w profilu Roaming. Klucz główny DPAPI wędruje z profilem mobilnym, więc sekrety w Roaming dawałoby
    /// się odszyfrować na każdym komputerze, na którym loguje się użytkownik.
    /// </summary>
    public sealed class LocalSecrets
    {
        /// <summary>Id kalendarza iCal -> zaszyfrowany adres.</summary>
        public Dictionary<string, string> CalendarUrls { get; set; } = new();
        public string GoogleClient { get; set; } = "";
        public string GoogleRefreshToken { get; set; } = "";
        public string MicrosoftRefreshToken { get; set; } = "";

        public bool IsEmpty =>
            CalendarUrls.Count == 0 && GoogleClient.Length == 0 && GoogleRefreshToken.Length == 0 && MicrosoftRefreshToken.Length == 0;
    }

    /// <summary>Przenoszenie sekretów między <see cref="AppSettings"/> a <see cref="LocalSecrets"/>.</summary>
    public static class SettingsSecrets
    {
        /// <summary>Sekrety z bieżących ustawień (pola Protected* nie trafiają do settings.json).</summary>
        public static LocalSecrets Extract(AppSettings s)
        {
            var r = new LocalSecrets
            {
                GoogleClient = s.Google?.ProtectedClient ?? "",
                GoogleRefreshToken = s.Google?.ProtectedRefreshToken ?? "",
                MicrosoftRefreshToken = s.Microsoft?.ProtectedRefreshToken ?? "",
            };
            foreach (var c in s.Calendars)
                if (!string.IsNullOrEmpty(c.ProtectedUrl)) r.CalendarUrls[c.Id] = c.ProtectedUrl;
            return r;
        }

        /// <summary>
        /// Wpisuje sekrety do ustawień. Wartość z <paramref name="primary"/> (secrets.json) ma pierwszeństwo,
        /// a z <paramref name="legacy"/> (stary settings.json) uzupełnia brakujące.
        /// </summary>
        public static void Apply(AppSettings s, LocalSecrets primary, LocalSecrets? legacy = null)
        {
            static string Pick(string a, string? b) => a.Length > 0 ? a : b ?? "";
            var g = Pick(primary.GoogleClient, legacy?.GoogleClient);
            var gr = Pick(primary.GoogleRefreshToken, legacy?.GoogleRefreshToken);
            if (s.Google != null || g.Length > 0 || gr.Length > 0)
            {
                s.Google ??= new GoogleAccountConfig();
                s.Google.ProtectedClient = g;
                s.Google.ProtectedRefreshToken = gr;
            }
            var mr = Pick(primary.MicrosoftRefreshToken, legacy?.MicrosoftRefreshToken);
            if (s.Microsoft != null || mr.Length > 0)
            {
                s.Microsoft ??= new MicrosoftAccountConfig();
                s.Microsoft.ProtectedRefreshToken = mr;
            }
            foreach (var c in s.Calendars)
            {
                if (primary.CalendarUrls.TryGetValue(c.Id, out var u) && u.Length > 0) c.ProtectedUrl = u;
                else if (legacy != null && legacy.CalendarUrls.TryGetValue(c.Id, out var lu)) c.ProtectedUrl = lu;
                else c.ProtectedUrl = "";
            }
        }

        /// <summary>Sekrety zapisane w settings.json przez wersje do 1.3.0 (pola Protected*). Pusty wynik, gdy ich nie ma.</summary>
        public static LocalSecrets ReadLegacy(string settingsJson)
        {
            var r = new LocalSecrets();
            try
            {
                using var doc = JsonDocument.Parse(settingsJson);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) return r;
                if (root.TryGetProperty("Calendars", out var cals) && cals.ValueKind == JsonValueKind.Array)
                    foreach (var c in cals.EnumerateArray())
                        if (Str(c, "Id") is { Length: > 0 } id && Str(c, "ProtectedUrl") is { Length: > 0 } url) r.CalendarUrls[id] = url;
                if (root.TryGetProperty("Google", out var g) && g.ValueKind == JsonValueKind.Object)
                {
                    r.GoogleClient = Str(g, "ProtectedClient") ?? "";
                    r.GoogleRefreshToken = Str(g, "ProtectedRefreshToken") ?? "";
                }
                if (root.TryGetProperty("Microsoft", out var m) && m.ValueKind == JsonValueKind.Object)
                    r.MicrosoftRefreshToken = Str(m, "ProtectedRefreshToken") ?? "";
            }
            catch (JsonException) { }
            return r;
        }

        private static string? Str(JsonElement e, string name) =>
            e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }
}

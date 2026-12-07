using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace CalendarFlyout.Core
{
    /// <summary>
    /// Sprawdza, czy na GitHubie jest nowsze wydanie. Tylko informacja: niczego nie pobiera ani nie instaluje.
    /// Zapytanie o listę wydań zawiera tylko nazwę i numer wersji programu w nagłówku User-Agent
    /// (GitHub API wymaga tego nagłówka).
    /// </summary>
    public static class UpdateCheck
    {
        public const string Repo = "ssawicz/trayday";
        public const string ReleasesApi = "https://api.github.com/repos/" + Repo + "/releases?per_page=10";

        /// <summary>Największa odpowiedź API, liczona po dekompresji (SEC-34).</summary>
        internal const int MaxBytes = 2_000_000;
        public const string ReleasesUrl = "https://github.com/" + Repo + "/releases";
        public const string ProjectUrl = "https://github.com/" + Repo;

        private static readonly Regex VersionRx = new(
            @"^v?(\d{1,5})\.(\d{1,5})\.(\d{1,5})(?:-([0-9A-Za-z.-]{1,40}))?(?:\+[0-9A-Za-z.-]+)?$",
            RegexOptions.CultureInvariant);

        public readonly record struct SemVer(int Major, int Minor, int Patch, string[] Pre)
        {
            public override string ToString() =>
                $"{Major}.{Minor}.{Patch}" + (Pre.Length > 0 ? "-" + string.Join('.', Pre) : "");
        }

        /// <summary>`1.2.3`, `v1.2.3` albo `1.2.3-rc1`; inne napisy dają null.</summary>
        public static SemVer? Parse(string? text)
        {
            if (text == null) return null;
            var m = VersionRx.Match(text.Trim());
            if (!m.Success) return null;
            int N(int i) => int.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture);
            var pre = m.Groups[4].Success ? m.Groups[4].Value.Split('.') : Array.Empty<string>();
            return new SemVer(N(1), N(2), N(3), pre);
        }

        private static readonly Regex TextNumber = new(@"^(.*\D)(\d+)$", RegexOptions.CultureInvariant);

        /// <summary>
        /// Porządek jak w SemVer (wydanie wstępne jest starsze od wydania o tym samym numerze), z jednym
        /// odstępstwem: `rc10` jest nowsze od `rc9`, bo liczba na końcu członu jest porównywana jako liczba.
        /// </summary>
        public static int Compare(SemVer a, SemVer b)
        {
            if (a.Major != b.Major) return a.Major.CompareTo(b.Major);
            if (a.Minor != b.Minor) return a.Minor.CompareTo(b.Minor);
            if (a.Patch != b.Patch) return a.Patch.CompareTo(b.Patch);
            if (a.Pre.Length == 0 || b.Pre.Length == 0) return (a.Pre.Length == 0 ? 1 : 0) - (b.Pre.Length == 0 ? 1 : 0);
            for (int i = 0; i < Math.Max(a.Pre.Length, b.Pre.Length); i++)
            {
                if (i >= a.Pre.Length) return -1;
                if (i >= b.Pre.Length) return 1;
                string x = a.Pre[i], y = b.Pre[i];
                if (x == y) continue;
                bool nx = long.TryParse(x, NumberStyles.None, CultureInfo.InvariantCulture, out var ix);
                bool ny = long.TryParse(y, NumberStyles.None, CultureInfo.InvariantCulture, out var iy);
                if (nx && ny) return ix.CompareTo(iy);
                if (nx != ny) return nx ? -1 : 1;
                var tx = TextNumber.Match(x);
                var ty = TextNumber.Match(y);
                if (tx.Success && ty.Success && tx.Groups[1].Value == ty.Groups[1].Value
                    && long.TryParse(tx.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var kx)
                    && long.TryParse(ty.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var ky)
                    && kx != ky)
                    return kx.CompareTo(ky);
                return string.CompareOrdinal(x, y) < 0 ? -1 : 1;
            }
            return 0;
        }

        /// <summary>
        /// Najnowsza wersja nowsza od <paramref name="current"/> z odpowiedzi API (JSON z listą wydań) albo null.
        /// Szkice są pomijane; wydania wstępne liczą się tylko dla kogoś, kto sam używa wydania wstępnego.
        /// </summary>
        public static string? NewerVersion(string current, string releasesJson)
        {
            var mine = Parse(current);
            if (mine == null) return null;
            bool wantPre = mine.Value.Pre.Length > 0;
            SemVer? best = null;
            using var doc = JsonDocument.Parse(releasesJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) throw new FormatException("Odpowiedź API nie jest listą.");
            foreach (var r in doc.RootElement.EnumerateArray())
            {
                if (r.ValueKind != JsonValueKind.Object) continue;
                if (r.TryGetProperty("draft", out var d) && d.ValueKind == JsonValueKind.True) continue;
                bool isPre = r.TryGetProperty("prerelease", out var p) && p.ValueKind == JsonValueKind.True;
                if (!r.TryGetProperty("tag_name", out var t) || t.ValueKind != JsonValueKind.String) continue;
                var v = Parse(t.GetString());
                if (v == null) continue;
                if ((isPre || v.Value.Pre.Length > 0) && !wantPre) continue;
                if (Compare(v.Value, mine.Value) <= 0) continue;
                if (best == null || Compare(v.Value, best.Value) > 0) best = v;
            }
            return best?.ToString();
        }

        /// <summary>Pyta GitHuba o wydania. Zwraca nowszą wersję, null (brak nowszej) albo rzuca przy błędzie sieci/odpowiedzi.</summary>
        public static async Task<string?> FetchNewerAsync(HttpClient http, string current, CancellationToken ct)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, ReleasesApi);
            req.Headers.Accept.ParseAdd("application/vnd.github+json");
            // numer wersji tylko tutaj, nie we wspólnym kliencie (SEC-37)
            if (Parse(current) is { } cv) req.Headers.UserAgent.ParseAdd($"TrayDay/{cv.Major}.{cv.Minor}.{cv.Patch}");
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(15));
            using var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
            res.EnsureSuccessStatusCode();
            // Lista 10 wydań to kilkanaście KB. Limit liczony na odczytanych bajtach, bo przy odpowiedzi
            // chunked albo skompresowanej Content-Length nie mówi, ile danych przyjdzie (SEC-34).
            if (res.Content.Headers.ContentLength is > MaxBytes) throw new FormatException("Odpowiedź API jest za duża.");
            await using var s = await res.Content.ReadAsStreamAsync(cts.Token).ConfigureAwait(false);
            using var ms = new System.IO.MemoryStream();
            var buf = new byte[16384];
            int n;
            while ((n = await s.ReadAsync(buf, cts.Token).ConfigureAwait(false)) > 0)
            {
                ms.Write(buf, 0, n);
                if (ms.Length > MaxBytes) throw new FormatException("Odpowiedź API jest za duża.");
            }
            return NewerVersion(current, System.Text.Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length));
        }
    }
}

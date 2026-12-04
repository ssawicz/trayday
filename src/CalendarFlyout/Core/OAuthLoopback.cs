using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web;

namespace CalendarFlyout.Core
{
    /// <summary>
    /// Odbiór kodu autoryzacji OAuth przez przekierowanie na lokalny port (aplikacje desktopowe, RFC 8252).
    /// Nasłuch tylko na adresach pętli zwrotnej, jedna udana odpowiedź, parametr state sprawdzany w stałym czasie.
    /// Wspólne dla Google (127.0.0.1) i Microsoft (localhost, który przeglądarka może otworzyć przez IPv4 albo IPv6).
    /// </summary>
    internal sealed class OAuthLoopback : IDisposable
    {
        private readonly List<TcpListener> _listeners = new();

        public int Port { get; }

        private OAuthLoopback(bool alsoIpv6)
        {
            // Ten sam port na 127.0.0.1 i ::1. Gdy na IPv6 jest zajęty (rzadkie), próbujemy inny.
            for (int attempt = 0; ; attempt++)
            {
                var v4 = new TcpListener(IPAddress.Loopback, 0);
                v4.Start();
                int port = ((IPEndPoint)v4.LocalEndpoint).Port;
                if (!alsoIpv6 || !Socket.OSSupportsIPv6)
                {
                    _listeners.Add(v4);
                    Port = port;
                    return;
                }
                try
                {
                    var v6 = new TcpListener(IPAddress.IPv6Loopback, port);
                    v6.Start();
                    _listeners.Add(v4);
                    _listeners.Add(v6);
                    Port = port;
                    return;
                }
                catch (SocketException) when (attempt < 5)
                {
                    v4.Stop();
                }
                catch (SocketException)
                {
                    // bez IPv6 też zadziała, jeśli przeglądarka wybierze 127.0.0.1
                    _listeners.Add(v4);
                    Port = port;
                    return;
                }
            }
        }

        /// <summary>Tylko 127.0.0.1 (Google).</summary>
        public static OAuthLoopback StartIpv4() => new(alsoIpv6: false);

        /// <summary>127.0.0.1 i ::1 na tym samym porcie (Microsoft wymaga adresu http://localhost).</summary>
        public static OAuthLoopback StartDualStack() => new(alsoIpv6: true);

        /// <summary>
        /// Czeka na przekierowanie z kodem. Ignoruje żądania bez parametrów (np. favicon) i ze złym state.
        /// Błąd zwrócony przez serwer logowania zamienia na wyjątek z <paramref name="onError"/>.
        /// </summary>
        public async Task<string> WaitForCodeAsync(string expectedState, string successMessage,
            Func<string, string?, Exception> onError, CancellationToken ct)
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var pending = _listeners.ToDictionary(l => l, l => l.AcceptTcpClientAsync(stop.Token).AsTask());
            try
            {
                while (true)
                {
                    var done = await Task.WhenAny(pending.Values).ConfigureAwait(false);
                    var listener = pending.First(p => p.Value == done).Key;
                    using var tcp = await done.ConfigureAwait(false);
                    pending[listener] = listener.AcceptTcpClientAsync(stop.Token).AsTask();

                    using var stream = tcp.GetStream();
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
                        await RespondAsync(stream, 200, "Logowanie nie powiodło się. Możesz zamknąć to okno i wrócić do programu.", ct).ConfigureAwait(false);
                        throw onError(error, q["error_description"]);
                    }
                    var code = q["code"];
                    if (string.IsNullOrEmpty(code))
                    {
                        await RespondAsync(stream, 400, "Brak kodu autoryzacji.", ct).ConfigureAwait(false);
                        continue;
                    }
                    await RespondAsync(stream, 200, successMessage, ct).ConfigureAwait(false);
                    return code;
                }
            }
            finally
            {
                stop.Cancel();
                // pozostałe oczekiwania na połączenie kończą się anulowaniem; ich wyjątków nikt nie potrzebuje
                foreach (var t in pending.Values) _ = t.ContinueWith(x => _ = x.Exception, TaskContinuationOptions.OnlyOnFaulted);
            }
        }

        public void Dispose()
        {
            foreach (var l in _listeners) l.Stop();
        }

        // ------------------------------------------------------------------ PKCE i losowe wartości

        public static string RandomToken(int bytes) => Base64Url(RandomNumberGenerator.GetBytes(bytes));

        /// <summary>code_challenge dla metody S256.</summary>
        public static string Challenge(string verifier) => Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

        public static string Base64Url(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        // ------------------------------------------------------------------ HTTP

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
            // prosta strona w kolorach systemu (jasny/ciemny), bez zewnętrznych zasobów
            var html = "<!doctype html><html lang=\"pl\"><head><meta charset=\"utf-8\"><meta name=\"color-scheme\" content=\"light dark\">" +
                       "<title>TrayDay</title></head>" +
                       "<body style=\"font-family:'Segoe UI Variable Text','Segoe UI',sans-serif;margin:48px\">" +
                       "<h2 style=\"font-weight:500\">" + WebUtility.HtmlEncode(message) + "</h2></body></html>";
            var bytes = Encoding.UTF8.GetBytes(html);
            var reason = status == 200 ? "OK" : status == 404 ? "Not Found" : "Bad Request";
            var head = $"HTTP/1.1 {status} {reason}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {bytes.Length}\r\n" +
                       "Cache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(head), ct).ConfigureAwait(false);
            await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
        }
    }
}

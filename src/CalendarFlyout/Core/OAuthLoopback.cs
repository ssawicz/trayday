using System;
using System.Collections.Generic;
using System.IO;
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

        /// <summary>Ile razy szukamy portu wolnego jednocześnie na 127.0.0.1 i ::1.</summary>
        internal const int MaxAttempts = 30;

        /// <param name="portForAttempt">Tylko dla testów: port do próby nr N (0 = wybiera system).</param>
        internal OAuthLoopback(bool alsoIpv6, Func<int, int>? portForAttempt = null)
        {
            // Ten sam port na 127.0.0.1 i ::1. Gdy na IPv6 jest zajęty, próbujemy inny port. Nie przechodzimy
            // po cichu na sam IPv4: przeglądarka otwierająca http://localhost mogłaby wysłać kod do obcego
            // procesu nasłuchującego na [::1] pod tym portem (SEC-21).
            for (int attempt = 0; ; attempt++)
            {
                var v4 = new TcpListener(IPAddress.Loopback, portForAttempt?.Invoke(attempt) ?? 0) { ExclusiveAddressUse = true };
                try { v4.Start(); }
                catch (SocketException ex) when (portForAttempt != null && ex.SocketErrorCode == SocketError.AddressAlreadyInUse && attempt + 1 < MaxAttempts) { continue; }
                int port = ((IPEndPoint)v4.LocalEndpoint).Port;
                if (!alsoIpv6 || !Socket.OSSupportsIPv6)
                {
                    _listeners.Add(v4);
                    Port = port;
                    return;
                }
                try
                {
                    var v6 = new TcpListener(IPAddress.IPv6Loopback, port) { ExclusiveAddressUse = true };
                    v6.Start();
                    _listeners.Add(v4);
                    _listeners.Add(v6);
                    Port = port;
                    return;
                }
                catch (SocketException ex) when (ex.SocketErrorCode == SocketError.AddressNotAvailable)
                {
                    // w systemie nie ma adresu ::1, więc nikt inny też na nim nie nasłuchuje
                    _listeners.Add(v4);
                    Port = port;
                    return;
                }
                catch (SocketException ex) when (ex.SocketErrorCode is SocketError.AddressAlreadyInUse or SocketError.AccessDenied)
                {
                    v4.Stop();
                    if (attempt + 1 >= MaxAttempts)
                        throw new IOException("Nie udało się otworzyć lokalnego portu logowania (IPv4 i IPv6).", ex);
                }
                catch
                {
                    v4.Stop();
                    throw;
                }
            }
        }

        /// <summary>Tylko 127.0.0.1 (Google).</summary>
        public static OAuthLoopback StartIpv4() => new(alsoIpv6: false);

        /// <summary>127.0.0.1 i ::1 na tym samym porcie (Microsoft wymaga adresu http://localhost).</summary>
        /// <exception cref="IOException">Nie ma portu wolnego na obu adresach.</exception>
        public static OAuthLoopback StartDualStack() => new(alsoIpv6: true);

        /// <summary>Ile połączeń obsługujemy naraz. Kolejne są od razu zamykane.</summary>
        private const int MaxConcurrent = 8;

        /// <summary>
        /// Czeka na przekierowanie z kodem. Ignoruje żądania bez parametrów (np. favicon) i ze złym state.
        /// Błąd zwrócony przez serwer logowania zamienia na wyjątek z <paramref name="onError"/>.
        /// Połączenia są obsługiwane równolegle i niezależnie: bezczynne, zerwane albo błędne połączenie
        /// (np. innego procesu albo „preconnect” przeglądarki) nie kończy logowania (SEC-20).
        /// Po otrzymaniu kodu nasłuch jest od razu zamykany.
        /// </summary>
        public async Task<string> WaitForCodeAsync(string expectedState, string successMessage,
            Func<string, string?, Exception> onError, CancellationToken ct)
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var result = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var slots = new SemaphoreSlim(MaxConcurrent); // bez Dispose: obsługa połączenia może skończyć się później
            using var reg = stop.Token.Register(() => result.TrySetCanceled(ct.IsCancellationRequested ? ct : stop.Token));
            var loops = _listeners.Select(AcceptLoopAsync).ToArray();
            try
            {
                return await result.Task.ConfigureAwait(false);
            }
            finally
            {
                stop.Cancel();
                foreach (var l in _listeners) l.Stop(); // nie czekamy na Dispose po wymianie kodu na tokeny
                try { await Task.WhenAll(loops).ConfigureAwait(false); } catch { }
            }

            async Task AcceptLoopAsync(TcpListener l)
            {
                while (!stop.IsCancellationRequested)
                {
                    TcpClient tcp;
                    try { tcp = await l.AcceptTcpClientAsync(stop.Token).ConfigureAwait(false); }
                    catch (Exception) when (stop.IsCancellationRequested) { return; }
                    catch (SocketException) { continue; }
                    catch (ObjectDisposedException) { return; }
                    if (!slots.Wait(0)) { tcp.Dispose(); continue; }
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            using (tcp)
                            {
                                var code = await HandleOneAsync(tcp, expectedState, successMessage, onError, stop.Token).ConfigureAwait(false);
                                if (code != null) result.TrySetResult(code);
                            }
                        }
                        catch (OperationCanceledException) when (!stop.IsCancellationRequested) { } // limit czasu na jedno połączenie
                        catch (IOException) { }
                        catch (SocketException) { }
                        catch (ObjectDisposedException) { }
                        catch (Exception ex) when (!stop.IsCancellationRequested) { result.TrySetException(ex); } // wyjątek z onError po poprawnym state
                        catch (Exception) { }
                        finally { slots.Release(); }
                    });
                }
            }
        }

        /// <summary>Obsługuje jedno połączenie. Zwraca kod albo null, gdy żądanie trzeba pominąć.</summary>
        private static async Task<string?> HandleOneAsync(TcpClient tcp, string expectedState, string successMessage,
            Func<string, string?, Exception> onError, CancellationToken ct)
        {
            using var stream = tcp.GetStream();
            var requestLine = await ReadRequestLineAsync(stream, ct).ConfigureAwait(false);

            // "GET /?code=...&state=... HTTP/1.1"
            var parts = requestLine.Split(' ');
            if (parts.Length < 2 || parts[0] != "GET")
            {
                await RespondAsync(stream, 400, "Nieprawidłowe żądanie.", ct).ConfigureAwait(false);
                return null;
            }
            var target = parts[1];
            var qIdx = target.IndexOf('?');
            if (qIdx < 0)
            {
                await RespondAsync(stream, 404, "", ct).ConfigureAwait(false); // np. /favicon.ico
                return null;
            }
            var q = HttpUtility.ParseQueryString(target[(qIdx + 1)..]);
            if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(q["state"] ?? ""), Encoding.ASCII.GetBytes(expectedState)))
            {
                await RespondAsync(stream, 400, "Niezgodny parametr state. Zamknij to okno i spróbuj ponownie.", ct).ConfigureAwait(false);
                return null;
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
                return null;
            }
            await RespondAsync(stream, 200, successMessage, ct).ConfigureAwait(false);
            return code;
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
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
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

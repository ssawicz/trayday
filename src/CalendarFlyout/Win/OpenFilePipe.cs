using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CalendarFlyout.Core;

namespace CalendarFlyout.Win
{
    /// <summary>
    /// Przekazanie ścieżki pliku .ics z drugiego uruchomienia programu (dwuklik pliku, „Otwórz za pomocą”)
    /// do działającej instancji. Potok ma nazwę z SID i jest dostępny tylko dla bieżącego konta
    /// (PipeOptions.CurrentUserOnly po obu stronach: serwer ustawia takie uprawnienia, a klient sprawdza,
    /// czy potok założył ten sam użytkownik, więc obcy proces z innego konta nie przejmie ścieżki).
    /// Odbiorca i tak sprawdza ścieżkę od nowa (IcsFile.TryValidatePath).
    /// </summary>
    internal sealed class OpenFilePipe : IDisposable
    {
        private const int MaxMessageBytes = IcsFile.MaxPathLength * 4;
        private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(3);

        private readonly string _name;
        private readonly Action<string> _onPath;
        private readonly CancellationTokenSource _cts = new();

        public OpenFilePipe(string name, Action<string> onPath)
        {
            _name = name;
            _onPath = onPath;
        }

        public void Start() => _ = Task.Run(LoopAsync);

        private async Task LoopAsync()
        {
            var ct = _cts.Token;
            while (!ct.IsCancellationRequested)
            {
                NamedPipeServerStream server;
                try
                {
                    // FirstPipeInstance: jeśli potok o tej nazwie już istnieje (inny proces), nie dołączamy do niego
                    server = new NamedPipeServerStream(_name, PipeDirection.In, 1, PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | PipeOptions.FirstPipeInstance);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    ErrorLog.Write(ex); // otwieranie plików z Eksploratora nie zadziała; reszta programu tak
                    return;
                }

                using (server)
                {
                    try
                    {
                        await server.WaitForConnectionAsync(ct).ConfigureAwait(false);
                        var path = await ReadMessageAsync(server, ct).ConfigureAwait(false);
                        if (path != null) _onPath(path);
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
                    catch (Exception ex) when (ex is IOException or OperationCanceledException or DecoderFallbackException)
                    {
                        // klient się rozłączył albo nie zmieścił się w czasie: czekamy na następnego
                    }
                }
            }
        }

        private static async Task<string?> ReadMessageAsync(Stream s, CancellationToken ct)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(ReadTimeout);
            var buf = new byte[MaxMessageBytes + 1];
            int total = 0, n;
            while (total < buf.Length && (n = await s.ReadAsync(buf.AsMemory(total), timeout.Token).ConfigureAwait(false)) > 0)
                total += n;
            if (total == 0 || total > MaxMessageBytes) return null;
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(buf, 0, total);
        }

        /// <summary>Wysyła ścieżkę do działającej instancji; false, gdy się nie udało (instancja jeszcze startuje, brak potoku).</summary>
        public static bool Send(string name, string path)
        {
            var bytes = Encoding.UTF8.GetBytes(path);
            if (bytes.Length == 0 || bytes.Length > MaxMessageBytes) return false;
            try
            {
                using var client = new NamedPipeClientStream(".", name, PipeDirection.Out, PipeOptions.CurrentUserOnly);
                client.Connect(3000);
                client.Write(bytes, 0, bytes.Length);
                client.Flush();
                return true;
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException)
            {
                ErrorLog.Write(ex);
                return false;
            }
        }

        public void Dispose()
        {
            _cts.Cancel();
            _cts.Dispose();
        }
    }
}

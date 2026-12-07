using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CalendarFlyout.Core;
using CalendarFlyout.Win;

namespace CalendarFlyout.UI
{
    public partial class SettingsWindow
    {
        private CancellationTokenSource? _googleCts;

        private void RenderGoogle()
        {
            if (!_google.HasClient)
            {
                GoogleStatus.Text = "Konto Google nie jest skonfigurowane";
                GoogleHint.Text = "Krok 1 z 2: wczytaj plik client_secret_….json z Google Cloud (klient OAuth typu „Aplikacja komputerowa”). Jak go utworzyć, opisuje strona github.com/ssawicz/trayday.";
            }
            else if (!_google.IsConnected)
            {
                GoogleStatus.Text = "Konto Google nie jest połączone";
                // bez nawyku omijania ostrzeżenia: najpierw sprawdzenie nazwy projektu (SEC-33)
                GoogleHint.Text = "Krok 2 z 2: kliknij „Połącz konto Google” i zaloguj się w przeglądarce. Google pokaże ostrzeżenie o niezweryfikowanej aplikacji. " +
                                  "Kontynuuj („Zaawansowane”, „Przejdź do …”) tylko wtedy, gdy nazwa aplikacji na tym ekranie to Twój własny projekt Google Cloud z kroku 1.";
            }
            else
            {
                GoogleStatus.Text = "Połączono: " + (_google.AccountName ?? "konto Google");
                GoogleHint.Text = "Zaznacz kalendarze, które mają się pokazywać. Wydarzenia dodasz przyciskiem + w panelu, do kalendarzy z prawem zapisu.";
            }

            GoogleConnectButton.IsEnabled = _google.HasClient;
            GoogleConnectButton.Content = _google.IsConnected ? "Połącz ponownie" : "Połącz konto Google";
            GoogleSyncButton.IsEnabled = _google.IsConnected;
            GoogleDisconnectButton.IsEnabled = _google.IsConnected;

            GoogleList.Items.Clear();
            foreach (var c in _google.Calendars)
            {
                // pole wyboru zawiera cały wiersz (kreska koloru + nazwa), więc klik w nazwę też przełącza
                var check = new CheckBox
                {
                    IsChecked = c.Enabled,
                    VerticalAlignment = VerticalAlignment.Center,
                    Content = CalendarRow(c.Name, c.Color, c.CanWrite ? null : "tylko odczyt", padded: false),
                };
                var id = c.Id;
                check.Checked += async (_, _) => await ToggleGoogle(id, true);
                check.Unchecked += async (_, _) => await ToggleGoogle(id, false);
                GoogleList.Items.Add(new ListBoxItem { Content = check, Focusable = false });
            }
        }

        private async Task ToggleGoogle(string id, bool enabled)
        {
            try
            {
                _google.SetEnabled(id, enabled);
                await _onChanged();
            }
            catch (Exception ex) { ErrorLog.Write(ex); GoogleFail("Nie udało się zapisać wyboru."); }
        }

        private async void GoogleImport_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Plik klienta OAuth z Google Cloud",
                Filter = "Plik JSON (*.json)|*.json",
                CheckFileExists = true,
            };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                var info = new FileInfo(dlg.FileName);
                if (info.Length > 64 * 1024) { GoogleFail("To nie jest plik klienta OAuth (za duży)."); return; }
                bool revoked = await _google.ImportClientJsonAsync(File.ReadAllText(dlg.FileName));
                if (revoked)
                    GoogleOk("Wczytano dane klienta (zapisane zaszyfrowane). Plik .json możesz teraz usunąć z dysku. Teraz kliknij „Połącz konto Google”.");
                else
                    GoogleFail("Wczytano dane klienta, ale Google nie potwierdził unieważnienia poprzedniego połączenia. Odbierz dostęp ręcznie na myaccount.google.com/connections, potem kliknij „Połącz konto Google”.");
                await _onChanged();
            }
            catch (FormatException ex) { GoogleFail(ex.Message); }
            catch (System.Text.Json.JsonException) { GoogleFail("Plik nie jest poprawnym JSON-em."); }
            catch (Exception ex) { ErrorLog.Write(ex); GoogleFail("Nie udało się wczytać pliku."); }
            RenderGoogle();
        }

        private async void GoogleConnect_Click(object sender, RoutedEventArgs e)
        {
            _googleCts?.Cancel();
            _googleCts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            SetGoogleBusy(true);
            GoogleOk("Otwieram przeglądarkę… Zaloguj się i zaznacz oba uprawnienia. Czekam do 5 minut.");
            try
            {
                await _google.ConnectAsync(_googleCts.Token);
                GoogleOk("Połączono. Zaznacz kalendarze, które mają się pokazywać.");
                await _onChanged();
            }
            catch (OperationCanceledException) { GoogleFail("Przerwano lub minął czas na zalogowanie."); }
            catch (GoogleAuthException ex) { GoogleFail(ex.Message); }
            catch (GoogleApiException ex) { GoogleFail("Google API: " + ex.Message + ApiHint(ex)); }
            catch (Exception ex) { ErrorLog.Write(ex); GoogleFail("Błąd połączenia: " + ex.GetType().Name); }
            finally { SetGoogleBusy(false); RenderGoogle(); }
        }

        private async void GoogleSync_Click(object sender, RoutedEventArgs e)
        {
            SetGoogleBusy(true);
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(40));
                await _google.SyncCalendarListAsync(cts.Token);
                GoogleOk("Lista kalendarzy odświeżona.");
                await _onChanged();
            }
            catch (GoogleAuthException ex) { GoogleFail(ex.Message); }
            catch (GoogleApiException ex) { GoogleFail("Google API: " + ex.Message + ApiHint(ex)); }
            catch (Exception ex) { ErrorLog.Write(ex); GoogleFail("Błąd: " + ex.GetType().Name); }
            finally { SetGoogleBusy(false); RenderGoogle(); }
        }

        private async void GoogleDisconnect_Click(object sender, RoutedEventArgs e)
        {
            var r = MessageBox.Show(this, "Rozłączyć konto Google? Spróbuję unieważnić dostęp w Google i usunę token oraz pobrane wydarzenia z komputera.",
                "Rozłącz konto", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (r != MessageBoxResult.Yes) return;
            SetGoogleBusy(true);
            try
            {
                if (await _google.DisconnectAsync())
                    GoogleOk("Rozłączono, dostęp w Google unieważniony.");
                else
                    GoogleFail("Rozłączono na tym komputerze, ale Google nie potwierdził unieważnienia. Odbierz dostęp ręcznie na myaccount.google.com/connections.");
                await _onChanged();
            }
            catch (Exception ex) { ErrorLog.Write(ex); GoogleFail("Błąd rozłączania."); }
            finally { SetGoogleBusy(false); RenderGoogle(); }
        }

        private static string ApiHint(GoogleApiException ex) =>
            ex.Status == 403 ? " (sprawdź, czy w projekcie Google Cloud włączono Google Calendar API)" : "";

        private void SetGoogleBusy(bool busy)
        {
            GoogleImportButton.IsEnabled = !busy;
            GoogleConnectButton.IsEnabled = !busy && _google.HasClient;
            GoogleSyncButton.IsEnabled = !busy && _google.IsConnected;
            GoogleDisconnectButton.IsEnabled = !busy && _google.IsConnected;
        }

        private void GoogleFail(string msg) { GoogleMessage.SetResourceReference(TextBlock.ForegroundProperty, "SystemFillColorCriticalBrush"); GoogleMessage.Text = msg; }
        private void GoogleOk(string msg) { GoogleMessage.SetResourceReference(TextBlock.ForegroundProperty, "SystemFillColorSuccessBrush"); GoogleMessage.Text = msg; }
    }
}

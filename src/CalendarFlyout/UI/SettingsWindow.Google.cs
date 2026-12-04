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
                GoogleStatus.Text = "Konto Google: nie skonfigurowano";
                GoogleHint.Text = "Krok 1: wczytaj plik client_secret_….json pobrany z Google Cloud (klient OAuth typu „Aplikacja komputerowa”). Instrukcja jest w README.md.";
            }
            else if (!_google.IsConnected)
            {
                GoogleStatus.Text = "Konto Google: niepołączone";
                GoogleHint.Text = "Krok 2: kliknij „Połącz konto Google” i zaloguj się w przeglądarce. Jeśli Google pokaże ostrzeżenie o niezweryfikowanej aplikacji, to Twój własny projekt: Zaawansowane → Przejdź do aplikacji.";
            }
            else
            {
                GoogleStatus.Text = "Połączono: " + (_google.AccountName ?? "konto Google");
                GoogleHint.Text = "Zaznacz kalendarze do pokazania. Wydarzenia możesz dodawać w kalendarzach z prawem zapisu (przycisk + w kalendarzu).";
            }

            GoogleConnectButton.IsEnabled = _google.HasClient;
            GoogleConnectButton.Content = _google.IsConnected ? "Połącz ponownie" : "Połącz konto Google";
            GoogleSyncButton.IsEnabled = _google.IsConnected;
            GoogleDisconnectButton.IsEnabled = _google.IsConnected;

            GoogleList.Items.Clear();
            foreach (var c in _google.Calendars)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 3, 4, 3) };
                var check = new CheckBox { IsChecked = c.Enabled, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
                var id = c.Id;
                check.Checked += async (_, _) => await ToggleGoogle(id, true);
                check.Unchecked += async (_, _) => await ToggleGoogle(id, false);
                row.Children.Add(check);
                row.Children.Add(new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 0, 8, 0), Background = SafeBrush(c.Color), VerticalAlignment = VerticalAlignment.Center });
                row.Children.Add(new TextBlock { Text = c.Name, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center });
                if (!c.CanWrite) row.Children.Add(new TextBlock { Text = "  (tylko odczyt)", Foreground = Brushes.Gray, VerticalAlignment = VerticalAlignment.Center });
                GoogleList.Items.Add(new ListBoxItem { Content = row, Focusable = false });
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

        private void GoogleImport_Click(object sender, RoutedEventArgs e)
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
                _google.ImportClientJson(File.ReadAllText(dlg.FileName));
                GoogleOk("Wczytano dane klienta (zapisane zaszyfrowane). Plik .json możesz teraz usunąć z dysku. Teraz kliknij „Połącz konto Google”.");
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
            var r = MessageBox.Show(this, "Rozłączyć konto Google? Token dostępu zostanie unieważniony w Google i usunięty z komputera.",
                "Rozłącz konto", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (r != MessageBoxResult.Yes) return;
            SetGoogleBusy(true);
            try
            {
                await _google.DisconnectAsync();
                GoogleOk("Rozłączono.");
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

        private void GoogleFail(string msg) { GoogleMessage.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x99, 0x80)); GoogleMessage.Text = msg; }
        private void GoogleOk(string msg) { GoogleMessage.Foreground = new SolidColorBrush(Color.FromRgb(0x8C, 0xE0, 0x9C)); GoogleMessage.Text = msg; }
    }
}

using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using CalendarFlyout.Core;
using CalendarFlyout.Win;

namespace CalendarFlyout.UI
{
    public partial class SettingsWindow
    {
        private CancellationTokenSource? _msCts;

        private void RenderMicrosoft()
        {
            MsClientIdBox.Text = _microsoft.HasBuiltInClientId && _microsoft.ClientId == MicrosoftAuth.DefaultClientId ? "" : _microsoft.ClientId;
            MsClientIdHint.Text = _microsoft.HasBuiltInClientId
                ? "Zostaw puste, żeby użyć aplikacji TrayDay. Własny identyfikator przydaje się, gdy organizacja dopuszcza tylko swoje aplikacje."
                : "Jednorazowo zarejestruj aplikację w Microsoft Entra i wklej tu jej identyfikator. Jak to zrobić, opisuje strona github.com/ssawicz/trayday.";

            if (!_microsoft.IsConnected)
            {
                MsStatus.Text = "Konto Microsoft nie jest połączone";
                MsHint.Text = "Kliknij „Połącz konto Microsoft” i zaloguj się w przeglądarce kontem Outlook.com, Microsoft 365 albo szkolnym. " +
                              "Program dostanie tylko odczyt kalendarzy, więc pokaże też spotkania z Teams z przyciskiem „Dołącz”.";
            }
            else
            {
                MsStatus.Text = "Połączono: " + (_microsoft.AccountName ?? "konto Microsoft");
                MsHint.Text = "Zaznacz kalendarze, które mają się pokazywać. Dostęp odbierzesz też na stronie konta Microsoft, w sekcji aplikacji z dostępem.";
            }

            MsConnectButton.Content = _microsoft.IsConnected ? "Połącz ponownie" : "Połącz konto Microsoft";
            MsSyncButton.IsEnabled = _microsoft.IsConnected;
            MsDisconnectButton.IsEnabled = _microsoft.IsConnected;

            MsList.Items.Clear();
            foreach (var c in _microsoft.Calendars)
            {
                var check = new CheckBox
                {
                    IsChecked = c.Enabled,
                    VerticalAlignment = VerticalAlignment.Center,
                    Content = CalendarRow(c.Name, c.Color, null, padded: false),
                };
                var id = c.Id;
                check.Checked += async (_, _) => await ToggleMicrosoft(id, true);
                check.Unchecked += async (_, _) => await ToggleMicrosoft(id, false);
                MsList.Items.Add(new ListBoxItem { Content = check, Focusable = false });
            }
        }

        private async Task ToggleMicrosoft(string id, bool enabled)
        {
            try
            {
                _microsoft.SetEnabled(id, enabled);
                await _onChanged();
            }
            catch (Exception ex) { ErrorLog.Write(ex); MsFail("Nie udało się zapisać wyboru."); }
        }

        private async void MsConnect_Click(object sender, RoutedEventArgs e)
        {
            try { _microsoft.SetClientId(MsClientIdBox.Text); }
            catch (FormatException ex) { MsFail(ex.Message); return; }
            if (!MicrosoftAuth.IsValidClientId(_microsoft.ClientId)) { MsFail("Wklej identyfikator aplikacji (klienta) z Microsoft Entra."); return; }

            _msCts?.Cancel();
            _msCts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            SetMsBusy(true);
            MsOk("Otwieram przeglądarkę. Zaloguj się i zatwierdź dostęp do kalendarzy. Czekam do 5 minut; jeśli przeglądarka pokazała błąd, zamknij to okno ustawień.");
            try
            {
                await _microsoft.ConnectAsync(_msCts.Token);
                MsOk("Połączono. Zaznacz kalendarze, które mają się pokazywać.");
                await _onChanged();
            }
            catch (OperationCanceledException) { MsFail("Przerwano albo minął czas na zalogowanie."); }
            catch (MicrosoftAuthException ex) { MsFail(ex.Message); }
            catch (MicrosoftApiException ex) { MsFail("Microsoft Graph: " + ex.Message); }
            catch (Exception ex) { ErrorLog.Write(ex); MsFail("Błąd połączenia: " + ex.GetType().Name); }
            finally { SetMsBusy(false); RenderMicrosoft(); }
        }

        private async void MsSync_Click(object sender, RoutedEventArgs e)
        {
            SetMsBusy(true);
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(40));
                await _microsoft.SyncCalendarListAsync(cts.Token);
                MsOk("Lista kalendarzy odświeżona.");
                await _onChanged();
            }
            catch (MicrosoftAuthException ex) { MsFail(ex.Message); }
            catch (MicrosoftApiException ex) { MsFail("Microsoft Graph: " + ex.Message); }
            catch (Exception ex) { ErrorLog.Write(ex); MsFail("Błąd: " + ex.GetType().Name); }
            finally { SetMsBusy(false); RenderMicrosoft(); }
        }

        private async void MsDisconnect_Click(object sender, RoutedEventArgs e)
        {
            var r = MessageBox.Show(this,
                "Rozłączyć konto Microsoft? Token i pobrane wydarzenia zostaną usunięte z komputera. " +
                "Żeby całkiem odebrać aplikacji dostęp, usuń ją też na stronie konta Microsoft (aplikacje z dostępem do konta).",
                "Rozłącz konto", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (r != MessageBoxResult.Yes) return;
            var consentUrl = MicrosoftAuth.ConsentPageUrl(_microsoft.IsPersonal); // przed Disconnect, który kasuje typ konta
            bool done = false;
            try
            {
                _microsoft.Disconnect();
                MsOk("Rozłączono.");
                done = true;
                await _onChanged();
            }
            catch (Exception ex) { ErrorLog.Write(ex); MsFail("Błąd rozłączania."); }
            finally { RenderMicrosoft(); }
            if (!done) return;
            // Microsoft nie pozwala aplikacji desktopowej unieważnić tokenu: dostęp odbiera się na stronie konta (SEC-31).
            if (consentUrl != null)
            {
                if (MessageBox.Show(this, "Otworzyć stronę konta Microsoft, aby odebrać aplikacji dostęp?", "Odbierz dostęp",
                        MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                    App.OpenUrl(consentUrl);
            }
            else
            {
                MessageBox.Show(this, "Dostęp aplikacji odbierzesz na stronie konta Microsoft: " + MicrosoftAuth.PersonalConsentUrl +
                    " (konto prywatne) albo " + MicrosoftAuth.WorkConsentUrl + " (konto służbowe lub szkolne).",
                    "Odbierz dostęp", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void SetMsBusy(bool busy)
        {
            MsConnectButton.IsEnabled = !busy;
            MsClientIdBox.IsEnabled = !busy;
            MsSyncButton.IsEnabled = !busy && _microsoft.IsConnected;
            MsDisconnectButton.IsEnabled = !busy && _microsoft.IsConnected;
        }

        private void MsFail(string msg) { MsMessage.SetResourceReference(TextBlock.ForegroundProperty, "SystemFillColorCriticalBrush"); MsMessage.Text = msg; }
        private void MsOk(string msg) { MsMessage.SetResourceReference(TextBlock.ForegroundProperty, "SystemFillColorSuccessBrush"); MsMessage.Text = msg; }
    }
}

using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using CalendarFlyout.Core;
using CalendarFlyout.Win;

namespace CalendarFlyout.UI
{
    /// <summary>
    /// Szczegóły jednego wydarzenia z agendy. Zmiana i usunięcie tylko dla wydarzeń Google, których organizatorem jest
    /// kalendarz z prawem zapisu (GoogleHub.CanEdit); pozostałe można otworzyć w Google Kalendarzu albo w Outlooku.
    /// </summary>
    public partial class EventDetailsWindow : Window
    {
        private readonly CalEvent _event;
        private readonly GoogleHub _google;
        private readonly Action<CalEvent> _edit;
        private readonly Func<Task> _onChanged;
        private readonly string? _webLink;
        private readonly string? _joinUrl;

        internal EventDetailsWindow(CalEvent ev, GoogleHub google, Action<CalEvent> edit, Func<Task> onChanged)
        {
            InitializeComponent();
            _event = ev;
            _google = google;
            _edit = edit;
            _onChanged = onChanged;

            var (r, g, b) = SafeColor.Rgb(ev.Color);
            ColorBar.Background = new SolidColorBrush(Color.FromRgb(r, g, b));
            TitleText.Text = ev.Title;
            Title = TextSanitizer.Clean(ev.Title, singleLine: true, max: 80) ?? "Wydarzenie";
            WhenText.Text = EventText.When(ev.Start, ev.End, ev.AllDay);
            CalendarText.Text = ev.CalendarName.Length > 0 ? "Kalendarz: " + ev.CalendarName : "";

            // miejsce będące samym linkiem pokazuje już „Dołącz” (jak w agendzie)
            if (!string.IsNullOrWhiteSpace(ev.Location) && !LinkExtractor.LooksLikeUrl(ev.Location))
            {
                LocationText.Text = ev.Location;
                LocationLabel.Visibility = LocationText.Visibility = Visibility.Visible;
            }

            // drugi raz walidujemy: dane mogą pochodzić z pamięci podręcznej
            _joinUrl = LinkExtractor.NormalizeMeetingUrl(ev.JoinUrl);
            if (_joinUrl != null)
            {
                JoinText.Text = "Spotkanie online: " + EventText.Host(_joinUrl) + (ev.JoinUrlFromText ? " (link z treści zaproszenia)" : "");
                JoinRow.Visibility = Visibility.Visible;
            }

            if (!string.IsNullOrWhiteSpace(ev.Description))
            {
                DescriptionBox.Text = ev.Description;
                DescriptionLabel.Visibility = DescriptionBox.Visibility = Visibility.Visible;
            }

            _webLink = EventLinks.NormalizeWebLink(ev.WebLink);
            if (_webLink != null)
            {
                WebButton.Content = "Otwórz w " + EventLinks.ServiceName(_webLink);
                WebButton.Visibility = Visibility.Visible;
            }

            bool canEdit = google.CanEdit(ev);
            if (canEdit) EditButton.Visibility = DeleteButton.Visibility = Visibility.Visible;
            ShowNote(NoteFor(ev, canEdit));
        }

        /// <summary>Dlaczego nie ma „Edytuj” albo co zmiana spowoduje.</summary>
        private static string? NoteFor(CalEvent ev, bool canEdit)
        {
            if (canEdit)
            {
                var notes = "";
                if (ev.Recurring) notes += "Wydarzenie cykliczne: zmiana i usunięcie dotyczą tylko tego wystąpienia. ";
                if (ev.HasGuests) notes += "Wydarzenie ma gości: dostaną powiadomienie o zmianie albo odwołaniu.";
                return notes.Trim() is { Length: > 0 } n ? n : null;
            }
            if (ev.CalendarId.StartsWith(GoogleCalendarSource.IdPrefix, StringComparison.Ordinal))
                return ev.IsOrganizer
                    ? "Ten kalendarz jest tylko do odczytu."
                    : "Zaproszenie od innej osoby: zmienić je może organizator.";
            if (ev.CalendarId.StartsWith("m:", StringComparison.Ordinal))
                return "Wydarzenia z kont Microsoft zmienisz w Outlooku.";
            return "Kalendarz z adresu iCal jest tylko do odczytu.";
        }

        private void ShowNote(string? note)
        {
            NoteText.Text = note ?? "";
            NoteText.Visibility = note != null ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Join_Click(object sender, RoutedEventArgs e) => OpenUrl(_joinUrl);

        private void Web_Click(object sender, RoutedEventArgs e) => OpenUrl(_webLink);

        private static void OpenUrl(string? url)
        {
            if (url == null) return;
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception ex) { ErrorLog.Write(ex); }
        }

        private void Edit_Click(object sender, RoutedEventArgs e)
        {
            Close();
            _edit(_event);
        }

        private async void Delete_Click(object sender, RoutedEventArgs e)
        {
            var what = _event.Recurring ? "to wystąpienie wydarzenia" : "wydarzenie";
            var guests = _event.HasGuests ? "\n\nGoście dostaną powiadomienie o odwołaniu." : "";
            var answer = MessageBox.Show(this, $"Usunąć {what} „{TextSanitizer.Clean(_event.Title, singleLine: true, max: 120)}”?{guests}",
                "Usuń wydarzenie", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes) return;

            DeleteButton.IsEnabled = EditButton.IsEnabled = false;
            Status("Usuwanie…", error: false);
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                await _google.DeleteEventAsync(_event, cts.Token);
                await _onChanged();
                Close();
            }
            catch (GoogleAuthException ex) { Status(ex.Message, error: true); }
            catch (GoogleApiException ex) { Status("Google: " + ex.Message, error: true); }
            catch (InvalidOperationException ex) { Status(ex.Message, error: true); }
            catch (Exception ex) { ErrorLog.Write(ex); Status("Nie udało się usunąć wydarzenia (" + ex.GetType().Name + ").", error: true); }
            finally { DeleteButton.IsEnabled = EditButton.IsEnabled = true; }
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();

        private void Status(string msg, bool error)
        {
            if (error) StatusText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "SystemFillColorCriticalBrush");
            else StatusText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            StatusText.Text = msg;
            StatusText.Visibility = Visibility.Visible;
        }
    }
}

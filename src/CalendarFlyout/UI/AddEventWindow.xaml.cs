using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using CalendarFlyout.Core;
using CalendarFlyout.Win;

namespace CalendarFlyout.UI
{
    public partial class AddEventWindow : Window
    {
        private readonly GoogleHub _google;
        private readonly Func<Task> _onAdded;
        /// <summary>Zmieniane wydarzenie Google; null przy dodawaniu nowego.</summary>
        private CalEvent? _editing;
        private static string? _lastCalendarId; // zapamiętany wybór w tej sesji

        /// <summary>Długość opisu przenoszonego z pliku .ics (Google przyjmuje dłuższe, ale okno ma być czytelne).</summary>
        private const int MaxPrefillDescription = 8000;

        internal AddEventWindow(GoogleHub google, DateTime day, Func<Task> onAdded, NewEvent? prefill = null)
        {
            InitializeComponent();
            _google = google;
            _onAdded = onAdded;

            var cals = google.WritableCalendars.ToList();
            CalendarBox.ItemsSource = cals;
            CalendarBox.SelectedItem = cals.FirstOrDefault(c => c.Id == _lastCalendarId)
                                       ?? cals.FirstOrDefault(c => c.Enabled)
                                       ?? cals.FirstOrDefault();

            StartDate.SelectedDate = day.Date;
            EndDate.SelectedDate = day.Date;
            if (day.Date == DateTime.Today)
            {
                // najbliższa pełna godzina
                var next = DateTime.Now.AddHours(1);
                StartTime.Text = next.ToString("HH:00", CultureInfo.InvariantCulture);
                EndTime.Text = next.AddHours(1).ToString("HH:00", CultureInfo.InvariantCulture);
                if (next.Date != DateTime.Today) { StartDate.SelectedDate = next.Date; EndDate.SelectedDate = next.Date; }
            }
            StartDate.SelectedDateChanged += (_, _) =>
            {
                if (StartDate.SelectedDate is { } s && (EndDate.SelectedDate == null || EndDate.SelectedDate < s)) EndDate.SelectedDate = s;
            };

            if (prefill != null) Prefill(prefill);

            if (cals.Count == 0)
            {
                Fail("Brak kalendarzy Google z prawem zapisu. Połącz konto w Ustawieniach.");
                SaveButton.IsEnabled = false;
            }
            Loaded += (_, _) => TitleBox.Focus();
        }

        /// <summary>Zmiana istniejącego wydarzenia Google (tylko gdy GoogleHub.CanEdit). Kalendarza nie da się zmienić.</summary>
        internal AddEventWindow(GoogleHub google, CalEvent existing, Func<Task> onSaved) : this(google, existing.Start.Date, onSaved)
        {
            _editing = existing;
            Title = "Edytuj wydarzenie";
            SaveButton.Content = "Zapisz";
            StatusText.Text = "";
            SaveButton.IsEnabled = true;
            var cal = google.WritableCalendars.FirstOrDefault(c => GoogleCalendarSource.IdPrefix + c.Id == existing.CalendarId);
            if (cal != null) CalendarBox.SelectedItem = cal;
            CalendarBox.IsEnabled = false;

            TitleBox.Text = existing.Title;
            LocationBox.Text = existing.Location ?? "";
            DescriptionBox.Text = existing.Description ?? "";
            if (!existing.DescriptionEditable)
            {
                // opis z formatowaniem albo za długi: zapis z okna by go zubożył, więc tylko do odczytu
                DescriptionBox.IsReadOnly = true;
                DescriptionLabel.Text = "Opis (ma formatowanie; zmienisz go w Google Kalendarzu)";
            }
            AllDayBox.IsChecked = existing.AllDay;
            StartDate.SelectedDate = existing.Start.Date;
            // CalEvent ma koniec wyłączny; w oknie całodniowe kończą się WŁĄCZNIE
            EndDate.SelectedDate = existing.AllDay ? (existing.End.Date > existing.Start.Date ? existing.End.Date.AddDays(-1) : existing.Start.Date) : existing.End.Date;
            if (!existing.AllDay)
            {
                StartTime.Text = existing.Start.ToString("H:mm", CultureInfo.InvariantCulture);
                EndTime.Text = existing.End.ToString("H:mm", CultureInfo.InvariantCulture);
            }
        }

        /// <summary>Pola z pliku .ics; użytkownik je widzi i może poprawić przed zapisem.</summary>
        private void Prefill(NewEvent ev)
        {
            Title = "Dodaj wydarzenie z pliku .ics";
            TitleBox.Text = ev.Title;
            LocationBox.Text = ev.Location ?? "";
            DescriptionBox.Text = ev.Description == null ? "" : TextSanitizer.Truncate(ev.Description, MaxPrefillDescription);
            AllDayBox.IsChecked = ev.AllDay;
            StartDate.SelectedDate = ev.Start.Date;
            EndDate.SelectedDate = ev.End.Date;
            if (!ev.AllDay)
            {
                StartTime.Text = ev.Start.ToString("H:mm", CultureInfo.InvariantCulture);
                EndTime.Text = ev.End.ToString("H:mm", CultureInfo.InvariantCulture);
            }
        }

        private void AllDay_Changed(object sender, RoutedEventArgs e)
        {
            var v = AllDayBox.IsChecked == true ? Visibility.Hidden : Visibility.Visible;
            StartTime.Visibility = v; EndTime.Visibility = v;
            StartTimeLabel.Visibility = v; EndTimeLabel.Visibility = v;
        }

        private static bool TryTime(string s, out TimeSpan t)
        {
            s = s.Trim().Replace('.', ':');
            if (!s.Contains(':') && int.TryParse(s, out var h) && h is >= 0 and <= 23) { t = TimeSpan.FromHours(h); return true; }
            return TimeSpan.TryParseExact(s, new[] { @"h\:mm", @"hh\:mm" }, CultureInfo.InvariantCulture, out t) && t < TimeSpan.FromDays(1);
        }

        private async void Save_Click(object sender, RoutedEventArgs e)
        {
            if (CalendarBox.SelectedItem is not GoogleCalendarSelection cal) { Fail("Wybierz kalendarz."); return; }
            if (string.IsNullOrWhiteSpace(TitleBox.Text)) { Fail("Podaj tytuł."); return; }
            if (StartDate.SelectedDate is not { } sd || EndDate.SelectedDate is not { } ed) { Fail("Wybierz daty."); return; }

            NewEvent ev;
            if (AllDayBox.IsChecked == true)
            {
                if (ed < sd) { Fail("Koniec przed początkiem."); return; }
                ev = new NewEvent { Title = TitleBox.Text, Start = sd.Date, End = ed.Date, AllDay = true, Location = LocationBox.Text, Description = DescriptionBox.Text };
            }
            else
            {
                if (!TryTime(StartTime.Text, out var st) || !TryTime(EndTime.Text, out var et)) { Fail("Godzina w formacie GG:MM, np. 9:30."); return; }
                var start = sd.Date + st;
                var end = ed.Date + et;
                if (end <= start) { Fail("Koniec musi być po początku."); return; }
                ev = new NewEvent { Title = TitleBox.Text, Start = start, End = end, Location = LocationBox.Text, Description = DescriptionBox.Text };
            }

            SaveButton.IsEnabled = false;
            StatusText.Foreground = Brushes.LightGray;
            StatusText.Text = "Zapisywanie…";
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                if (_editing != null) await _google.UpdateEventAsync(_editing, ev, cts.Token);
                else
                {
                    await _google.CreateEventAsync(cal.Id, ev, cts.Token);
                    _lastCalendarId = cal.Id;
                }
                await _onAdded();
                Close();
            }
            catch (ArgumentException ex) { Fail(ex.Message); }
            catch (GoogleAuthException ex) { Fail(ex.Message); }
            catch (GoogleApiException ex) { Fail("Google: " + ex.Message); }
            catch (InvalidOperationException ex) when (_editing != null) { Fail(ex.Message); }
            catch (Exception ex) { ErrorLog.Write(ex); Fail((_editing != null ? "Nie udało się zapisać zmian (" : "Nie udało się dodać wydarzenia (") + ex.GetType().Name + ")."); }
            finally { SaveButton.IsEnabled = true; }
        }

        private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

        private void Fail(string msg)
        {
            StatusText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "SystemFillColorCriticalBrush");
            StatusText.Text = msg;
        }
    }
}

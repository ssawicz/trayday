using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using CalendarFlyout.Core;
using CalendarFlyout.Win;

namespace CalendarFlyout.UI
{
    public enum SettingsPage { General, Notifications, Google, Microsoft, Ical, About }

    /// <summary>Co okno ustawień może zlecić aplikacji.</summary>
    internal sealed class SettingsActions
    {
        public Func<Task> OnSourcesChanged { get; init; } = () => Task.CompletedTask;
        /// <summary>Nowsza wersja albo null; wyjątek przy błędzie sieci.</summary>
        public Func<Task<string?>> CheckForUpdate { get; init; } = () => Task.FromResult<string?>(null);
        public Func<string?> NewerVersion { get; init; } = () => null;
        public Action ShowTestReminder { get; init; } = () => { };
        public string Version { get; init; } = "";
    }

    public partial class SettingsWindow
    {
        private static readonly (SettingsPage Page, string Title)[] Pages =
        {
            (SettingsPage.General, "Ogólne"), (SettingsPage.Notifications, "Powiadomienia"), (SettingsPage.Google, "Konto Google"),
            (SettingsPage.Microsoft, "Konto Microsoft"), (SettingsPage.Ical, "Adresy iCal"), (SettingsPage.About, "O programie"),
        };

        // ------------------------------------------------------------ nawigacja

        public void ShowPage(SettingsPage page)
        {
            var idx = Array.FindIndex(Pages, p => p.Page == page);
            if (idx >= 0) Nav.SelectedIndex = idx;
        }

        private void Nav_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (Nav.SelectedIndex < 0) return;
            var (page, title) = Pages[Nav.SelectedIndex];
            PageTitle.Text = title;
            PageGeneral.Visibility = page == SettingsPage.General ? Visibility.Visible : Visibility.Collapsed;
            PageNotifications.Visibility = page == SettingsPage.Notifications ? Visibility.Visible : Visibility.Collapsed;
            PageGoogle.Visibility = page == SettingsPage.Google ? Visibility.Visible : Visibility.Collapsed;
            PageMicrosoft.Visibility = page == SettingsPage.Microsoft ? Visibility.Visible : Visibility.Collapsed;
            PageIcal.Visibility = page == SettingsPage.Ical ? Visibility.Visible : Visibility.Collapsed;
            PageAbout.Visibility = page == SettingsPage.About ? Visibility.Visible : Visibility.Collapsed;
            PageScroll.ScrollToTop();
            if (page == SettingsPage.About) RenderAbout();
        }

        // ------------------------------------------------------------ powiadomienia

        private void InitNotifications()
        {
            _loading = true;
            var times = Enumerable.Range(0, 96).Select(i => TimeSpan.FromMinutes(i * 15)).ToList();
            foreach (var t in times)
            {
                WorkStartBox.Items.Add(new ComboBoxItem { Content = t.ToString(@"h\:mm", CultureInfo.InvariantCulture), Tag = t });
                WorkEndBox.Items.Add(new ComboBoxItem { Content = t.ToString(@"h\:mm", CultureInfo.InvariantCulture), Tag = t });
            }
            var r = _settings.Reminders;
            NotifyEnabledBox.IsChecked = r.Enabled;
            NotifyWeekBox.IsChecked = r.WeekBefore;
            NotifyDayBox.IsChecked = r.DayBefore;
            WorkdaysOnlyBox.IsChecked = r.WorkdaysOnly;
            SelectTime(WorkStartBox, r.Start);
            SelectTime(WorkEndBox, r.End);
            _loading = false;
            RenderNotifications();
        }

        private static void SelectTime(ComboBox box, TimeSpan t)
        {
            var rounded = TimeSpan.FromMinutes(Math.Round(t.TotalMinutes / 15) * 15);
            box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (TimeSpan)i.Tag == rounded);
        }

        private void RenderNotifications()
        {
            var r = _settings.Reminders;
            NotifyDetails.IsEnabled = r.Enabled;
            NotifyDetails.Opacity = r.Enabled ? 1 : 0.5;
            WorkHoursHint.Text = r.End > r.Start
                ? $"Przypomnienie, które wypadłoby poza godzinami {r.Start:h\\:mm}–{r.End:h\\:mm}, przychodzi wcześniej: w ostatniej minucie pracy przed terminem. " +
                  $"Spotkanie we wtorek o 18:00 dostanie przypomnienie 24 godziny przed w poniedziałek o {r.End.Add(TimeSpan.FromMinutes(-1)):h\\:mm}."
                : "Koniec godzin pracy musi być później niż początek.";
        }

        private void Notify_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            var r = _settings.Reminders;
            bool wasEnabled = r.Enabled;
            r.Enabled = NotifyEnabledBox.IsChecked == true;
            r.WeekBefore = NotifyWeekBox.IsChecked == true;
            r.DayBefore = NotifyDayBox.IsChecked == true;
            r.WorkdaysOnly = WorkdaysOnlyBox.IsChecked == true;
            // po włączeniu nie nadrabiamy terminów, które minęły, gdy powiadomienia były wyłączone
            if (r.Enabled && !wasEnabled) _settings.RemindersSince = DateTime.Now;
            SaveReminderSettings();
        }

        private void WorkHours_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_loading) return;
            if (WorkStartBox.SelectedItem is ComboBoxItem { Tag: TimeSpan s }) _settings.Reminders.WorkStart = s.ToString(@"hh\:mm", CultureInfo.InvariantCulture);
            if (WorkEndBox.SelectedItem is ComboBoxItem { Tag: TimeSpan en }) _settings.Reminders.WorkEnd = en.ToString(@"hh\:mm", CultureInfo.InvariantCulture);
            SaveReminderSettings();
        }

        private void SaveReminderSettings()
        {
            try { _store.Save(_settings); }
            catch (Exception ex) { ErrorLog.Write(ex); }
            RenderNotifications();
        }

        private void NotifyTest_Click(object sender, RoutedEventArgs e) => _actions.ShowTestReminder();

        // ------------------------------------------------------------ o programie

        private void RenderAbout()
        {
            AboutVersion.Text = "Wersja " + _actions.Version;
            AboutUpdateText.Text = _actions.NewerVersion() is { } v
                ? $"Dostępna jest wersja {v}. Pobierzesz ją ze strony wydań."
                : _settings.CheckUpdates
                    ? "TrayDay sprawdza to sam po starcie i raz na dobę."
                    : "Automatyczne sprawdzanie jest wyłączone na stronie Ogólne.";
        }

        private async void CheckUpdate_Click(object sender, RoutedEventArgs e)
        {
            CheckUpdateButton.IsEnabled = false;
            AboutUpdateText.Text = "Sprawdzam…";
            try
            {
                var newer = await _actions.CheckForUpdate();
                AboutUpdateText.Text = newer != null
                    ? $"Dostępna jest wersja {newer}. Pobierzesz ją ze strony wydań."
                    : $"Masz najnowszą wersję ({_actions.Version}).";
                if (newer != null) App.OpenUrl(UpdateCheck.ReleasesUrl);
            }
            catch (Exception ex)
            {
                ErrorLog.Write(ex);
                AboutUpdateText.Text = "Nie udało się połączyć z GitHubem. Spróbuj później.";
            }
            finally { CheckUpdateButton.IsEnabled = true; }
        }

        private void Link_Click(object sender, RoutedEventArgs e)
        {
            // tylko stałe adresy projektu
            var url = (sender as Hyperlink)?.Tag switch
            {
                "project" => UpdateCheck.ProjectUrl,
                "releases" => UpdateCheck.ReleasesUrl,
                "issues" => UpdateCheck.ProjectUrl + "/issues",
                "privacy" => UpdateCheck.ProjectUrl + "/blob/main/docs/privacy.html",
                _ => null,
            };
            if (url != null) App.OpenUrl(url);
        }
    }
}

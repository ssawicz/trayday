using System;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CalendarFlyout.Core;
using CalendarFlyout.Win;

namespace CalendarFlyout.UI
{
    public partial class SettingsWindow : Window
    {
        // paleta kolorów Kalendarza Google
        private static readonly (string Name, string Hex)[] Palette =
        {
            ("Pomidor", "#D50000"), ("Flaming", "#E67C73"), ("Mandarynka", "#F4511E"), ("Banan", "#F6BF26"),
            ("Szałwia", "#33B679"), ("Bazylia", "#0B8043"), ("Paw", "#039BE5"), ("Borówka", "#3F51B5"),
            ("Lawenda", "#7986CB"), ("Winogrono", "#8E24AA"), ("Grafit", "#616161"),
        };
        private static readonly Regex HexRx = new("^#[0-9A-Fa-f]{6}$");

        private readonly AppSettings _settings;
        private readonly SettingsStore _store;
        private readonly ITextCache _cache;
        private readonly HttpClient _http;
        private readonly Func<Task> _onChanged;
        private readonly GoogleHub _google;
        private readonly MicrosoftHub _microsoft;
        private CalendarConfig? _editing;
        private bool _loading;

        private readonly SettingsActions _actions;

        internal SettingsWindow(AppSettings settings, SettingsStore store, ITextCache cache, HttpClient http, GoogleHub google, MicrosoftHub microsoft, SettingsActions actions)
        {
            InitializeComponent();
            _google = google;
            _microsoft = microsoft;
            _settings = settings;
            _store = store;
            _cache = cache;
            _http = http;
            _actions = actions;
            _onChanged = actions.OnSourcesChanged;
            KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) Close(); };

            // próbki kolorów jako proste kółka (przycisk Fluent zmieniałby im tło po najechaniu)
            foreach (var (name, hex) in Palette)
            {
                var swatch = new Border
                {
                    Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 4, 0),
                    Background = SafeBrush(hex), ToolTip = name, Cursor = System.Windows.Input.Cursors.Hand,
                };
                swatch.MouseLeftButtonUp += (_, _) => ColorBox.Text = hex;
                ColorPanel.Children.Add(swatch);
            }

            _loading = true;
            try { AutoStartBox.IsChecked = AutoStart.IsEnabled(); } catch { AutoStartBox.IsChecked = false; }
            UpdatesBox.IsChecked = _settings.CheckUpdates;
            _loading = false;

            RefreshList();
            if (_settings.Calendars.Count > 0) CalList.SelectedIndex = 0;
            else StartNew();

            Closed += (_, _) => { _googleCts?.Cancel(); _msCts?.Cancel(); };
            RenderGoogle();
            RenderMicrosoft();
            InitNotifications();
            RenderAbout();
            NavVersion.Text = "Wersja " + _actions.Version;
            if (Nav.SelectedIndex < 0) Nav.SelectedIndex = 0;
        }

        private void RefreshList(string? selectId = null)
        {
            CalList.Items.Clear();
            foreach (var c in _settings.Calendars)
            {
                var item = new ListBoxItem { Content = CalendarRow(c.Name, c.Color, c.Enabled ? null : "ukryty", c.Enabled), Tag = c };
                CalList.Items.Add(item);
                if (c.Id == selectId) CalList.SelectedItem = item;
            }
        }

        /// <summary>Wiersz listy kalendarzy: kreska w kolorze kalendarza (ten sam znak co w agendzie), nazwa i dopisek.</summary>
        internal static StackPanel CalendarRow(string name, string color, string? note, bool active = true, bool padded = true)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = padded ? new Thickness(0, 4, 0, 4) : new Thickness(0) };
            row.Children.Add(new Border { Style = (Style)Application.Current.FindResource("CalendarBar"), Background = SafeBrush(color), Opacity = active ? 1 : 0.4 });
            var title = new TextBlock { Text = TextSanitizer.Clean(name, singleLine: true, max: 100), VerticalAlignment = VerticalAlignment.Center };
            title.SetResourceReference(TextBlock.ForegroundProperty, active ? "TextFillColorPrimaryBrush" : "TextFillColorTertiaryBrush");
            row.Children.Add(title);
            if (note != null)
            {
                var n = new TextBlock { Text = note, FontSize = 12, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                n.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorTertiaryBrush");
                row.Children.Add(n);
            }
            return row;
        }

        private void CalList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (CalList.SelectedItem is ListBoxItem { Tag: CalendarConfig c }) Edit(c);
        }

        private void Edit(CalendarConfig c)
        {
            _editing = c;
            NameBox.Text = c.Name;
            ColorBox.Text = c.Color;
            UrlBox.Clear();
            UrlHint.Text = string.IsNullOrEmpty(c.ProtectedUrl)
                ? "Brak zapisanego adresu."
                : "Adres zapisany (zaszyfrowany). Zostaw puste, aby go nie zmieniać.";
            EnabledBox.IsChecked = c.Enabled;
            StatusText.Text = "";
        }

        private void StartNew()
        {
            _editing = null;
            CalList.SelectedItem = null;
            NameBox.Text = "";
            ColorBox.Text = Palette[(_settings.Calendars.Count * 3 + 6) % Palette.Length].Hex;
            UrlBox.Clear();
            UrlHint.Text = "Wklej adres „basic.ics”, link do kalendarza Google albo kod <iframe> ze strony. Tajny adres traktuj jak hasło.";
            EnabledBox.IsChecked = true;
            StatusText.Text = "";
            NameBox.Focus();
        }

        private void New_Click(object sender, RoutedEventArgs e) => StartNew();

        private async void Save_Click(object sender, RoutedEventArgs e)
        {
            var name = NameBox.Text.Trim();
            var color = ColorBox.Text.Trim();
            if (name.Length == 0) { Fail("Podaj nazwę."); return; }
            if (!HexRx.IsMatch(color)) { Fail("Kolor w formacie #RRGGBB."); return; }

            string? newProtected = null;
            if (UrlBox.Password.Length > 0)
            {
                try { newProtected = Dpapi.ProtectString(IcsCalendarSource.NormalizeUrl(UrlBox.Password)); }
                catch (ArgumentException ex) { Fail(ex.Message); return; }
            }
            else if (_editing == null || string.IsNullOrEmpty(_editing.ProtectedUrl))
            {
                Fail("Podaj adres iCal.");
                return;
            }

            var c = _editing ?? new CalendarConfig();
            c.Name = name;
            c.Color = color.ToUpperInvariant();
            c.Enabled = EnabledBox.IsChecked == true;
            if (newProtected != null)
            {
                c.ProtectedUrl = newProtected;
                _cache.Delete(c.Id); // nowy adres = stary cache nieaktualny
            }
            if (_editing == null) _settings.Calendars.Add(c);

            try { _store.Save(_settings); }
            catch (Exception ex) { ErrorLog.Write(ex); Fail("Nie udało się zapisać ustawień."); return; }

            UrlBox.Clear();
            RefreshList(c.Id);
            Edit(c);
            Ok("Zapisano. Odświeżam…");
            await _onChanged();
            Ok("Zapisano.");
        }

        private async void Delete_Click(object sender, RoutedEventArgs e)
        {
            if (_editing == null) return;
            var r = MessageBox.Show(this, $"Usunąć kalendarz „{TextSanitizer.Clean(_editing.Name, singleLine: true, max: 100)}”? Zapisany adres i pamięć podręczna zostaną skasowane.",
                "Usuń kalendarz", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (r != MessageBoxResult.Yes) return;

            _settings.Calendars.Remove(_editing);
            _cache.Delete(_editing.Id);
            _settings.ShownReminders.Clear();
            _settings.RemindersSince = DateTime.Now;
            _store.Save(_settings);
            _store.PurgeBackups();
            RefreshList();
            if (_settings.Calendars.Count > 0) CalList.SelectedIndex = 0; else StartNew();
            await _onChanged();
        }

        private async void Test_Click(object sender, RoutedEventArgs e)
        {
            string? url = UrlBox.Password.Length > 0 ? UrlBox.Password : Dpapi.TryUnprotectString(_editing?.ProtectedUrl);
            if (string.IsNullOrWhiteSpace(url)) { Fail("Brak adresu do przetestowania."); return; }
            try { url = IcsCalendarSource.NormalizeUrl(url); }
            catch (ArgumentException ex) { Fail(ex.Message); return; }

            StatusText.Foreground = Brushes.LightGray;
            StatusText.Text = "Pobieranie…";
            var captured = url;
            var src = new IcsCalendarSource("test", "test", "#000000", () => captured, NullTextCache.Instance, _http);
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(40));
                var prov = await src.LoadAsync(cts.Token);
                if (src.LastError != null) { Fail("Błąd: " + src.LastError); return; }
                var count = prov.GetEvents(DateTime.Today, DateTime.Today.AddDays(30)).Count;
                if (NameBox.Text.Trim().Length == 0 && !string.IsNullOrWhiteSpace(prov.CalendarName)) NameBox.Text = prov.CalendarName;
                Ok($"OK: „{prov.CalendarName ?? "bez nazwy"}”, wydarzeń w ciągu 30 dni: {count}.");
            }
            catch (Exception ex) { ErrorLog.Write(ex); Fail("Błąd testu."); }
        }

        private void AutoStart_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            try { AutoStart.Set(AutoStartBox.IsChecked == true); }
            catch (Exception ex) { ErrorLog.Write(ex); Fail("Nie udało się zmienić autostartu."); }
        }

        private void Updates_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            _settings.CheckUpdates = UpdatesBox.IsChecked == true;
            try { _store.Save(_settings); }
            catch (Exception ex) { ErrorLog.Write(ex); Fail("Nie udało się zapisać ustawienia."); }
        }

        private void ColorBox_TextChanged(object sender, TextChangedEventArgs e) =>
            ColorPreview.Background = HexRx.IsMatch(ColorBox.Text.Trim()) ? SafeBrush(ColorBox.Text.Trim()) : Brushes.Transparent;

        private void Close_Click(object sender, RoutedEventArgs e) => Close();

        private void Fail(string msg) { StatusText.SetResourceReference(TextBlock.ForegroundProperty, "SystemFillColorCriticalBrush"); StatusText.Text = msg; }
        private void Ok(string msg) { StatusText.SetResourceReference(TextBlock.ForegroundProperty, "SystemFillColorSuccessBrush"); StatusText.Text = msg; }

        private static Brush SafeBrush(string hex)
        {
            // tylko #RRGGBB (SEC-36)
            if (SafeColor.Normalize(hex, "").Length == 0) return Brushes.Gray;
            var (r, g, b) = SafeColor.Rgb(hex);
            return new SolidColorBrush(Color.FromRgb(r, g, b));
        }
    }
}

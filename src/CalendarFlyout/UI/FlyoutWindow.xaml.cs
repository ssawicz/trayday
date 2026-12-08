using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using CalendarFlyout.Core;

namespace CalendarFlyout.UI
{
    public partial class FlyoutWindow : Window
    {
        private static readonly CultureInfo Pl = new("pl-PL");

        private readonly CalendarService _svc;
        private readonly DispatcherTimer _clock;
        private readonly int _agendaDays;
        private DateTime _month;     // pierwszy dzień wyświetlanego miesiąca
        private DateTime _selected;  // wybrany dzień (początek agendy)
        private DateTime _lastHidden = DateTime.MinValue;

        public event Action? SettingsRequested;
        public event Action? RefreshRequested;
        public event Action<DateTime>? AddRequested;
        /// <summary>Kliknięcie wydarzenia w agendzie: panel szczegółów obok kalendarza.</summary>
        public event Action<CalEvent>? EventRequested;
        /// <summary>Panel został schowany (Esc, kliknięcie obok, ikona w zasobniku).</summary>
        public event Action? Hidden;

        /// <summary>Panel szczegółów obok kalendarza: przejście do niego (albo do jego okien) nie chowa kalendarza.</summary>
        public Window? Companion { get; set; }

        /// <summary>Przycisk „+” widoczny tylko, gdy jest połączony kalendarz Google z prawem zapisu.</summary>
        public void SetCanAdd(bool canAdd) => AddButton.Visibility = canAdd ? Visibility.Visible : Visibility.Collapsed;

        public FlyoutWindow(CalendarService svc, int agendaDays)
        {
            InitializeComponent();
            _svc = svc;
            _agendaDays = Math.Clamp(agendaDays, 1, 31);
            _selected = DateTime.Today;
            _month = FirstOfMonth(_selected);

            BuildWeekdayHeader();

            _clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _clock.Tick += (_, _) => UpdateClock();

            // sprawdzenie po zakończeniu zmiany aktywnego okna: fokus mógł przejść do panelu szczegółów
            Deactivated += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(HideUnlessActiveWithin));
            PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) HideFlyout(); };
            SizeChanged += (_, _) => PositionNearTray();
            _svc.Updated += () => Dispatcher.BeginInvoke(new Action(() => { if (IsVisible) Render(); }));
        }

        // ------------------------------------------------------------ pokazywanie

        /// <summary>Pokazuje panel; <paramref name="day"/> (np. z kliknięcia w przypomnienie) wybiera dzień w agendzie.</summary>
        public void ShowFlyout(DateTime? day = null)
        {
            if (IsVisible)
            {
                if (day is { } d) { _selected = d.Date; _month = FirstOfMonth(_selected); Render(); }
                Activate();
                return;
            }
            _selected = (day ?? DateTime.Today).Date;
            _month = FirstOfMonth(_selected);
            UpdateClock();
            Render();
            Show();
            PositionNearTray();
            Activate();
            _clock.Start();
            if (_svc.LastRefresh == null || DateTime.Now - _svc.LastRefresh > TimeSpan.FromMinutes(2))
                RefreshRequested?.Invoke();
        }

        public void HideFlyout()
        {
            if (!IsVisible) return;
            _clock.Stop();
            Hide();
            _lastHidden = DateTime.Now;
            Hidden?.Invoke();
        }

        /// <summary>Chowa panel, chyba że na pierwszym planie jest on sam, panel szczegółów albo ich okno (np. pytanie „Usunąć?”).</summary>
        public void HideUnlessActiveWithin()
        {
            if (!IsVisible) return;
            var roots = Companion is { } c
                ? new[] { new WindowInteropHelper(this).Handle, new WindowInteropHelper(c).Handle }
                : new[] { new WindowInteropHelper(this).Handle };
            if (!Win.NativeMethods.ForegroundIsWithin(roots)) HideFlyout();
        }

        public void Toggle()
        {
            if (IsVisible) { HideFlyout(); return; }
            // klik w ikonę zasobnika najpierw zabiera fokus (ukrycie), potem przychodzi Click – nie otwieraj ponownie
            if ((DateTime.Now - _lastHidden).TotalMilliseconds < 400) return;
            ShowFlyout();
        }

        private void PositionNearTray()
        {
            if (ActualHeight <= 0) return;
            var wa = SystemParameters.WorkArea;
            Left = wa.Right - ActualWidth;
            Top = wa.Top > 0 && wa.Bottom >= SystemParameters.PrimaryScreenHeight - 1
                ? wa.Top                       // pasek zadań u góry
                : wa.Bottom - ActualHeight;    // pasek zadań na dole (domyślnie)
        }

        // ------------------------------------------------------------ rysowanie

        private void UpdateClock()
        {
            var now = DateTime.Now;
            ClockText.Text = now.ToString("HH:mm:ss", Pl);
            DateText.Text = now.ToString("dddd, d MMMM yyyy", Pl);
        }

        private void Render()
        {
            RenderMonth();
            RenderAgenda();
            RenderStatus();
        }

        private void BuildWeekdayHeader()
        {
            WeekdayHeader.Children.Clear();
            foreach (var name in new[] { "pn", "wt", "śr", "cz", "pt", "so", "nd" })
            {
                var t = Text(name, Tertiary, 12);
                t.HorizontalAlignment = HorizontalAlignment.Center;
                t.Margin = new Thickness(0, 4, 0, 4);
                WeekdayHeader.Children.Add(t);
            }
        }

        // Klucze pędzli motywu Fluent: trzy role tekstu i akcent systemowy.
        private const string Primary = "TextFillColorPrimaryBrush";
        private const string Secondary = "TextFillColorSecondaryBrush";
        private const string Tertiary = "TextFillColorTertiaryBrush";
        private const string Disabled = "TextFillColorDisabledBrush";
        private const string AccentFill = "AccentFillColorDefaultBrush";
        private const string AccentText = "AccentTextFillColorPrimaryBrush";
        private const string OnAccent = "TextOnAccentFillColorPrimaryBrush";

        /// <summary>Tekst z kolorem z motywu; SetResourceReference przemalowuje go po zmianie motywu w Windows.</summary>
        private static TextBlock Text(string text, string brushKey, double size = 13)
        {
            var t = new TextBlock { Text = text, FontSize = size, TextTrimming = TextTrimming.CharacterEllipsis };
            t.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
            return t;
        }

        private void RenderMonth()
        {
            MonthTitle.Content = Capitalize(_month.ToString("MMMM yyyy", Pl));
            DaysGrid.Children.Clear();

            var gridStart = _month.AddDays(-MondayIndex(_month.DayOfWeek));
            var gridEnd = gridStart.AddDays(42);
            var dots = new Dictionary<DateTime, List<string>>();
            foreach (var e in _svc.GetEvents(gridStart, gridEnd))
            {
                // zakres przycięty do siatki: wieloletnie wydarzenie nie może oznaczać setek tysięcy pętli
                var first = e.Start.Date < gridStart ? gridStart : e.Start.Date;
                var last = e.End > e.Start ? e.End.AddTicks(-1).Date : e.Start.Date;
                if (last >= gridEnd) last = gridEnd.AddDays(-1);
                for (var d = first; d <= last; d = d.AddDays(1))
                {
                    if (!dots.TryGetValue(d, out var list)) dots[d] = list = new List<string>();
                    if (!list.Contains(e.Color) && list.Count < 3) list.Add(e.Color);
                }
            }

            for (int i = 0; i < 42; i++)
            {
                var day = gridStart.AddDays(i);
                bool inMonth = day.Month == _month.Month;
                bool isToday = day == DateTime.Today;
                bool isSelected = day == _selected.Date;

                var number = Text(day.Day.ToString(Pl), isToday ? OnAccent : inMonth ? Primary : Disabled);
                number.HorizontalAlignment = HorizontalAlignment.Center;
                number.VerticalAlignment = VerticalAlignment.Center;
                number.FontWeight = isToday ? FontWeights.Medium : FontWeights.Normal;
                number.Typography.NumeralAlignment = FontNumeralAlignment.Tabular;

                // dziś: pełne koło w akcencie systemu; wybrany dzień: sam obrys
                var circle = new Grid { Width = 28, Height = 28 };
                if (isToday || isSelected)
                {
                    var ring = new Ellipse { StrokeThickness = isToday ? 0 : 1.5 };
                    ring.SetResourceReference(isToday ? Shape.FillProperty : Shape.StrokeProperty, AccentFill);
                    circle.Children.Add(ring);
                }
                circle.Children.Add(number);

                // do trzech kropek w kolorach kalendarzy, które mają wydarzenie tego dnia
                var dotRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Height = 4, Margin = new Thickness(0, 4, 0, 0) };
                if (dots.TryGetValue(day, out var colors))
                    foreach (var c in colors)
                        dotRow.Children.Add(new Ellipse { Width = 4, Height = 4, Margin = new Thickness(1, 0, 1, 0), Fill = BrushFrom(c), Opacity = inMonth ? 1 : 0.4 });

                var content = new StackPanel();
                content.Children.Add(circle);
                content.Children.Add(dotRow);

                var btn = new Button
                {
                    Style = (Style)FindResource("DayButton"),
                    Content = content,
                    ToolTip = Capitalize(day.ToString("dddd, d MMMM", Pl)),
                };
                AutomationProperties.SetName(btn, day.ToString("d MMMM yyyy", Pl));
                var captured = day;
                btn.Click += (_, _) =>
                {
                    _selected = captured;
                    if (captured.Month != _month.Month || captured.Year != _month.Year) _month = FirstOfMonth(captured);
                    Render();
                };
                DaysGrid.Children.Add(btn);
            }
        }

        private const int MaxRowsPerDay = 50;

        private static string EventsWord(int n) =>
            n == 1 ? "wydarzenie" : n % 10 is >= 2 and <= 4 && n % 100 is not (>= 12 and <= 14) ? "wydarzenia" : "wydarzeń";
        private const int MaxRowsTotal = 300;

        private void RenderAgenda()
        {
            var from = _selected.Date;
            var to = from.AddDays(_agendaDays);
            AgendaTitle.Text = from == DateTime.Today ? "Dzisiaj i najbliższe dni" : "Od " + from.ToString("dddd, d MMMM", Pl);
            AgendaPanel.Children.Clear();

            var events = _svc.GetEvents(from, to);
            bool any = false;
            int rowsTotal = 0, hidden = 0;
            for (var d = from; d < to; d = d.AddDays(1))
            {
                var dayEvents = events.Where(e => e.OccursOn(d)).ToList();
                if (rowsTotal >= MaxRowsTotal) { hidden += dayEvents.Count; continue; }
                if (dayEvents.Count == 0 && d != from) continue;
                any |= dayEvents.Count > 0;

                var label = Text(DayLabel(d), Secondary, 12);
                label.FontWeight = FontWeights.Medium;
                label.Margin = new Thickness(8, AgendaPanel.Children.Count == 0 ? 4 : 12, 0, 4);
                AgendaPanel.Children.Add(label);

                if (dayEvents.Count == 0)
                {
                    var none = Text("Brak wydarzeń", Tertiary);
                    none.Margin = new Thickness(8, 4, 0, 4);
                    AgendaPanel.Children.Add(none);
                    continue;
                }
                // limit wierszy: tysiące wydarzeń jednego dnia (np. ze złośliwego .ics) nie zawieszą panelu
                int dayRows = 0;
                foreach (var e in dayEvents)
                {
                    if (dayRows >= MaxRowsPerDay || rowsTotal >= MaxRowsTotal) { hidden++; continue; }
                    AgendaPanel.Children.Add(BuildEventRow(e, d));
                    dayRows++;
                    rowsTotal++;
                }
            }
            if (hidden > 0)
            {
                var more = Text($"i jeszcze {hidden} {EventsWord(hidden)}", Tertiary, 12);
                more.Margin = new Thickness(8, 8, 0, 4);
                AgendaPanel.Children.Add(more);
            }

            if (!any && _svc.LastRefresh != null)
            {
                var empty = Text($"Brak wydarzeń w ciągu {_agendaDays} dni", Tertiary, 12);
                empty.Margin = new Thickness(8, 8, 0, 4);
                AgendaPanel.Children.Add(empty);
            }
            AgendaScroll.ScrollToTop();
        }

        private UIElement BuildEventRow(CalEvent e, DateTime day)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // kreska w kolorze kalendarza: ten sam znak co w ustawieniach
            var bar = new Rectangle { Fill = BrushFrom(e.Color), RadiusX = 2, RadiusY = 2, Margin = new Thickness(0, 2, 0, 2) };
            grid.Children.Add(bar);

            // hierarchia kolorem, nie grubością: tytuł w kolorze głównym, reszta w drugorzędnym
            var text = new StackPanel { Margin = new Thickness(8, 0, 8, 0) };
            text.Children.Add(Text(e.Title, Primary));
            text.Children.Add(Text(TimeLabel(e, day) + " · " + e.CalendarName, Secondary, 12));
            if (!string.IsNullOrWhiteSpace(e.Location) && !LinkExtractor.LooksLikeUrl(e.Location))
                text.Children.Add(Text(e.Location, Secondary, 12));
            Grid.SetColumn(text, 1);
            grid.Children.Add(text);

            if (e.JoinUrl != null)
            {
                var join = new Button
                {
                    Style = (Style)FindResource("FlatButton"),
                    Content = "Dołącz",
                    VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = JoinTooltip(e.JoinUrl, e.JoinUrlFromText),
                };
                join.SetResourceReference(ForegroundProperty, AccentText);
                AutomationProperties.SetName(join, "Dołącz: " + e.Title);
                var url = e.JoinUrl;
                join.Click += (_, _) => OpenMeeting(url);
                Grid.SetColumn(join, 2);
                grid.Children.Add(join);
            }

            var row = new Border { Padding = new Thickness(8), CornerRadius = new CornerRadius(4), Background = Brushes.Transparent, Child = grid };
            row.MouseEnter += (_, _) => row.SetResourceReference(Border.BackgroundProperty, "SubtleFillColorSecondaryBrush");
            row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
            if (!e.AllDay && e.End <= DateTime.Now && e.End > e.Start) row.Opacity = 0.55;

            // kliknięcie (albo Enter/spacja) otwiera panel szczegółów obok; „Dołącz” obsługuje kliknięcie sam (Handled)
            row.Cursor = Cursors.Hand;
            row.Focusable = true;
            row.FocusVisualStyle = null;
            AutomationProperties.SetName(row, e.Title + ", " + TimeLabel(e, day));
            AutomationProperties.SetHelpText(row, "Szczegóły wydarzenia");
            row.GotKeyboardFocus += (_, _) => row.SetResourceReference(Border.BackgroundProperty, "SubtleFillColorSecondaryBrush");
            row.LostKeyboardFocus += (_, _) => { if (!row.IsMouseOver) row.Background = Brushes.Transparent; };
            row.MouseLeftButtonUp += (_, a) => { if (!a.Handled) { a.Handled = true; ShowDetails(e); } };
            row.KeyDown += (_, a) => { if (a.Key is Key.Enter or Key.Space) { a.Handled = true; ShowDetails(e); } };
            if (!string.IsNullOrWhiteSpace(e.Description))
            {
                var desc = e.Description.Length > 600 ? e.Description[..600] + "…" : e.Description;
                row.ToolTip = new TextBlock { Text = desc, TextWrapping = TextWrapping.Wrap, MaxWidth = 360 };
            }
            return row;
        }

        private void RenderStatus()
        {
            string s;
            if (_svc.IsRefreshing) s = "Odświeżanie…";
            else if (_svc.LastRefresh is { } t) s = "Odświeżono " + t.ToString("HH:mm", Pl);
            else s = "Pobieranie…";

            var errors = _svc.Errors;
            if (errors.Count > 0)
            {
                s += errors.Count == 1 ? " · 1 kalendarz z błędem" : $" · kalendarze z błędem: {errors.Count}";
                StatusText.SetResourceReference(TextBlock.ForegroundProperty, "SystemFillColorCautionBrush");
                StatusText.ToolTip = string.Join(Environment.NewLine, errors);
            }
            else
            {
                StatusText.SetResourceReference(TextBlock.ForegroundProperty, Tertiary);
                StatusText.ToolTip = null;
            }
            StatusText.Text = s;
        }

        // ------------------------------------------------------------ zdarzenia

        private void MonthTitle_Click(object sender, RoutedEventArgs e)
        {
            _selected = DateTime.Today;
            _month = FirstOfMonth(_selected);
            Render();
        }

        private void PrevMonth_Click(object sender, RoutedEventArgs e) { _month = _month.AddMonths(-1); RenderMonth(); }
        private void NextMonth_Click(object sender, RoutedEventArgs e) { _month = _month.AddMonths(1); RenderMonth(); }
        private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshRequested?.Invoke();

        private void Add_Click(object sender, RoutedEventArgs e)
        {
            var day = _selected.Date;
            HideFlyout();
            AddRequested?.Invoke(day);
        }

        private void ShowDetails(CalEvent e) => EventRequested?.Invoke(e);

        private void Settings_Click(object sender, RoutedEventArgs e)
        {
            HideFlyout();
            SettingsRequested?.Invoke();
        }

        private void OpenMeeting(string url)
        {
            // drugi raz walidujemy – otwieramy tylko https na znanych hostach spotkań, w postaci znormalizowanej
            var norm = LinkExtractor.NormalizeMeetingUrl(url);
            if (norm == null) return;
            try
            {
                Process.Start(new ProcessStartInfo(norm) { UseShellExecute = true });
                HideFlyout();
            }
            catch (Exception ex) { Win.ErrorLog.Write(ex); }
        }

        // ------------------------------------------------------------ pomocnicze

        private static DateTime FirstOfMonth(DateTime d) => new(d.Year, d.Month, 1);
        private static int MondayIndex(DayOfWeek d) => ((int)d + 6) % 7;
        private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpper(s[0], Pl) + s[1..];

        private static string DayLabel(DateTime d)
        {
            if (d == DateTime.Today) return "Dzisiaj";
            if (d == DateTime.Today.AddDays(1)) return "Jutro";
            return Capitalize(d.ToString("dddd, d MMMM", Pl));
        }

        private static string TimeLabel(CalEvent e, DateTime day)
        {
            if (e.AllDay)
            {
                var days = (e.End.Date - e.Start.Date).Days;
                return days > 1 ? $"Cały dzień ({(day - e.Start.Date).Days + 1}/{days})" : "Cały dzień";
            }
            bool startsToday = e.Start.Date == day;
            bool endsToday = e.End.Date == day || (e.End.TimeOfDay == TimeSpan.Zero && e.End.Date == day.AddDays(1));
            var s = startsToday ? e.Start.ToString("HH:mm", Pl) : "…";
            var en = endsToday ? e.End.ToString("HH:mm", Pl) : "…";
            return e.End > e.Start ? $"{s}–{en}" : s;
        }

        /// <summary>Host i początek ścieżki (nie sam host), z dopiskiem, gdy link pochodzi z treści zaproszenia.</summary>
        private static string JoinTooltip(string url, bool fromText)
        {
            var where = Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host + u.AbsolutePath : url;
            where = TextSanitizer.Clean(where, singleLine: true, max: 120) ?? "";
            return fromText ? where + "\n(link z treści zaproszenia)" : where;
        }

        private static readonly Dictionary<string, Brush> BrushCache = new();

        private static Brush BrushFrom(string hex)
        {
            if (BrushCache.TryGetValue(hex, out var b)) return b;
            // tylko #RRGGBB, bez pełnej składni ColorConverter (ContextColor z URI profilu ICC) (SEC-36)
            var (r, g, bl) = SafeColor.Rgb(hex);
            b = new SolidColorBrush(Color.FromRgb(r, g, bl));
            b.Freeze();
            BrushCache[hex] = b;
            return b;
        }
    }
}

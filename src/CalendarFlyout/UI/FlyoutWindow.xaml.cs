using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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

            Deactivated += (_, _) => HideFlyout();
            PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) HideFlyout(); };
            SizeChanged += (_, _) => PositionNearTray();
            _svc.Updated += () => Dispatcher.BeginInvoke(new Action(() => { if (IsVisible) Render(); }));
        }

        // ------------------------------------------------------------ pokazywanie

        public void ShowFlyout()
        {
            if (IsVisible) { Activate(); return; }
            _selected = DateTime.Today;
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
                WeekdayHeader.Children.Add(new TextBlock
                {
                    Text = name,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Foreground = (Brush)FindResource("Subtle"),
                    FontSize = 12,
                    Margin = new Thickness(0, 4, 0, 4),
                });
            }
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
                var last = e.End > e.Start ? e.End.AddTicks(-1).Date : e.Start.Date;
                for (var d = e.Start.Date; d <= last && d < gridEnd; d = d.AddDays(1))
                {
                    if (d < gridStart) continue;
                    if (!dots.TryGetValue(d, out var list)) dots[d] = list = new List<string>();
                    if (!list.Contains(e.Color) && list.Count < 3) list.Add(e.Color);
                }
            }

            var accent = (Brush)FindResource("Accent");
            for (int i = 0; i < 42; i++)
            {
                var day = gridStart.AddDays(i);
                bool inMonth = day.Month == _month.Month;
                bool isToday = day == DateTime.Today;
                bool isSelected = day == _selected.Date;

                var number = new TextBlock
                {
                    Text = day.Day.ToString(Pl),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = isToday ? Brushes.Black : inMonth ? Brushes.White : new SolidColorBrush(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF)),
                    FontWeight = isToday ? FontWeights.SemiBold : FontWeights.Normal,
                };
                var circle = new Grid { Width = 28, Height = 28 };
                if (isToday) circle.Children.Add(new Ellipse { Fill = accent });
                else if (isSelected) circle.Children.Add(new Ellipse { Stroke = accent, StrokeThickness = 1.5 });
                circle.Children.Add(number);

                var dotRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Height = 6, Margin = new Thickness(0, 1, 0, 0) };
                if (dots.TryGetValue(day, out var colors))
                    foreach (var c in colors)
                        dotRow.Children.Add(new Ellipse { Width = 5, Height = 5, Margin = new Thickness(1, 0, 1, 0), Fill = BrushFrom(c), Opacity = inMonth ? 1 : 0.5 });

                var content = new StackPanel();
                content.Children.Add(circle);
                content.Children.Add(dotRow);

                var btn = new Button { Style = (Style)FindResource("DayButton"), Content = content };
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

        private void RenderAgenda()
        {
            var from = _selected.Date;
            var to = from.AddDays(_agendaDays);
            AgendaTitle.Text = from == DateTime.Today ? "Dzisiaj i najbliższe dni" : "Od " + from.ToString("dddd, d MMMM", Pl);
            AgendaPanel.Children.Clear();

            var events = _svc.GetEvents(from, to);
            bool any = false;
            for (var d = from; d < to; d = d.AddDays(1))
            {
                var dayEvents = events.Where(e => e.OccursOn(d)).ToList();
                if (dayEvents.Count == 0 && d != from) continue;
                any |= dayEvents.Count > 0;

                AgendaPanel.Children.Add(new TextBlock
                {
                    Text = DayLabel(d),
                    Foreground = (Brush)FindResource("Subtle"),
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(10, AgendaPanel.Children.Count == 0 ? 4 : 10, 0, 2),
                });

                if (dayEvents.Count == 0)
                {
                    AgendaPanel.Children.Add(new TextBlock
                    {
                        Text = "Brak wydarzeń",
                        Foreground = (Brush)FindResource("Subtle"),
                        Margin = new Thickness(10, 2, 0, 2),
                    });
                    continue;
                }
                foreach (var e in dayEvents) AgendaPanel.Children.Add(BuildEventRow(e, d));
            }

            if (!any && _svc.LastRefresh != null)
            {
                AgendaPanel.Children.Add(new TextBlock
                {
                    Text = $"Nic więcej w ciągu {_agendaDays} dni.",
                    Foreground = (Brush)FindResource("Subtle"),
                    FontSize = 12,
                    Margin = new Thickness(10, 8, 0, 4),
                });
            }
            AgendaScroll.ScrollToTop();
        }

        private UIElement BuildEventRow(CalEvent e, DateTime day)
        {
            var grid = new Grid { Margin = new Thickness(0, 1, 0, 1) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var bar = new Rectangle { Fill = BrushFrom(e.Color), RadiusX = 2, RadiusY = 2, Margin = new Thickness(0, 2, 0, 2) };
            grid.Children.Add(bar);

            var text = new StackPanel { Margin = new Thickness(10, 0, 6, 0) };
            text.Children.Add(new TextBlock { Text = e.Title, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            text.Children.Add(new TextBlock
            {
                Text = TimeLabel(e, day) + " · " + e.CalendarName,
                Foreground = (Brush)FindResource("Subtle"),
                FontSize = 12,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            if (!string.IsNullOrWhiteSpace(e.Location) && !LinkExtractor.LooksLikeUrl(e.Location))
            {
                text.Children.Add(new TextBlock
                {
                    Text = e.Location,
                    Foreground = (Brush)FindResource("Subtle"),
                    FontSize = 12,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                });
            }
            Grid.SetColumn(text, 1);
            grid.Children.Add(text);

            if (e.JoinUrl != null)
            {
                var join = new Button
                {
                    Style = (Style)FindResource("FlatButton"),
                    Content = "Dołącz",
                    Foreground = (Brush)FindResource("Accent"),
                    VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = HostOf(e.JoinUrl),
                };
                var url = e.JoinUrl;
                join.Click += (_, _) => OpenMeeting(url);
                Grid.SetColumn(join, 2);
                grid.Children.Add(join);
            }

            var row = new Border { Padding = new Thickness(10, 6, 6, 6), CornerRadius = new CornerRadius(4), Background = Brushes.Transparent, Child = grid };
            row.MouseEnter += (_, _) => row.Background = new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
            row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
            if (!e.AllDay && e.End <= DateTime.Now && e.End > e.Start) row.Opacity = 0.55;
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
                s += " · problem: " + errors.Count;
                StatusText.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xB9, 0x00));
                StatusText.ToolTip = string.Join(Environment.NewLine, errors);
            }
            else
            {
                StatusText.Foreground = (Brush)FindResource("Subtle");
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

        private void Settings_Click(object sender, RoutedEventArgs e)
        {
            HideFlyout();
            SettingsRequested?.Invoke();
        }

        private void OpenMeeting(string url)
        {
            // drugi raz walidujemy – otwieramy tylko https na znanych hostach spotkań
            if (!LinkExtractor.IsAllowedMeetingUrl(url)) return;
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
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
            return e.End > e.Start ? $"{s} – {en}" : s;
        }

        private static string HostOf(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : url;

        private static readonly Dictionary<string, Brush> BrushCache = new();

        private static Brush BrushFrom(string hex)
        {
            if (BrushCache.TryGetValue(hex, out var b)) return b;
            try
            {
                var c = (Color)ColorConverter.ConvertFromString(hex);
                b = new SolidColorBrush(c);
            }
            catch
            {
                b = new SolidColorBrush(Color.FromRgb(0x03, 0x9B, 0xE5));
            }
            b.Freeze();
            BrushCache[hex] = b;
            return b;
        }
    }
}

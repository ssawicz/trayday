using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using CalendarFlyout.Core;

namespace CalendarFlyout.UI
{
    /// <summary>Podgląd wydarzeń z lokalnego pliku .ics, z przyciskiem otwierającym okno „Nowe wydarzenie”.</summary>
    public partial class IcsPreviewWindow : Window
    {
        private static readonly CultureInfo Pl = CultureInfo.GetCultureInfo("pl-PL");
        private readonly Action<IcsPreviewItem> _add;

        internal IcsPreviewWindow(string fileName, IcsFilePreview preview, bool canAdd, Action<IcsPreviewItem> add)
        {
            InitializeComponent();
            _add = add;

            // nazwa pliku też pochodzi od obcej osoby (załącznik): bez znaków sterujących i bidi
            FileNameText.Text = TextSanitizer.Clean(fileName, singleLine: true, max: 120);
            var calName = preview.CalendarName;
            if (!string.IsNullOrWhiteSpace(calName)) FileNameText.ToolTip = "Kalendarz: " + calName;

            var methodText = IcsFile.MethodText(preview.Method);
            if (methodText != null) { MethodText.Text = methodText; MethodText.Visibility = Visibility.Visible; }

            EventList.ItemsSource = preview.Items.Select(i => new Row(i, canAdd)).ToList();

            string? footer = null;
            if (preview.Items.Count == 0) footer = "Plik nie zawiera wydarzeń.";
            else if (preview.TotalEvents > preview.Items.Count)
                footer = $"Pokazano {preview.Items.Count} najwcześniejszych z {preview.TotalEvents} wydarzeń.";
            if (!canAdd && preview.Items.Any(i => !i.Cancelled))
                footer = (footer != null ? footer + " " : "") + "Żeby dodać wydarzenie do kalendarza, połącz konto Google w Ustawieniach.";
            if (footer != null) { FooterText.Text = footer; FooterText.Visibility = Visibility.Visible; }
        }

        private void Add_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement { Tag: Row row }) _add(row.Item);
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();

        /// <summary>Wiersz listy. Link do spotkania tylko jako host (tekst), bez klikania z podglądu.</summary>
        public sealed class Row
        {
            public Row(IcsPreviewItem item, bool canAdd)
            {
                Item = item;
                Title = item.Title;
                When = WhenText(item);
                Location = item.Location ?? "";
                Join = item.JoinUrl != null && Uri.TryCreate(item.JoinUrl, UriKind.Absolute, out var u) ? "Spotkanie online: " + u.Host : "";
                Note = item.Cancelled ? "Odwołane."
                    : item.Recurring ? "Wydarzenie cykliczne: pokazane i dodawane jest pierwsze wystąpienie; powtórzenia ustaw w Google."
                    : item.SingleOccurrenceChange ? "Zmiana jednego wystąpienia wydarzenia cyklicznego."
                    : "";
                AddVisibility = canAdd && !item.Cancelled ? Visibility.Visible : Visibility.Collapsed;
            }

            public IcsPreviewItem Item { get; }
            public string Title { get; }
            public string When { get; }
            public string Location { get; }
            public string Join { get; }
            public string Note { get; }
            public Visibility LocationVisibility => Location.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            public Visibility JoinVisibility => Join.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            public Visibility NoteVisibility => Note.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            public Visibility AddVisibility { get; }

            private static string WhenText(IcsPreviewItem i)
            {
                if (i.AllDay)
                {
                    var last = i.End.Date > i.Start.Date ? i.End.Date.AddDays(-1) : i.Start.Date;
                    var first = i.Start.ToString("ddd d MMMM yyyy", Pl);
                    return last == i.Start.Date ? first + ", cały dzień" : first + " – " + last.ToString("ddd d MMMM yyyy", Pl) + ", cały dzień";
                }
                var s = i.Start.ToString("ddd d MMMM yyyy, H:mm", Pl);
                if (i.End <= i.Start) return s;
                return i.End.Date == i.Start.Date
                    ? s + "–" + i.End.ToString("H:mm", Pl)
                    : s + " – " + i.End.ToString("ddd d MMMM yyyy, H:mm", Pl);
            }
        }
    }
}

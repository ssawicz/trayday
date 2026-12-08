using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace CalendarFlyout.Core
{
    /// <summary>Jedno wydarzenie z otwartego pliku .ics, gotowe do podglądu (teksty już oczyszczone przez parser).</summary>
    public sealed class IcsPreviewItem
    {
        public string Title { get; init; } = "";
        public DateTime Start { get; init; }
        /// <summary>Koniec wyłączny (dla całodniowych: północ dnia następnego), jak w <see cref="CalEvent"/>.</summary>
        public DateTime End { get; init; }
        public bool AllDay { get; init; }
        public string? Location { get; init; }
        public string? Description { get; init; }
        public string? JoinUrl { get; init; }
        /// <summary>Wydarzenie cykliczne (RRULE albo RDATE); podgląd pokazuje pierwsze wystąpienie.</summary>
        public bool Recurring { get; init; }
        /// <summary>Zmiana jednego wystąpienia wydarzenia cyklicznego (RECURRENCE-ID).</summary>
        public bool SingleOccurrenceChange { get; init; }
        /// <summary>Odwołane: STATUS:CANCELLED albo cały plik z METHOD:CANCEL.</summary>
        public bool Cancelled { get; init; }

        /// <summary>Wydarzenie do okna „Nowe wydarzenie” (koniec całodniowych włącznie, jak w <see cref="NewEvent"/>).</summary>
        public NewEvent ToNewEvent() => new()
        {
            Title = Title,
            Start = AllDay ? Start.Date : Start,
            End = AllDay ? (End.Date > Start.Date ? End.Date.AddDays(-1) : Start.Date) : (End > Start ? End : Start.AddHours(1)),
            AllDay = AllDay,
            Location = Location,
            Description = Description,
        };
    }

    public sealed class IcsFilePreview
    {
        public string? CalendarName { get; init; }
        /// <summary>METHOD z VCALENDAR (REQUEST zaproszenie, CANCEL odwołanie, PUBLISH, REPLY …) albo null.</summary>
        public string? Method { get; init; }
        public IReadOnlyList<IcsPreviewItem> Items { get; init; } = Array.Empty<IcsPreviewItem>();
        /// <summary>Wszystkich wydarzeń w pliku; podgląd pokazuje najwyżej <see cref="IcsFile.MaxPreviewItems"/>.</summary>
        public int TotalEvents { get; init; }
    }

    /// <summary>
    /// Otwieranie lokalnego pliku .ics (zaproszenie z e-maila, plik z dysku). Treść pochodzi od obcych osób,
    /// więc obowiązują te same limity co dla subskrypcji: rozmiar, nagłówek BEGIN:VCALENDAR, limity parsera.
    /// Plik niczego nie dodaje sam: podgląd tylko pokazuje wydarzenia.
    /// </summary>
    public static class IcsFile
    {
        /// <summary>Limit tekstu, ten sam co dla subskrypcji.</summary>
        public const int MaxChars = IcsCalendarSource.MaxChars;
        /// <summary>Limit rozmiaru pliku przed odczytem (UTF-8 z BOM i znakami wielobajtowymi).</summary>
        public const long MaxBytes = 4L * MaxChars;
        public const int MaxPreviewItems = 50;
        /// <summary>Najdłuższa ścieżka przyjmowana z linii poleceń i od drugiej instancji programu.</summary>
        public const int MaxPathLength = 4096;

        /// <summary>
        /// Sprawdza ścieżkę z linii poleceń, okna wyboru pliku albo od drugiej instancji. Przyjmuje tylko pełną
        /// ścieżkę lokalną (z literą dysku, także zamapowanego) do istniejącego pliku .ics. Odrzuca ścieżki UNC
        /// i urządzeń (\\serwer\…, \\?\…, \\.\…): otwarcie ich łączy się z serwerem i wysyła mu dane logowania Windows.
        /// </summary>
        public static bool TryValidatePath(string? path, out string fullPath, out string error)
        {
            fullPath = "";
            error = "";
            if (string.IsNullOrWhiteSpace(path) || path.Length > MaxPathLength || path.IndexOf('\0') >= 0)
            {
                error = "nieprawidłowa ścieżka pliku";
                return false;
            }
            path = path.Trim().Trim('"');
            if (path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal) || !Path.IsPathFullyQualified(path))
            {
                error = "obsługiwane są tylko pliki na dysku tego komputera";
                return false;
            }
            try { path = Path.GetFullPath(path); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                error = "nieprawidłowa ścieżka pliku";
                return false;
            }
            if (path.StartsWith(@"\\", StringComparison.Ordinal))
            {
                error = "obsługiwane są tylko pliki na dysku tego komputera";
                return false;
            }
            if (!string.Equals(Path.GetExtension(path), ".ics", StringComparison.OrdinalIgnoreCase))
            {
                error = "to nie jest plik .ics";
                return false;
            }
            if (!File.Exists(path))
            {
                error = "plik nie istnieje";
                return false;
            }
            fullPath = path;
            return true;
        }

        /// <summary>Wczytuje plik (po <see cref="TryValidatePath"/>) i buduje podgląd. Błędy jako <see cref="SourceException"/>.</summary>
        public static IcsFilePreview Load(string fullPath)
        {
            string text;
            try
            {
                var info = new FileInfo(fullPath);
                if (info.Length > MaxBytes) throw new SourceException("plik za duży");
                using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                var sb = new StringBuilder();
                var buf = new char[16384];
                int n;
                while ((n = reader.Read(buf, 0, buf.Length)) > 0)
                {
                    sb.Append(buf, 0, n);
                    if (sb.Length > MaxChars) throw new SourceException("plik za duży");
                }
                text = sb.ToString();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new SourceException("nie można odczytać pliku");
            }
            return FromText(text);
        }

        /// <summary>Podgląd z treści pliku. Treść, która nie zaczyna się od BEGIN:VCALENDAR, jest odrzucana.</summary>
        public static IcsFilePreview FromText(string text)
        {
            if (!text.TrimStart((char)0xFEFF, ' ', '\r', '\n', '\t').StartsWith("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase))
                throw new SourceException("to nie jest plik iCal");

            var cal = IcsCalendar.Parse(text);
            string? method = ReadMethod(text);
            bool fileCancels = method == "CANCEL";

            var items = new List<IcsPreviewItem>();
            foreach (var ev in cal.Events)
            {
                try
                {
                    var start = ev.Start.ToLocal();
                    var end = IcsCalendar.ComputeEnd(ev, start);
                    items.Add(new IcsPreviewItem
                    {
                        Title = string.IsNullOrWhiteSpace(ev.Summary) ? "(bez tytułu)" : ev.Summary,
                        Start = start,
                        End = end,
                        AllDay = ev.Start.IsDate,
                        Location = ev.Location,
                        Description = ev.CleanDescription,
                        JoinUrl = ev.JoinUrl,
                        Recurring = ev.RecurrenceId == null && (ev.RRule != null || ev.RDates.Count > 0),
                        SingleOccurrenceChange = ev.RecurrenceId != null,
                        Cancelled = fileCancels || ev.Status == "CANCELLED",
                    });
                }
                catch (Exception ex) when (ex is ArgumentException or OverflowException or FormatException)
                {
                    // wydarzenie z datą poza zakresem pomijamy, reszta pliku się pokazuje
                }
            }

            return new IcsFilePreview
            {
                CalendarName = cal.CalendarName,
                Method = method,
                TotalEvents = items.Count,
                Items = items.OrderBy(i => i.Start).Take(MaxPreviewItems).ToList(),
            };
        }

        /// <summary>METHOD na poziomie VCALENDAR (przed pierwszym komponentem), wielkimi literami, albo null.</summary>
        private static string? ReadMethod(string text)
        {
            int depth = 0;
            foreach (var line in IcsCalendar.Unfold(text))
            {
                if (!IcsCalendar.TryParseLine(line, out var name, out _, out var value)) continue;
                if (name == "BEGIN") { depth++; if (depth > 1) return null; continue; }
                if (name == "END") { depth--; continue; }
                if (depth == 1 && name == "METHOD")
                {
                    var m = value.Trim().ToUpperInvariant();
                    return m.Length is > 0 and <= 32 && m.All(char.IsAsciiLetter) ? m : null;
                }
            }
            return null;
        }

        /// <summary>Opis METHOD dla podglądu albo null, gdy nie ma czego dopowiadać.</summary>
        public static string? MethodText(string? method) => method switch
        {
            "REQUEST" => "Zaproszenie na spotkanie. Dodanie do kalendarza nie wysyła organizatorowi odpowiedzi.",
            "CANCEL" => "Odwołanie spotkania. Usuń je z kalendarza ręcznie, jeśli już tam jest.",
            "REPLY" => "Odpowiedź uczestnika na zaproszenie.",
            "COUNTER" => "Propozycja innego terminu od uczestnika.",
            _ => null,
        };
    }
}

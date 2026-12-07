using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CalendarFlyout.Core
{
    /// <summary>Łączy wszystkie źródła, trzyma ostatnio pobrane dane, odświeża bez nakładania się.</summary>
    public sealed class CalendarService
    {
        private readonly object _lock = new();
        private readonly SemaphoreSlim _refreshGate = new(1, 1);
        private List<ICalendarSource> _sources = new();
        private readonly Dictionary<string, IEventProvider> _providers = new();

        public event Action? Updated;
        public DateTime? LastRefresh { get; private set; }
        public bool IsRefreshing { get; private set; }
        /// <summary>Limit jednego źródła w RefreshAsync (obrona w głąb: zawieszone źródło nie blokuje pozostałych).</summary>
        public TimeSpan SourceTimeout { get; init; } = TimeSpan.FromSeconds(120);

        public void SetSources(IEnumerable<ICalendarSource> sources)
        {
            lock (_lock)
            {
                _sources = sources.ToList();
                var ids = _sources.Select(s => s.Id).ToHashSet();
                foreach (var stale in _providers.Keys.Where(k => !ids.Contains(k)).ToList())
                    _providers.Remove(stale);
            }
            Updated?.Invoke();
        }

        public async Task RefreshAsync(CancellationToken ct)
        {
            if (!await _refreshGate.WaitAsync(0, ct).ConfigureAwait(false)) return; // już trwa
            try
            {
                IsRefreshing = true;
                Updated?.Invoke();
                List<ICalendarSource> snapshot;
                lock (_lock) snapshot = _sources.ToList();

                var results = await Task.WhenAll(snapshot.Select(s => LoadWithTimeoutAsync(s, ct))).ConfigureAwait(false);
                lock (_lock)
                {
                    // źródło, które przekroczyło czas (p == null), zachowuje poprzednie dane
                    foreach (var (s, p) in results)
                        if (p != null && _sources.Any(x => x.Id == s.Id)) _providers[s.Id] = p;
                }
                LastRefresh = DateTime.Now;
            }
            finally
            {
                IsRefreshing = false;
                _refreshGate.Release();
                Updated?.Invoke();
            }
        }

        private async Task<(ICalendarSource s, IEventProvider? p)> LoadWithTimeoutAsync(ICalendarSource s, CancellationToken ct)
        {
            using var c = CancellationTokenSource.CreateLinkedTokenSource(ct);
            c.CancelAfter(SourceTimeout);
            try
            {
                // WaitAsync: także źródło, które zignoruje token, nie zatrzyma bramki odświeżania
                return (s, await s.LoadAsync(c.Token).WaitAsync(SourceTimeout, ct).ConfigureAwait(false));
            }
            catch (TimeoutException) { return (s, null); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return (s, null); }
        }

        public IReadOnlyList<string> Errors
        {
            get
            {
                lock (_lock)
                    return _sources.Where(s => s.LastError != null)
                                   .Select(s => $"{s.Name}: {s.LastError}{(s.FromCache ? " (dane z pamięci)" : "")}")
                                   .ToList();
            }
        }

        public IReadOnlyList<CalEvent> GetEvents(DateTime from, DateTime to)
        {
            List<(ICalendarSource s, IEventProvider p)> pairs;
            lock (_lock)
                pairs = _sources.Where(s => _providers.ContainsKey(s.Id)).Select(s => (s, _providers[s.Id])).ToList();

            var all = new List<CalEvent>();
            foreach (var (s, p) in pairs)
            {
                foreach (var e in p.GetEvents(from, to))
                {
                    e.CalendarId = s.Id;
                    e.CalendarName = TextSanitizer.Clean(s.Name, singleLine: true, max: 100) ?? "";
                    e.Color = s.Color;
                    all.Add(e);
                }
            }
            return all.OrderBy(e => e.Start.Date).ThenBy(e => e.AllDay ? 0 : 1).ThenBy(e => e.Start).ThenBy(e => e.Title).ToList();
        }
    }
}

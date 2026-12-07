using System;
using System.Threading;

namespace CalendarFlyout.Core
{
    /// <summary>
    /// Licznik „generacji” połączonego konta. Każda zmiana konta (rozłączenie, nowy identyfikator klienta,
    /// ponowne logowanie) zwiększa go pod blokadą. Operacje w tle zapamiętują generację z chwili startu
    /// i nie mogą już zmienić stanu konta, które w międzyczasie się zmieniło (np. zapisać rotowanego tokenu
    /// po „Rozłącz” albo odtworzyć pamięci podręcznej rozłączonego konta).
    /// </summary>
    public sealed class AccountGeneration
    {
        private readonly object _sync = new();
        private int _value;

        public int Current => Volatile.Read(ref _value);

        public bool IsCurrent(int generation) => Current == generation;

        /// <summary>Funkcja sprawdzająca, czy generacja z tej chwili jest nadal bieżąca.</summary>
        public Func<bool> Snapshot()
        {
            var g = Current;
            return () => IsCurrent(g);
        }

        /// <summary>Zmienia konto: nowa generacja i zmiany stanu w jednej sekcji krytycznej.</summary>
        public void Change(Action mutate)
        {
            lock (_sync)
            {
                _value++;
                mutate();
            }
        }

        /// <summary>
        /// Zapis rotowanego refresh tokenu: tylko z bieżącej generacji i tylko gdy zapisany token to wciąż
        /// ten, który właśnie wymieniono (inaczej token starego konta nadpisałby token nowego).
        /// </summary>
        public bool TryRotate(int generation, Func<string?> readStored, string oldToken, Action apply)
        {
            lock (_sync)
            {
                if (generation != _value || readStored() != oldToken) return false;
                apply();
                return true;
            }
        }
    }
}

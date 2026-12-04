# Zmiany

Opis wydań. Sekcja danej wersji trafia do opisu wydania na GitHubie (workflow `wydanie`), więc nagłówek musi mieć postać `## <wersja> - <data>`.

## 1.1.0 - 2026-12-04

Powiadomienia o nowych wersjach, okno „O programie” i automatyczne wydania. Instalator jest niepodpisany, więc Windows SmartScreen ostrzega o nieznanym wydawcy.

Zmiany sprawdzono testami automatycznymi. W działającym programie nie zostały jeszcze przeklikane: dymek z powiadomieniem, pozycja menu „Pobierz wersję…” i nowe pole w Ustawieniach. Lista rzeczy do przejścia ręcznie jest w `TESTY-RECZNE.md`.

### Zmiany

- Powiadomienie o nowej wersji: po starcie i potem raz na dobę program pyta API GitHuba o listę wydań. Gdy jest nowsza wersja, pokazuje dymek i pozycję „Pobierz wersję …” na górze menu ikony. Kliknięcie otwiera stronę wydania; program niczego nie pobiera ani nie instaluje sam. Do wyłączenia w Ustawieniach („Informuj o nowych wersjach”). To jedyne połączenie, którego nie zlecasz sam, i nie wysyła żadnych danych z programu.
- „O programie…” w menu ikony: numer wersji, licencja i link do repozytorium.
- Odporność parsera iCal na uszkodzone i złośliwe pliki .ics: błędne liczby w RRULE i ogromne DURATION nie wyłączają już całego kalendarza, a długie listy BYDAY/BYMONTHDAY nie zawieszają panelu (jedno zepsute wydarzenie jest pomijane).
- Nazwa programu widoczna dla użytkownika: TrayDay.
- Wydania budowane w GitHub Actions z pliku `SHA256SUMS` i atestacją pochodzenia; CI uruchamia testy przy każdym pushu.

### Przed aktualizacją

- Instalator 1.1.0 zastępuje 1.0.0 w miejscu (ten sam identyfikator aplikacji). Ustawienia, adresy kalendarzy i połączenie z Google zostają.
- Wersja 1.0.0 nie ma sprawdzania aktualizacji, więc o tym wydaniu nie powie: trzeba ją zaktualizować ręcznie.

### Pliki

- `TrayDay-Setup-1.1.0.exe` – instalator dla Windows 10 1809+/11 (x64), z .NET w środku.
- `SHA256SUMS` – suma kontrolna instalatora.

## 1.0.0 - 2026-12-04

Pierwsze wydanie: panel kalendarza nad zegarem Windows 11, adresy iCal i konto Google, przycisk „Dołącz”, dodawanie wydarzeń, instalator bez uprawnień administratora.

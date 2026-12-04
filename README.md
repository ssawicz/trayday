# TrayDay

[![ci](https://github.com/ssawicz/trayday/actions/workflows/ci.yml/badge.svg)](https://github.com/ssawicz/trayday/actions/workflows/ci.yml)
[![wydanie](https://img.shields.io/github/v/release/ssawicz/trayday?label=wydanie)](https://github.com/ssawicz/trayday/releases/latest)
[![licencja](https://img.shields.io/github/license/ssawicz/trayday?label=licencja)](LICENSE)

*Kalendarz w zasobniku Windows: zerknij na plan dnia jednym kliknięciem w zegar.*

Panel kalendarza nad zegarem w Windows 11: siatka miesiąca, agenda na 7 dni, kolory kalendarzy, przycisk „Dołącz” dla Teams/Meet/ClickMeeting/Zoom.
Otwiera się z ikony w zasobniku (pokazuje dzisiejszy dzień) albo skrótem **Win+Shift+K**. Zamyka się po kliknięciu obok lub klawiszem Esc.

Źródła wydarzeń:
- **adresy iCal** (.ics): Google Calendar, Outlook, USOS i każdy inny kalendarz z adresem iCal, także cudze kalendarze publiczne;
- **konto Google** (Google Calendar API): kalendarze udostępnione i dodawanie wydarzeń z poziomu panelu.

> **English:** a calendar flyout for the Windows 11 taskbar clock: month grid, 7-day agenda, calendar colors and a „Join” button for online meetings.
> Reads iCal (.ics) feeds and, optionally, Google Calendar via your own OAuth client. The interface is in Polish only.
> Download the installer from [Releases](../../releases). Requires Windows 10 1809+ / Windows 11, x64; no administrator rights needed.

## Stan projektu

Bieżące wydanie to 1.1.0; opis zmian jest w [CHANGELOG.md](CHANGELOG.md). Program powstał na własny użytek i jest rozwijany na Windows 11 z kalendarzami Google.

Parser iCal, OAuth i klient Google API, sprawdzanie wersji oraz cicha instalacja i odinstalowanie mają testy automatyczne (uruchamiane w CI).
Bez potwierdzenia na innych komputerach: kalendarze z Outlooka i innych źródeł niż Google, pasek zadań w innym miejscu niż na dole,
monitory z różną skalą, Windows 10 oraz powiadomienie o nowej wersji (dodane w 1.1.0).
Lista kontrolna do przejścia ręcznie przed wydaniem jest w [TESTY-RECZNE.md](TESTY-RECZNE.md). Błędy i pomysły: [Issues](../../issues).

## 1. Instalacja

Pobierz `TrayDay-Setup-….exe` z zakładki [Releases](../../releases) i uruchom.
Instalator nie wymaga uprawnień administratora i ma w środku .NET, więc nic więcej nie trzeba instalować.
Program trafia do `%LOCALAPPDATA%\Programs\TrayDay`, dostaje skrót w menu Start i opcjonalnie autostart.

Instalator nie jest podpisany certyfikatem, więc Windows SmartScreen może pokazać „System Windows ochronił ten komputer”.
Kliknij **Więcej informacji → Uruchom mimo to**. Jeśli wolisz, zbuduj program sam ze źródeł (punkt 6).

Odinstalowanie: **Ustawienia → Aplikacje → TrayDay**. Deinstalator pyta, czy usunąć też ustawienia (domyślnie zostają).

**Sprawdzenie pobranego pliku.** Każde wydanie od 1.1.0 ma plik `SHA256SUMS` i atestację pochodzenia z GitHub Actions,
czyli dowód, że instalator zbudował workflow z tego repozytorium, a nie ktoś na swoim komputerze:

```powershell
Get-FileHash .\TrayDay-Setup-1.1.0.exe   # porównaj z SHA256SUMS
gh attestation verify .\TrayDay-Setup-1.1.0.exe --repo ssawicz/trayday
```

**Aktualizacje.** Program po starcie i raz na dobę sprawdza, czy jest nowsza wersja, i pokazuje dymek z linkiem do strony wydania.
Nową wersję instalujesz, uruchamiając jej instalator; ustawienia zostają. Powiadomienia wyłączysz w Ustawieniach.

## 2. Adresy iCal z Google

Dla każdego kalendarza, który chcesz widzieć:

1. calendar.google.com → ⚙ → **Ustawienia** → po lewej kliknij kalendarz.
2. Sekcja **Integracja kalendarza** → **Tajny adres w formacie iCal** → kopiuj.
3. W programie: **Ustawienia → Nowy** → nazwa, kolor, wklej adres → **Testuj** → **Zapisz**.

Kalendarz subskrybowany w Google z zewnętrznego adresu (np. plan zajęć z USOSweba) nie ma tajnego adresu. Wklej wtedy oryginalny adres iCal z jego źródła.

Google odświeża tajne adresy z kilkuminutowym opóźnieniem. Program pobiera dane co 5 minut i przy otwarciu, jeśli od ostatniego pobrania minęły ponad 2 minuty.

### Cudzy kalendarz publiczny (masz tylko link albo kod do wstawienia na stronę)

Wklej w polu adresu, co masz: link `https://calendar.google.com/calendar/embed?src=…`, cały kod `<iframe …>`, link z `?cid=…` albo sam identyfikator `…@group.calendar.google.com`.
Program sam zamieni to na publiczny adres `https://calendar.google.com/calendar/ical/<identyfikator>/public/basic.ics`.
Jeśli kod iframe zawiera kilka kalendarzy (kilka `src=`), brany jest pierwszy. Pozostałe dodaj osobno, wklejając ich identyfikatory.
Działa tylko dla kalendarza ustawionego jako publiczny („Udostępnij publicznie”). Jeśli test zwróci HTTP 404, właściciel nie udostępnił go publicznie.

## 3. Konto Google (opcjonalnie): kalendarze udostępnione + dodawanie wydarzeń

Program nie ma wbudowanego klienta Google. Każdy używa własnego, darmowego projektu w Google Cloud, więc Twoje dane nie przechodzą przez nikogo innego.
Google Calendar API nie ma opłat, obowiązują tylko limity zapytań (program zużywa ułamek). Projekt nie wymaga karty ani konta rozliczeniowego.

### Jednorazowa konfiguracja w Google Cloud (ok. 10 minut)

1. Wejdź na https://console.cloud.google.com zalogowany na konto Google, którego kalendarz chcesz widzieć → u góry wybór projektu → **Nowy projekt**, np. „TrayDay”.
2. **Interfejsy API i usługi → Biblioteka** → wyszukaj **Google Calendar API** → **Włącz**.
3. **Google Auth Platform** (dawniej „Ekran zgody OAuth”) → **Rozpocznij**:
   nazwa aplikacji np. „TrayDay”, e-mail pomocy: Twój, odbiorcy: **Zewnętrzni**, e-mail kontaktowy: Twój → Utwórz.
4. **Odbiorcy (Audience)** → **Opublikuj aplikację** (stan „W produkcji”).
   Ważne: w stanie „Testowanie” Google unieważnia tokeny po 7 dniach i trzeba by łączyć konto co tydzień.
   Weryfikacja przez Google nie jest potrzebna do użytku własnego; przy logowaniu pojawi się tylko ostrzeżenie o niezweryfikowanej aplikacji.
5. (opcjonalnie) **Dostęp do danych** → Dodaj zakresy: `.../auth/calendar.calendarlist.readonly` i `.../auth/calendar.events`.
6. **Klienci** → **Utwórz klienta** → typ: **Aplikacja komputerowa** → Utwórz → **Pobierz JSON**.

### W programie

1. Ustawienia → zakładka **Konto Google** → **Wczytaj plik klienta OAuth…** → wskaż pobrany `client_secret_….json`.
   Dane są zapisywane zaszyfrowane; plik .json usuń potem z dysku (Pobrane).
2. **Połącz konto Google** → zaloguj się w przeglądarce.
   Ekran „Google nie zweryfikował tej aplikacji” → **Zaawansowane** → **Przejdź do …** (to Twój własny projekt).
   Zaznacz **oba** uprawnienia.
3. Zaznacz kalendarze do pokazania. Kalendarze z iCal dla tych samych danych wyłącz albo usuń, żeby nie dublować wydarzeń.
4. Przycisk **+** w kalendarzu (nad agendą) dodaje wydarzenie w wybranym dniu, do kalendarza z prawem zapisu.

### Co program może na koncie Google

- Zakresy: **lista kalendarzy (tylko odczyt)** oraz **wydarzenia (odczyt i zapis)** we wszystkich kalendarzach, do których masz dostęp.
  Bez dostępu do Gmaila, Dysku, kontaktów, ustawień kalendarzy ani ich udostępniania.
- Token odświeżania jest zapisany tylko zaszyfrowany DPAPI. Kto go ukradnie razem z Twoim kontem Windows, może czytać i zmieniać wydarzenia.
- **Rozłącz** w ustawieniach unieważnia token w Google. Dostęp można też odebrać na https://myaccount.google.com/connections.
- Logowanie: przekierowanie tylko na `127.0.0.1` (losowy port), PKCE i sprawdzanie parametru `state`.
- Konto służbowe lub szkolne (Google Workspace) może nie zadziałać: administrator mógł zablokować niezweryfikowane aplikacje.
  Wtedy użyj adresów iCal albo poproś o udostępnienie kalendarza na prywatne konto Google.

## 4. Bezpieczeństwo i prywatność

- Program nie ma własnego serwera i nie zbiera żadnych danych. Łączy się tylko z adresami kalendarzy, które sam dodasz, i z Google API.
- Jedyne połączenie, którego nie zlecasz sam: po starcie i raz na dobę zapytanie `api.github.com` o listę wydań TrayDay.
  Nie wysyła żadnych danych z programu, niczego nie pobiera i da się je wyłączyć (Ustawienia, „Informuj o nowych wersjach”).
- Tajny adres iCal daje każdemu, kto go zna, odczyt kalendarza. Traktuj go jak hasło.
- Adresy są zapisane wyłącznie zaszyfrowane DPAPI (klucz konta Windows) w `%APPDATA%\CalendarFlyout\settings.json`. Nie są pokazywane w oknie ani zapisywane w logach.
- Pobrane pliki .ics są w pamięci podręcznej, również zaszyfrowanej: `%LOCALAPPDATA%\CalendarFlyout\cache`. Dzięki temu program działa bez sieci.
- Adres wyciekł? W Google przy tajnym adresie kliknij **Resetuj**, wklej nowy w programie.
- Przycisk „Dołącz” otwiera wyłącznie linki `https://` na znanych hostach spotkań, żeby treść wydarzenia od obcej osoby nie mogła uruchomić dowolnego adresu.
- Program działa bez uprawnień administratora; autostart to wpis w `HKCU\...\Run`.
- Szczegóły: [polityka prywatności](docs/privacy.html).

## 5. Pliki

| Ścieżka | Zawartość |
|---|---|
| `src/CalendarFlyout/Core` | parser iCal (RRULE, EXDATE, strefy czasowe), źródła, OAuth i klient Google, sprawdzanie wersji – bez zależności od Windows |
| `src/CalendarFlyout/Win` | DPAPI, ustawienia, autostart, ikona w zasobniku, skrót klawiszowy |
| `src/CalendarFlyout/UI` | okno kalendarza, ustawień i dodawania wydarzenia (WPF) |
| `installer/CalendarFlyout.iss` | skrypt instalatora (Inno Setup 6) |
| `tests/CoreTests` | testy parsera: `dotnet run --project tests\CoreTests` |
| `tests/GoogleTests` | testy OAuth i Google API na atrapie serwera: `dotnet run --project tests\GoogleTests` |
| `docs` | strona programu i polityka prywatności (np. dla GitHub Pages) |
| `.github/workflows` | `ci` (budowa i testy przy każdym pushu) i `wydanie` (instalator, tag, wydanie) |
| `CHANGELOG.md`, `TESTY-RECZNE.md` | opis wydań i lista kontrolna przed wydaniem |
| `%LOCALAPPDATA%\CalendarFlyout\error.log` | log błędów |

## 6. Budowa ze źródeł

1. Jeśli nie masz .NET 8 SDK: `winget install Microsoft.DotNet.SDK.8` (potem zamknij i otwórz terminal ponownie).
2. W folderze projektu uruchom `build.cmd`.
3. Gotowy plik: `dist\CalendarFlyout.exe` (wymaga .NET 8 Desktop Runtime).

Opcja `build.cmd selfcontained` daje około 70 MB plik .exe, który działa bez zainstalowanego .NET.
Projekt nie ma żadnych zależności NuGet.

### Instalator

1. Jednorazowo: `winget install JRSoftware.InnoSetup --scope user`.
2. Uruchom `installer.cmd` → `dist\TrayDay-Setup-<wersja>.exe` (ok. 47 MB, .NET jest w środku).

Numer wersji jest tylko w jednym miejscu: `<Version>` w `src/CalendarFlyout/CalendarFlyout.csproj`. Czytają go instalator, workflow wydania i sam program.

### Wydanie

1. Podnieś `<Version>` w `.csproj` i dopisz sekcję `## <wersja> - <data>` na górze [CHANGELOG.md](CHANGELOG.md); wypchnij na `main`.
2. Poczekaj, aż przejdzie workflow **ci**.
3. GitHub → **Actions → wydanie → Run workflow** (z gałęzi `main`). Workflow buduje instalator na czystej maszynie,
   tworzy tag `v<wersja>`, wydanie z opisem z CHANGELOG, plik `SHA256SUMS` i atestację pochodzenia.
4. Przed wydaniem przejdź [TESTY-RECZNE.md](TESTY-RECZNE.md) na zbudowanym instalatorze (jest też w artefaktach przebiegu workflow).

### Praca nad kodem

```powershell
dotnet build src\CalendarFlyout\CalendarFlyout.csproj
dotnet run --project tests\CoreTests     # parser iCal, RRULE, złośliwe .ics, wersje
dotnet run --project tests\GoogleTests   # OAuth i Google API na atrapie serwera
```

Testy liczą czas lokalny w strefie Europe/Warsaw (CI przestawia na nią maszynę).

## Licencja

[MIT](LICENSE)

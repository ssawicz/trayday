# TrayDay

[![ci](https://github.com/ssawicz/trayday/actions/workflows/ci.yml/badge.svg)](https://github.com/ssawicz/trayday/actions/workflows/ci.yml)
[![wydanie](https://img.shields.io/github/v/release/ssawicz/trayday?label=wydanie&cacheSeconds=3600)](https://github.com/ssawicz/trayday/releases/latest)
[![licencja](https://img.shields.io/github/license/ssawicz/trayday?label=licencja)](LICENSE)

Kalendarz w panelu nad zegarem Windows 11. Pokazuje siatkę miesiąca z kolorowymi kropkami kalendarzy i agendę na 7 dni, a przy spotkaniach w Teams, Meet, ClickMeeting i Zoom ma przycisk „Dołącz”.
Panel otwiera się kliknięciem ikony w zasobniku (ikona pokazuje dzisiejszy dzień) albo skrótem Win+Shift+K i zamyka po kliknięciu obok lub klawiszem Esc. Wygląd, jasny albo ciemny, idzie za ustawieniem Windows.

<p>
  <img src="docs/img/panel-ciemny.png" alt="Panel TrayDay w motywie ciemnym: zegar, grudzień 2026 z kolorowymi kropkami kalendarzy i agenda z przyciskami Dołącz" width="300">
  <img src="docs/img/panel-jasny.png" alt="Ten sam panel w motywie jasnym" width="300">
</p>

Na zrzutach są przykładowe wydarzenia. Kolor kółka dzisiejszego dnia i przycisku „Dołącz” to kolor akcentu ustawiony w Windows.

Wydarzenia przychodzą z dwóch źródeł:
- z adresów iCal (.ics): Google Calendar, Outlook, USOS i każdy kalendarz, który ma adres iCal, także cudzy kalendarz publiczny;
- z konta Google przez Google Calendar API, co daje dostęp do kalendarzy udostępnionych i pozwala dodawać wydarzenia z panelu.

> English: a calendar flyout above the Windows 11 taskbar clock with a month grid, a 7-day agenda, calendar colors and a "Join" button for online meetings.
> It reads iCal (.ics) feeds and, optionally, Google Calendar through your own OAuth client. The interface is in Polish.
> The installer is on the [Releases](../../releases) page. It needs Windows 10 1809 or later, x64, and no administrator rights.

## Stan projektu

Bieżące wydanie i lista zmian są w [CHANGELOG.md](CHANGELOG.md). Program powstał na własny użytek i jest rozwijany na Windows 11 z kalendarzami Google.

Testy automatyczne w CI obejmują parser iCal, OAuth i klienta Google API oraz sprawdzanie wersji. Instalacja i odinstalowanie były sprawdzone w trybie cichym.
Nikt jeszcze nie potwierdził na innym komputerze kalendarzy z Outlooka i innych źródeł niż Google, paska zadań u góry lub z boku, monitorów z różną skalą, Windows 10 ani powiadomienia o nowej wersji.
Lista rzeczy do sprawdzenia ręcznie przed wydaniem jest w [TESTY-RECZNE.md](TESTY-RECZNE.md). Błędy i pomysły zgłaszaj w [Issues](../../issues).

## 1. Instalacja

Pobierz `TrayDay-Setup-….exe` ze strony [Releases](../../releases) i uruchom. Instalator nie wymaga uprawnień administratora i ma w środku .NET, więc niczego więcej nie trzeba instalować.
Program trafia do `%LOCALAPPDATA%\Programs\TrayDay`, dostaje skrót w menu Start i, jeśli zostawisz zaznaczoną opcję, uruchamia się razem z Windows.

Instalator nie ma podpisu cyfrowego, dlatego SmartScreen może pokazać „System Windows ochronił ten komputer”. Kliknij „Więcej informacji”, a potem „Uruchom mimo to”. Możesz też zbudować program ze źródeł (punkt 6).

Program odinstalujesz w Ustawieniach Windows, w sekcji Aplikacje. Deinstalator zapyta, czy usunąć też ustawienia; domyślnie zostają.

### Sprawdzenie pobranego pliku

Od wersji 1.1.0 każde wydanie ma plik `SHA256SUMS` i atestację pochodzenia z GitHub Actions. Atestacja potwierdza, że instalator zbudował workflow z tego repozytorium, z konkretnego commita:

```powershell
Get-FileHash .\TrayDay-Setup-<wersja>.exe   # porównaj z SHA256SUMS
gh attestation verify .\TrayDay-Setup-<wersja>.exe --repo ssawicz/trayday
```

### Aktualizacje

Po starcie i potem raz na dobę program sprawdza, czy jest nowsza wersja. Jeśli jest, pokazuje dymek, a w menu ikony pojawia się pozycja „Pobierz wersję …”, która otwiera stronę wydania.
Nową wersję instalujesz jej instalatorem, a ustawienia zostają. Powiadomienia wyłączysz w Ustawieniach programu.

## 2. Adresy iCal z Google

Dla każdego kalendarza, który chcesz widzieć:

1. Na calendar.google.com otwórz Ustawienia (ikona koła zębatego) i po lewej kliknij kalendarz.
2. W sekcji „Integracja kalendarza” skopiuj „Tajny adres w formacie iCal”.
3. W programie otwórz Ustawienia, kliknij „Nowy”, wpisz nazwę, wybierz kolor i wklej adres. Kliknij „Testuj”, a potem „Zapisz”.

Kalendarz, który Google subskrybuje z zewnętrznego adresu (np. plan zajęć z USOSweba), nie ma tajnego adresu. Wklej wtedy oryginalny adres iCal ze źródła.

Google odświeża tajne adresy z kilkuminutowym opóźnieniem. Program pobiera dane co 5 minut, a także przy otwarciu panelu, jeśli od ostatniego pobrania minęły ponad 2 minuty.

### Cudzy kalendarz publiczny

Jeśli masz tylko link albo kod do wstawienia na stronę, wklej go w pole adresu. Program przyjmie link `https://calendar.google.com/calendar/embed?src=…`, cały kod `<iframe …>`, link z `?cid=…` albo sam identyfikator `…@group.calendar.google.com` i zamieni go na publiczny adres `https://calendar.google.com/calendar/ical/<identyfikator>/public/basic.ics`.
Gdy kod iframe zawiera kilka kalendarzy (kilka `src=`), program bierze pierwszy. Pozostałe dodaj osobno, wklejając ich identyfikatory.
To działa tylko z kalendarzem udostępnionym publicznie. HTTP 404 w teście oznacza, że właściciel go nie udostępnił.

## 3. Konto Google (opcjonalnie)

Konto Google daje dostęp do kalendarzy udostępnionych i pozwala dodawać wydarzenia. Program nie ma wbudowanego klienta Google: łączysz go przez własny, darmowy projekt w Google Cloud, więc Twoje dane nie przechodzą przez nikogo innego.
Google Calendar API jest bezpłatne i ma tylko limity zapytań, z których program zużywa niewielką część. Projekt nie wymaga karty ani konta rozliczeniowego.

### Konfiguracja w Google Cloud (raz, około 10 minut)

1. Wejdź na https://console.cloud.google.com, zalogowany na konto, którego kalendarz chcesz widzieć. U góry otwórz wybór projektu i utwórz nowy projekt, np. „TrayDay”.
2. W „Interfejsy API i usługi”, w Bibliotece, wyszukaj Google Calendar API i kliknij „Włącz”.
3. Otwórz Google Auth Platform (dawniej „Ekran zgody OAuth”) i kliknij „Rozpocznij”. Wpisz nazwę aplikacji, np. „TrayDay”, swój e-mail pomocy i kontaktowy, a jako odbiorców wybierz „Zewnętrzni”.
4. W „Odbiorcy” kliknij „Opublikuj aplikację”, żeby miała stan „W produkcji”. W stanie „Testowanie” Google unieważnia tokeny po 7 dniach i konto trzeba by łączyć co tydzień.
   Do użytku własnego weryfikacja przez Google nie jest potrzebna; przy logowaniu zobaczysz tylko ostrzeżenie o niezweryfikowanej aplikacji.
5. Opcjonalnie w „Dostęp do danych” dodaj zakresy `.../auth/calendar.calendarlist.readonly` i `.../auth/calendar.events`.
6. W „Klienci” utwórz klienta typu „Aplikacja komputerowa” i pobierz plik JSON.

### W programie

1. W Ustawieniach, na karcie „Konto Google”, kliknij „Wczytaj plik klienta OAuth…” i wskaż pobrany `client_secret_….json`. Program zapisuje dane zaszyfrowane, więc plik .json możesz potem usunąć z folderu Pobrane.
2. Kliknij „Połącz konto Google” i zaloguj się w przeglądarce. Na ekranie „Google nie zweryfikował tej aplikacji” wybierz „Zaawansowane” i „Przejdź do …”; to Twój własny projekt. Zaznacz oba uprawnienia.
3. Zaznacz kalendarze do pokazania. Jeśli te same kalendarze masz też jako adresy iCal, wyłącz je albo usuń, żeby wydarzenia się nie dublowały.
4. Przycisk + nad agendą dodaje wydarzenie w wybranym dniu do kalendarza, w którym masz prawo zapisu.

### Do czego program ma dostęp na koncie Google

- Do listy kalendarzy (tylko odczyt) i do wydarzeń (odczyt i zapis) we wszystkich kalendarzach, do których masz dostęp. Do Gmaila, Dysku, kontaktów, ustawień kalendarzy i ich udostępniania nie ma dostępu.
- Token odświeżania jest zapisany zaszyfrowany DPAPI. Kto ukradnie go razem z Twoim kontem Windows, może czytać i zmieniać wydarzenia.
- Przycisk „Rozłącz” w ustawieniach unieważnia token w Google. Dostęp możesz też odebrać na https://myaccount.google.com/connections.
- Logowanie przekierowuje tylko na `127.0.0.1` (losowy port) i używa PKCE oraz parametru `state`.
- Konto służbowe lub szkolne (Google Workspace) może nie zadziałać, jeśli administrator zablokował niezweryfikowane aplikacje. Użyj wtedy adresów iCal albo poproś o udostępnienie kalendarza na prywatne konto Google.

## 4. Bezpieczeństwo i prywatność

- Program nie ma własnego serwera i nie zbiera danych. Łączy się z adresami kalendarzy, które dodasz, z Google API, jeśli połączysz konto, oraz raz na dobę z `api.github.com`, żeby pobrać listę wydań TrayDay. To ostatnie zapytanie nie zawiera danych z programu i można je wyłączyć w Ustawieniach („Informuj o nowych wersjach”).
- Tajny adres iCal daje odczyt kalendarza każdemu, kto go zna, więc traktuj go jak hasło. Program zapisuje adresy tylko zaszyfrowane DPAPI (kluczem konta Windows) w `%APPDATA%\CalendarFlyout\settings.json`, nie pokazuje ich w oknie i nie zapisuje w logach.
- Pobrane pliki .ics leżą w zaszyfrowanej pamięci podręcznej w `%LOCALAPPDATA%\CalendarFlyout\cache`, dzięki czemu program pokazuje wydarzenia także bez sieci.
- Jeśli adres wyciekł, kliknij w Google „Resetuj” przy tajnym adresie i wklej nowy w programie.
- „Dołącz” otwiera tylko linki `https://` na znanych serwisach spotkań, więc wydarzenie od obcej osoby nie uruchomi dowolnego adresu.
- Program działa bez uprawnień administratora. Autostart to wpis w `HKCU\...\Run`.
- Więcej w [polityce prywatności](docs/privacy.html).

## 5. Pliki

| Ścieżka | Zawartość |
|---|---|
| `src/CalendarFlyout/Core` | parser iCal (RRULE, EXDATE, strefy czasowe), źródła, OAuth, klient Google i sprawdzanie wersji; bez zależności od Windows |
| `src/CalendarFlyout/Win` | DPAPI, ustawienia, autostart, ikona w zasobniku, skrót klawiszowy |
| `src/CalendarFlyout/UI` | panel kalendarza, ustawienia i okno nowego wydarzenia (WPF, motyw Fluent) |
| `installer/CalendarFlyout.iss` | skrypt instalatora (Inno Setup 6) |
| `tests/CoreTests` | testy parsera, wersji i źródeł |
| `tests/GoogleTests` | testy OAuth i Google API na atrapie serwera |
| `docs` | strona programu i polityka prywatności |
| `.github/workflows` | `ci` buduje i testuje przy każdym pushu, `wydanie` buduje instalator i publikuje wydanie |
| `CHANGELOG.md`, `TESTY-RECZNE.md` | opis wydań i lista kontrolna przed wydaniem |
| `%LOCALAPPDATA%\CalendarFlyout\error.log` | log błędów |

## 6. Budowa ze źródeł

1. Zainstaluj .NET 10 SDK: `winget install Microsoft.DotNet.SDK.10`, potem otwórz nowy terminal.
2. W folderze projektu uruchom `build.cmd`. Gotowy plik to `dist\CalendarFlyout.exe`; wymaga .NET 10 Desktop Runtime.

`build.cmd selfcontained` buduje plik .exe z .NET w środku (około 70 MB). Projekt nie ma zależności NuGet.

### Instalator

1. Raz: `winget install JRSoftware.InnoSetup --scope user`.
2. Uruchom `installer.cmd`. Instalator powstaje w `dist\TrayDay-Setup-<wersja>.exe` i ma około 50 MB.

Numer wersji jest w jednym miejscu, w `<Version>` w `src/CalendarFlyout/CalendarFlyout.csproj`. Czytają go instalator, workflow wydania i sam program.

### Wydanie

1. Podnieś `<Version>` w `.csproj`, dopisz na górze [CHANGELOG.md](CHANGELOG.md) sekcję `## <wersja> - <data>` i wypchnij zmiany na `main`.
2. Poczekaj, aż przejdzie workflow `ci`.
3. Na GitHubie otwórz Actions, wybierz workflow `wydanie` i kliknij „Run workflow” na gałęzi `main`. Workflow zbuduje instalator na czystej maszynie i utworzy tag `v<wersja>` oraz wydanie z opisem z CHANGELOG, plikiem `SHA256SUMS` i atestacją pochodzenia.
4. Przed wydaniem przejdź [TESTY-RECZNE.md](TESTY-RECZNE.md) na instalatorze z artefaktów przebiegu workflow.

### Praca nad kodem

```powershell
dotnet build src\CalendarFlyout\CalendarFlyout.csproj
dotnet run --project tests\CoreTests     # parser iCal, RRULE, złośliwe .ics, wersje
dotnet run --project tests\GoogleTests   # OAuth i Google API na atrapie serwera
```

Testy liczą czas lokalny w strefie Europe/Warsaw, dlatego CI przestawia na nią maszynę.

## Licencja

[MIT](LICENSE)

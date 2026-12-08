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

Wydarzenia przychodzą z trzech źródeł:
- z adresów iCal (.ics): Google Calendar, Outlook, USOS i każdy kalendarz, który ma adres iCal, także cudzy kalendarz publiczny;
- z konta Google przez Google Calendar API, co daje dostęp do kalendarzy udostępnionych i pozwala dodawać wydarzenia z panelu;
- z konta Microsoft przez Microsoft Graph: kalendarze Outlooka ze spotkaniami Teams (tylko odczyt).

O wydarzeniach przypominają powiadomienia Windows, 7 dni i 24 godziny przed, tylko w godzinach pracy.

<img src="docs/img/ustawienia-powiadomienia.png" alt="Okno ustawień TrayDay, strona Powiadomienia: 7 dni i 24 godziny przed, godziny pracy 7:30–15:30, tylko dni robocze" width="620">

> English: a calendar flyout above the Windows 11 taskbar clock with a month grid, a 7-day agenda, calendar colors and a "Join" button for online meetings.
> It reads iCal (.ics) feeds and, optionally, Google Calendar and Outlook/Microsoft 365 (including Teams meetings) after you sign in. The interface is in Polish.
> The installer is on the [Releases](../../releases) page. It needs Windows 10 1809 or later, x64, and no administrator rights.

## Stan projektu

Bieżące wydanie i lista zmian są w [CHANGELOG.md](CHANGELOG.md). Program powstał na własny użytek i jest rozwijany na Windows 11 z kalendarzami Google.

Testy automatyczne w CI obejmują parser iCal, OAuth i klientów Google API oraz Microsoft Graph, a także sprawdzanie wersji. Połączenie z prawdziwym kontem Microsoft nie było jeszcze sprawdzane. Instalacja i odinstalowanie były sprawdzone w trybie cichym.
Nikt jeszcze nie potwierdził na innym komputerze kalendarzy z Outlooka i innych źródeł niż Google, paska zadań u góry lub z boku, monitorów z różną skalą, Windows 10 ani powiadomienia o nowej wersji.
Lista rzeczy do sprawdzenia ręcznie przed wydaniem jest w [TESTY-RECZNE.md](TESTY-RECZNE.md). Błędy i pomysły zgłaszaj w [Issues](../../issues). Podatności bezpieczeństwa zgłaszaj prywatnie, według [SECURITY.md](SECURITY.md), nie w Issues.

## 1. Instalacja

Pobierz `TrayDay-Setup-….exe` ze strony [Releases](../../releases) i uruchom. Instalator nie wymaga uprawnień administratora i ma w środku .NET, więc niczego więcej nie trzeba instalować.
Program trafia zawsze do `%LOCALAPPDATA%\Programs\TrayDay` (instalator nie pozwala wybrać innego folderu), dostaje skrót w menu Start i, jeśli zostawisz zaznaczoną opcję, uruchamia się razem z Windows.

Instalator nie ma podpisu cyfrowego, dlatego SmartScreen może pokazać „System Windows ochronił ten komputer”. Nie uruchamiaj instalatora TrayDay pobranego spoza strony Releases tego repozytorium; przed uruchomieniem możesz go sprawdzić (niżej, „Sprawdzenie pobranego pliku”). Potem kliknij „Więcej informacji” i „Uruchom mimo to”. Możesz też zbudować program ze źródeł (punkt 6).

Program odinstalujesz w Ustawieniach Windows, w sekcji Aplikacje. Deinstalator zawsze unieważnia token Google i usuwa z komputera tokeny kont, tajne adresy iCal i pobrane wydarzenia, także przy cichej deinstalacji. Potem pyta, czy usunąć też pozostałe ustawienia (nazwy i kolory kalendarzy, preferencje); domyślnie zostają. Przy cichej deinstalacji usunie je parametr `/PURGE` (np. `unins000.exe /VERYSILENT /PURGE`). Dostęp aplikacji w Microsoft odbiera się na stronie konta Microsoft.

### Sprawdzenie pobranego pliku

Od wersji 1.1.0 każde wydanie ma plik `SHA256SUMS` i atestację pochodzenia z GitHub Actions. Atestacja potwierdza, że instalator zbudował workflow wydania (`release.yml`) z gałęzi `main` tego repozytorium, z konkretnego commita. Samo `--repo` przyjęłoby atestację z dowolnego workflowu i gałęzi, dlatego polecenie sprawdza też workflow i gałąź:

```powershell
Get-FileHash .\TrayDay-Setup-<wersja>.exe   # porównaj z SHA256SUMS
gh attestation verify .\TrayDay-Setup-<wersja>.exe --repo ssawicz/trayday `
  --signer-workflow ssawicz/trayday/.github/workflows/release.yml `
  --source-ref refs/heads/main `
  --deny-self-hosted-runners
```

### Podpis cyfrowy

Instalator i program nie mają podpisu cyfrowego (Authenticode). Program SignPath Foundation, który daje darmowe certyfikaty projektom open source, w grudniu 2026 odrzucił wniosek TrayDay, bo projekt jest jeszcze mało znany. Wniosek można złożyć ponownie, gdy projekt będzie szerzej używany.

Do tego czasu pochodzenie instalatora potwierdza atestacja z GitHub Actions (wyżej, „Sprawdzenie pobranego pliku”): instalator zbudował workflow wydania z gałęzi `main` tego repozytorium. Każde wydanie przed publikacją zatwierdza właściciel repozytorium, a konto GitHub jest chronione uwierzytelnianiem dwuskładnikowym.

### Aktualizacje

Po starcie i potem raz na dobę program sprawdza, czy jest nowsza wersja. Jeśli jest, pokazuje dymek, a w menu ikony pojawia się pozycja „Pobierz wersję …”, która otwiera stronę wydania.
Nową wersję instalujesz jej instalatorem, a ustawienia zostają. Sprawdzanie wyłączysz w Ustawieniach programu na stronie „Ogólne”, a ręcznie sprawdzisz na stronie „O programie”.

## 2. Adresy iCal z Google

Dla każdego kalendarza, który chcesz widzieć:

1. Na calendar.google.com otwórz Ustawienia (ikona koła zębatego) i po lewej kliknij kalendarz.
2. W sekcji „Integracja kalendarza” skopiuj „Tajny adres w formacie iCal”.
3. W programie otwórz Ustawienia, przejdź na stronę „Adresy iCal”, kliknij „Nowy”, wpisz nazwę, wybierz kolor i wklej adres. Kliknij „Testuj”, a potem „Zapisz”.

Kalendarz, który Google subskrybuje z zewnętrznego adresu (np. plan zajęć z USOSweba), nie ma tajnego adresu. Wklej wtedy oryginalny adres iCal ze źródła.

Google odświeża tajne adresy z kilkuminutowym opóźnieniem. Program pobiera dane co 5 minut, a także przy otwarciu panelu, jeśli od ostatniego pobrania minęły ponad 2 minuty.

### Cudzy kalendarz publiczny

Jeśli masz tylko link albo kod do wstawienia na stronę, wklej go w pole adresu. Program przyjmie link `https://calendar.google.com/calendar/embed?src=…`, cały kod `<iframe …>`, link z `?cid=…` albo sam identyfikator `…@group.calendar.google.com` i zamieni go na publiczny adres `https://calendar.google.com/calendar/ical/<identyfikator>/public/basic.ics`.
Gdy kod iframe zawiera kilka kalendarzy (kilka `src=`), program bierze pierwszy. Pozostałe dodaj osobno, wklejając ich identyfikatory.
To działa tylko z kalendarzem udostępnionym publicznie. HTTP 404 w teście oznacza, że właściciel go nie udostępnił.

### Plik .ics z dysku (zaproszenie z e-maila)

Plik `.ics`, np. zaproszenie na spotkanie z załącznika e-maila, otworzysz w TrayDay przez „Otwórz za pomocą → TrayDay” w Eksploratorze albo pozycją „Otwórz plik .ics…” w menu ikony. Program pokazuje podgląd wydarzeń: tytuł, termin, miejsce i serwis spotkania online.
Przy połączonym koncie Google przycisk „Dodaj do Google…” otwiera okno nowego wydarzenia wypełnione danymi z pliku; sprawdzasz je i zapisujesz. Z wydarzenia cyklicznego dodawane jest tylko pierwsze wystąpienie, a dodanie zaproszenia nie wysyła organizatorowi odpowiedzi. Bez konta Google podgląd tylko pokazuje wydarzenia.
Instalator dodaje TrayDay do listy „Otwórz za pomocą” bez zmiany domyślnego programu dla `.ics` (np. Outlooka). Program otwiera tylko pliki z dysków tego komputera, także zamapowanych, a nie ścieżki sieciowe `\\serwer\…`.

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

1. W Ustawieniach, na stronie „Konto Google”, kliknij „Wczytaj plik klienta OAuth…” i wskaż pobrany `client_secret_….json`. Program zapisuje dane zaszyfrowane, więc plik .json możesz potem usunąć z folderu Pobrane.
2. Kliknij „Połącz konto Google” i zaloguj się w przeglądarce. Na ekranie „Google nie zweryfikował tej aplikacji” wybierz „Zaawansowane” i „Przejdź do …”; to Twój własny projekt. Zaznacz oba uprawnienia.
3. Zaznacz kalendarze do pokazania. Jeśli te same kalendarze masz też jako adresy iCal, wyłącz je albo usuń, żeby wydarzenia się nie dublowały.
4. Przycisk + nad agendą dodaje wydarzenie w wybranym dniu do kalendarza, w którym masz prawo zapisu.
5. Kliknięcie wydarzenia w agendzie otwiera panel szczegółów obok kalendarza. Wydarzenie z kalendarza z prawem zapisu, którego ten kalendarz jest organizatorem, można tam zmienić albo usunąć. W wydarzeniu cyklicznym zmiana dotyczy tylko jednego wystąpienia; serię zmienisz w Google Kalendarzu (przycisk „Otwórz w Google”). Gdy wydarzenie ma gości, Google wysyła im powiadomienie o zmianie albo odwołaniu.

### Do czego program ma dostęp na koncie Google

- Do listy kalendarzy (tylko odczyt) i do wydarzeń (odczyt i zapis) we wszystkich kalendarzach, do których masz dostęp. Do Gmaila, Dysku, kontaktów, ustawień kalendarzy i ich udostępniania nie ma dostępu.
- Token odświeżania jest zapisany zaszyfrowany DPAPI. Kto ukradnie go razem z Twoim kontem Windows, może czytać i zmieniać wydarzenia.
- Przycisk „Rozłącz” w ustawieniach unieważnia token w Google. Unieważnienie wymaga sieci; jeśli Google go nie potwierdzi, program usunie token z komputera i powie, że dostęp trzeba odebrać ręcznie. Wczytanie nowego pliku klienta i „Połącz ponownie” też najpierw unieważniają stary token. Dostęp możesz też odebrać na https://myaccount.google.com/connections.
- Logowanie przekierowuje tylko na `127.0.0.1` (losowy port) i używa PKCE oraz parametru `state`.
- Konto służbowe lub szkolne (Google Workspace) może nie zadziałać, jeśli administrator zablokował niezweryfikowane aplikacje. Użyj wtedy adresów iCal albo poproś o udostępnienie kalendarza na prywatne konto Google.

## 3a. Konto Microsoft: Outlook i Teams (opcjonalnie)

Po połączeniu konta Microsoft (Outlook.com, Microsoft 365, konto służbowe albo szkolne) panel pokazuje wydarzenia z kalendarzy Outlooka, w tym spotkania z Teams z przyciskiem „Dołącz”. Program ma do nich dostęp tylko do odczytu (uprawnienie `Calendars.Read` w Microsoft Graph). Wydarzeń cyklicznych nie rozwija sam: robi to serwer Microsoftu. Kliknięcie wydarzenia pokazuje szczegóły i przycisk „Otwórz w Outlooku”, gdzie można je zmienić.

### W programie

1. W Ustawieniach, na stronie „Konto Microsoft”, wklej identyfikator aplikacji (klienta), jeśli pole jest puste (opis niżej).
2. Kliknij „Połącz konto Microsoft” i zaloguj się w przeglądarce. Zatwierdź dostęp do kalendarzy.
3. Zaznacz kalendarze do pokazania. Na początku włączony jest tylko kalendarz domyślny.

Konto służbowe lub szkolne może wymagać zgody administratora na aplikację. Program pokaże wtedy komunikat o zgodzie administratora. Zostają dwie drogi: poprosić administratora o zgodę albo opublikować kalendarz w Outlooku i dodać go jako adres iCal (Ustawienia Outlooka, Kalendarz, Kalendarze udostępnione, „Opublikuj kalendarz”, link ICS).

„Rozłącz” usuwa token i pobrane wydarzenia z komputera, a potem proponuje otwarcie strony konta Microsoft właściwej dla typu konta. Microsoft nie pozwala aplikacjom desktopowym unieważnić tokenu, więc dostęp odbierzesz całkiem na stronie konta: dla konta prywatnego na account.microsoft.com, w sekcji prywatności i aplikacji z dostępem, a dla konta służbowego lub szkolnego na myapps.microsoft.com.

### Rejestracja aplikacji w Microsoft Entra (raz, około 5 minut)

Aplikacja desktopowa Microsoft nie ma sekretu, tylko publiczny identyfikator. Wystarczy jedna rejestracja dla wszystkich użytkowników tej kopii programu. Do rejestracji potrzebne jest konto służbowe lub szkolne, w którego organizacji użytkownicy mogą rejestrować aplikacje, albo darmowe konto Azure.

1. Wejdź na https://entra.microsoft.com, otwórz „Aplikacje”, „Rejestracje aplikacji” i kliknij „Nowa rejestracja”.
2. Nazwa: np. „TrayDay”. Obsługiwane typy kont: „Konta w dowolnym katalogu organizacyjnym i osobiste konta Microsoft”.
3. Identyfikator URI przekierowania: platforma „Klient publiczny/natywny (aplikacje mobilne i klasyczne)”, adres `http://localhost`. Kliknij „Zarejestruj”.
4. W „Uprawnienia interfejsu API” dodaj uprawnienie delegowane Microsoft Graph `Calendars.Read` (`User.Read` jest dodane domyślnie i może zostać).
5. Skopiuj „Identyfikator aplikacji (klienta)” z karty „Przegląd” i wklej go w ustawieniach TrayDay.

Adres `http://localhost` musi być na platformie aplikacji mobilnych i klasycznych. Na platformie „Sieć Web” Microsoft zażąda sekretu klienta (błąd AADSTS7000218).

## 3b. Powiadomienia o wydarzeniach

TrayDay przypomina o wydarzeniach z włączonych kalendarzy zwykłymi powiadomieniami Windows: 7 dni przed i 24 godziny przed. Kliknięcie powiadomienia otwiera kalendarz na dniu wydarzenia. Gdy kilka przypomnień przypada naraz, przychodzi jedno powiadomienie z listą.

Powiadomienia pojawiają się tylko w godzinach pracy, domyślnie od 7:30 do 15:30 od poniedziałku do piątku. Przypomnienie, które wypadłoby poza tymi godzinami, przychodzi wcześniej: w ostatniej minucie pracy przed terminem. Spotkanie we wtorek o 18:00 dostanie przypomnienie w poniedziałek o 15:29, a spotkanie w poniedziałek o 8:00 w piątek o 15:29. Wydarzenie całodniowe liczy się od początku godzin pracy, więc przypomnienie 24 godziny przed wydarzeniem w środę przyjdzie we wtorek o 7:30.

Jeśli komputer był wyłączony, zaległe przypomnienie pokaże się w najbliższych godzinach pracy, o ile wydarzenie jeszcze się nie zaczęło. Każde przypomnienie pokazuje się raz, także po ponownym uruchomieniu programu. Godziny, dni i rodzaje przypomnień zmienisz w Ustawieniach na stronie „Powiadomienia”. W trybie „Nie przeszkadzać” Windows chowa powiadomienia do centrum powiadomień.

## 4. Bezpieczeństwo i prywatność

- Program nie ma własnego serwera i nie zbiera danych. Łączy się z adresami kalendarzy, które dodasz, z Google API i Microsoft Graph, jeśli połączysz konta, oraz raz na dobę z `api.github.com`, żeby pobrać listę wydań TrayDay. To ostatnie zapytanie zawiera tylko nazwę i numer wersji programu w nagłówku User-Agent (GitHub API wymaga tego nagłówka) i można je wyłączyć w Ustawieniach na stronie „Ogólne” („Informuj o nowych wersjach”).
- Tajny adres iCal daje odczyt kalendarza każdemu, kto go zna, więc traktuj go jak hasło. Program zapisuje adresy tylko zaszyfrowane DPAPI (kluczem konta Windows) w `%LOCALAPPDATA%\CalendarFlyout\secrets.json`, nie pokazuje ich w oknie i nie zapisuje w logach. Tam leżą też tokeny kont i dane klienta OAuth Google. Plik jest tylko na tym komputerze: przy profilu mobilnym nie wędruje na serwer profili, więc na innym komputerze trzeba połączyć konta od nowa. Szyfrowanie DPAPI chroni te dane przed innymi kontami Windows i przed skopiowaniem na inny komputer, ale nie przed złośliwym programem uruchomionym na Twoim koncie.
- Pobrane pliki .ics leżą w zaszyfrowanej pamięci podręcznej w `%LOCALAPPDATA%\CalendarFlyout\cache`, dzięki czemu program pokazuje wydarzenia także bez sieci. Nazwy plików są skrótami, bez identyfikatorów kalendarzy.
- Jawnie (bez szyfrowania) w `%APPDATA%\CalendarFlyout\settings.json` leżą: nazwa albo adres e-mail połączonych kont, nazwy i identyfikatory wybranych kalendarzy (identyfikator kalendarza Google bywa adresem e-mail osoby, która go udostępniła), kolory i ustawienia. Znaczniki pokazanych przypomnień są skrótami bez tytułów; „Rozłącz” i usunięcie kalendarza je czyszczą.
- Jeśli adres wyciekł, kliknij w Google „Resetuj” przy tajnym adresie i wklej nowy w programie.
- „Dołącz” otwiera tylko linki `https://` na znanych serwisach spotkań, więc wydarzenie od obcej osoby nie uruchomi dowolnego adresu.
- Program działa bez uprawnień administratora. Autostart to wpis w `HKCU\...\Run`.
- Więcej w [polityce prywatności](docs/privacy.html).

## 5. Pliki

| Ścieżka | Zawartość |
|---|---|
| `src/CalendarFlyout/Core` | parser iCal (RRULE, EXDATE, strefy czasowe), źródła, OAuth, klienci Google i Microsoft Graph, sprawdzanie wersji; bez zależności od Windows |
| `src/CalendarFlyout/Win` | DPAPI, ustawienia, autostart, ikona w zasobniku, skrót klawiszowy |
| `src/CalendarFlyout/UI` | panel kalendarza, okno ustawień (z „O programie”) i okno nowego wydarzenia (WPF, motyw Fluent) |
| `installer/CalendarFlyout.iss` | skrypt instalatora (Inno Setup 6) |
| `tests/CoreTests` | testy parsera, wersji i źródeł |
| `tests/GoogleTests` | testy OAuth i Google API na atrapie serwera |
| `tests/MicrosoftTests` | testy OAuth Microsoft i Microsoft Graph na atrapie serwera |
| `docs` | strona programu i polityka prywatności |
| `.github/workflows` | `ci` buduje i testuje przy każdym pushu, `wydanie` buduje instalator i publikuje wydanie |
| `CHANGELOG.md`, `TESTY-RECZNE.md` | opis wydań i lista kontrolna przed wydaniem |
| `%APPDATA%\CalendarFlyout\settings.json` | preferencje, bez sekretów |
| `%LOCALAPPDATA%\CalendarFlyout\secrets.json` | tokeny kont, dane klienta OAuth, adresy iCal (zaszyfrowane DPAPI, tylko ten komputer) |
| `%LOCALAPPDATA%\CalendarFlyout\error.log` | log błędów |

## 6. Budowa ze źródeł

1. Zainstaluj .NET 10 SDK: `winget install Microsoft.DotNet.SDK.10`, potem otwórz nowy terminal.
2. W folderze projektu uruchom `build.cmd`. Gotowy plik to `dist\CalendarFlyout.exe`; wymaga .NET 10 Desktop Runtime.

`build.cmd selfcontained` buduje plik .exe z .NET w środku (około 70 MB) i obok niego kilka bibliotek DLL grafiki WPF; przenoś cały folder `dist`. Projekt nie ma zależności NuGet.

Wersji przenośnej nie uruchamiaj z folderu Pobrane ani z innego katalogu, do którego zapisują inne programy lub konta. Trzymaj `CalendarFlyout.exe` np. w `%LOCALAPPDATA%\Programs\TrayDay`. Program nie uruchomi się z uprawnieniami administratora.

### Instalator

1. Raz: `winget install JRSoftware.InnoSetup --version 6.7.1 --scope user` (ta sama wersja co w workflow wydania).
2. Uruchom `installer.cmd`. Instalator powstaje w `dist\TrayDay-Setup-<wersja>.exe` i ma około 50 MB.

Numer wersji jest w jednym miejscu, w `<Version>` w `src/CalendarFlyout/CalendarFlyout.csproj`. Czytają go instalator, workflow wydania i sam program.

### Wydanie

1. Podnieś `<Version>` w `.csproj`, dopisz na górze [CHANGELOG.md](CHANGELOG.md) sekcję `## <wersja> - <data>` i scal to do `main` przez pull request (gałąź `main` przyjmuje zmiany tylko przez PR z zielonym `ci`).
2. Poczekaj, aż przejdzie workflow `ci`.
3. Na GitHubie otwórz Actions, wybierz workflow `wydanie` i kliknij „Run workflow” na gałęzi `main`. Workflow zbuduje instalator na czystej maszynie, a zadanie `release` czeka na akceptację w environment `release` („Review deployments”, potem „Approve and deploy”). Po akceptacji utworzy tag `v<wersja>` oraz wydanie z opisem z CHANGELOG, plikiem `SHA256SUMS` i atestacją pochodzenia. Tagów `v*` nie da się później usunąć ani przesunąć.
4. Przed wydaniem przejdź [TESTY-RECZNE.md](TESTY-RECZNE.md) na instalatorze z artefaktów przebiegu workflow.

Instalator zawiera runtime .NET z SDK przypiętego w `global.json`, więc łatka bezpieczeństwa .NET dociera do użytkowników dopiero z nowym wydaniem TrayDay. Workflow `kontrola-dotnet` w każdą środę porównuje runtime ostatniego wydania z oficjalnymi wydaniami .NET i, gdy wyszła nowsza łatka bezpieczeństwa, zakłada zgłoszenie z listą CVE. Dependabot proponuje wtedy PR z nowym SDK w `global.json`; po jego scaleniu trzeba podnieść `<Version>` i wydać wersję poprawkową jak wyżej.

### Praca nad kodem

```powershell
dotnet build src\CalendarFlyout\CalendarFlyout.csproj
dotnet run --project tests\CoreTests     # parser iCal, RRULE, złośliwe .ics, wersje
dotnet run --project tests\GoogleTests   # OAuth i Google API na atrapie serwera
dotnet run --project tests\MicrosoftTests   # OAuth Microsoft i Microsoft Graph na atrapie serwera
```

Testy liczą czas lokalny w strefie Europe/Warsaw, dlatego CI przestawia na nią maszynę.

## Licencja

[MIT](LICENSE)

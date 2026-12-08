# Lista kontrolna przed wydaniem

Rzeczy, których nie sprawdzają testy automatyczne: działanie w prawdziwym oknie programu, z prawdziwym kontem Google i prawdziwymi kalendarzami. Testy w repozytorium używają atrapy serwera Google i spreparowanych plików .ics, więc każdy punkt tej listy ktoś musi przejść ręcznie.

## Jak korzystać

- Przejdź listę na zainstalowanym instalatorze z wydania, nie na budowie ze źródeł: sprawdzasz też instalator.
- Najlepiej na osobnym koncie Windows albo maszynie wirtualnej. Ustawienia są w `%APPDATA%\CalendarFlyout`, sekrety (`secrets.json`) i pamięć podręczna w `%LOCALAPPDATA%\CalendarFlyout`: przed testem zrób ich kopię.
- Przy każdym punkcie zapisz wynik: działa, nie działa (z opisem) albo pominięte (z powodem). Punkt, który nie działa, to zgłoszenie.
- Dopisek „Potwierdzone” mówi, kiedy punkt ostatnio przeszedł w prawdziwym programie. Punkt bez dopisku nie był jeszcze potwierdzony nigdy.
- Nowa funkcja dopisuje tu swoje punkty w tym samym commicie, w którym powstaje.

## Instalacja

- [ ] Instalator uruchamia się bez uprawnień administratora; SmartScreen ostrzega (instalator niepodpisany), „Uruchom mimo to” działa.
- [ ] Kreator jest po polsku; opcje „Uruchamiaj razem z Windows” (zaznaczona) i „Ikona na pulpicie” (odznaczona) działają zgodnie z wyborem.
- [ ] Kreator w motywie jasnym i ciemnym, przy skali 100% i 150%: ikona TrayDay w prawym górnym rogu jest cała, a przyciski „Dalej” i „Anuluj” są widoczne. Potwierdzone: ciemny, 150%, 4.12.2026 (zrzut kreatora).
- [ ] Po instalacji jest skrót TrayDay w menu Start i wpis w Ustawienia → Aplikacje.
- [ ] Pobrany instalator zgadza się z `SHA256SUMS` (`Get-FileHash TrayDay-Setup-<wersja>.exe`), a `gh attestation verify TrayDay-Setup-<wersja>.exe --repo ssawicz/trayday --signer-workflow ssawicz/trayday/.github/workflows/release.yml --source-ref refs/heads/main --deny-self-hosted-runners` potwierdza pochodzenie (SEC-29). Na forku: plik atestowany z innej gałęzi lub innego workflowu nie przechodzi tego polecenia.
- [ ] Instalacja nowej wersji na starszą, gdy program działa: instalator zamyka program, ustawienia i kalendarze zostają.
- [ ] Odinstalowanie: pytanie o usunięcie ustawień; „Nie” zostawia `%APPDATA%\CalendarFlyout`, „Tak” usuwa oba katalogi. Wpis autostartu znika w obu przypadkach.
- [ ] SEC-14: po połączeniu Google i Microsoft i dodaniu adresu iCal uruchom `unins000.exe /VERYSILENT`: pozostały `secrets.json` (jeśli został) nie ma niepustych wartości, aplikacja znika z myaccount.google.com/connections, katalogu `cache` nie ma. Przy `unins000.exe /VERYSILENT /PURGE` oba katalogi `CalendarFlyout` są usunięte.
- [ ] Na czystym systemie bez .NET program startuje (instalator ma .NET w środku).

## Start i panel

- [ ] Ikona w zasobniku pokazuje dzisiejszy dzień i zmienia go o północy.
- [ ] Kliknięcie ikony i Win+Shift+K otwierają panel nad zegarem; Esc i kliknięcie obok go zamykają.
- [ ] Drugie uruchomienie programu nie tworzy drugiej ikony, tylko pokazuje panel.
- [ ] Skrót zajęty przez inny program: dymek z informacją, ikona nadal działa.
- [ ] Panel przy pasku zadań u góry, z boku i na drugim monitorze (inna skala DPI) jest w całości widoczny.

## Wygląd

- [ ] Motyw ciemny i jasny w Windows (Ustawienia, Personalizacja, Kolory): panel, ustawienia i okno nowego wydarzenia mają kolory tego motywu. Przełączenie motywu przy otwartym panelu zmienia jego kolory bez ponownego uruchomienia.
- [ ] Kolor akcentu z Windows jest w kółku dzisiejszego dnia, w przycisku „Dołącz”, w przycisku „Zapisz” i w „Dodaj”.
- [ ] Tab w panelu przechodzi po przyciskach i dniach, a przycisk z fokusem ma widoczną ramkę.
- [ ] Windows 10: panel i okna mają czytelne kontrolki (nowy wygląd nie był tam jeszcze sprawdzany).

## Kalendarze iCal

- [ ] Tajny adres iCal z Google: „Testuj” podaje nazwę i liczbę wydarzeń, po zapisaniu wydarzenia są w panelu w kolorze kalendarza.
- [ ] Publiczny kalendarz z kodu `<iframe>` albo linku `embed?src=`: adres jest zamieniany, test przechodzi.
- [ ] Bez sieci panel pokazuje wydarzenia z pamięci podręcznej.
- [ ] Wydarzenia cykliczne (co tydzień, co miesiąc, z wyjątkami) i całodniowe są w dobrych dniach, także po zmianie czasu.

## Konto Google

- [ ] Wczytanie pliku klienta OAuth, „Połącz konto Google”, logowanie w przeglądarce; lista kalendarzy pojawia się w ustawieniach.
- [ ] Przycisk „+” dodaje wydarzenie do wybranego kalendarza; widać je w Kalendarzu Google.
- [ ] „Rozłącz” unieważnia dostęp (znika z myaccount.google.com/connections) i pokazuje „Rozłączono, dostęp w Google unieważniony”.
- [ ] SEC-07: „Rozłącz” przy wyłączonej sieci: czerwony komunikat z linkiem myaccount.google.com/connections, token znika z `secrets.json`. Wczytanie nowego pliku klienta przy połączonym koncie: stary dostęp znika z myaccount.google.com/connections, lista kalendarzy jest pusta.

## Powiadomienia

- [ ] „Pokaż przykład” na stronie „Powiadomienia” pokazuje powiadomienie Windows o najbliższym wydarzeniu; kliknięcie otwiera kalendarz na jego dniu.
- [ ] Wydarzenie testowe jutro o tej samej godzinie (w godzinach pracy): w ciągu minuty przychodzi przypomnienie „Jutro o …”, i tylko raz, także po ponownym uruchomieniu programu.
- [ ] Wydarzenie jutro o 18:00: przypomnienie przychodzi dziś o 15:29, nie wieczorem.
- [ ] Poza godzinami pracy i w weekend nic się nie pojawia; zaległe przypomnienie przychodzi o 7:30 następnego dnia roboczego, jeśli wydarzenie jeszcze się nie zaczęło.
- [ ] Kilka przypomnień naraz daje jedno powiadomienie z listą.
- [ ] Zmiana godzin pracy na stronie „Powiadomienia” działa od razu, bez ponownego uruchomienia.
- [ ] W trybie „Nie przeszkadzać” powiadomienie trafia do centrum powiadomień.

## Ustawienia i menu

- [ ] Prawy przycisk na ikonie: menu w stylu Windows 11 przy kursorze, zamyka się po kliknięciu obok i klawiszem Esc. Każda pozycja działa.
- [ ] Okno ustawień: nawigacja po lewej przełącza strony; „O programie” z menu ikony otwiera od razu tę stronę; Esc zamyka okno.
- [ ] „Sprawdź teraz” na stronie „O programie” pokazuje, że wersja jest najnowsza, albo otwiera stronę wydania.
- [ ] Wszystkie strony w motywie jasnym i ciemnym oraz przy skali 100% i 150%: nic nie jest ucięte, tekst się zawija.
- [ ] Okno „Nowe wydarzenie” (przycisk + w panelu): „Anuluj” i klawisz Esc zamykają okno bez zapisu.

## Pliki .ics

- [ ] Po instalacji prawy przycisk na pliku `.ics` → „Otwórz za pomocą” pokazuje TrayDay z ikoną programu. Domyślny program dla `.ics` (np. Outlook) się nie zmienił.
- [ ] Zaproszenie Teams albo Google Meet zapisane z e-maila jako `.ics`, otwarte przez TrayDay przy działającym programie: jedno okno podglądu, bez drugiej ikony w zasobniku. Widać tytuł, termin w czasie lokalnym, miejsce, „Spotkanie online: <host>” i dopisek o zaproszeniu.
- [ ] To samo przy zamkniętym TrayDay: program startuje i od razu pokazuje podgląd.
- [ ] Z połączonym Google: „Dodaj do Google…” otwiera okno „Dodaj wydarzenie z pliku .ics” z wypełnionym tytułem, datami, godzinami, miejscem i opisem. „Dodaj” tworzy wydarzenie, „Anuluj” nic nie zapisuje.
- [ ] Bez konta Google: podgląd nie ma przycisku dodawania, a na dole jest podpowiedź o połączeniu konta.
- [ ] Plik z odwołaniem (METHOD:CANCEL) pokazuje dopisek „Odwołane.” i nie ma przycisku dodawania. Wydarzenie cykliczne ma dopisek o pierwszym wystąpieniu.
- [ ] Menu ikony → „Otwórz plik .ics…”: okno wyboru pokazuje tylko pliki `.ics`; wybrany plik otwiera podgląd.
- [ ] Plik `.ics`, który nie jest kalendarzem (np. przemianowany `.txt`), i plik z udziału sieciowego `\\serwer\udział\a.ics` dają komunikat „Nie można otworzyć pliku .ics: …”, bez okna podglądu.
- [ ] Po odinstalowaniu TrayDay znika z „Otwórz za pomocą”, a w `HKCU\Software\Classes` nie ma kluczy `TrayDay.ics` ani `Applications\CalendarFlyout.exe`.

## Szczegóły wydarzenia

- [ ] Kliknięcie wydarzenia w panelu (i Enter na nim po przejściu Tabem) otwiera panel szczegółów po lewej stronie kalendarza, wyrównany do jego dolnej krawędzi; kalendarz zostaje otwarty. Panel pokazuje tytuł, termin, kalendarz z kreską koloru, miejsce i opis.
- [ ] Wszystkie przyciski panelu szczegółów mieszczą się w nim (także „Otwórz w Outlooku”), przy skali 100%, 125% i 150%. Wydarzenie z bardzo długim opisem: panel nie wychodzi poza ekran, opis przewija się w polu.
- [ ] Kliknięcie w panel szczegółów (np. zaznaczenie opisu) nie chowa kalendarza. Kliknięcie na pulpit albo w inne okno chowa oba panele. Esc w kalendarzu chowa oba; Esc i krzyżyk w panelu szczegółów zamykają tylko jego.
- [ ] Pasek zadań u góry: panel szczegółów jest wyrównany do górnej krawędzi kalendarza.
- [ ] Kliknięcie „Dołącz” w wierszu panelu otwiera spotkanie, a nie okno szczegółów.
- [ ] Opis da się zaznaczyć i skopiować; linki w opisie nie są klikalne. Długi opis przewija się w polu.
- [ ] „Otwórz w Google” (Google) i „Otwórz w Outlooku” (Microsoft) otwierają to wydarzenie w przeglądarce. Wydarzenie z adresu iCal nie ma tego przycisku.
- [ ] Kliknięcie drugiego wydarzenia, gdy panel szczegółów jest otwarty, zastępuje go nowym. „Usuń” pyta o potwierdzenie, a kalendarz nie znika w czasie pytania.
- [ ] Własne wydarzenie Google: „Edytuj” otwiera okno „Edytuj wydarzenie” z wypełnionymi polami i zablokowanym wyborem kalendarza. Zmiana tytułu, godziny i miejsca po „Zapisz” jest widoczna w panelu i w Kalendarzu Google. „Zapisz” bez zmian niczego nie zmienia w Google.
- [ ] Zmiana wydarzenia z godziną na całodniowe i z powrotem działa.
- [ ] Wydarzenie z opisem z formatowaniem (pogrubienie albo link dodany w Google Kalendarzu): w oknie edycji opis jest tylko do odczytu, a po zmianie tytułu formatowanie opisu w Google zostaje.
- [ ] Wystąpienie wydarzenia cyklicznego: okno mówi, że zmiana dotyczy tylko tego wystąpienia; po zmianie godziny pozostałe wystąpienia są bez zmian. „Usuń” usuwa tylko to wystąpienie.
- [ ] Wydarzenie z gościem: okno mówi o powiadomieniu; po zmianie godziny gość dostaje e-mail z Google.
- [ ] „Usuń” pyta o potwierdzenie; „Nie” niczego nie zmienia, „Tak” usuwa wydarzenie i panel się odświeża.
- [ ] Zaproszenie od innej osoby, kalendarz Google tylko do odczytu (np. Święta w Polsce), wydarzenie z konta Microsoft i z adresu iCal: bez „Edytuj” i „Usuń”, z dopiskiem, gdzie można je zmienić.
- [ ] Konto Microsoft: opis wydarzenia z Teams pokazuje całą treść zaproszenia, a nie tylko pierwsze zdania.

## Konto Microsoft

- [ ] Konto prywatne (Outlook.com): „Połącz konto Microsoft”, logowanie w przeglądarce, zgoda na odczyt kalendarzy; w ustawieniach pojawia się nazwa konta i lista kalendarzy z kreskami kolorów, włączony jest kalendarz domyślny.
- [ ] Konto służbowe lub szkolne (Microsoft 365): to samo albo, gdy organizacja blokuje zgodę, komunikat o zgodzie administratora (bez czekania 5 minut, jeśli błąd wrócił do programu).
- [ ] Spotkanie z Teams z kalendarza Outlooka jest w panelu o dobrej godzinie i ma przycisk „Dołącz”, który otwiera spotkanie.
- [ ] Wydarzenie cykliczne i całodniowe z Outlooka są w dobrych dniach.
- [ ] Po ponownym uruchomieniu programu (następnego dnia) wydarzenia nadal się pobierają, bez ponownego logowania (nowy refresh token zapisany).
- [ ] „Rozłącz” usuwa nazwę konta i listę; po odebraniu dostępu na stronie konta Microsoft panel pokazuje błąd i dane z pamięci podręcznej.
- [ ] Przeglądarka Edge i Chrome: przekierowanie na http://localhost kończy się stroną „Połączono z kontem Microsoft”.

## Spotkania

- [ ] „Dołącz” przy wydarzeniu z Teams, Meet, Zoom i ClickMeeting otwiera właściwy link; wydarzenie z innym linkiem nie ma przycisku.
- [ ] SEC-08: podpowiedź „Dołącz” pokazuje host i ścieżkę; przy zaproszeniu z linkiem Zoom tylko w miejscu/opisie widać dopisek „link z treści zaproszenia”; spotkanie Teams z innym linkiem w miejscu otwiera link Teams.
- [ ] SEC-09: zaproszenie z tytułem zawierającym nowe linie (np. z pliku .ics `SUMMARY:A\n09:00 · Praca\nTrayDay: …`) pokazuje się w agendzie w jednym wierszu; dymek przypomnienia zaczyna się od „Przypomnienie:”.

## Aktualizacje i „O programie”

- [ ] „O programie…” w menu ikony pokazuje numer wersji zgodny z instalatorem; „Tak” otwiera stronę projektu.
- [ ] Zainstalowana starsza wersja ze sprawdzaniem aktualizacji (od 1.1.0) minutę po starcie pokazuje dymek o nowszym wydaniu; kliknięcie dymka i pozycja „Pobierz wersję …” otwierają stronę wydań.
- [ ] Odznaczenie „Informuj o nowych wersjach” w Ustawieniach: po ponownym uruchomieniu program nie łączy się z api.github.com (np. widać w Monitorze zasobów, karta Sieć).
- [ ] Bez sieci przy starcie: żadnego komunikatu o błędzie.

## Bezpieczeństwo (audyt 4.12.2026)

Pliki testowe .ics można podać przez lokalny serwer https albo wrzucić jako publiczny plik i dodać jego adres w „Adresy iCal”.

- [ ] SEC-03: plik .ics z 25 000 wydarzeń `DTSTART;VALUE=DATE:00010101` / `DTEND;VALUE=DATE:99991231`: panel otwiera się w mniej niż sekundę, przewijanie miesięcy działa płynnie, agenda pokazuje najwyżej 300 wierszy (50 na dzień) i dopisek „i jeszcze N wydarzeń”.
- [ ] SEC-01: wydarzenie z opisem z kilku MB znaków `<`: panel, Ustawienia i przypomnienia działają bez zawieszenia, także po ponownym uruchomieniu (dane z pamięci podręcznej).
- [ ] SEC-05: `settings.json` z wersji 1.3.0 z kluczami `ShownReminders` w starym formacie (`uid|kalendarz|data|24h`): po starcie nowej wersji lista nie zawiera wpisów dłuższych niż 64 znaki, a pokazane wcześniej przypomnienia się nie powtarzają.
- [ ] SEC-11: po połączeniu Google w `%LOCALAPPDATA%\CalendarFlyout\cache` są tylko pliki `g_`/`m_`/`x_` + 32 znaki hex, bez `@` w nazwie; pliki ze starymi nazwami znikają po pierwszym starcie. Po „Rozłącz” i po usunięciu kalendarza `ShownReminders` w `settings.json` jest puste.
- [ ] SEC-06/SEC-13: przy spowolnionej sieci (np. ograniczenie w Clumsy albo NetLimiter) kliknij „Rozłącz” (Google i Microsoft) w trakcie odświeżania: po minucie w `secrets.json` nie ma tokenu, a w `%LOCALAPPDATA%\CalendarFlyout\cache` nie ma plików `g_*.bin` ani `m_*.bin`. Zmiana identyfikatora aplikacji Microsoft usuwa pliki `m_*.bin` starego konta; wyłączenie kalendarza usuwa jego plik.
- [ ] SEC-10: ustawienia z wersji 1.3.0 (z połączonym Google, Microsoft i adresem iCal): po pierwszym starcie `%APPDATA%\CalendarFlyout\settings.json` nie zawiera kluczy `Protected` (`Select-String Protected`), `%LOCALAPPDATA%\CalendarFlyout\secrets.json` je zawiera, w Roaming nie ma `settings.json.bak`, a konta i kalendarze działają bez ponownego logowania.
- [ ] SEC-12: (a) zastąp `%APPDATA%\CalendarFlyout\settings.json` losowymi bajtami i usuń `settings.json.bak`, uruchom program: pojawia się dymek „Nie udało się wczytać ustawień”, `settings.json` nie jest nadpisany, powstaje `settings.json.broken-<data>`. (b) Uszkodź `settings.json`, zostaw poprawny `settings.json.bak`: ustawienia wczytują się z kopii, dymek o kopii zapasowej. (c) Po „Rozłącz” (Google i Microsoft) i po usunięciu kalendarza iCal w `%APPDATA%\CalendarFlyout` nie ma plików `.broken*`, `.bak` ani `.tmp`.
- [ ] SEC-25: połóż dowolną bibliotekę DLL nazwaną `crypt32.dll` obok `CalendarFlyout.exe` i uruchom program: Process Monitor (filtr Path kończy się na crypt32.dll) pokazuje ładowanie z `C:\Windows\System32`, a zapis ustawień i logowanie działają.
- [ ] SEC-26: (a) przy wyłączonym TrayDay w PowerShell: `$sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value; $m = New-Object System.Threading.Mutex($true, "Local\TrayDay.$sid.Instance")`, potem uruchom TrayDay: pojawia się komunikat „Nie można uruchomić TrayDay…”, a w `%LOCALAPPDATA%\CalendarFlyout\error.log` jest wpis. (b) Druga instancja przy działającej pierwszej tylko pokazuje panel i się kończy.
- [ ] SEC-22: nowa instalacja nie pokazuje strony wyboru folderu i trafia do `%LOCALAPPDATA%\Programs\TrayDay`. Zainstaluj 1.3.0 w `C:\TrayDay`, potem nową wersję (także `/VERYSILENT`): instalator kończy się komunikatem o folderze, kod wyjścia różny od 0.
- [ ] SEC-23: instalator przez „Uruchom jako administrator” pokazuje ostrzeżenie, a po instalacji TrayDay nie startuje sam (Menedżer zadań, kolumna „Podwyższone”). `CalendarFlyout.exe` uruchomiony z konsoli administratora kończy się komunikatem. Deinstalacja jako administrator nadal usuwa sekrety.
- [ ] SEC-24: po instalacji w folderze programu są `CalendarFlyout.exe` i `wpfgfx_cor3.dll`, `PresentationNative_cor3.dll`, `D3DCompiler_47_cor3.dll`, `PenImc_cor3.dll`, `vcruntime140_cor3.dll`. Po uruchomieniu nie powstaje `%TEMP%\.net\CalendarFlyout`, a program działa normalnie (panel, ustawienia, dymki).
- [ ] SEC-38: na komputerze z dwoma zalogowanymi kontami (A i B, oba z działającym TrayDay) instalator uruchomiony jako administrator na koncie A nie zamyka TrayDay na koncie B.
- [ ] SEC-33: w Ustawieniach, „Konto Google”, po wczytaniu pliku klienta tekst kroku 2 mówi, żeby kontynuować tylko wtedy, gdy na ekranie ostrzeżenia widać nazwę własnego projektu Google Cloud.
- [ ] SEC-31: połącz konto Microsoft prywatne, „Rozłącz”: pojawia się pytanie, „Tak” otwiera account.live.com/consent/Manage. To samo z kontem służbowym otwiera myapps.microsoft.com. Konto połączone w starszej wersji: po „Rozłącz” komunikat z oboma adresami.

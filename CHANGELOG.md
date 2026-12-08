# Zmiany

Sekcja danej wersji trafia do opisu wydania na GitHubie (workflow `wydanie`), dlatego nagłówek musi mieć postać `## <wersja> - <data>`.

## 1.6.1 - 2026-12-08

Poprawki panelu szczegółów wydarzenia z wersji 1.6.0.

### Poprawki

- Szczegóły wydarzenia otwierają się jako panel obok kalendarza, w tym samym stylu. Kalendarz zostaje otwarty, więc można klikać kolejne wydarzenia; kliknięcie poza oboma panelami albo Esc w kalendarzu chowa oba, a Esc albo krzyżyk w panelu szczegółów zamyka tylko jego.
- Przyciski panelu szczegółów mieszczą się w oknie („Otwórz w Google” zamiast „Otwórz w Google Kalendarzu”, zamykanie krzyżykiem w rogu). Długi opis przewija się w polu, a panel nie wychodzi poza ekran.

### Przed aktualizacją

- Instalator 1.6.1 zastępuje wcześniejszą wersję w miejscu. Ustawienia i konta zostają.

### Pliki

- `TrayDay-Setup-1.6.1.exe`: instalator dla Windows 10 1809+ i Windows 11 (x64), z .NET w środku. Bez podpisu cyfrowego (zob. „Podpis cyfrowy” w README). Pochodzenie potwierdza atestacja z GitHub Actions.
- `SHA256SUMS`: suma kontrolna instalatora.

## 1.6.0 - 2026-12-08

Szczegóły wydarzenia po kliknięciu w panelu oraz zmiana i usuwanie wydarzeń Google bez otwierania przeglądarki.

Zapis zmian w Google ma testy automatyczne na atrapie serwera. Okna szczegółów i edycji nikt jeszcze nie przeszedł ręcznie na prawdziwym koncie; lista jest w `TESTY-RECZNE.md`, w sekcji „Szczegóły wydarzenia”.

### Zmiany

- Kliknięcie wydarzenia w panelu otwiera okno szczegółów: termin, kalendarz, miejsce, cały opis (tekst da się zaznaczyć i skopiować), „Dołącz” i „Otwórz w Google Kalendarzu” albo „Otwórz w Outlooku”.
- Wydarzenia Google można zmienić („Edytuj”) albo usunąć („Usuń”, z potwierdzeniem), gdy kalendarz ma prawo zapisu i jest organizatorem wydarzenia. W wydarzeniu cyklicznym zmiana dotyczy tylko klikniętego wystąpienia. Gdy wydarzenie ma gości, Google wysyła im powiadomienie. Zapisywane są tylko zmienione pola; opis z formatowaniem albo bardzo długi można zmienić tylko w Google Kalendarzu.
- Zaproszeń od innych osób, wydarzeń z kont Microsoft i kalendarzy iCal program nie zmienia; okno szczegółów mówi, gdzie to zrobić.
- Dla kont Microsoft program pobiera całą treść wydarzenia (do 8000 znaków) zamiast pierwszych 255 znaków.

### Bezpieczeństwo

- Instalator zawiera własny runtime .NET. Cotygodniowa kontrola w GitHub Actions przypomina o wydaniu wersji poprawkowej, gdy Microsoft opublikuje łatkę bezpieczeństwa .NET (SEC-30). Ta wersja ma najnowszy runtime .NET 10.0.15.

### Przed aktualizacją

- Instalator 1.6.0 zastępuje wcześniejszą wersję w miejscu. Ustawienia, konta i adresy kalendarzy zostają; kont Google i Microsoft nie trzeba łączyć ponownie.
- Możliwość zmiany wydarzenia pojawia się po pierwszym odświeżeniu kalendarzy w nowej wersji (dane z pamięci podręcznej starszej wersji nie mają potrzebnych informacji).

### Pliki

- `TrayDay-Setup-1.6.0.exe`: instalator dla Windows 10 1809+ i Windows 11 (x64), z .NET w środku. Bez podpisu cyfrowego (zob. „Podpis cyfrowy” w README). Pochodzenie potwierdza atestacja z GitHub Actions.
- `SHA256SUMS`: suma kontrolna instalatora.

## 1.5.0 - 2026-12-08

Otwieranie plików `.ics` z dysku, np. zaproszeń z załączników e-maili, i poprawka okna „Nowe wydarzenie”.

Odczyt plików `.ics` ma testy automatyczne. Okna podglądu, wpisu „Otwórz za pomocą” i instalatora nikt jeszcze nie przeszedł ręcznie; lista jest w `TESTY-RECZNE.md`, w sekcji „Pliki .ics”.

### Zmiany

- Plik `.ics` z dysku, np. zaproszenie na spotkanie z załącznika e-maila, można otworzyć w TrayDay: „Otwórz za pomocą → TrayDay” w Eksploratorze albo „Otwórz plik .ics…” w menu ikony. Program pokazuje podgląd wydarzeń, a przy połączonym koncie Google przycisk „Dodaj do Google…” otwiera okno nowego wydarzenia wypełnione danymi z pliku. Nic nie jest dodawane bez zapisania w tym oknie. Z wydarzenia cyklicznego dodawane jest pierwsze wystąpienie.
- Instalator dodaje TrayDay do listy „Otwórz za pomocą” dla `.ics` tylko dla bieżącego konta, bez zmiany domyślnego programu. Otwierane są tylko pliki z dysków tego komputera (bez ścieżek sieciowych), z tymi samymi limitami co subskrypcje iCal.

### Poprawki

- „Anuluj” i klawisz Esc zamykają okno „Nowe wydarzenie”. Wcześniej działał tylko przycisk X.

### Przed aktualizacją

- Instalator 1.5.0 zastępuje wersję 1.4.0 w miejscu. Ustawienia, konta i adresy kalendarzy zostają.

### Pliki

- `TrayDay-Setup-1.5.0.exe`: instalator dla Windows 10 1809+ i Windows 11 (x64), z .NET w środku. Bez podpisu cyfrowego: program SignPath Foundation odrzucił wniosek, bo projekt jest jeszcze mało znany (zob. „Podpis cyfrowy” w README). Pochodzenie potwierdza atestacja z GitHub Actions.
- `SHA256SUMS`: suma kontrolna instalatora.

## 1.4.0 - 2026-12-07

Wydanie z poprawkami z audytu bezpieczeństwa z 4.12.2026 (identyfikatory SEC-NN). Nie ma nowych funkcji; zmienia się obsługa danych od obcych osób (pliki iCal, zaproszenia), przechowywanie tokenów, instalator i proces wydań.

Poprawki mają testy automatyczne. Instalatora 1.4.0 (stała ścieżka, ostrzeżenie dla administratora, biblioteki obok programu) i migracji ustawień z 1.3.0 nikt jeszcze nie przeszedł ręcznie; lista jest w `TESTY-RECZNE.md`.

### Bezpieczeństwo

- Złośliwy albo przejęty kalendarz ICS nie zawiesi już panelu (SEC-01, SEC-02, SEC-03). Długie opisy, tytuły i listy dat są przycinane, a reguły powtarzania mają limit pracy. Panel pokazuje najwyżej 50 wydarzeń dnia i 300 w agendzie, resztę jako „i jeszcze N wydarzeń”. Wydarzenie trwające dłużej niż ok. 10 lat kończy się po 10 latach.
- Serwer kalendarza ICS, który przestaje wysyłać dane, nie blokuje już odświeżania wszystkich kalendarzy, także Google i Microsoft (SEC-04). Pobranie jednego pliku ICS ma limit 60 s, a każde źródło 120 s; po przekroczeniu panel pokazuje „przekroczono czas” i dane z pamięci podręcznej. Nawiązanie połączenia ma limit 15 s.
- Klucze pokazanych przypomnień w `settings.json` są skrótem SHA-256 o stałej długości zamiast UID albo tytułu wydarzenia (SEC-05). Długie UID z obcego kalendarza nie rozdmuchają już pliku ustawień, a plik nie zawiera tytułów wydarzeń. Przy pierwszym uruchomieniu program usuwa klucze w starym formacie i nie nadrabia przypomnień sprzed aktualizacji, więc żadne przypomnienie nie pokaże się drugi raz.
- Uszkodzony plik ustawień nie kasuje już po cichu kalendarzy i połączeń kont (SEC-12). Program próbuje kopii `settings.json.bak`. Jeśli i ta zawiedzie, pokazuje dymek ze ścieżką kopii uszkodzonego pliku (`settings.json.broken-<data>`) i nie nadpisuje go, dopóki użytkownik sam czegoś nie zmieni w Ustawieniach. Plik większy niż 8 MB jest traktowany jak uszkodzony. Zapis ustawień jest trwały (zapis na dysk przed podmianą pliku). „Rozłącz” i usunięcie kalendarza kasują kopie `.bak`, `.tmp` i `.broken*`.
- Nazwy plików pamięci podręcznej są skrótami z prefiksem źródła (`g_`, `m_`, `x_`) zamiast identyfikatora kalendarza, który bywał adresem e-mail (SEC-11). Przy pierwszym uruchomieniu stare pliki są usuwane, więc do pierwszego odświeżenia (bez sieci) panel może nie pokazywać wydarzeń. „Rozłącz” i usunięcie kalendarza czyszczą też znaczniki pokazanych przypomnień. Polityka prywatności i README opisują, co leży w ustawieniach bez szyfrowania.
- „Rozłącz” w trakcie odświeżania nie zostawia już tokenu ani pobranych wydarzeń na dysku (SEC-06, SEC-13). Nowy refresh token Microsoft trafia do ustawień tylko wtedy, gdy konto nadal jest tym samym połączeniem, więc nie wraca po „Rozłącz” i nie nadpisuje tokenu konta połączonego później. Zmiana identyfikatora aplikacji Microsoft usuwa token, listę kalendarzy i pobrane wydarzenia starego konta, a wyłączenie kalendarza Google albo Microsoft usuwa jego pobrane wydarzenia.
- „Rozłącz” konto Google sprawdza, czy Google potwierdził unieważnienie tokenu (SEC-07). Gdy nie (brak sieci, błąd serwera), program nadal usuwa dane z komputera, ale mówi wprost, że dostęp trzeba odebrać na myaccount.google.com/connections. Wczytanie nowego pliku klienta OAuth i ponowne połączenie najpierw unieważniają stary token; wczytanie nowego klienta usuwa też listę kalendarzy i pobrane wydarzenia poprzedniego połączenia.
- Deinstalacja zawsze unieważnia token Google i usuwa z komputera tokeny Google i Microsoft, dane klienta OAuth, tajne adresy iCal, pobrane wydarzenia i kopie ustawień, także przy cichej deinstalacji (SEC-14). Pytanie o usunięcie ustawień dotyczy już tylko preferencji (nazwy i kolory kalendarzy). Parametr `/PURGE` usuwa wszystko przy cichej deinstalacji. Po ponownej instalacji trzeba znowu połączyć konta i wkleić adresy iCal.
- Sekrety (tokeny Google i Microsoft, dane klienta OAuth, tajne adresy iCal) są przeniesione z `%APPDATA%\CalendarFlyout\settings.json` do `%LOCALAPPDATA%\CalendarFlyout\secrets.json` (SEC-10). Przy profilu mobilnym nie wędrują już na serwer profili i inne komputery. Migracja dzieje się sama przy pierwszym uruchomieniu, bez ponownego logowania; kopie starego pliku z sekretami są usuwane. Na innym komputerze z tym samym profilem trzeba połączyć konta i wkleić adresy iCal od nowa.
- Przycisk „Dołącz” bierze najpierw link z pól usługi (spotkanie Teams, Google Meet), a dopiero potem z miejsca lub opisu wpisanego przez organizatora (SEC-08). Podpowiedź przycisku pokazuje host i ścieżkę, a przy linku z treści zaproszenia dopisek „link z treści zaproszenia”. Subdomeny są przyjmowane tylko dla Zoom, Webex i ClickMeeting (konta firm); linki z `użytkownik@` albo niestandardowym portem są odrzucane.
- Tytuły, miejsca, opisy i nazwy kalendarzy są oczyszczane ze znaków nowej linii (w tytułach), znaków bidi, niewidocznych i pozostałych znaków formatujących Unicode, a separatory wierszy i akapitów (U+2028, U+2029) zamieniane na spację (SEC-09). Tytuł wydarzenia od obcej osoby nie dorysuje już w panelu fałszywych wierszy. Dymek przypomnienia o jednym wydarzeniu ma tytuł „Przypomnienie: …”.
- Kalendarze iCal mają osobne połączenie bez automatycznych przekierowań i bez ciasteczek (SEC-15). Program sam wykonuje najwyżej 5 przekierowań, tylko na https, i nie pozwala serwerowi z adresem publicznym przekierować pobierania na adres w sieci lokalnej (np. 192.168.x.x, localhost). Program łączy się tylko z adresem, który sam sprawdził, więc serwer nie obejdzie tego zmianą odpowiedzi DNS między sprawdzeniem a połączeniem (DNS rebinding). Blokadę zdejmuje tylko adres, który na pewno jest lokalny; nazwa z mieszanymi albo nierozwiązanymi adresami jest traktowana jak publiczna. Adres prywatny wpisany przez użytkownika działa jak dotąd.
- Plik iCal może mieć najwyżej 5 MB tekstu (wcześniej 20 MB), a odpowiedź, która nie zaczyna się od `BEGIN:VCALENDAR`, jest odrzucana od razu, bez pobierania całości (SEC-16). Bardzo duży kalendarz (np. pełny eksport z wieloletnią historią) pokaże błąd „plik za duży”.
- Kalendarz z ponad 1000 wydarzeń w najbliższych dniach nie wywołuje już dymka i zapisu ustawień co minutę (SEC-18). Program pamięta do 20 000 pokazanych przypomnień i przy nadmiarze usuwa te o najstarszej dacie wydarzenia. Zbiorczy dymek z kilkoma przypomnieniami pojawia się najwyżej co 15 minut; przypomnienia, które w tym czasie przypadną, przyjdą w następnym dymku.
- Logowanie Google i Microsoft nie kończy się już błędem, gdy z lokalnym portem logowania połączy się inny proces albo przeglądarka otworzy połączenie na zapas (SEC-20). Połączenia są obsługiwane równolegle, a port jest zamykany zaraz po otrzymaniu kodu. Przy logowaniu Microsoft program nie przechodzi po cichu na sam adres IPv4, gdy port na [::1] jest zajęty, tylko szuka innego portu (SEC-21).
- Biblioteki systemowe (m.in. `crypt32.dll`, która szyfruje tokeny) są ładowane tylko z katalogu System32, nigdy z folderu programu (SEC-25).
- Inny program nie może już po cichu zablokować uruchomienia TrayDay, zakładając obiekt o tej samej nazwie (SEC-26). Nazwy obiektów pojedynczej instancji zawierają identyfikator konta; gdy obiekt jest zajęty przez obcy proces, program pokazuje komunikat i zapisuje błąd w `error.log`. Błędy przy starcie i poza wątkiem okien też trafiają do `error.log`.
- Instalator nie pozwala już wybrać folderu: program trafia zawsze do `%LOCALAPPDATA%\Programs\TrayDay` (SEC-22). Aktualizacja instalacji z innego folderu (np. `C:\TrayDay`) kończy się komunikatem; odinstaluj wtedy starszą wersję i zainstaluj ponownie.
- Instalator uruchomiony jako administrator ostrzega o tym i nie uruchamia programu po instalacji, a sam TrayDay nie startuje z uprawnieniami administratora (SEC-23).
- Biblioteki grafiki WPF są instalowane obok programu, zamiast wypakowywania przy każdym starcie do `%TEMP%\.net` (SEC-24). `build.cmd selfcontained` tworzy w `dist` exe i te biblioteki; przenoś cały folder.
- Instalator zamyka przed aktualizacją tylko TrayDay bieżącego konta, nie innych zalogowanych osób (SEC-38).
- Połączenia z Google, Microsoftem i GitHubem nie zapamiętują ciasteczek, wykonują najwyżej 3 przekierowania i mają limit 64 MB na odpowiedź; lista kalendarzy Google ma najwyżej 10 stron, a sprawdzanie aktualizacji czyta najwyżej 2 MB, także przy odpowiedzi skompresowanej (SEC-34).
- Serwery kalendarzy iCal, Google i Microsoft dostają User-Agent „TrayDay” bez numeru wersji; numer wersji dostaje tylko zapytanie o aktualizacje do GitHuba (SEC-37). Polityka prywatności opisuje ten nagłówek i powiadomienia Windows z tytułami wydarzeń.
- Przy łączeniu Google program wymaga dokładnie zakresu `calendar.events`; zgoda tylko na odczyt wydarzeń (`calendar.events.readonly`) kończy się komunikatem o braku dostępu (SEC-32). Podpowiedź w kroku 2 mówi, żeby ostrzeżenie Google o niezweryfikowanej aplikacji pomijać tylko wtedy, gdy na ekranie widać nazwę własnego projektu Google Cloud (SEC-33).
- Po „Rozłącz” dla konta Microsoft program proponuje otwarcie strony, na której odbiera się aplikacji dostęp: account.live.com dla kont prywatnych, myapps.microsoft.com dla służbowych i szkolnych (SEC-31). Typ konta jest zapamiętywany przy logowaniu; dla kont połączonych przed tą wersją program pokazuje oba adresy. Odszyfrowane tokeny nie zostają w pośrednich buforach programu.
- Kolory kalendarzy są przyjmowane tylko w postaci `#RRGGBB`, także przy odczycie `settings.json` (SEC-36). Inna wartość (np. pełna składnia kolorów WPF z adresem profilu ICC) daje kolor domyślny.
- Podatności bezpieczeństwa zgłasza się prywatnie przez formularz „Report a vulnerability” na karcie Security repozytorium, według nowego pliku `SECURITY.md` (SEC-40). README opisuje politykę podpisywania kodu: projekt złożył wniosek o certyfikat SignPath Foundation, a podpisywane będą tylko pliki z workflow wydania (SEC-27).

### Przed aktualizacją

- Instalator 1.4.0 zastępuje wersję 1.3.0 w miejscu, jeśli była zainstalowana w domyślnym folderze `%LOCALAPPDATA%\Programs\TrayDay`. Instalacja w innym folderze kończy się komunikatem: odinstaluj wtedy starszą wersję i zainstaluj 1.4.0.
- Przy pierwszym uruchomieniu tokeny kont, dane klienta OAuth i tajne adresy iCal przenoszą się same do `%LOCALAPPDATA%\CalendarFlyout\secrets.json`, bez ponownego logowania. Przy profilu mobilnym na innych komputerach trzeba połączyć konta i wkleić adresy iCal od nowa.
- Pamięć podręczna wydarzeń jest czyszczona, więc bez sieci panel pokaże wydarzenia dopiero po pierwszym odświeżeniu. Przypomnienia sprzed aktualizacji nie są nadrabiane ani pokazywane drugi raz.
- TrayDay nie uruchamia się z uprawnieniami administratora. Na koncie administratora z wyłączonym UAC program nie wystartuje.
- Deinstalacja zawsze usuwa tokeny i tajne adresy iCal, także gdy zostawiasz ustawienia. Po ponownej instalacji trzeba znowu połączyć konta i wkleić adresy.

### Pliki

- `TrayDay-Setup-1.4.0.exe`: instalator dla Windows 10 1809+ i Windows 11 (x64), z .NET w środku. Bez podpisu cyfrowego (zob. „Podpis cyfrowy” w README).
- `SHA256SUMS`: suma kontrolna instalatora.

## 1.3.0 - 2026-12-04

Przypomnienia o wydarzeniach, nowe okno ustawień, menu ikony w stylu Windows 11 oraz kalendarze Outlooka i spotkania z Teams po zalogowaniu kontem Microsoft.

Połączenie z Microsoftem jest sprawdzone testami na atrapie serwerów Microsoftu, ale jeszcze nie z prawdziwym kontem. Zasady przypomnień mają testy automatyczne, a samych powiadomień, nowego okna ustawień i menu nikt jeszcze nie przeklikał w działającym programie. Lista rzeczy do przejścia ręcznie jest w `TESTY-RECZNE.md`.

### Zmiany

- Powiadomienia Windows o wydarzeniach: 7 dni przed i 24 godziny przed, tylko w godzinach pracy (domyślnie 7:30–15:30, poniedziałek–piątek). Przypomnienie spoza tych godzin przychodzi wcześniej, w ostatniej minucie pracy przed terminem. Kliknięcie otwiera kalendarz na dniu wydarzenia. Godziny i rodzaje przypomnień ustawia się na stronie „Powiadomienia”. Po aktualizacji program nie nadrabia terminów sprzed jej zainstalowania.
- Nowe okno ustawień w układzie Ustawień Windows 11: nawigacja po lewej (Ogólne, Powiadomienia, Konto Google, Konto Microsoft, Adresy iCal, O programie) i karty z opisem przy każdej opcji. „O programie” jest teraz stroną ustawień z wersją, przyciskiem „Sprawdź teraz” i linkami, zamiast okienka z komunikatem.
- Menu ikony w zasobniku (prawy przycisk) ma wygląd menu Windows 11, z ikonami, w motywie jasnym i ciemnym. Wcześniej było to stare menu WinForms.

- Nowa karta „Konto Microsoft” w Ustawieniach. Po zalogowaniu kontem Outlook.com, Microsoft 365, służbowym albo szkolnym panel pokazuje wydarzenia z wybranych kalendarzy Outlooka, a spotkania z Teams mają przycisk „Dołącz”. Program ma dostęp tylko do odczytu (`Calendars.Read`).
- Do połączenia potrzebny jest identyfikator aplikacji zarejestrowanej w Microsoft Entra. Rejestrację opisuje README; robi się ją raz.
- Gdy organizacja wymaga zgody administratora na aplikację, program mówi to wprost i podpowiada link ICS z Outlooka jako drugą drogę.
- W prawym górnym rogu kreatora instalacji jest ikona TrayDay w rozmiarach dla skal od 100 do 250%. Domyślny obrazek Inno Setup (pudełko z płytą) był przy skali 150% przycięty przez krawędź okna.
- Kreator instalacji ma styl Windows 11 i, tak jak program, idzie za motywem systemu. Ostatnia strona nie ma już domyślnego dużego obrazka Inno Setup.

### Przed aktualizacją

- Instalator 1.3.0 zastępuje poprzednią wersję w miejscu. Ustawienia, adresy kalendarzy i połączenie z Google zostają.

### Pliki

- `TrayDay-Setup-1.3.0.exe`: instalator dla Windows 10 1809+ i Windows 11 (x64), z .NET w środku.
- `SHA256SUMS`: suma kontrolna instalatora.

## 1.2.0 - 2026-12-04

Nowy wygląd w stylu Windows 11. Instalator nadal nie ma podpisu cyfrowego, więc SmartScreen ostrzega o nieznanym wydawcy.

Panel, ustawienia i okno nowego wydarzenia zostały sprawdzone na podglądzie w motywie jasnym i ciemnym. W działającym programie nikt ich jeszcze nie przeklikał, a na Windows 10 nowy wygląd nie był sprawdzany. Lista rzeczy do przejścia ręcznie jest w `TESTY-RECZNE.md`.

### Zmiany

- Program idzie za motywem Windows: jasny albo ciemny, z kolorem akcentu ustawionym w systemie. Kontrolki w ustawieniach i w oknie nowego wydarzenia (przyciski, karty, pola, lista rozwijana, wybór daty) wyglądają jak w Windows 11; wcześniej były jasnymi kontrolkami WPF na ciemnym tle.
- Panel ma uporządkowane odstępy i jedną linię lewej krawędzi dla zegara, miesiąca i agendy. Tytuły wydarzeń są zwykłą czcionką, a ważniejsze od reszty są dzięki kolorowi. Data pod zegarem nie jest już w kolorze akcentu.
- Kreska w kolorze kalendarza, znana z agendy, jest teraz także na listach kalendarzy w ustawieniach i przy wyborze kalendarza w oknie nowego wydarzenia.
- Przyciski w panelu mają widoczną ramkę przy obsłudze klawiaturą i nazwy dla czytników ekranu.
- Drobne poprawki tekstów, np. „Brak wydarzeń w ciągu 7 dni” zamiast „Nic więcej w ciągu 7 dni.”, a przy błędzie pobierania liczba kalendarzy z błędem.
- Program działa na .NET 10 (wsparcie do listopada 2028) zamiast .NET 8. Instalator ma .NET w środku, więc niczego nie trzeba doinstalowywać.

### Przed aktualizacją

- Instalator 1.2.0 zastępuje poprzednią wersję w miejscu. Ustawienia, adresy kalendarzy i połączenie z Google zostają.
- Wersja 1.1.0 pokaże powiadomienie o tym wydaniu. Wersja 1.0.0 nie sprawdza aktualizacji, więc trzeba ją zaktualizować ręcznie.

### Pliki

- `TrayDay-Setup-1.2.0.exe`: instalator dla Windows 10 1809+ i Windows 11 (x64), z .NET w środku.
- `SHA256SUMS`: suma kontrolna instalatora.

## 1.1.0 - 2026-12-04

Powiadomienia o nowych wersjach, okno „O programie” i wydania budowane automatycznie.

### Zmiany

- Po starcie i potem raz na dobę program pobiera z API GitHuba listę wydań. Gdy jest nowsza wersja, pokazuje dymek i pozycję „Pobierz wersję …” na górze menu ikony, która otwiera stronę wydania. Program niczego sam nie pobiera ani nie instaluje, a zapytanie zawiera tylko nazwę i numer wersji programu w nagłówku User-Agent (GitHub API wymaga tego nagłówka). Powiadomienia wyłącza pole „Informuj o nowych wersjach” w Ustawieniach.
- Menu ikony ma pozycję „O programie…” z numerem wersji, licencją i linkiem do repozytorium.
- Uszkodzony albo złośliwy plik .ics nie wyłącza już całego kalendarza: błędne liczby w RRULE i ogromne DURATION powodują pominięcie jednego wydarzenia, a długie listy BYDAY i BYMONTHDAY nie zawieszają panelu.
- Program nazywa się TrayDay.
- Wydania buduje GitHub Actions, z plikiem `SHA256SUMS` i atestacją pochodzenia. CI uruchamia testy przy każdym pushu.

### Przed aktualizacją

- Instalator 1.1.0 zastępuje 1.0.0 w miejscu. Ustawienia, adresy kalendarzy i połączenie z Google zostają.
- Wersja 1.0.0 nie sprawdza aktualizacji, więc o tym wydaniu nie powie.

### Pliki

- `TrayDay-Setup-1.1.0.exe`: instalator dla Windows 10 1809+ i Windows 11 (x64), z .NET w środku.
- `SHA256SUMS`: suma kontrolna instalatora.

## 1.0.0 - 2026-12-04

Pierwsze wydanie: panel kalendarza nad zegarem Windows 11, adresy iCal i konto Google, przycisk „Dołącz”, dodawanie wydarzeń i instalator bez uprawnień administratora.

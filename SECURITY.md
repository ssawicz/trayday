# Bezpieczeństwo

> English: please report security vulnerabilities privately through GitHub's
> [Report a vulnerability](https://github.com/ssawicz/trayday/security/advisories/new) form, not in public Issues.
> Only the latest release is supported. You will get a first reply within 7 days. Reports in English or Polish are welcome.

## Obsługiwane wersje

Poprawki bezpieczeństwa trafiają tylko do najnowszego wydania z [Releases](https://github.com/ssawicz/trayday/releases). Starszych wersji nie łatam; po poprawce trzeba zainstalować nowe wydanie.

Instalator zawiera własny runtime .NET. Gdy Microsoft wyda łatkę bezpieczeństwa .NET, wydaję wersję poprawkową TrayDay z nowym runtime; przypomina o tym cotygodniowy workflow `kontrola-dotnet`.

| Wersja | Poprawki bezpieczeństwa |
|---|---|
| najnowsze wydanie | tak |
| starsze | nie |

## Jak zgłosić podatność

Nie zakładaj publicznego Issue. Użyj formularza [Report a vulnerability](https://github.com/ssawicz/trayday/security/advisories/new) na karcie Security repozytorium. Zgłoszenie widzę tylko ja i Ty.

Napisz w zgłoszeniu:
- której wersji TrayDay i Windows dotyczy problem;
- co może zrobić atakujący i czego potrzebuje (np. złośliwy plik iCal, zaproszenie od obcej osoby, dostęp do tego samego konta Windows);
- jak odtworzyć problem: kroki, przykładowy plik albo kod.

Nie dołączaj prawdziwych tokenów, tajnych adresów iCal ani danych z własnego kalendarza. Jeśli są potrzebne do pokazania problemu, zastąp je atrapami.

## Co dalej ze zgłoszeniem

1. Odpowiadam w ciągu 7 dni, że zgłoszenie dotarło, i piszę, czy uznaję je za podatność.
2. Przygotowuję poprawkę w prywatnej gałęzi zgłoszenia (GitHub Security Advisory) i, jeśli chcesz, daję Ci ją do sprawdzenia.
3. Wydaję nową wersję. Program sam informuje użytkowników o nowej wersji, jeśli nie wyłączyli tej opcji.
4. Publikuję advisory z opisem problemu i, jeśli się zgodzisz, z podziękowaniem dla Ciebie.

Proszę nie publikować szczegółów, dopóki poprawka nie jest wydana albo dopóki nie minie 90 dni od zgłoszenia, zależnie od tego, co nastąpi wcześniej. Jeśli poprawka potrwa dłużej, ustalimy termin razem.

## Zakres

Zgłaszaj w szczególności:
- złośliwy plik iCal, odpowiedź Google API albo Microsoft Graph, która zawiesza program, wykonuje kod albo czyta lub zapisuje pliki;
- wyciek tokenów kont, tajnych adresów iCal albo treści wydarzeń (do logów, innych kont Windows, sieci);
- obejście ograniczeń przycisku „Dołącz” (otwarcie innego adresu niż link spotkania);
- przechwycenie logowania OAuth przez inny proces na tym samym komputerze;
- problemy z instalatorem, deinstalatorem albo procesem wydań (workflow GitHub Actions, atestacje, podpis).

Poza zakresem (znane ograniczenia, opisane w [README](README.md#4-bezpieczeństwo-i-prywatność)):
- złośliwy program uruchomiony na tym samym koncie Windows co TrayDay; szyfrowanie DPAPI nie chroni przed takim programem;
- ktoś z dostępem administratora do komputera;
- wydania nie mają podpisu cyfrowego (zob. „Podpis cyfrowy” w README);
- błędy w usługach Google, Microsoft i GitHub; zgłaszaj je bezpośrednio tym firmom.

## Sprawdzenie pochodzenia wydania

Każde wydanie ma plik `SHA256SUMS` i atestację pochodzenia z GitHub Actions. Polecenie do sprawdzenia instalatora jest w README, w sekcji „Sprawdzenie pobranego pliku”.

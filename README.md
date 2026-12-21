# <img src="ikony/klient.png" width="48" alt=""> AgentXP

[English](README.en.md)

**Agent AI dla starych komputerów: Windows 98, ME, 2000, XP i 7.** Piszesz na starym komputerze, co ma zrobić, a agent czyta, porządkuje i poprawia tam pliki
oraz uruchamia polecenia. Sam agent (Claude Code) działa na komputerze z Windows 11 w tej samej sieci,
bo na starym systemie już by się nie uruchomił.

## Pobierz

| Gdzie | Plik | Wymagania |
|---|---|---|
| Windows 11 | **[⬇ AgentXP-Serwer.exe](https://github.com/marekmitonski/AgentXP/releases/latest/download/AgentXP-Serwer.exe)** | konto Claude z dostępem do Claude Code, np. Pro lub Max |
| Windows 98 / ME / 2000 / XP / 7 | **[⬇ AgentXP-Klient.exe](https://github.com/marekmitonski/AgentXP/releases/latest/download/AgentXP-Klient.exe)** | .NET Framework 2.0 lub 3.5 (Windows 7 ma go w systemie, starsze: patrz [Instalacja](#instalacja)) |

Linki prowadzą zawsze do najnowszej wersji. Starsze są na stronie [wydań](https://github.com/marekmitonski/AgentXP/releases).
Nie ma instalatora, każdy program to jeden plik.

- Windows XP i starsze nie otworzą już GitHuba. Pobierz klienta na innym komputerze i przenieś go np. pendrivem.
- Programy nie są podpisane certyfikatem, więc Windows 11 może ostrzec przy pierwszym uruchomieniu: **Więcej informacji**, potem **Uruchom mimo to**.

> Program był dotąd sprawdzany tylko na Windows 11. Obsługa Windows 98, ME i 2000 jest nowa i **nikt jej jeszcze nie uruchomił na prawdziwym starym komputerze**. Jeśli na Twoim coś nie działa, [zgłoś to](https://github.com/marekmitonski/AgentXP/issues).

## Co potrafi

**Praca na plikach starego komputera**
- przegląda foldery, szuka plików po nazwie i po treści, czyta teksty i obrazy
- tworzy, poprawia, kopiuje, przenosi i usuwa pliki, z zachowaniem polskich znaków w starych kodowaniach
- uruchamia polecenia i programy na starym komputerze, po Twojej zgodzie
- trudniejsze pliki (PDF, Office) pobiera na Windows 11, tam je obrabia i odsyła wynik
- szuka informacji w internecie, także gdy stary komputer nie ma do niego dostępu
- na Twoją prośbę ogląda ekran starego komputera, np. żeby odczytać komunikat błędu
- klika i pisze w oknach starego komputera, gdy zadania nie da się zrobić na plikach (po Twojej zgodzie)
- zna Twoje stałe instrukcje dla danego komputera, np. gdzie są faktury i czego nie ruszać

**Rozmowa na dwóch komputerach**
- to samo widać na starym komputerze i na Windows 11, z obu można pisać, a kolory pokazują, skąd przyszła wiadomość
- kilka rozmów naraz, każda z własną nazwą, historią i modelem (np. Opus, Sonnet, Haiku)
- gdy agent musi o coś zapytać, odpowiadasz jednym kliknięciem
- obrazy wklejane przez Ctrl+V, a na starym komputerze także wycinek ekranu zaznaczany myszą

**Kontrola i wygoda**
- agent widzi tylko wskazane foldery, a o zgodę na polecenia i usuwanie pyta na starym komputerze
- na Windows 11 można podejrzeć ekran starego komputera, po zgodzie przy tamtym komputerze
- przycisk **Wyjaśnij prostym językiem** mówi przed zgodą, co dana operacja zrobi i czy jest ryzykowna
- przycisk **Cofnij zmiany** przywraca pliki sprzed ostatniej odpowiedzi agenta
- serwery w sieci widać na liście, a połączenie wymaga kodu parowania i jest szyfrowane
- programy same znajdują nowe wersje i proponują ich instalację
- okna po polsku, angielsku, niemiecku, hiszpańsku, francusku i portugalsku

```
 Windows 98 - 7                    sieć lokalna               Windows 11
 AgentXP-Klient.exe  <--- szyfrowane połączenie --->  AgentXP-Serwer.exe --> Claude Code
 foldery + rozmowa                                    narzędzia agenta       (Twoje konto)
```

## Instalacja

**Windows 11**

1. Skopiuj i uruchom `AgentXP-Serwer.exe`.
2. Kliknij **Zainstaluj / zaloguj Claude**, jeśli napis „Claude” nie jest zielony. Więcej w części „Co musi być na serwerze”.
3. Kliknij **Odblokuj w zaporze** (jednorazowo). Serwer sam sprawdza zaporę przy starcie i po zmianie sieci, a gdy blokuje ona połączenia, wyświetla komunikat.
4. Zaznacz **Uruchamiaj razem z Windows (w tle)**, jeśli serwer ma startować sam po zalogowaniu. Znajdziesz go wtedy jako ikonę przy zegarze.
   Ustawienie przetrwa aktualizację, a nawet przeniesienie pliku programu: wpis w Windows poprawia się przy każdym starcie.

**Stary komputer**

1. Skopiuj i uruchom `AgentXP-Klient.exe`.
   To ten sam plik dla wszystkich systemów, program sam rozpoznaje, na czym działa. Wcześniej może być potrzebne:

   | System | Co doinstalować |
   |---|---|
   | Windows 7 | nic |
   | Windows XP | .NET Framework 2.0 lub 3.5, jeśli go nie ma (objaw: błąd przy starcie). Wersja 3.5 SP1 wymaga XP SP2 lub nowszego |
   | Windows 2000 | Service Pack 4, Windows Installer 3.0, .NET Framework 2.0 |
   | Windows 98 / ME | Internet Explorer 5.01 lub nowszy, Windows Installer 2.0, .NET Framework 2.0 w pierwszym wydaniu (bez dodatków Service Pack) |

   Windows 95 i NT 4.0 nie są obsługiwane, bo nie ma dla nich .NET Framework 2.0.
   Stary komputer musi być w tej samej sieci co Windows 11. W Windows 98 często trzeba najpierw zainstalować sterownik karty sieciowej.
2. Otworzy się lista serwerów widocznych w sieci (później: przycisk **Serwery...**). Wybierz swój, wpisz kod parowania
   z okna serwera i kliknij **Połącz**. Jeśli go nie widać, wpisz adres IP z okna serwera.
3. Kliknij **Dodaj...** i wskaż foldery dla agenta.
4. Zaznacz **Uruchamiaj razem z Windows**, jeśli klient ma startować sam (zminimalizowany) i od razu łączyć się z serwerem.
5. Zaznacz **Podgląd ekranu bez pytania**, jeśli chcesz z Windows 11 oglądać ekran tego komputera w dowolnej chwili, także gdy nikogo przy nim nie ma.
   Czerwony pasek „Ekran jest oglądany” i tak pojawia się na górze ekranu, dopóki podgląd jest otwarty.

Następnym razem klient połączy się sam z ostatnio używanym serwerem. Kody innych serwerów też pamięta.

**Język** wybiera się z listy: u klienta w prawym górnym rogu, na serwerze w zakładce **Parowanie i ustawienia**. Na początku jest taki jak w systemie.

## Aktualizacje

Serwer przy starcie i co 6 godzin sprawdza wydania na GitHubie i sam pobiera nową wersję. Instalujesz ją przyciskiem **Zainstaluj**
w zakładce **Parowanie i ustawienia**. Potem stary komputer dostaje nowy program od serwera i pyta, czy go zainstalować
(Windows XP sam nie połączy się już z GitHubem). Wersje starsze niż 1.4.0 trzeba raz podmienić ręcznie.

## Co musi być na serwerze

- **Claude Code** (program `claude.exe`) zalogowany na konto Claude z dostępem do Claude Code, np. Pro lub Max. Przycisk w oknie serwera instaluje go
  i otwiera logowanie. Wystarczy też wtyczka Claude Code w VS Code (VS Code nie musi być otwarte), ale wtedy ten sam przycisk
  proponuje doinstalowanie wersji terminalowej, żeby serwer nie zależał od VS Code. Robi się to raz: przeglądarka służy tylko do zalogowania i potem może być zamknięta.
- Uruchomiony `AgentXP-Serwer.exe` (może być zminimalizowany), włączony komputer i internet.
- **Nie są potrzebne**: aplikacja Claude na komputer, otwarta strona claude.ai ani klucz API (jeśli jest ustawiony w systemie, program go pomija).
  Samo zalogowanie w przeglądarce lub w aplikacji Claude nie wystarczy.

## Używanie

Pisz na dole okna i naciśnij Enter (Shift+Enter to nowa linia). Na pole tekstowe można przeciągnąć plik, żeby wstawić jego ścieżkę.

- „Uporządkuj zdjęcia w C:\Zdjęcia według lat”
- „Znajdź umowę, w której jest nazwisko Nowak”
- „Popraw skrypt kopia.bat, bo nie działa”

### Rozmowy

- Można prowadzić kilka rozmów (wątków) i przełączać się między nimi, także gdy agent pracuje w kilku naraz.
  Przyciski: **Nowa**, **Zmień nazwę**, **Usuń**.
- Pisać można z obu komputerów, na serwerze w zakładce **Rozmowy**. Oba okna pokazują to samo:
  niebieskie wiadomości napisano na starym komputerze, zielone na Windows 11.
- **Obrazy**: wklej je przez Ctrl+V (zrzut ekranu, skopiowane zdjęcie albo plik graficzny), na obu komputerach.
  Na starym komputerze przycisk **Wycinek** pozwala zaznaczyć fragment ekranu i od razu go dołącza. Przed wysłaniem obraz można
  powiększyć kliknięciem albo usunąć przyciskiem **X**. W wiadomości mogą być najwyżej 4. Dwuklik w rozmowie otwiera pełny obraz.
- **Pytania agenta**: gdy agent potrzebuje decyzji, pod rozmową pojawiają się przyciski z odpowiedziami. Można też wpisać własną. Odpowiedzieć można z obu komputerów.
- **Instrukcje...**: stałe wskazówki dla tego komputera, które agent zna w każdej rozmowie. Działają od następnej wiadomości.
- **Cofnij zmiany**: przywraca zmienione, przeniesione i usunięte pliki oraz usuwa utworzone, po potwierdzeniu na starym komputerze. Kolejne kliknięcie cofa
  wcześniejszą odpowiedź. Pomija pliki, które ktoś później zmienił, oraz większe niż 50 MB. Nie cofa skutków poleceń i programów.
  Działa do zamknięcia programu na starym komputerze.
- **Ekran** (na serwerze, w zakładce **Rozmowy**): pokazuje ekran starego komputera, odświeżany mniej więcej co sekundę. To sam podgląd, bez sterowania.
  Na starym komputerze trzeba się za każdym razem zgodzić, chyba że zaznaczono tam **Podgląd ekranu bez pytania**.
  Można jednocześnie oglądać kilka komputerów: wybierz komputer z listy i kliknij **Ekran**, każdy otwiera się w osobnym oknie. Przez cały czas widać tam czerwony pasek z przyciskiem **Przerwij**.
- **Dopisywanie w trakcie pracy**: gdy agent pracuje, można dalej pisać. Przycisk **Dodaj** (lub Enter) przekazuje wiadomość agentowi
  przy jego najbliższym kroku, np. „zapisz to jednak w folderze Faktury”. Strzałka obok pozwala wybrać **Wyślij po zakończeniu pracy**:
  wtedy rozmowa sama ruszy dalej, gdy agent skończy. Wiadomość z obrazem zawsze czeka na koniec pracy. **Stop** anuluje też dopisane wiadomości.
- **Praca agenta**: nad polem tekstowym widać, że agent pracuje, od ilu sekund i co właśnie robi (np. „Czytam: C:\Dane\a.txt”).
- **Sterowanie**: agent może klikać, przewijać i pisać na starym komputerze, np. żeby zmienić ustawienie w Panelu sterowania.
  Najpierw pyta o zgodę, która obowiązuje do końca jego odpowiedzi. Okno AgentXP chowa się wtedy na pasek zadań, a na górze ekranu
  jest czerwony pasek z przyciskiem **Zatrzymaj agenta**. Każde kliknięcie widać w rozmowie razem z opisem, co agent klika i dlaczego.
  Kilka oczywistych kroków (np. kliknij pole, wpisz tekst, Enter) agent robi naraz i ogląda ekran dopiero na końcu, a zrzut wysyła się,
  gdy ekran przestanie się zmieniać. Najdłużej trwa jednak myślenie modelu: do sterowania ekranem szybszy jest Sonnet niż Opus.
  Agent może czasem chybić, ale zwykle sam to zauważa na kolejnym zrzucie.
- **Agent i ekran**: napisz np. „wyskoczył mi błąd, co to?”. Agent zrobi zrzut ekranu po Twojej zgodzie, a okno AgentXP na ten moment zniknie.
- O zgodę program pyta zawsze na starym komputerze, także gdy polecenie napisano na Windows 11.
- Każda rozmowa ma swój **model**. Lista pochodzi z zalogowanego konta, a przy odpowiedzi widać, który model jej udzielił.
- Rozmowy są zapisane na serwerze w `%APPDATA%\AgentXP\rozmowy`.

## Bezpieczeństwo

- Agent widzi tylko dodane foldery. Każdy może być „zapis i odczyt” albo „tylko odczyt”. Pilnuje tego stary komputer, nie serwer.
- Domyślnie klient pyta o zgodę na uruchomienie polecenia i na usunięcie. Można też włączyć pytanie o każdą zmianę.
- **Zatwierdzone polecenie może sięgnąć poza udostępnione foldery**, dlatego czytaj je przed kliknięciem „Zezwól”.
- Zrzut ekranu zrobiony przez agenta trafia do Claude razem ze wszystkim, co widać, także spoza udostępnionych folderów.
  Przy ustawieniu „Nie pytaj o nic” agent robi zrzuty i steruje myszą bez pytania.
- Sterujący agent może zrobić to samo co Ty, także poza udostępnionymi folderami. Ruch myszą go nie zatrzyma, służy do tego przycisk **Zatrzymaj agenta** lub **Stop**. Podgląd przyciskiem **Ekran** nie trafia do Claude i zawsze wymaga zgody.
- „Wyjaśnij prostym językiem” to opinia AI, która może się mylić. Nie zastępuje zgody i niczego sama nie zatwierdza.
- Usunięte pliki trafiają do Kosza. Poprzednie wersje nadpisanych plików (do 50 MB) są w `%APPDATA%\AgentXP\kopie`. Ten folder nie czyści się sam.
- Nazwę i adres serwera widzi każdy w sieci lokalnej, ale połączyć się można tylko z kodem parowania.
- Połączenie jest szyfrowane kluczem z kodu parowania. Nie wystawiaj portu 47800 do internetu.
- Treść plików czytanych przez agenta trafia do Claude, tak jak w zwykłym Claude Code.
- Opcja „Agent może uruchamiać programy na tym komputerze” na serwerze jest domyślnie wyłączona.
  Przydaje się do dokumentów Office i kompilacji, ale takie programy nie są ograniczone do folderu roboczego.

## Windows 98 i ME

Rozmowy, obrazy, cofanie zmian, pytania, instrukcje i języki są takie same jak w nowszych systemach. Różnice:

- Polecenia wykonuje COMMAND.COM, więc działają tylko proste polecenia i programy z tamtych lat.
- Przy aktualizacji plik programu podmienia się dopiero po jego zamknięciu, więc okno na chwilę znika i otwiera się ponownie.
- Przy robieniu wycinka ekranu okno programu na chwilę się chowa.
- Nazwy plików ze znakami spoza języka systemu mogą być niedostępne.

## Gdy coś nie działa

| Objaw | Co zrobić |
|---|---|
| „Nie znaleziono serwera” | Sprawdź, czy serwer działa, kliknij **Odblokuj w zaporze**, wpisz adres IP ręcznie |
| „inna wersja programu” | Pobierz na oba komputery programy z najnowszego wydania |
| „Zły kod parowania” | Przepisz kod jeszcze raz (nie ma w nim liter I, O ani cyfr 0, 1) |
| „Claude nie jest zalogowany” | Na Windows 11 kliknij **Zainstaluj / zaloguj Claude** |

## Dla programisty

Każdy commit na `main` sam tworzy nowe wydanie z plikami exe (`.github/workflows/wydanie.yml`). Trzecia liczba wersji rośnie automatycznie,
dwie pierwsze zmienia się w `shared/App.cs`. Niegotowe zmiany trzymaj na osobnej gałęzi, bo to, co trafi na `main`, trafia do użytkowników. Pierwsze komunikaty połączenia (`hello`, `update`) muszą zostać zgodne ze starszymi wersjami.

`build.cmd` buduje oba programy kompilatorami wbudowanymi w Windows (klient: .NET 2.0, serwer: .NET 4.8).

- `shared/` – protokół, szyfrowanie, kodowania tekstu, panel rozmów (`ChatPanel.cs`)
- `client/` – okno, operacje na plikach i kontrola dostępu (`FileOps.cs`)
- `server/` – połączenia, zapis rozmów (`Book.cs`), uruchamianie Claude Code (`AgentRunner.cs`), narzędzia agenta (`McpHost.cs`)
- `shared/jezyki.txt` – tłumaczenia: polski napis, a pod nim pięć języków. `perl test/tlumaczenia.pl` sprawdza, czy są kompletne (robi to też każde wydanie)
- `test/` – test bez okna (`SmokeTest.cs`), test myszy i klawiatury (`WejscieTest.cs`) i test, czy napisy mieszczą się w oknach we wszystkich językach (`OknaTest.cs`)

Ustawienia są w `%APPDATA%\AgentXP`, a pliki robocze agenta w `Dokumenty\AgentXP`.

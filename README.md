# AgentXP

Agent AI dla Windows XP i Windows 7. Agent (Claude Code) działa na komputerze z Windows 11,
a na starym komputerze jest małe okno: wybierasz foldery i piszesz, co ma zrobić.

```
 Windows XP / 7                    sieć lokalna               Windows 11
 AgentXP-Klient.exe  <--- szyfrowane połączenie --->  AgentXP-Serwer.exe --> Claude Code
 foldery + rozmowa                                    narzędzia agenta       (Twoje konto)
```

## Instalacja

Nie ma instalatora, każdy program to jeden plik. Najnowsza wersja do pobrania:

- **[AgentXP-Serwer.exe](https://github.com/marekmitonski/AgentXP/releases/latest/download/AgentXP-Serwer.exe)** na komputer z Windows 11
- **[AgentXP-Klient.exe](https://github.com/marekmitonski/AgentXP/releases/latest/download/AgentXP-Klient.exe)** na stary komputer.
  Windows XP nie otworzy już GitHuba, więc pobierz plik na innym komputerze i przenieś go np. pendrivem.

Starsze wersje są na stronie [wydań](https://github.com/marekmitonski/AgentXP/releases).

**Windows 11**

1. Skopiuj i uruchom `AgentXP-Serwer.exe`.
2. Kliknij **Zainstaluj / zaloguj Claude**, jeśli napis „Claude” nie jest zielony. Więcej w części „Co musi być na serwerze”.
3. Kliknij **Odblokuj w zaporze** (jednorazowo).

**Windows XP / 7**

1. Skopiuj i uruchom `AgentXP-Klient.exe`.
   - Windows 7: działa od razu.
   - Windows XP: potrzebny jest .NET Framework 2.0 lub 3.5. Jeśli go nie ma, pojawi się błąd przy starcie.
     Zainstaluj wtedy .NET Framework 3.5 SP1 (wymaga XP SP2 lub nowszego).
2. Otworzy się lista serwerów widocznych w sieci (później: przycisk **Serwery...**). Wybierz swój, wpisz kod parowania
   z okna serwera i kliknij **Połącz**. Jeśli go nie widać, wpisz adres IP z okna serwera.
3. Kliknij **Dodaj...** i wskaż foldery dla agenta.

Następnym razem klient połączy się sam z ostatnio używanym serwerem. Kody innych serwerów też pamięta.

## Aktualizacje

Serwer przy starcie i co 6 godzin sprawdza wydania na GitHubie i sam pobiera nową wersję. Instalujesz ją przyciskiem **Zainstaluj**
w zakładce **Parowanie i ustawienia**. Potem stary komputer dostaje nowy program od serwera i pyta, czy go zainstalować
(Windows XP sam nie połączy się już z GitHubem). Wersje starsze niż 1.4.0 trzeba raz podmienić ręcznie.

## Co musi być na serwerze

- **Claude Code** (program `claude.exe`) zalogowany na konto Claude z dostępem do Claude Code, np. Pro lub Max. Przycisk w oknie serwera instaluje go
  i otwiera logowanie. Robi się to raz: przeglądarka służy tylko do zalogowania i potem może być zamknięta.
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
- O zgodę program pyta zawsze na starym komputerze, także gdy polecenie napisano na Windows 11.
- Każda rozmowa ma swój **model**. Lista pochodzi z zalogowanego konta, a przy odpowiedzi widać, który model jej udzielił.
- Rozmowy są zapisane na serwerze w `%APPDATA%\AgentXP\rozmowy`.

## Bezpieczeństwo

- Agent widzi tylko dodane foldery. Każdy może być „zapis i odczyt” albo „tylko odczyt”. Pilnuje tego stary komputer, nie serwer.
- Domyślnie klient pyta o zgodę na uruchomienie polecenia i na usunięcie. Można też włączyć pytanie o każdą zmianę.
- **Zatwierdzone polecenie może sięgnąć poza udostępnione foldery**, dlatego czytaj je przed kliknięciem „Zezwól”.
- Usunięte pliki trafiają do Kosza. Poprzednie wersje nadpisanych plików (do 50 MB) są w `%APPDATA%\AgentXP\kopie`. Ten folder nie czyści się sam.
- Nazwę i adres serwera widzi każdy w sieci lokalnej, ale połączyć się można tylko z kodem parowania.
- Połączenie jest szyfrowane kluczem z kodu parowania. Nie wystawiaj portu 47800 do internetu.
- Treść plików czytanych przez agenta trafia do Claude, tak jak w zwykłym Claude Code.
- Opcja „Agent może uruchamiać programy na tym komputerze” na serwerze jest domyślnie wyłączona.
  Przydaje się do dokumentów Office i kompilacji, ale takie programy nie są ograniczone do folderu roboczego.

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
- `test/` – test bez okna

Ustawienia są w `%APPDATA%\AgentXP`, a pliki robocze agenta w `Dokumenty\AgentXP`.

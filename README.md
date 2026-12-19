# AgentXP

Agent AI dla Windows XP i Windows 7. Agent (Claude Code) działa na komputerze z Windows 11,
a na starym komputerze jest małe okno: wybierasz foldery i piszesz, co ma zrobić.

```
 Windows XP / 7                    sieć lokalna               Windows 11
 AgentXP-Klient.exe  <--- szyfrowane połączenie --->  AgentXP-Serwer.exe --> Claude Code
 foldery + rozmowa                                    narzędzia agenta       (Twoje konto)
```

## Instalacja

Nie ma instalatora, każdy program to jeden plik z folderu `dist`.

**Windows 11**

1. Skopiuj i uruchom `AgentXP-Serwer.exe`.
2. Kliknij **Zainstaluj / zaloguj Claude**, jeśli napis „Claude” nie jest zielony.
   Używane jest zalogowane konto Claude. Klucz API nie jest potrzebny, a jeśli jest ustawiony w systemie, program go pomija.
3. Kliknij **Odblokuj w zaporze** (jednorazowo).

**Windows XP / 7**

1. Skopiuj i uruchom `AgentXP-Klient.exe`.
   - Windows 7: działa od razu.
   - Windows XP: potrzebny jest .NET Framework 2.0 lub 3.5. Jeśli go nie ma, pojawi się błąd przy starcie.
     Zainstaluj wtedy .NET Framework 3.5 SP1 (wymaga XP SP2 lub nowszego).
2. Przepisz kod parowania z okna serwera i kliknij **Połącz**. Adres zostaw pusty, serwer znajdzie się sam.
   Jeśli się nie znajdzie, wpisz adres IP widoczny w oknie serwera.
3. Kliknij **Dodaj...** i wskaż foldery dla agenta.

Następnym razem klient połączy się sam.

## Używanie

Pisz na dole okna i naciśnij Enter (Shift+Enter to nowa linia). Na pole tekstowe można przeciągnąć plik, żeby wstawić jego ścieżkę.

- „Uporządkuj zdjęcia w C:\Zdjęcia według lat”
- „Znajdź umowę, w której jest nazwisko Nowak”
- „Popraw skrypt kopia.bat, bo nie działa”

## Bezpieczeństwo

- Agent widzi tylko dodane foldery. Każdy może być „zapis i odczyt” albo „tylko odczyt”. Pilnuje tego stary komputer, nie serwer.
- Domyślnie klient pyta o zgodę na uruchomienie polecenia i na usunięcie. Można też włączyć pytanie o każdą zmianę.
- **Zatwierdzone polecenie może sięgnąć poza udostępnione foldery**, dlatego czytaj je przed kliknięciem „Zezwól”.
- Usunięte pliki trafiają do Kosza. Poprzednie wersje nadpisanych plików (do 50 MB) są w `%APPDATA%\AgentXP\kopie`. Ten folder nie czyści się sam.
- Połączenie jest szyfrowane kluczem z kodu parowania. Nie wystawiaj portu 47800 do internetu.
- Treść plików czytanych przez agenta trafia do Claude, tak jak w zwykłym Claude Code.
- Opcja „Agent może uruchamiać programy na tym komputerze” na serwerze jest domyślnie wyłączona.
  Przydaje się do dokumentów Office i kompilacji, ale takie programy nie są ograniczone do folderu roboczego.

## Gdy coś nie działa

| Objaw | Co zrobić |
|---|---|
| „Nie znaleziono serwera” | Sprawdź, czy serwer działa, kliknij **Odblokuj w zaporze**, wpisz adres IP ręcznie |
| „Zły kod parowania” | Przepisz kod jeszcze raz (nie ma w nim liter I, O ani cyfr 0, 1) |
| „Claude nie jest zalogowany” | Na Windows 11 kliknij **Zainstaluj / zaloguj Claude** |

## Dla programisty

`build.cmd` buduje oba programy kompilatorami wbudowanymi w Windows (klient: .NET 2.0, serwer: .NET 4.8).

- `shared/` – protokół, szyfrowanie, kodowania tekstu
- `client/` – okno, operacje na plikach i kontrola dostępu (`FileOps.cs`)
- `server/` – połączenia, uruchamianie Claude Code (`AgentRunner.cs`), narzędzia agenta (`McpHost.cs`)
- `test/` – test bez okna

Ustawienia są w `%APPDATA%\AgentXP`, a pliki robocze agenta w `Dokumenty\AgentXP`.

# GK2 Zombie Engineer 0.1.3 alpha

Działający kod interfejsu F9 (Unity IMGUI) i analiza wymagań bieżącej receptury. Graveyard Keeper 2 / Windows / BepInEx 5 / HarmonyX. Build 1.013.6.4038afd58a (GK2 Fixes); SHA-256 Assembly-CSharp.dll: `7f8170ceee77ca3750aae1532a989f696742ecccb16491090dffb3f52099dfa4`.

## Aktualizacja z 0.1.2, 0.1.1 lub 0.1.0

1. Zrób kopię zapisu, zamknij grę i GOG Galaxy.
2. Rozpakuj nowy ZIP do folderu `mody` w katalogu gry. Uruchom **Zbuduj-i-zainstaluj.cmd z nowej paczki**.
3. Instalator kompiluje lokalnie i dopiero po sukcesie aktualizuje `BepInEx/plugins/GK2.ZombieEngineer/GK2.ZombieEngineer.dll`. Dotychczasowy DLL archiwizuje poza BepInEx, w `GK2-Mod-Backups/ZombieEngineer` jako `.dll.bak`. Nie trzeba usuwać go ręcznie. Przy błędzie kompilacji stary DLL zostaje na miejscu. Bez pobierania zależności i bez podmiany plików gry.
4. Wczytaj kopię zapisu jednoosobowego. F9 musi pokazywać **0.1.3 alpha**. Wybór inżyniera i konfiguracja pozostają bez zmian, jeśli ID nadal istnieje w rejestrze.
5. F9 → **Stanowiska / receptury**. Wyszukaj stanowisko, strefę, zombie lub nazwę składnika. Pod bieżącą recepturą jest tabela składników. Raport pokazuje także wykazane niedobory oraz ewentualne limity F6.

## Interfejs

- Nowe, nieprzezroczyste okno, złote obramowania, małe oryginalne ikony pikselowe, większa typografia, kolorowe statusy i podział raportu na dwie niezależnie przewijane kolumny. Jest to kod interaktywnych kontrolek, nie obrazek/makieta. Układ inspirowany zaakceptowaną makietą i F6, bez gwarancji zgodności piksel w piksel.
- Przyciski −/+ zmieniają preferowaną skalę (`Panel.WindowScale`), z automatycznym ograniczeniem do ekranu. Pozostałe zakładki także otrzymały nowe tło, przyciski i karty.
- Zachowano wyszukiwanie i wybór dowolnego zombie, odwołanie oraz powiadomienia podczas rozgrywki. Wybór jest funkcją dodatkową, nie zawodem silnika gry. Przy zamkniętym F9 nadal działa analiza, jeśli wybrano inżyniera i włączono powiadomienia.

## Receptury i surowce

Na podstawie kodu `LocalCoal.cs` w Smart Stock odczytywane są `CraftElementBase.Def`, `CraftDefBase.needItems`, `needItemsFromWgo`, `NeedItemData.id`, `IsGroup`, `count`. Ilość jednej partii pochodzi z pola liczbowego lub `LazyExpression.EvaluateInt` (kontekst WgoData, jeżeli dostępny, albo metoda bezargumentowa). Nie wywołujemy startu/kończenia receptury ani metod sprawdzających start podlegających patchom innych modów. Nie ustawiamy ręcznie żadnych ilości. Odczyt ilości dla receptur innych niż zweryfikowany wcześniej przykład węgla wymaga testu w grze, zwłaszcza dla wyrażeń zależnych od kontekstu.

| Kolumna | Znaczenie |
| --- | --- |
| Surowiec / źródło | Nazwa z definicji przedmiotu lub ID; strefa albo własny inwentarz komponentu stanowiska. |
| Potrzeba | Odczytana liczba na jedną partię. Powtarzające się identyczne wpisy w tym samym zakresie są dodawane. Nie liczymy całej kolejki. |
| Lokalnie | Fizyczna liczba sztuk w `MultiInventoryWgoDatas` strefy albo w `Inventory.Data.Inventory` stanowiska; aliasy inwentarza deduplikowane. To nie jest gwarancja, że zombie może użyć wszystkich policzonych sztuk. Nie odliczamy rezerwacji i nie doliczamy przedmiotów na ziemi. |
| Brakuje | Maksimum z 0 i Potrzeba minus Lokalnie, tylko dla potwierdzonej nierozpoczętej receptury i odczytanych wartości. Dla aktywnej/zakończonej receptury —, ponieważ materiały mogły być już zużyte. |
| F6 | Opcjonalny pomiar z pamięci Global Stock Managera dla dokładnego ID, tylko dla tego samego świata i potwierdzonego pomiaru. Nie wymusza odświeżenia F6. |

`—` oznacza brak pomiaru lub nie dotyczy, nigdy domyślne zero. Gdy obie listy wymagań istnieją i są puste, wyświetlany jest brak składników w tych listach; nie dowodzi to braku wszystkich innych wymagań (np. paliwa, energii, narzędzia). Jeżeli nie odczytano bieżącej receptury, nie oznacza to receptury bez surowców. Grupy / alternatywne warianty mogą mieć odczytaną wymaganą ilość, ale bez potwierdzonej semantyki nie sumujemy zapasu jakości ani nie pokazujemy fikcyjnego niedoboru. Brak lub błąd odczytu inwentarza daje —. Niedobory są osobno dla stanowiska/partii, nie są sumowane do wspólnego zapotrzebowania z powodu rezerwacji i współdzielonych zapasów. Możliwy związek z osiągniętym limitem F6 nie jest dowodem przyczyny postoju. Liczby z cache F6 mogą być starsze od lokalnego pomiaru.

Domyślnie odświeżanie co 2 s, inwentarze stref współdzielą jeden tymczasowy odczyt na cykl; nie przeglądamy wszystkich obiektów świata. Analiza odbywa się na głównym wątku. Wydajność na 67+ zombie wymaga pomiaru w grze; można zwiększyć `Analysis.RefreshSeconds` do 10 s. Statusy nieustalone pozostają nieustalone. Dodano ograniczone wpisy diagnostyczne `ZombieEngineer activity` i `ZombieEngineer materials`.

## Bezpieczeństwo i ograniczenia

Opcjonalna pasywna sonda Harmony startu receptury (bez modyfikacji argumentów ani wyniku), bez zmian kolejek, przydziałów, ekwipunku, limitów lub save; tylko odczyt danych i konfiguracja samego moda. Wyłącznie single player. Nie ma jeszcze nowej profesji/biura inżyniera, analizy całego katalogu receptur, produkcji wielopartiowej, wszystkich paliw i rezerwacji czy automatycznych zmian produkcji. Nie zmieniono innych modów ani repozytoriów. Konfiguracja pozostaje w `BepInEx/config/pl.gk2.zombieengineer.cfg` (m.in. `Engineer.SelectedId`, `Engineer.Notifications`, `Analysis.RefreshSeconds`, `Panel.WindowScale`).

Wycofanie aktualizacji: zamknij grę; przenieś DLL 0.1.3 poza BepInEx, a następnie skopiuj wybraną kopię `.dll.bak` z `GK2-Mod-Backups/ZombieEngineer` pod nazwą `GK2.ZombieEngineer.dll` do kanonicznego folderu pluginu. Nie zostawiaj obu wersji w BepInEx.

## Status testów

Log użytkownika z 0.1.2 potwierdza uruchomienie, wybór inżyniera, odczyt 16-19 receptur i powiadomienia. 0.1.3: kontrola statyczna kodu i struktury ZIP; nie skompilowano z bibliotekami gry ani nie uruchomiono w Unity. Wymaga kompilacji i testów na kopii zapisu Windows (patrz TESTY.md). W razie problemu prześlij `Install.log`, `BepInEx/LogOutput.log` oraz zrzut zakładki Stanowiska / receptury dla konkretnej receptury.

Źródła techniczne: [Smart Stock / LocalCoal.cs](https://github.com/sliferek2-cmyk/gk2_smartstock/blob/main/LocalCoal.cs), [Smart Stock / LocalLogs.cs](https://github.com/sliferek2-cmyk/gk2_smartstock/blob/main/LocalLogs.cs), [Global Stock Manager](https://github.com/sliferek2-cmyk/gk2_Global-Stock-Manager/blob/main/src/GlobalStockManager.cs), [Gildia Zombiaków](https://github.com/sliferek2-cmyk/gk2_GK2-Mod-Manager/blob/main/src/ZombieGuild.cs). Wersja bazowa: poprzednia paczka Zombie Engineer 0.1.2.

## Nowości 0.1.3

- Raport: krótka nazwa problemu, braki ilościowe, jedna czynność do wykonania. Przycisk Szczegóły rozwija dowody, dane pracownika i pełną tabelę. Powiadomienia także skrócone. Liczniki załogi widoczne nad przewijanymi kolumnami.
- Rozpoznanie stanów na podstawie LogOutput(10).log: CanNotPutItemToInventory, WaitingForStorage, WaitingOtherCaretakersOnInventory, OnStation, WaitingForWgoDeath i wybrane operacje; rola Free oznaczona osobno. OnStation/Free nie są dowodem bezczynności. Dalsza diagnostyka: ZombieEngineer unknown schema. Nie zakładamy, że wszyscy nierozpoznani zostaną poprawnie sklasyfikowani.
- Opcjonalna sonda obserwuje wyłącznie wywołania GetStartCraftStatus wykonywane przez grę dla bieżącego elementu. Nie wywołuje tej metody samodzielnie. Porównuje odczyt przed i po postfixie F6. Tylko gdy wykryto oczekiwaną zmianę OK -> NotEnoughSpaceInMultiInventory i brak innych postfixów, raport może oznaczyć zaobserwowaną blokadę przez F6. To odczyt ostatniej próby, nie gwarancja przyczyny następnej. Jeśli sonda nie ma pomiaru, pozostaje ostrożna korelacja. Potwierdzony limit nie generuje alertu o awarii.
- Sonda wymaga testu zgodności z HarmonyX i kolejności patchy w grze. Można wyłączyć przez Analysis.ObserveCraftStart=false i restart. Brak lub błąd instalacji sondy nie blokuje podstawowego raportu. Instalator wymaga lokalnego 0Harmony.dll.
- Wymagania nadal dla jednej partii; nie zaimplementowano odczytu całej kolejki ani rezerwacji.

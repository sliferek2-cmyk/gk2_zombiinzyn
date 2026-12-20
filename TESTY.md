# Testy Zombie Engineer 0.4.4 alpha

## Automatyczne sprawdzenia poza grą

W katalogu repozytorium z kompilatorem Mono można przetestować pięć plików produkcyjnych na modelu gry, Unity i BepInEx. Instalator pomija katalog `tests`.

```sh
mcs -langversion:5 -warnaserror -out:/tmp/EngineerTests.exe src/*.cs tests/*.cs
mono /tmp/EngineerTests.exe
```

Osobno można sprawdzić, czy rzeczywisty HarmonyX instaluje i usuwa poprawki na symulowanych klasach gry. Ustaw `CORE` na pełną ścieżkę do katalogu `BepInEx/core` zawierającego `0Harmony.dll` i jego zależności.

```sh
mcs -langversion:5 -warnaserror -define:HARMONYX -r:"$CORE/0Harmony.dll" -out:/tmp/EngineerHooks.exe src/*.cs tests/*.cs
MONO_PATH="$CORE" mono --optimize=-inline /tmp/EngineerHooks.exe
```

Testy obejmują podział dostaw na stanowisko i strefę, ładunek, priorytet gry, ograniczenia ilościowe, rezerwacje, dostęp fabryczny, aktualność receptury, zmianę świata, obsługę błędu startu i usuwanie zleceń. Symulacja nie odtwarza rzeczywistej nawigacji, zachowania zapisu ani zwrotów gry.

## Lista zombiaków w F9 na kopii zapisu

1. Przed aktualizacją zanotuj ID wybranego inżyniera i ustawienia liści. Po aktualizacji z 0.4.0 sprawdź te same wartości. W **Wybór inżyniera** przełącz **Pokaż ID**. Domyślny widok powinien pokazywać imię, zawód, stan, strefę i stanowisko.
2. Porównaj imię w F9 z oknem pracownika w grze. Sprawdź zombiaka w Domu przy małej stacji dostawcy, rzemieślnika w tartaku oraz wolnego zombiaka. Sprawdź, czy po zmianie przydziału aktualizuje się nagłówek.
3. Znajdź dwa zombiaki o tym samym imieniu. Przełącz sortowanie, przefiltruj wyniki i porównaj numery. Odsłoń identyfikatory, wybierz drugiego z nich i wczytaj zapis ponownie. Potwierdź zgodność pełnego ID. Wyłącz **Pokaż ID** i znajdź go po pierwszych ośmiu znakach ID.
4. Przewiń listę na koniec. Sprawdź, czy wyszukiwarka nadal jest widoczna. Wpisz `dostawca dom` oraz `mala stacja`, sprawdź filtr **Bez operacji / wolni** i przycisk **Wyczyść**. Weryfikuj wyniki na podstawie faktycznej obsady.
5. Na modelu gry testy symulują tłumaczenia, brak tłumaczenia, imiona własne, 67 wpisów, zmianę przydziału, kliknięcie **Wyznacz** i reset po zmianie świata. Wygląd w Unity i faktyczne tłumaczenia wymagają uruchomienia gry.

## Przetwarzanie liści na kopii zapisu

1. Na świeżej konfiguracji 0.4.1 sprawdź, czy przetwarzanie jest wyłączone przy pierwszym uruchomieniu. Wybierz inżyniera, wyłącz dostawy i powiadomienia. Przygotuj 1700 liści w kilku wspólnych skrzyniach oraz wolne miejsca na produkty. Na czas tej próby wyklucz inne źródła i odbiorców tych przedmiotów oraz limity F6.
2. W **F9 → Nadwyżki** zaznacz **Przetwarzaj liście w tle**, zostaw 500 liści, wybierz wszystkie produkty po jednej partii i zapisz. Zamknij F9. Po przetworzeniu sprawdź zapas 500 liści, przyrost 60 węgla, 120 torfu i 30 czystego papieru. Porównaj z raportem po ponownym otwarciu F9.
3. Ustaw własny próg 0 i proporcje 2:1:1. Przy 250 wolnych liściach powinno powstać 20 węgla, 20 torfu i 5 papieru. Powtórz z wyłączonymi produktami i sprawdź przekierowanie na pozostałe receptury. Wartości ujemne, tekst lub liczba partii spoza 1–9 nie powinny nadpisywać poprawnych ustawień.
4. Ustaw limit F9 dla węgla, którego nie przekroczy tylko jedna pełna partia. Ustaw niższy limit w F6 i sprawdź, czy działa ten drugi. Przetestuj STOP oraz puste pole F9. Ustaw źródło progu liści na F6, zmień w nim limit, usuń go i sprawdź zatrzymanie przetwarzania. Wróć do trybu własnego progu.
5. Sprawdź zapełnione oraz filtrowane skrzynie, istniejące rezerwacje dostaw, brak inżyniera, pauzę i co-op. Liście nie powinny znikać bez produktu. Sprawdź przycisk **Wyłącz teraz**. Ponownie wczytaj zapis i sprawdź zachowanie ustawień oraz wyzerowanie liczników.

Testy poza grą używają modelu F6. Obejmują również częściowe przyjęcie produktu oraz błąd powiadomienia po zmianie zawartości skrzyni.

## Tragarze na kopii zapisu

1. Wyznacz inżyniera w F9. Włącz **Dostawy składników** i **Tragarze między strefami**. Sprawdź w logu `ZombieEngineer porter: ready`. Obsadzona stacja tragarza na mapie RuinedTemple musi mieć działającą trasę. Wyłącz na czas próby zwykły wywóz winogron.
2. Przygotuj w Piwnicy winnicy prasę z bieżącą recepturą na 6 winogron. Zostaw 4 w jej strefie, a 10 w skrzyni na winnicy. Zostaw miejsce w piwnicy. Upewnij się, że nie ma innych odbiorców ani blokady F6. W F9 sprawdź nazwę tragarza i 2 sztuki w dostawie. Drugi wolny tragarz nie powinien powielać kursu.
3. Po starcie sprawdź 8 sztuk w źródle, 2 w plecaku i 4 w piwnicy. Tragarz idzie swoją trasą stacji. Po sukcesie w piwnicy powinno być 6 lub powinno ruszyć tłoczenie. Sprawdź powrót tragarza oraz wznowienie zwykłych dostaw.
4. W trakcie kolejnego kursu dołóż ręcznie 1 winogrono. Oczekuj dowozu 1 sztuki i zwrotu 1 do źródła. Powtórz ze zmianą partii, zapełnieniem magazynu i przerwaniem drogi. Sprawdź sumę zapasów oraz plecak.
5. Powtórz z zajętym tragarzem, pełnym plecakiem, stacją fabryki, blokadą F6, istniejącym transportem do piwnicy i wyłączoną opcją tragarzy. Sprawdź też zapis w czasie kursu, zwrot do źródła, wczytanie i ponowne wykrycie braków.

## Dostawcy lokalni na kopii zapisu

Na czas tej części wyłącz **Tragarze między strefami**.

1. W F9 wyznacz inżyniera, włącz **Dostawy składników** i wyłącz powiadomienia. Obsadzaj kolejno zwykłą i małą stację dostawcy w strefie z recepturą. Zamknij F9. Sprawdź w logu `ZombieEngineer delivery: ready`, później `assigned`, a po dostarczeniu `delivered`.
2. Dla składnika oznaczonego jako **Stanowisko** zostaw w nim np. 2 z potrzebnych 5 sztuk. Zapewnij 8 sztuk w obsługiwanej skrzyni. Gdy gra sama nie zleci dostawy, wolny dostawca powinien pójść po 3, pobrać i przynieść 3. Sprawdź, czy ubyły ze źródła. Uwzględnij ewentualne natychmiastowe zużycie przez produkcję.
3. Dla **Strefy** przygotuj niedobór w magazynach wspólnych i zapas w lokalnej skrzyni poza indeksem lub pod dostępnym wejściem fabryki `_TOP`. Sprawdź wzrost wspólnego zapasu i ubytek w źródle. Przy zapasie wyłącznie w innej strefie bez wejścia oraz przy dwóch dostępach do tej samej skrzyni nie powinien powstać kurs.
4. Sprawdź dwa brakujące surowce i dwóch dostawców. Dopuszczalne są dwa różne kursy. Jeden niedobór w strefie z dwiema skrzyniami nie może wygenerować dwóch takich samych zamówień. W F9 sprawdź liczbę kursów i wpis **W dostawie**.
5. Przygotuj zwykłe zlecenie gry. Powinno mieć pierwszeństwo. Sprawdź zajętego dostawcę, niesiony ładunek, tragarza, zombie bez stanowiska i dostawcę z innej strefy. Inżynier nie powinien przejmować żadnego z nich. Powtórz z aktywnym Smart Stock i obserwuj także dostawy opału po obsłużeniu produkcji.
6. Sprawdź brak miejsca, filtry, brak drogi, zmianę receptury, ręczne uzupełnienie braków, zniknięcie źródła i przesunięcie celu w drodze. Po anulowaniu sprawdź sumę w źródle, celu, ładunku i miejscu zwrotu. Sprawdź wznowienie działania po usunięciu przeszkody.
7. Wyłącz dostawy lub odwołaj inżyniera w trakcie kursu. Bieżące zlecenie może się zakończyć. Nowe zlecenia F9 nie powinny powstawać. Sprawdź nieaktywną sondę startu, aktywny limit F6 oraz co-op.
8. Zapisz grę podczas marszu po towar i osobno po pobraniu. Wczytaj każdy zapis. Sprawdź anulowanie nieaktualnego zlecenia, zwrot towaru i późniejsze wznowienie pracy. Wczytaj inny świat i upewnij się, że nie zostały stare kursy. Przed wycofaniem aktualizacji zakończ dostawy zgodnie z README.

## Regresja raportu i instalatora na kopii zapisu

1. Aktualizacja z 0.4.0, 0.3.0, 0.2.0 lub 0.1.3 — zamknij grę, uruchom CMD z nowej paczki. Install.log kończy się ZAINSTALOWANO, stary DLL jest poza BepInEx. W BepInEx/LogOutput.log jest tylko jedno uruchomienie Zombie Engineer 0.4.1. F6, F7 i F8 nadal działają.
2. W F9 sprawdź nieprzezroczyste tło, dwie przewijane kolumny, pięć zakładek, czytelność przy rozdzielczości używanej dotychczas oraz +/- przy większej rozdzielczości. Zmień filtr i wybierz inżyniera. Dotychczasowy ID pozostaje, o ile zombie nadal występuje w rejestrze.
3. W Stanowiska / receptury znajdź rzemieślnika przy prasie do winogron lub kamieniu młyńskim, któremu przydzielono konkretną recepturę. Porównaj nazwę oraz ilość potrzebną na jedną partię z natywnym ekranem receptury. Podaj faktycznie wyświetlane liczby, jeśli są różnice.
4. Dla receptury nierozpoczętej wymagającej 5 szt. konkretnego surowca zorganizuj 2 szt. w indeksowanym inwentarzu strefy. Oczekiwane przy kompletnym odczycie: potrzeba 5, lokalnie 2, brakuje 3. Są to przykładowe liczby testowe, nie założenie o rzeczywistej recepturze. Po dostawie 3 szt. odśwież; brakuje 0. Nie traktuj obecności fizycznego zapasu jako gwarancji dostępności dla zombie.
5. Rozpocznij recepturę, pozwól jej pobrać składniki. Brakuje = —, aby nie interpretować zużytego surowca jako niedoboru dla trwającej partii. Receptura bez wpisów w obu listach pokazuje brak składników w listach; brak bieżącej receptury pokazuje brak odczytu.
6. Sprawdź recepturę z grupą/alternatywnymi jakościami oraz recepturę zależną od inwentarza stanowiska. Grupa nie daje wymyślonej dostępności. Inwentarz stanowiska nie jest zastępowany globalnym zapasem. Brak odczytu nie jest zerem.
7. Sprawdź wspólny zapas skrzyni z dwoma stanowiskami. Każde ma własny odczyt partii; brak deklaracji, że oba mogą jednocześnie pobrać ten sam zapas. F6 pokazuje tylko potwierdzony cache; osiągnięty limit nadal jest potencjalną korelacją.
8. Zamknij F9, zostaw przypisanego inżyniera. Długotrwałe wykryte problemy powinny generować ograniczone czasowo powiadomienia. Odwołanie inżyniera wyłącza komunikaty. Przejdź do menu, wczytaj inny zapis; nie mogą pozostać dane poprzedniego świata. Sprawdź także brak działania w co-op.
9. Porównaj FPS przy 67+ zombie z wersją 0.1.1; przy problemach ustaw Analysis.RefreshSeconds=5 lub 10. W logu odszukaj `ZombieEngineer materials`, `ZombieEngineer activity` oraz ostrzeżenia dotyczące recipe/inventory. Prześlij log wraz z ekranem natywnej receptury i F9.
10. Wycofaj aktualizację według README; poprzedni DLL powinien dać się przywrócić po zakończeniu kursów.

11. W raporcie F9 sprawdź krótkie karty: nazwa stanowiska, problem, brakująca ilość (jeśli odczytana), jedna sugestia. Szczegóły/Zwiń pokazują lub ukrywają tabelę. Liczniki pozostają widoczne podczas przewijania.
12. Sprawdź na kopii zapisu stanowisko węgla przy limicie F6: jeśli sonda zaobserwuje OK -> NotEnoughSpaceInMultiInventory i wyłącznie znane postfixy, oczekiwany Limit F6 zamiast czerwonej awarii; bez pomiaru tylko możliwy związek z F6. Sprawdź log ZombieEngineer start probe oraz ZombieEngineer start status. Porównaj zachowanie F6 przy włączonej i wyłączonej sondzie (restart).
13. Sprawdź oczekiwanie na magazyn, niemożność odłożenia wyrobu i stan na stanowisku. Nie oznaczamy Free/OnStation jako bezczynnych. Podeślij log z wpisami unknown schema, start status i materiały.

## Regresja 0.4.2: kamień nie blokuje marmuru

1. Na kopii zapisu, z włączonym Smart Stock 0.1.7 i limitem kamienia F9, przygotuj skład kamienia o pojemności np. 10 jednostek oraz aktywną stację tragarza z kamieniem i marmurem.
2. Przy 4/10 tragarz może pobrać najwyżej 1 kamień; przy 5/10 i 6/10 nie pobiera nowego kamienia. Po wyczerpaniu części zapasu wznowi dostawy wyłącznie do 5/10.
3. Dwa portery obsługujące ten sam skład nie powinny razem wysłać więcej niż wynosi deficyt do 50%. Dostęp TOP współdzielący dane nie powinien podwoić pojemności.
4. Przy pełnym plecaku ze starego zapisu zwolnij fizyczne miejsce w składzie kamienia. Istniejący ładunek ma zostać rozładowany przez grę bez utraty, także gdy skład przekracza 50%; po opróżnieniu plecaka nie wolno pobierać nadmiaru kamienia. Sprawdź kurs z marmurem.
5. Przy stanie marmuru poniżej 50% sprawdź jego dostawę do fabryki przez Smart Stock. Wyłączenie limitu kamienia w F9 przywraca natywną decyzję pobierania. Sprawdź niezmienioną trasę zamówień.
6. Sprawdź `LogOutput.log`: start StoneStock oraz decyzje z rzeczywistym ID kamienia. Brak zgodności API/IL nie może zmienić innych funkcji F9.

Test wykonywalny na atrapach API: `tests/StoneStockTests.cs` i workflow `.github/workflows/stone-stock-tests.yml`. Wymagana oddzielna próba w grze.

## Regresja wydajności 0.4.3

1. Na tej samej kopii zapisu porównaj płynność z 0.4.2 i 0.4.3 przy zamkniętym F9, składzie kamienia powyżej 50% i wielu tragarzach; porównaj również otwarte F9.
2. Włącz opcjonalnie `[Analysis] PerformanceDiagnostics = true`. Po 30–60 sekundach sprawdź `ZombieEngineer StoneStock perf` (calls, scans, blocked_cache_hits, total_ms) oraz `ZombieEngineer F9 perf` (avg_ms, max_ms). Po próbie wyłącz diagnostykę.
3. Po zużyciu kamienia dostawa może wznowić się do sekundy później, ale nie może przekroczyć 50% wskutek cache dodatnich decyzji. Marmur i pozostałe towary bez zmian.
4. Zmień zapis, upewnij się, że nie pozostały decyzje poprzedniego świata.

## 0.4.4 – niebieskie kryształy na bagnach

1. Na kopii zapisu po ukończeniu misji bogini: F9 → Nadwyżki → Niebieskie kryształy. Wyznacz inżyniera, przygotuj wspólną skrzynię i ustaw limit F6 na 100. Włącz funkcję przed dniem Zazdrości; kryształy nie powinny pojawić się wcześniej.
2. W dniu Zazdrości sprawdź, czy rzeczywisty stos zniknął z bagna oraz czy w skrzyniach przybyły dokładnie istniejące sztuki (do 4). Po zamknięciu F9 funkcja działa w tle bez zmiany zadania inżyniera. Sprawdź log `ZombieEngineer Crystal`. Jeżeli gra używa innego obiektu, log wskaże brak potwierdzenia; nie wolno uznać samego wykrycia kandydata za zbiór.
3. Powtórz z miejscem tylko na 3 sztuki, osiągniętym limitem F6, bez misji odblokowującej, w pauzie i po wyłączeniu funkcji. Stos powinien pozostać.
4. Zapisz/wczytaj, sprawdź że zebrany stos nie pojawia się ponownie tego samego dnia, odczekaj tydzień do kolejnego naturalnego stosu. Ręcznie upuszczone kryształy nie powinny być zabierane.
5. CI `.github/workflows/crystal-tests.yml` kompiluje rzeczywisty plik kolektora z modelami API i sprawdza transfer istniejącego stosu, dwa tygodnie, limit produktu i grupy, pełną skrzynię oraz pomijanie zrzutu gracza. Nie zastępuje testu Work/Craft w Unity.

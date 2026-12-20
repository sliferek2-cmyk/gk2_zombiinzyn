# GK2 Zombie Engineer 0.4.4 alpha

## 0.4.4 alpha – tygodniowe kryształy

F9 → **Nadwyżki → Niebieskie kryształy**. Wybierz inżyniera i zaznacz zbiór (domyślnie wyłączony). Mod odczytuje natywny dzień Zazdrości z `ConstDef.Get("day_envy")`, identyfikuje niebieski kryształ po dokładnej nazwie/ID z rzeczywistego katalogu i sprawdza istniejący stos na bagnach. W razie braku jednoznacznego ID ustaw `[Engineer] BlueCrystalItemId` na potwierdzony ID z F6. Odkłada wyłącznie realne przedmioty do wspólnych skrzyń, preferując strefę inżyniera; uwzględnia limit grupy i produktu F6 oraz pojemność. Nie spawnuje kryształów i nie odblokowuje misji. Obsługuje natywny stos TakeAll, zrzut z aktualnego dnia oraz ostrożnie rozpoznaną darmową akcję Work/Craft, jeżeli daje wyłącznie cztery kryształy. Działanie Work/Craft na rzeczywistym obiekcie nie zostało zweryfikowane bez danych balansu zapisu; jeżeli akcja nie spełnia warunków, mod jej nie wymusza i zgłasza stan oraz kandydata w logu. W dniu Zazdrości maksymalnie jeden skan co 10 s, po odebraniu czterech sztuk zatrzymuje skan do kolejnego dnia. Poza tym dniem tylko odczyt zegara co 2 s, bez dodatkowego odświeżania listy pracowników. Gra wstrzymana, co-op i niewyznaczony inżynier: brak zbioru.

## 0.4.3 alpha – płynność gry

- Niezwiązane z kamieniem odczyty tragarzy nie wykonują kontroli sesji ani pojemności. Powtarzające się odmowy dla kamienia na tej samej trasie mają maksymalnie sekundowy czas oczekiwania. Każda dodatnia decyzja natychmiast odczytuje aktualny magazyn i rezerwacje; zmiana świata usuwa oczekujące odmowy.
- Przy zamkniętym F9 i braku wolnego tragarza pomijamy kosztowne planowanie nowych kursów po skrzyniach. Aktywne kursy są nadal obsługiwane, a otwarty panel zachowuje pełne wskazówki. Opcjonalny typ InputSystem i nazwa klawisza nie są ponownie wyszukiwane w każdej klatce.
- Analiza F9 i kontroler kamienia współdzielą ograniczony cache metadanych CLR, również dla brakujących opcjonalnych pól. Cache nie przechowuje stanów magazynów, receptur ani obiektów świata.
- Opcjonalne `[Analysis] PerformanceDiagnostics = true` w konfiguracji F9 zapisuje agregaty czasu odświeżania F9 i kontroli kamienia co 15 sekund oraz decyzje o kamieniu. Domyślnie wyłączone, aby ograniczyć I/O logu. Dotychczasowy interwał odświeżania i reguły transportu pozostają bez zmian.
- Test regresji 1000 odczytów kamienia przy osiągniętym limicie sprawdza liczbę wywołań natywnej pojemności; 1000 odczytów marmuru nie może wywoływać analizy sesji ani pojemności kamienia. To pomiar liczby operacji na atrapach, nie pomiar FPS.


## 0.4.2 alpha – limit kamienia w transporcie

W **F9 → Wybór inżyniera** przełącznik **Kamień: maks. 50% składu docelowego** jest domyślnie włączony. Działa w grze jednoosobowej także przy zamkniętym F9 i bez wyznaczonego inżyniera, o ile mod jest włączony. Można go wyłączyć w F9 lub przez `[Engineer] LimitStoneStock = false` w konfiguracji.

Natywni tragarze pobierają surowy kamień tylko w ilości, która mieści się w 50% rzeczywistej pojemności ich natywnej trasy docelowej. Uwzględniane są filtry, wolne miejsce, już zmagazynowany kamień oraz plecaki tragarzy o nakładających się celach. Współdzielony magazyn i jego dostęp TOP liczą się raz. Dla nieparzystej pojemności limit jest zaokrąglany w dół. Zapełnienie co najmniej 50% wstrzymuje nowe pobrania kamienia; poniżej 50% można ponownie dostarczać do tego limitu. To nie jest cykl do 100%: pozostałe miejsce powinno pozostać dostępne dla innych surowców.

Marmur i inne przedmioty pozostają w natywnym transporcie i dotychczasowych modach; Smart Stock 0.1.7 nadal odpowiada za marmur fabryki od progu 50% do pełna. Limit nie zmienia rozładunku ani zawartości plecaka. Jeśli aktualny zapis zawiera już tragarza z pełnym plecakiem kamienia, zużyj kamień ze składu, żeby umożliwić dotychczasowy rozładunek; nie usuwamy ani nie teleportujemy ładunku. Nie zmieniamy trasy zamówień fabryki, pracy kamieniarzy ani F6.

W logu szukaj `ZombieEngineer StoneStock: gotowy; limit=50%` oraz decyzji ze stanem, wolnym miejscem, ładunkiem w drodze i ilością do pobrania. Testy `tests/StoneStockTests.cs` wykonują rzeczywisty kontroler na atrapach natywnego API; nie zastępują próby na kopii zapisu w Unity. Zobacz TESTY.md.


Wyznacz inżyniera w **F9 → Wybór inżyniera**. W **F9 → Nadwyżki** możesz włączyć przetwarzanie liści na węgiel, torf i czysty papier. Po pierwszej instalacji przetwarzanie jest wyłączone. Aktualizacja z 0.4.0 zachowuje Twoje ustawienia.

Dostawy składników i kursy tragarzy między strefami są domyślnie aktywne. Dostawca uzupełnia braki lokalnie. Tragarz może dostarczyć składniki z innej strefy na tej samej mapie. Wszystkie trzy funkcje działają także przy zamkniętym F9 i wyłączonych powiadomieniach.

Graveyard Keeper 2 na Windows, BepInEx 5 i HarmonyX. Tylko gra jednoosobowa. Wymagany build `1.013.6.4038afd58a` (GK2 Fixes) z SHA-256 `Assembly-CSharp.dll` równym `7f8170ceee77ca3750aae1532a989f696742ecccb16491090dffb3f52099dfa4`.

## Instalacja i aktualizacja z 0.1.0–0.1.3, 0.2.0, 0.3.0, 0.4.0 i 0.4.1

Zamknij grę i GOG Galaxy, zrób kopię zapisu i w GK2 Mod Managerze 0.3.3 lub nowszym wybierz **Live Sync • GitHub → Zombie Engineer F9 (alpha) → Aktualizuj wybrany mod**. Manager zachowuje konfigurację i archiwizuje DLL w `mody/_kopie_pluginow/`.

### Instalacja ręczna

1. Zrób kopię zapisu, zamknij grę i GOG Galaxy.
2. Rozpakuj nowy ZIP do folderu `mody` w katalogu gry. Uruchom **Zbuduj-i-zainstaluj.cmd z nowej paczki**.
3. Instalator kompiluje lokalnie i dopiero po sukcesie aktualizuje `BepInEx/plugins/GK2.ZombieEngineer/GK2.ZombieEngineer.dll`. Dotychczasowy DLL archiwizuje poza BepInEx, w `GK2-Mod-Backups/ZombieEngineer` jako `.dll.bak`. Nie trzeba usuwać go ręcznie. Przy błędzie kompilacji stary DLL zostaje na miejscu. Bez pobierania zależności i bez podmiany plików gry.
4. Wczytaj kopię zapisu jednoosobowego. F9 musi pokazywać **0.4.1 alpha**. Wybór inżyniera i konfiguracja pozostają bez zmian, jeśli ID nadal istnieje w rejestrze.
5. F9 → **Stanowiska / receptury**. Wyszukaj stanowisko, strefę, zombie lub nazwę składnika. Pod bieżącą recepturą jest tabela składników. Raport pokazuje także wykazane niedobory oraz ewentualne limity F6.

## F9 → Wybór inżyniera

- Pierwszy wiersz pokazuje imię z gry, zawód i stan. Pod spodem znajdziesz strefę oraz stanowisko. Przydział widać również w nagłówku F9. Gdy nie da się ustalić imienia, etykietą jest zawód.
- Wybrany inżynier jest pierwszy wśród wyników. Kliknij **Imię**, **Strefa** lub **Zawód**, żeby posortować pozostałych. Wyszukiwarka pozostaje na ekranie podczas przewijania. Spróbuj wpisać `dom dostawca` albo `mala stacja`. Słowa mogą wystąpić w dowolnej kolejności, a polskie znaki są opcjonalne.
- Osoby o tym samym imieniu rozróżnisz po numerach **#1**, **#2** i miejscu pracy. Numer zależy od składu rejestru. Filtrowanie i sortowanie go nie zmieniają. Przełącznik **Pokaż ID** odsłania pełny identyfikator, bieżącą strefę z nazwą mapy oraz kod stanowiska. Po fragmencie ID można wyszukiwać także przy wyłączonym przełączniku.
- Kliknięcie **Wyznacz** zachowuje dotychczasową pracę zombiaka. F9 zapisuje wybór po pełnym ID i nie zmienia imion w grze. Odczytuje `ZombieWgoData.Name` i tłumaczy klucze `zombie_name_*` przez `LLBase.L(string)`, tak jak okno pracownika w grze. Gildia F7 jest opcjonalna.

## F9 → Nadwyżki

1. Wyznacz inżyniera. Otwórz **Nadwyżki** i zaznacz **Przetwarzaj liście w tle**. Zwykłe dostawy i tragarze mogą pozostać wyłączeni.
2. W polu **Zostaw liści** podaj minimalną liczbę liści we wszystkich dostępnych wspólnych skrzyniach łącznie. Domyślna wartość to **500**. Wartość **0** pozwala spożytkować wszystkie pełne partie.
3. Opcjonalnie zaznacz **Użyj limitu liści z F6**. Inżynier zachowa wtedy tyle liści, ile wynosi aktywny limit w Global Stock Managerze. Brak limitu, wyłączony F6 albo STOP wstrzymuje przetwarzanie w tym trybie. Pamiętaj, że limit F6 może równocześnie ograniczyć produkcję nowych liści. Własny próg F9 działa niezależnie od limitu liści w F6.
4. Wybierz produkty, liczbę partii na rundę (1–9) i ewentualne limity ich zapasów. Kliknij **Zapisz ustawienia**. Przycisk **Wyłącz teraz** zatrzymuje przetwarzanie bez czekania na zapis zmian w polach.

| Produkt | Koszt jednej partii | Wynik jednej partii | Domyślne partie |
| --- | ---: | ---: | ---: |
| Węgiel | 50 liści | 10 | 1 |
| Torf | 100 liści | 20 | 1 |
| Czysty papier | 50 liści | 5 | 1 |

**Przykład**. Przy 1700 liściach, zapasie 500 i proporcjach 1:1:1 inżynier wykona sześć pełnych rund, o ile wystarcza miejsca, limity na to pozwalają i liście są wolne. W skrzyniach przybędzie 60 sztuk węgla, 120 torfu i 30 czystego papieru. Ustawienie 2:1:1 da dwie partie węgla na każdą partię torfu i papieru.

**Limit F9** dotyczy zapasu danego produktu we wspólnych skrzyniach. Puste pole usuwa dodatkowy limit, 0 zatrzymuje produkt. Każda pełna partia musi się zmieścić zarówno w limicie F9, jak i w aktywnych limitach F6 dla produktu i grupy. Jeśli do limitu węgla brakuje 6 sztuk, inżynier pominie partię 10 sztuk i przydzieli dostępną nadwyżkę pozostałym produktom. Rozpoznane limity F6 są sprawdzane na bieżąco. Błąd pomiaru wstrzymuje przetwarzanie. F9 nie zmienia ustawień F6.

Są to receptury moda. Inżynier przetwarza liście bez dodatkowych stanowisk, paliwa, pracowników i punktów technologii. Co odświeżenie przelicza zapas i wykonuje do 27 partii ze wszystkich wybranych produktów. Pomija plecaki, prywatne inwentarze, skrzynie w trakcie przenoszenia i niedostępne strefy. Chroni wykryte rezerwacje dostaw i potrzeby nierozpoczętych receptur. Partie mogą łączyć liście z kilku skrzyń. Produkt trafia do wspólnej skrzyni w strefie, z której pobrano liście, z uwzględnieniem filtrów i wolnego miejsca. Przed rozpoczęciem zostaw miejsce na pełną partię. W razie niepełnego rozładunku mod próbuje wycofać wynik i zwrócić liście. Po błędzie sprawdź stan skrzyń oraz `BepInEx/LogOutput.log` przed wznowieniem.

Raport pokazuje stan zapasów, liczbę wykorzystanych liści i wyprodukowanych przedmiotów od wczytania świata. Ustawienia są zapisywane w sekcji `[LeafRecycling]` (włącznik `RecycleLeaves`) pliku `BepInEx/config/pl.gk2.zombieengineer.cfg`. Liczniki sesji zerują się po ponownym wczytaniu. Gra musi być uruchomiona i bez pauzy.

## Tragarze między strefami

**Przykład z winnicy**. Prasa w Piwnicy winnicy potrzebuje 6 winogron, a wspólne skrzynie w piwnicy mają 4. Jeśli w skrzyni przy farmie są przynajmniej 2 wolne winogrona, tragarz może zabrać 2 do plecaka. W F9 przy prasie zobaczysz imię lub zawód tragarza, ilość i kierunek **Winnica → Piwnica winnicy**. Zapas w piwnicy rośnie po udanej dostawie. Prasa może go od razu zużyć.

- Dodatkowy kurs wymaga opcji `PorterDeliveries = true` i `Deliveries = true` w sekcji `[Engineer]`. Gra najpierw sprawdza własne zamówienia. Tragarz musi czekać przy czynnej stacji, z pustym plecakiem i bez rozpoczętej trasy. Stacja `porter_station_conveyor_storage` pozostaje przy zamówieniach miasta.
- Mod daje pierwszeństwo dostawom lokalnym. Potem szuka zwykłych skrzyń na tej samej mapie. Dla piwnicy najpierw sprawdza winnicę. Uwzględnia m.in. lokalne receptury, zlecenia dostaw, ładunki tragarzy i wolne miejsce. Pomija duże przedmioty, niejednoznaczne grupy jakości, skrzynie z aliasem i nieaktywne magazyny.
- Pierwszeństwo ma tragarz ze strefy źródłowej. Jeśli go brak, może ruszyć wolny tragarz z innej stacji na tej samej mapie. Mod przypisuje skrzynię źródłową i cel tylko dla tego kursu. Załadunek odbywa się przy starcie, a rozładunek na końcu zwykłej trasy stacji (`GDGraph`). Na ekranie zombie idzie trasą swojej stacji. Nie musi fizycznie schodzić do piwnicy ani podchodzić do skrzyni przy farmie.
- Jeśli po drodze zmienisz recepturę lub uzupełnisz zapas, tragarz spróbuje oddać nadwyżkę do źródła po powrocie. Przy utracie źródła albo braku miejsca reszta zostaje w plecaku i może trafić na zwykłą trasę gry. Nieudana trasa wstrzymuje kolejną próbę tego tragarza na 30 s. W logu szukaj `ZombieEngineer porter`.
- Plan kursu tragarza istnieje tylko w pamięci. Przy przygotowaniu zapisu mod próbuje zakończyć swoje kursy i zwrócić niedostarczony ładunek. Przed aktualizacją lub odinstalowaniem wyłącz dostawy i poczekaj, aż liczba kursów spadnie do zera.

## Dostawcy lokalni

Opcja `Deliveries = true` w sekcji `[Engineer]` jest domyślnie włączona. Dotyczy też aktualizacji z wcześniej wybranym inżynierem. Wyłącz ją w F9 albo w pliku `BepInEx/config/pl.gk2.zombieengineer.cfg`, jeśli chcesz korzystać tylko z raportu. Wyłączenie dostaw lub odwołanie inżyniera zatrzymuje nowe kursy. Rozpoczęte kursy mogą się zakończyć.

- Gra najpierw szuka własnego zlecenia. Inżynier może zlecić kurs dostawcy (`Caretaker`) przy `zombie_supplier_station` lub `zombie_supplier_station_mini`, gdy stoi, czeka na pracę, nie ma zlecenia i niczego nie niesie. Nie zmienia zawodów ani obsady. Zombie bez przydziału (`Free`) nie otrzymują zleceń. Tragarze wykonują osobne kursy opisane wyżej.
- Liczy się jedna nierozpoczęta partia u zarejestrowanego pracownika. Dla zapotrzebowania na 5 sztuk i lokalnego zapasu 2 sztuk dostawca zabierze najwyżej 3. Kurs ograniczają też dostępne sztuki w jednym źródle, rozmiar stosu i miejsce w celu. Po dostawie mod ponownie sprawdza braki.
- **Stanowisko** (`needItemsFromWgo`) otrzymuje składnik bezpośrednio do własnego inwentarza. Dostawca szuka zapasu w magazynach strefy, potem w dodatkowych źródłach opisanych poniżej.
- **Strefa** (`needItems`) otrzymuje składnik do dostępnej wspólnej skrzyni. Kurs między dwiema skrzyniami już wliczonymi do zapasu strefy niczego by nie uzupełnił. Dlatego źródłem może być zwykła lokalna skrzynia spoza wspólnego zapasu z `OpenInMultiInventory=false` lub lokalny dostęp `_TOP` do rzeczywistego magazynu fabryki. Dostęp musi wskazywać ten sam inwentarz. Dostawca chodzi wyłącznie po własnej strefie.
- Brak odpowiedniego źródła, pełny cel, filtry, niepewny odczyt, grupa wariantów lub osiągnięty limit produktu F6 mogą wstrzymać dostawę. Sam globalny zapas F6 nie wystarcza do wyznaczenia trasy. Mod nie pobiera przedmiotów z ekwipunku gracza ani z ziemi i nie przelicza paliwa.
- Różni dostawcy mogą jednocześnie nieść różne składniki. Mod sprawdza istniejące zlecenia `DeliveryOrder`, aby nie dublować dostawy do tego samego celu i uwzględnić zarezerwowany towar. Nie widzi wszystkich innych rezerwacji gry. Przy pobieraniu i rozładunku ponownie sprawdza m.in. recepturę, braki oraz miejsce. W razie zmiany zostawia zwrot ładunku mechanizmom gry.
- W F9 na dole widać stan dostaw i liczbę kursów. W raporcie pod zapotrzebowaniem pojawia się **W dostawie**. Kolumna **Brakuje** uwzględnia towar dopiero po dotarciu. Log zawiera wpisy `ZombieEngineer delivery: ready`, `assigned` i `delivered`. Gdy instalacja poprawek dostaw się nie powiedzie, podstawowy raport działa dalej.

## Interfejs

- Nowe, nieprzezroczyste okno, złote obramowania, małe oryginalne ikony pikselowe, większa typografia, kolorowe statusy i podział raportu na dwie niezależnie przewijane kolumny. Jest to kod interaktywnych kontrolek, nie obrazek/makieta. Układ inspirowany zaakceptowaną makietą i F6, bez gwarancji zgodności piksel w piksel.
- Przyciski −/+ zmieniają preferowaną skalę (`Panel.WindowScale`), z automatycznym ograniczeniem do ekranu. Pozostałe zakładki także otrzymały nowe tło, przyciski i karty.
- Zachowano wyszukiwanie i wybór dowolnego zombie, odwołanie oraz powiadomienia podczas rozgrywki. Wybór jest funkcją dodatkową, nie zawodem silnika gry. Przy zamkniętym F9 analiza działa, jeśli wybrano inżyniera i włączono dostawy, powiadomienia lub przetwarzanie liści.

## Receptury i surowce

Na podstawie kodu `LocalCoal.cs` w Smart Stock odczytywane są `CraftElementBase.Def`, `CraftDefBase.needItems`, `needItemsFromWgo`, `NeedItemData.id`, `IsGroup`, `count`. Ilość jednej partii pochodzi z pola liczbowego lub `LazyExpression.EvaluateInt` (kontekst WgoData, jeżeli dostępny, albo metoda bezargumentowa). Nie wywołujemy startu/kończenia receptury ani metod sprawdzających start podlegających patchom innych modów. Ilości do dostarczenia wynikają z receptury i pomiaru zapasu. Odczyt ilości dla receptur innych niż zweryfikowany wcześniej przykład węgla wymaga testu w grze, zwłaszcza dla wyrażeń zależnych od kontekstu.

| Kolumna | Znaczenie |
| --- | --- |
| Surowiec / źródło | Nazwa z definicji przedmiotu lub ID; strefa albo własny inwentarz komponentu stanowiska. |
| Potrzeba | Odczytana liczba na jedną partię. Powtarzające się identyczne wpisy w tym samym zakresie są dodawane. Nie liczymy całej kolejki. |
| Lokalnie | Fizyczna liczba sztuk w `MultiInventoryWgoDatas` strefy albo w `Inventory.Data.Inventory` stanowiska; aliasy inwentarza deduplikowane. To nie jest gwarancja, że zombie może użyć wszystkich policzonych sztuk. Nie odliczamy rezerwacji i nie doliczamy przedmiotów na ziemi. |
| Brakuje | Maksimum z 0 i Potrzeba minus Lokalnie, tylko dla potwierdzonej nierozpoczętej receptury i odczytanych wartości. Dla aktywnej/zakończonej receptury —, ponieważ materiały mogły być już zużyte. |
| F6 | Opcjonalny pomiar z pamięci Global Stock Managera dla dokładnego ID, tylko dla tego samego świata i potwierdzonego pomiaru. Nie wymusza odświeżenia F6. |

`—` oznacza brak pomiaru lub nie dotyczy, nigdy domyślne zero. Gdy obie listy wymagań istnieją i są puste, wyświetlany jest brak składników w tych listach; nie dowodzi to braku wszystkich innych wymagań (np. paliwa, energii, narzędzia). Jeżeli nie odczytano bieżącej receptury, nie oznacza to receptury bez surowców. Grupy / alternatywne warianty mogą mieć odczytaną wymaganą ilość, ale bez potwierdzonej semantyki nie sumujemy zapasu jakości ani nie pokazujemy fikcyjnego niedoboru. Brak lub błąd odczytu inwentarza daje —. Niedobory są osobno dla stanowiska/partii, nie są sumowane do wspólnego zapotrzebowania z powodu rezerwacji i współdzielonych zapasów. Możliwy związek z osiągniętym limitem F6 nie jest dowodem przyczyny postoju. Liczby z cache F6 mogą być starsze od lokalnego pomiaru.

Raport odświeża się domyślnie co 2 s. Stanowiska strefy współdzielą jeden tymczasowy odczyt na cykl. Dostawy dodatkowo sprawdzają bieżący stan, a skrzynie i dostępy wyszukują przez indeks definicji gry. Analiza odbywa się na głównym wątku. Wydajność na 67+ zombie wymaga pomiaru w grze; można zwiększyć `Analysis.RefreshSeconds` do 10 s. Statusy nieustalone pozostają nieustalone. Dodano ograniczone wpisy diagnostyczne `ZombieEngineer activity` i `ZombieEngineer materials`.

## Bezpieczeństwo i ograniczenia

Sonda startu receptury jest opcjonalna i tylko obserwuje wyniki. Dostawy działają od niej niezależnie. Podobnie jak [Smart Stock](https://github.com/sliferek2-cmyk/gk2_smartstock/blob/main/LocalStock.cs), mod używa zleceń gry, jej ruchu i czasu pobierania. Przy rozładunku przekazuje rzeczywisty niesiony stos do `Inventory.AddItemToInventory`. Smart Stock nie jest wymagany. Zlecenia inżyniera mają własne oznaczenie i są oferowane po zwykłych zadaniach gry, przed uzupełnianiem zapasów Smart Stock. Mod nie uruchamia receptur stanowisk i nie zmienia kolejki ani ustawień F6. Przetwarzanie nadwyżek zmienia zawartość skrzyń po osobnym włączeniu w F9.

**Gra może zapisać lokalne zlecenie dostawcy.** Plan kursu pozostaje w pamięci bieżącego świata. Po wczytaniu kurs bez planu podlega przerwaniu lub zwrotowi przez grę. Sprawdź to na kopii zapisu przed użyciem w głównej rozgrywce.

Aby wycofać aktualizację, wyłącz **Przetwarzaj liście w tle** oraz **Dostawy składników**, pozwól zakończyć kursy, zapisz grę i zamknij ją. Przenieś DLL 0.4.1 poza BepInEx. Przywróć kopię `.dll.bak` z `GK2-Mod-Backups/ZombieEngineer` pod nazwą `GK2.ZombieEngineer.dll` w folderze pluginu. Nie zostawiaj obu wersji w BepInEx. Zachowaj kopię zapisu sprzed aktualizacji.

## Status testów

Kod 0.4.1 skompilowano w trybie C# 5 z oryginalnym `Assembly-CSharp.dll` zgodnym z SHA powyżej, BepInEx 5.4.23.3, HarmonyX oraz zastępczymi typami Unity i LazyBearTechnology. Testy obejmują listę 67 zombiaków, powtarzające się imiona, wyszukiwanie, wybór po ID, symulację przetwarzania liści, limitów F6 i dostaw oraz osobne uruchomienie prawdziwych poprawek HarmonyX na tych obiektach. Instalacja na Windows, ruch, zwroty, zapis i współpraca z innymi modami wymagają sprawdzenia w grze. Zobacz [TESTY.md](TESTY.md). W razie problemu prześlij `Install.log`, `BepInEx/LogOutput.log` i zrzut F9 dla konkretnej receptury.

Źródła techniczne: [Smart Stock / LocalCoal.cs](https://github.com/sliferek2-cmyk/gk2_smartstock/blob/main/LocalCoal.cs), [Smart Stock / LocalLogs.cs](https://github.com/sliferek2-cmyk/gk2_smartstock/blob/main/LocalLogs.cs), [Global Stock Manager](https://github.com/sliferek2-cmyk/gk2_Global-Stock-Manager/blob/main/src/GlobalStockManager.cs), [Gildia Zombiaków](https://github.com/sliferek2-cmyk/gk2_GK2-Mod-Manager/blob/main/src/ZombieGuild.cs). Podstawą dostaw jest Zombie Engineer 0.1.3.

## Raport i sonda z wersji 0.1.3

- Raport: krótka nazwa problemu, braki ilościowe, jedna czynność do wykonania. Przycisk Szczegóły rozwija dowody, dane pracownika i pełną tabelę. Powiadomienia także skrócone. Liczniki załogi widoczne nad przewijanymi kolumnami.
- Rozpoznanie stanów na podstawie LogOutput(10).log: CanNotPutItemToInventory, WaitingForStorage, WaitingOtherCaretakersOnInventory, OnStation, WaitingForWgoDeath i wybrane operacje; rola Free oznaczona osobno. OnStation/Free nie są dowodem bezczynności. Dalsza diagnostyka: ZombieEngineer unknown schema. Nie zakładamy, że wszyscy nierozpoznani zostaną poprawnie sklasyfikowani.
- Opcjonalna sonda obserwuje wyłącznie wywołania GetStartCraftStatus wykonywane przez grę dla bieżącego elementu. Nie wywołuje tej metody samodzielnie. Porównuje odczyt przed i po postfixie F6. Tylko gdy wykryto oczekiwaną zmianę OK -> NotEnoughSpaceInMultiInventory i brak innych postfixów, raport może oznaczyć zaobserwowaną blokadę przez F6. To odczyt ostatniej próby, nie gwarancja przyczyny następnej. Jeśli sonda nie ma pomiaru, pozostaje ostrożna korelacja. Potwierdzony limit nie generuje alertu o awarii.
- Sonda wymaga testu zgodności z HarmonyX i kolejności patchy w grze. Można wyłączyć przez Analysis.ObserveCraftStart=false i restart. Brak lub błąd instalacji sondy nie blokuje podstawowego raportu. Instalator wymaga lokalnego 0Harmony.dll.
- Wymagania nadal dla jednej partii; nie zaimplementowano odczytu całej kolejki ani rezerwacji.

# Testy akceptacyjne 0.1.3 (na kopii zapisu)

Następujące testy są planem, nie potwierdzonymi wynikami w Unity.

1. Aktualizacja 0.1.2: zamknij grę, uruchom CMD z nowej paczki. Install.log kończy się ZAINSTALOWANO, stary DLL jest poza BepInEx. W BepInEx/LogOutput.log jest tylko jedno uruchomienie Zombie Engineer 0.1.3. F6, F7 i F8 nadal działają.
2. W F9 sprawdź nieprzezroczyste tło, dwie przewijane kolumny, cztery zakładki, czytelność przy rozdzielczości używanej dotychczas oraz +/- przy większej rozdzielczości. Zmień filtr i wybierz inżyniera. Dotychczasowy ID pozostaje, o ile zombie nadal występuje w rejestrze.
3. W Stanowiska / receptury znajdź rzemieślnika przy prasie do winogron lub kamieniu młyńskim, któremu przydzielono konkretną recepturę. Porównaj nazwę oraz ilość potrzebną na jedną partię z natywnym ekranem receptury. Podaj faktycznie wyświetlane liczby, jeśli są różnice.
4. Dla receptury nierozpoczętej wymagającej 5 szt. konkretnego surowca zorganizuj 2 szt. w indeksowanym inwentarzu strefy. Oczekiwane przy kompletnym odczycie: potrzeba 5, lokalnie 2, brakuje 3. Są to przykładowe liczby testowe, nie założenie o rzeczywistej recepturze. Po dostawie 3 szt. odśwież; brakuje 0. Nie traktuj obecności fizycznego zapasu jako gwarancji dostępności dla zombie.
5. Rozpocznij recepturę, pozwól jej pobrać składniki. Brakuje = —, aby nie interpretować zużytego surowca jako niedoboru dla trwającej partii. Receptura bez wpisów w obu listach pokazuje brak składników w listach; brak bieżącej receptury pokazuje brak odczytu.
6. Sprawdź recepturę z grupą/alternatywnymi jakościami oraz recepturę zależną od inwentarza stanowiska. Grupa nie daje wymyślonej dostępności. Inwentarz stanowiska nie jest zastępowany globalnym zapasem. Brak odczytu nie jest zerem.
7. Sprawdź wspólny zapas skrzyni z dwoma stanowiskami. Każde ma własny odczyt partii; brak deklaracji, że oba mogą jednocześnie pobrać ten sam zapas. F6 pokazuje tylko potwierdzony cache; osiągnięty limit nadal jest potencjalną korelacją.
8. Zamknij F9, zostaw przypisanego inżyniera. Długotrwałe wykryte problemy powinny generować ograniczone czasowo powiadomienia. Odwołanie inżyniera wyłącza komunikaty. Przejdź do menu, wczytaj inny zapis; nie mogą pozostać dane poprzedniego świata. Sprawdź także brak działania w co-op.
9. Porównaj FPS przy 67+ zombie z wersją 0.1.1; przy problemach ustaw Analysis.RefreshSeconds=5 lub 10. W logu odszukaj `ZombieEngineer materials`, `ZombieEngineer activity` oraz ostrzeżenia dotyczące recipe/inventory. Prześlij log wraz z ekranem natywnej receptury i F9.
10. Wycofaj aktualizację według README; poprzedni DLL powinien dać się przywrócić, bez zmian zapisu gry.

11. W raporcie F9 sprawdź krótkie karty: nazwa stanowiska, problem, brakująca ilość (jeśli odczytana), jedna sugestia. Szczegóły/Zwiń pokazują lub ukrywają tabelę. Liczniki pozostają widoczne podczas przewijania.
12. Sprawdź na kopii zapisu stanowisko węgla przy limicie F6: jeśli sonda zaobserwuje OK -> NotEnoughSpaceInMultiInventory i wyłącznie znane postfixy, oczekiwany Limit F6 zamiast czerwonej awarii; bez pomiaru tylko możliwy związek z F6. Sprawdź log ZombieEngineer start probe oraz ZombieEngineer start status. Porównaj zachowanie F6 przy włączonej i wyłączonej sondzie (restart).
13. Sprawdź oczekiwanie na magazyn, niemożność odłożenia wyrobu i stan na stanowisku. Nie oznaczamy Free/OnStation jako bezczynnych. Podeślij log z wpisami unknown schema, start status i materiały.

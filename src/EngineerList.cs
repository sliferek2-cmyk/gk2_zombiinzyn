using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace GK2.ZombieEngineer
{
    public sealed partial class Plugin
    {
        enum RosterSort { Name, Area, Role }
        RosterSort rosterSort;
        bool showWorkerIds, localeChecked;
        MethodInfo localizeWorker;
        static readonly string[] NameMembers = {
            "Name", "name", "ZombieName", "zombieName", "CustomZombieName", "customZombieName",
            "GivenName", "givenName", "PersonalName", "personalName"
        };

        // UIZombieWorkerWindow.RedrawName reads ZombieWgoData.Name and calls
        // LLBase.L(string). Never roll names or consume the game's name pool.
        string LocalizedLabel(string key)
        {
            if (String.IsNullOrEmpty(key)) return "";
            try {
                if (!localeChecked) {
                    localeChecked = true;
                    foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies()) {
                        Type locale = assembly.GetType("LazyBearTechnology.LLBase", false);
                        if (locale == null) continue;
                        localizeWorker = locale.GetMethod("L", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                                                          null, new[] { typeof(string) }, null);
                        if (localizeWorker != null && localizeWorker.ReturnType == typeof(string)) break;
                        localizeWorker = null;
                    }
                }
                if (localizeWorker == null) return "";
                string value = localizeWorker.Invoke(null, new object[] { key }) as string;
                if (CleanLabel(value) && value.IndexOf(key, StringComparison.OrdinalIgnoreCase) < 0)
                    return value.Trim();
            } catch (Exception ex) { Warn("roster localization", ex); }
            return "";
        }

        static bool CleanLabel(string s)
        {
            return !String.IsNullOrWhiteSpace(s) && s.Length <= 200 && !s.Any(Char.IsControl)
                && s.IndexOf("zombie_name_", StringComparison.OrdinalIgnoreCase) < 0
                && s.IndexOf('<') < 0 && s.IndexOf('>') < 0 && s.Any(Char.IsLetterOrDigit);
        }

        string PersonalName(Worker w)
        {
            foreach (string field in NameMembers) {
                string raw = Safe(w.Zombie, field) as string;
                if (String.IsNullOrWhiteSpace(raw) || raw.Length > 200 || raw.Any(Char.IsControl)) continue;
                raw = raw.Trim();
                if (raw.StartsWith("zombie_name_", StringComparison.OrdinalIgnoreCase))
                    return LocalizedLabel(raw);
                Guid id;
                if (!CleanLabel(raw) || Guid.TryParse(raw, out id) ||
                    String.Equals(raw, w.Id, StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(raw, w.Role, StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(raw, "zombie", StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(raw, "zombiak", StringComparison.OrdinalIgnoreCase)) continue;
                return raw;
            }
            return "";
        }

        void ReadWorkerLabels(Worker w, string currentZone)
        {
            w.Name = PersonalName(w);
            string zone = Text(Safe(Safe(w.StationObject, "WorldZoneData"), "id"));
            if (zone.Length == 0) zone = currentZone;
            w.Area = zone.Length == 0 ? "Nieznana strefa" : Friendly(zone);
            if (zone.Length > 0 && !PlaceNames.ContainsKey(zone)) {
                string local = LocalizedLabel("wz_" + zone);
                if (local.Length > 0) w.Area = local;
            }
            w.Workplace = w.Station.Length == 0 ? "Bez stanowiska" : Friendly(w.Station);
            if (w.Station.Length == 0 || PlaceNames.ContainsKey(w.Station)) return;
            // A building's translation key can differ from its WGO id.
            try {
                var buildings = Safe(nameBalance, "buildableWgos") as IDictionary;
                if (buildings == null || !buildings.Contains(w.Station)) return;
                string local = LocalizedLabel(Text(Safe(buildings[w.Station], "id")));
                if (local.Length > 0) w.Workplace = local;
            } catch (Exception ex) { Warn("roster station", ex); }
        }

        static string SearchText(string value)
        {
            return value.ToLowerInvariant().Replace('ą','a').Replace('ć','c').Replace('ę','e')
                .Replace('ł','l').Replace('ń','n').Replace('ó','o').Replace('ś','s').Replace('ź','z').Replace('ż','z');
        }

        static string RosterName(Worker w) { return String.IsNullOrEmpty(w.Name) ? RoleLabel(w.Role) : w.Name; }
        static string WorkerLabel(Worker w)
        {
            return RosterName(w) + w.Number + (String.IsNullOrEmpty(w.Name) ? "" : "  •  " + RoleLabel(w.Role));
        }
        static string WorkplaceLabel(Worker w) { return w.Area + "  •  " + w.Workplace; }
        static string EngineerLabel(Worker w) { return WorkerLabel(w) + "  |  " + WorkplaceLabel(w); }

        // Number equal names over the complete registry, before filtering or
        // pinning a selection. The number never participates in saved identity.
        static void IndexRoster(List<Worker> rows)
        {
            foreach (var group in rows.GroupBy(RosterName, StringComparer.OrdinalIgnoreCase)) {
                if (group.Count() < 2) continue;
                int n = 0;
                foreach (Worker w in group.OrderBy(row => row.Id, StringComparer.Ordinal))
                    w.Number = " #" + (++n);
            }
            foreach (Worker w in rows)
                w.Search = SearchText(EngineerLabel(w) + " " + w.Zone + " " + w.Station + " " +
                                      w.Role + " " + StateLabel(w.Status) + " " + w.Id);
        }

        List<Worker> Candidates()
        {
            string[] words = SearchText(engineerQuery ?? "").Split(new[] {' '}, StringSplitOptions.RemoveEmptyEntries);
            var cmp = StringComparer.CurrentCultureIgnoreCase;
            return workers.Where(w => (!idleFilter || w.Status == State.Idle || w.Status == State.Unassigned)
                                      && words.All(word => w.Search.Contains(word)))
                .OrderBy(w => w.Id == engineerId ? 0 : 1)
                .ThenBy(w => rosterSort == RosterSort.Area ? w.Area :
                             rosterSort == RosterSort.Role ? RoleLabel(w.Role) : RosterName(w), cmp)
                .ThenBy(RosterName, cmp).ThenBy(w => w.Id, StringComparer.Ordinal).ToList();
        }

        void DrawEngineer()
        {
            GUILayout.BeginVertical(cardStyle);
            GUILayout.BeginHorizontal();
            Header("Wyznacz inżyniera");
            if (engineerId.Length > 0 && Btn("Odwołaj inżyniera", GUILayout.Width(192))) SetEngineer("");
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            bool notify = GUILayout.Toggle(notifications.Value, "Powiadomienia w grze", toggleStyle);
            if (notify != notifications.Value) { notifications.Value = notify; if (!notify) ClearAlerts(); else next = 0f; }
            bool supply = GUILayout.Toggle(deliveries.Value, "Dostawy składników", toggleStyle);
            if (supply != deliveries.Value) { deliveries.Value = supply; next = 0f; }
            bool carry = GUILayout.Toggle(porterDeliveries.Value, "Tragarze między strefami", toggleStyle);
            if (carry != porterDeliveries.Value) { porterDeliveries.Value = carry; next = 0f; }
            GUILayout.EndHorizontal();
            Hint("Dostawcy pracują lokalnie. Tragarze mogą przynieść składniki z innych stref tej samej mapy. Wyłączenie dostaw zatrzymuje nowe kursy.");

            bool limitStone = GUILayout.Toggle(stoneStockEnabled.Value, "Kamień: maks. 50% składu docelowego", toggleStyle);
            if (limitStone != stoneStockEnabled.Value) stoneStockEnabled.Value = limitStone;
            if (stoneStock == null || !stoneStock.Ready) Hint("Limit kamienia niedostępny — sprawdź LogOutput.log.");
            else if (limitStone) Hint("Tragarze nie biorą nadmiaru kamienia; istniejący ładunek rozładowują normalnie.");

            string query = engineerQuery;
            bool idle = idleFilter;
            RosterSort order = rosterSort;
            GUILayout.BeginHorizontal();
            GUILayout.Label("Szukaj", bodyStyle, GUILayout.Width(65));
            engineerQuery = GUILayout.TextField(engineerQuery ?? "", inputStyle, GUILayout.ExpandWidth(true));
            if (Btn("Wyczyść", GUILayout.Width(100))) { engineerQuery = ""; idleFilter = false; }
            idleFilter = GUILayout.Toggle(idleFilter, "Bez operacji / wolni", toggleStyle, GUILayout.Width(180));
            showWorkerIds = GUILayout.Toggle(showWorkerIds, "Pokaż ID", toggleStyle, GUILayout.Width(108));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label("Sortuj", bodyStyle, GUILayout.Width(65));
            if (SortButton("Imię", RosterSort.Name)) rosterSort = RosterSort.Name;
            if (SortButton("Strefa", RosterSort.Area)) rosterSort = RosterSort.Area;
            if (SortButton("Zawód", RosterSort.Role)) rosterSort = RosterSort.Role;
            if (query != engineerQuery || idle != idleFilter || order != rosterSort) scroll = Vector2.zero;
            List<Worker> eligible = Candidates();
            GUILayout.Label("Widoczni  " + eligible.Count + " / " + workers.Count, bodyStyle, GUILayout.Width(180));
            Hint("Szukaj po imieniu, zawodzie, strefie lub stanowisku.");
            GUILayout.EndHorizontal();
            if (selectionNotice.Length > 0) GUILayout.Label(selectionNotice, greenStyle);
            GUILayout.EndVertical();

            // Keep the search and sorting controls visible even with a long roster.
            string chosen = null;
            scroll = GUILayout.BeginScrollView(scroll, GUILayout.ExpandHeight(true));
            if (eligible.Count == 0) Body(workers.Count == 0 ? "Brak zombiaków w rejestrze." : "Brak wyników. Zmień filtr lub kliknij Wyczyść.");
            foreach (Worker w in eligible) {
                bool current = w.Id == engineerId;
                GUILayout.BeginHorizontal(rowStyle);
                GUILayout.BeginVertical(GUILayout.ExpandWidth(true));
                GUILayout.Label(WorkerLabel(w), current ? sectionStyle : boldStyle);
                GUILayout.Label(WorkplaceLabel(w), bodyStyle);
                if (showWorkerIds) Hint("ID " + w.Id + "  |  " + w.Zone + "  |  " + w.Station);
                GUILayout.EndVertical();
                GUILayout.Label(StateLabel(w.Status), StatusStyle(w.Status), GUILayout.Width(185));
                bool prev = GUI.enabled;
                GUI.enabled = prev && !current;
                if (GUILayout.Button(current ? "INŻYNIER" : "Wyznacz", current ? selectedStyle : buttonStyle,
                                     GUILayout.Width(130), GUILayout.Height(40)) && !current) chosen = w.Id;
                GUI.enabled = prev;
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();
            if (chosen != null) { SetEngineer(chosen); scroll = Vector2.zero; }
        }

        bool SortButton(string label, RosterSort value)
        {
            return GUILayout.Button(label, rosterSort == value ? selectedStyle : buttonStyle,
                                    GUILayout.Width(100), GUILayout.Height(32));
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using BepInEx.Configuration;

namespace LazyBearTechnology
{
    // Match the overload used by UIZombieWorkerWindow.RedrawName.
    public static class LLBase
    {
        public static string L(string key, int index) { throw new Exception("Wrong overload"); }
        public static string L(string key)
        {
            switch (key) {
                case "zombie_name_5": return "Łucja";
                case "zombie_name_6": return "Bruno";
                case "wz_farm": return "Gospodarstwo";
                case "bench_p": return "Stół roboczy";
                default: return "[" + key + "]";
            }
        }
    }
}

namespace GK2.ZombieEngineer
{
    public sealed partial class Plugin
    {
        static void RunRosterTests()
        {
            var f = new Fixture();
            var p = f.p;
            var saved = p.savedEngineer = new ConfigEntry<string> { Value = p.engineerId };
            f.crafter.Name = "zombie_name_6";
            f.courier.Name = "  Łucja  ";
            f.second.Name = "zombie_name_5";
            f.second.ZombieName = "Older field";
            f.second.AttachedWgoData.WorldZoneData = new WorldZoneData { id = "home" };
            p.Refresh(p.world);
            var first = p.Candidates().First();
            Check(first.Zombie == f.crafter && first.Name == "Bruno", "pinned selection gets game translation");
            var second = p.workers.Single(w => w.Zombie == f.second);
            var other = p.workers.Single(w => w.Zombie == f.courier);
            Check(second.Name == "Łucja" && other.Name == "Łucja", "native key and custom name");
            Check(second.Number != other.Number && second.Number.Length > 0, "disambiguate duplicates");
            Check(EngineerLabel(second).Contains("Łucja") && EngineerLabel(second).Contains("Dostawca")
                  && WorkplaceLabel(second) == "Dom  •  Mała stacja dostawcy", "prefer assigned station area");
            Check(!EngineerLabel(second).Contains("RuinedTemple") && !EngineerLabel(second).Contains(second.Id), "no technical labels");
            p.engineerQuery = "dostawca   dom mala LUCJA";
            Check(p.Candidates().Single() == second, "accent-insensitive multiword search");
            p.engineerQuery = second.Id.Substring(0, 8);
            Check(p.Candidates().Single() == second, "hidden id prefix searchable");
            p.engineerQuery = "zombie_supplier_station_mini";
            Check(p.Candidates().Single() == second, "search raw station id");
            p.engineerQuery = "  ";
            p.rosterSort = RosterSort.Area;
            Check(p.Candidates().First() == first && p.Candidates()[1] == second, "area sort keeps selected worker first");
            p.idleFilter = true;
            Check(!p.Candidates().Contains(second), "station staff excluded by idle filter");
            p.idleFilter = false;
            p.rosterSort = RosterSort.Role;
            MainGame.ZombieSystemData.zombieOnSceneWgoIds.Reverse();
            p.Refresh(p.world);
            Check(p.Candidates().Single(w => w.Id == second.Id).Number == second.Number, "number independent of selection and sorting");

            var labels = new List<string>();
            GUI.enabled = true;
            GUILayout.OnLabel = labels.Add;
            try {
                p.DrawEngineer();
                Check(labels.Contains(WorkerLabel(second)) && labels.Contains(WorkplaceLabel(second)), "list displays name and assignment");
                Check(!labels.Any(s => s.Contains(second.Id) || s.Contains("RuinedTemple") || s.Contains("zombie_name_")), "ID hidden by default");
                p.showWorkerIds = true;
                labels.Clear();
                p.DrawEngineer();
                Check(labels.Any(s => s.Contains(second.Id) && s.Contains("RuinedTemple")), "optional technical details");
                Check(saved.Value == first.Id && p.engineerId == first.Id, "filters never change saved choice");
                p.engineerQuery = "dom";
                GUILayout.Click = "Wyznacz";
                p.DrawEngineer();
                Check(saved.Value == second.Id && p.engineerId == second.Id, "click saves the correct duplicate's full id");
            } finally { GUILayout.OnLabel = null; GUILayout.Click = null; }

            p.engineerQuery = "";
            f.second.Name = "zombie_name_9999";
            f.courier.Name = f.courier.UniqueId.Id;
            f.crafter.Name = "<b>test</b>";
            f.bench.id = "weaving_loom";
            p.Refresh(p.world);
            Check(p.workers.All(w => w.Name == ""), "reject missing keys, ids and markup");
            Check(p.Candidates()[0].Id == second.Id && EngineerLabel(p.Candidates()[0]).StartsWith("Dostawca"), "role fallback preserves selection");
            Check(p.workers.Single(w => w.Zombie == f.crafter).Workplace == "Krosno", "loom in Polish");
            f.crafter.Name = null;
            f.crafter.ZombieName = "Własne imię";
            f.bench.id = "unknown_bench";
            f.zone.id = "farm";
            GameBalance.Me.buildableWgos[f.bench.id] = new WGODef {id = "bench_p"};
            p.Refresh(p.world);
            first = p.workers.Single(w => w.Zombie == f.crafter);
            Check(first.Name == "Własne imię", "compatible explicit custom name");
            Check(WorkplaceLabel(first) == "Gospodarstwo  •  Stół roboczy", "native area and building keys");
            f.second.Name = "zombie_name_5";
            p.localizeWorker = null;
            p.Refresh(p.world);
            Check(p.Candidates().First().Name == "" && p.workers.Count == 3, "missing translation API retains workers");
            f.second.Name = "Anna";
            f.second.AttachedWgoData = null;
            f.second.ZombieType = "Free";
            p.Refresh(p.world);
            Check(p.Candidates().First().Name == "Anna" && p.Candidates().First().Workplace == "Bez stanowiska", "role update keeps selection without station");
            Check(saved.Value == second.Id && f.second.Name == "Anna", "game name and saved id not overwritten");
            for (int i=0; i<64; i++) f.Register(f.Store("sawmill_wood_crafter", 0), "Crafter").Name = "Jan";
            p.Refresh(p.world);
            Check(p.Candidates().Count == 67 && p.Candidates().Select(WorkerLabel).Distinct().Count() == 67, "full roster with 64 duplicates");
            p.engineerQuery = "obrobka drewna jan";
            Check(p.Candidates().Count == 64, "translated workshop search at scale");
            p.Reset(true);
            Check(!p.showWorkerIds && p.engineerQuery == "" && p.Candidates().Count == 0, "reset list on save change");
        }
    }
}

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BepInEx.Configuration;
using UnityEngine;

namespace GK2.ZombieEngineer
{
    public sealed partial class Plugin
    {
        const string LeafId="leaf";
        const string LeafSection="LeafRecycling";
        const int MaxLeafBatches=27;
        const int LeafTab=4;

        sealed class LeafRecipe
        {
            public readonly string Name,Key;
            public readonly int Cost,Yield;
            public string Id;
            public ConfigEntry<bool> Enabled;
            public ConfigEntry<int> Weight,Cap;
            public bool DraftEnabled;
            public string DraftWeight,DraftCap;
            public string Note="";
            public long Made,Stock;
            public int? F6Cap;
            public LeafRecipe(string name,string key,string id,int cost,int yieldCount)
            {
                Name=name; Key=key; Id=id; Cost=cost; Yield=yieldCount;
            }
        }
        readonly LeafRecipe[] leafRecipes={
            new LeafRecipe("Węgiel","Coal","coal",50,10),
            new LeafRecipe("Torf","Peat","fertilizer:peat",100,20),
            new LeafRecipe("Czysty papier","Paper","clean_paper",50,5)
        };
        ConfigEntry<bool> recycleLeaves, useF6Leaves;
        ConfigEntry<int> keepLeaves;
        object stockAdapter;
        bool stockReadFailed;
        bool draftRecycling,draftF6,leafBusy,leafFault;
        string draftKeep,leafMessage="",leafStatus="Oczekiwanie na odczyt skrzyń.";
        long leafStock,leafUsed;
        int? liveLeafCap;
        int leafCursor;
        float nextLeafPass;
        bool LeavesEnabled { get { return recycleLeaves!=null && recycleLeaves.Value; } }

        void BindLeaves()
        {
            recycleLeaves=Config.Bind(LeafSection,"RecycleLeaves",false,"Recycle surplus leaves while an engineer is assigned.");
            useF6Leaves=Config.Bind(LeafSection,"UseF6LeafLimit",false,"Use the active F6 leaf cap as the reserve. Missing or zero pauses recycling.");
            keepLeaves=Config.Bind(LeafSection,"KeepLeaves",500,"Minimum leaf stock to keep in shared chests. Zero allows all full batches.");
            foreach(LeafRecipe r in leafRecipes) {
                r.Enabled=Config.Bind(LeafSection,r.Key+"Enabled",true,"Enable this product.");
                r.Weight=Config.Bind(LeafSection,r.Key+"Batches",1,"Batches per round, from 1 to 9.");
                r.Cap=Config.Bind(LeafSection,r.Key+"Limit",-1,"End stock cap. -1 = no extra cap, 0 = stop. Active F6 caps still apply.");
            }
            LoadLeafDraft();
        }
        void ResetLeaves()
        {
            stockAdapter=null; liveLeafCap=null; leafCursor=0; nextLeafPass=0;
            leafUsed=leafStock=0; leafFault=false;
            leafStatus="Oczekiwanie na odczyt skrzyń."; leafMessage="";
            foreach(LeafRecipe r in leafRecipes) { r.Stock=r.Made=0; r.Note=""; r.F6Cap=null; }
            if(recycleLeaves!=null) LoadLeafDraft();
        }
        void LoadLeafDraft()
        {
            draftKeep=keepLeaves.Value.ToString(CultureInfo.InvariantCulture);
            draftRecycling=recycleLeaves.Value; draftF6=useF6Leaves.Value;
            foreach(LeafRecipe r in leafRecipes) {
                r.DraftEnabled=r.Enabled.Value;
                r.DraftWeight=r.Weight.Value.ToString(CultureInfo.InvariantCulture);
                r.DraftCap=r.Cap.Value==-1 ? "" : r.Cap.Value.ToString(CultureInfo.InvariantCulture);
            }
        }
        static bool Natural(string value,out int number)
        {
            return Int32.TryParse(value.Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out number);
        }
        bool ApplyLeafDraft()
        {
            int reserve;
            if(!Natural(draftKeep,out reserve)) { leafMessage="Wpisz liczbę liści od 0 do 2147483647."; return false; }
            int[] weights=new int[leafRecipes.Length], caps=new int[leafRecipes.Length];
            for(int i=0;i<leafRecipes.Length;i++) {
                LeafRecipe r=leafRecipes[i];
                if(!Natural(r.DraftWeight,out weights[i]) || weights[i]<1 || weights[i]>9) {
                    leafMessage=r.Name+" — liczba partii musi wynosić od 1 do 9."; return false;
                }
                caps[i]=-1;
                if(r.DraftCap.Trim().Length>0 && !Natural(r.DraftCap,out caps[i])) {
                    leafMessage=r.Name+" — wpisz limit od 0 do 2147483647 albo pozostaw puste pole."; return false;
                }
            }
            bool autoSave=Config.SaveOnConfigSet;
            try {
                // Commit all validated values together in a single config write.
                Config.SaveOnConfigSet=false;
                recycleLeaves.Value=false;
                keepLeaves.Value=reserve; useF6Leaves.Value=draftF6;
                for(int i=0;i<leafRecipes.Length;i++) {
                    LeafRecipe r=leafRecipes[i];
                    r.Enabled.Value=r.DraftEnabled; r.Weight.Value=weights[i]; r.Cap.Value=caps[i];
                }
                recycleLeaves.Value=draftRecycling; Config.Save();
                leafFault=false; leafCursor=0; next=0; nextLeafPass=0;
                leafMessage="Ustawienia zapisane."; LoadLeafDraft();
                return true;
            } catch(Exception ex) {
                leafFault=true; leafMessage="Błąd zapisu. Przetwarzanie wstrzymane."; Warn("leaf config",ex); return false;
            } finally { Config.SaveOnConfigSet=autoSave; }
        }

        // F6's report may be stale. Use its own current-world stock scan once,
        // then account for each successful batch against exact and group caps.
        sealed class LeafBudget
        {
            public int Limit;
            public long Remaining;
        }
        List<LeafBudget>[] LeafBudgets(bool canRun)
        {
            var result=leafRecipes.Select(r=>new List<LeafBudget>()).ToArray();
            liveLeafCap=null;
            foreach(LeafRecipe r in leafRecipes) r.F6Cap=null;
            if(stockReadFailed) throw new InvalidOperationException("F6 read failed");
            object f6=stockAdapter;
            if(f6==null || Flag(Read(f6,"Active"))==false) return result;
            var caps=Read(f6,"Limits") as IDictionary;
            if(caps==null || Flag(Read(f6,"Active"))!=true) throw new InvalidOperationException("F6 limits unavailable");
            if(caps.Contains(LeafId)) liveLeafCap=(int)caps[LeafId];
            foreach(LeafRecipe r in leafRecipes) if(caps.Contains(r.Id)) r.F6Cap=(int)caps[r.Id];
            int reserve=useF6Leaves.Value ? liveLeafCap ?? -1 : keepLeaves.Value;
            if(!canRun || (useF6Leaves.Value && reserve<=0) || leafStock-reserve<50) return result;
            if(!leafRecipes.Any(r=>caps.Contains(r.Id)) && !caps.Keys.Cast<string>().Any(k=>k.StartsWith("group:",StringComparison.Ordinal)))
                return result;
            var type=f6.GetType();
            if(!(bool)Method(type,"Scan",typeof(bool),typeof(bool)).Invoke(f6,new object[]{true})
                || !ReferenceEquals(Read(f6,"scannedWorld"),world)) throw new InvalidOperationException("F6 scan unavailable");
            var measured=Method(type,"IsMeasured",typeof(bool),typeof(string));
            var amount=Method(type,"Amount",typeof(long),typeof(string));
            var group=Method(type,"GroupKey",typeof(string),typeof(string));
            var budgets=new Dictionary<string,LeafBudget>();
            for(int i=0;i<leafRecipes.Length;i++) {
                LeafRecipe r=leafRecipes[i];
                foreach(string key in new[]{r.Id,(string)group.Invoke(f6,new object[]{r.Id})}) {
                    if(key==null || !caps.Contains(key)) continue;
                    LeafBudget b;
                    if(!budgets.TryGetValue(key,out b)) {
                        if(!(bool)measured.Invoke(f6,new object[]{key})) throw new InvalidOperationException("Missing F6 measurement "+key);
                        int limit=(int)caps[key];
                        budgets[key]=b=new LeafBudget {Limit=limit,Remaining=(long)limit-(long)amount.Invoke(f6,new object[]{key})};
                    }
                    result[i].Add(b);
                    r.F6Cap=Math.Min(r.F6Cap ?? Int32.MaxValue,b.Limit);
                }
            }
            return result;
        }

        sealed class LeafChest
        {
            public object Wgo,Zone,Inventory;
            public int Available;
        }
        // Only top-level stacks in ordinary shared chests can be debited.
        int DirectStock(object inventory,string id)
        {
            return (int)countItem.Invoke(Read(inventory,"Data"),new object[]{id,null,true});
        }
        long LeafCommitments(object zone)
        {
            IEnumerable orders=Read(zone,"Orders") as IEnumerable;
            if(orders==null) return Int32.MaxValue;
            long total=0;
            foreach(object order in orders)
                if(deliveryType.IsInstanceOfType(order)) total+=Count(Read(order,"Item"),LeafId);
            foreach(Worker w in workers.Where(w=>w.NotStarted==true && ReferenceEquals(ZoneOf(w.StationObject),zone)))
                foreach(Ingredient i in w.Ingredients.Where(i=>!i.FromStation && i.Id==LeafId))
                    total+=i.Required ?? Int32.MaxValue;
            return total;
        }
        List<LeafChest> LeafChests(object leaves)
        {
            var result=new List<LeafChest>();
            var seen=new HashSet<object>(new RefComparer());
            var commitments=new Dictionary<object,long>(new RefComparer());
            leafStock=0;
            foreach(LeafRecipe r in leafRecipes) { r.Stock=0; r.Note=""; }
            foreach(object chest in Chests()) {
                object zone=ZoneOf(chest), root=Data(chest);
                if(root==null || !Active(zone) || !Usable(chest,zone) || !IsChest(chest)
                    || !IsShared(zone,chest) || !seen.Add(root)) continue;
                object inv=Read(chest,"Inventory");
                var bin=new LeafChest { Wgo=chest, Zone=zone, Inventory=inv };
                result.Add(bin);
                foreach(LeafRecipe r in leafRecipes) r.Stock+=DirectStock(inv,r.Id);
                int have=DirectStock(inv,LeafId);
                if(have<=0 || !Accepts(chest,leaves)) continue;
                leafStock+=have;
                long keep;
                if(!commitments.TryGetValue(zone,out keep)) keep=LeafCommitments(zone);
                commitments[zone]=Math.Max(0L,keep-have);
                bin.Available=(int)Math.Max(0L,have-keep);
            }
            return result;
        }
        LeafChest Destination(List<LeafChest> stores,LeafRecipe recipe,object def)
        {
            // Prefer a partial stack, then a leaf chest, then another shared
            // chest in the same source area. Never use a player or station bag.
            var zones=new HashSet<object>(stores.Where(c=>c.Available>0).Select(c=>c.Zone),new RefComparer());
            return stores.Where(c=>zones.Contains(c.Zone) && Accepts(c.Wgo,def))
                .OrderByDescending(c=>DirectStock(c.Inventory,recipe.Id)>0)
                .ThenByDescending(c=>c.Available>0)
                .FirstOrDefault(c=>(int)capacity.Invoke(Data(c.Wgo),new object[]{def,recipe.Yield,true,null,true})>=recipe.Yield);
        }

        // A batch is all or nothing. Track actual deltas, including a callback
        // throwing after an inventory already changed. Roll back output first.
        sealed class LeafDebit
        {
            public LeafChest Chest;
            public int Before,Take;
            public IList Stacks;
        }
        void RestoreLeaves(LeafDebit d)
        {
            // Restore the actual stacks first. A native notification may throw
            // after removal but before the API can return the removed stacks.
            int missing=d.Before-DirectStock(d.Chest.Inventory,LeafId);
            if(missing>d.Take) throw new InvalidOperationException("Unexpected change to leaf inventory");
            if(d.Stacks!=null) foreach(object stack in d.Stacks) {
                int n=Count(stack,LeafId);
                if(n<=0 || n>missing) continue;
                addCargo.Invoke(d.Chest.Inventory,new object[]{stack,null,true});
                missing=d.Before-DirectStock(d.Chest.Inventory,LeafId);
            }
            while(missing>0) {
                int n=Math.Min(missing,(int)Read(itemDefs[LeafId],"stackCount"));
                if(n<=0) throw new InvalidOperationException("Bad leaf stack size");
                object stack=newItem.Invoke(new object[]{LeafId,n});
                addCargo.Invoke(d.Chest.Inventory,new object[]{stack,null,true});
                int left=d.Before-DirectStock(d.Chest.Inventory,LeafId);
                if(left>=missing) throw new InvalidOperationException("Cannot restore leaf stack");
                missing=left;
            }
        }
        bool MakeLeafBatch(LeafRecipe recipe,List<LeafChest> bins,LeafChest destination)
        {
            var plan=new List<LeafDebit>();
            int left=recipe.Cost;
            foreach(LeafChest bin in bins.Where(b=>b.Available>0).OrderByDescending(b=>ReferenceEquals(b.Zone,destination.Zone))) {
                int n=Math.Min(left,bin.Available),before=DirectStock(bin.Inventory,LeafId);
                if(before<n || !ReferenceEquals(Read(bin.Wgo,"Inventory"),bin.Inventory)) return false;
                plan.Add(new LeafDebit {Chest=bin,Before=before,Take=n});
                left-=n;
                if(left==0) break;
            }
            if(left!=0) return false;
            object output=newItem.Invoke(new object[]{recipe.Id,recipe.Yield});
            object target=destination.Inventory;
            if(!ReferenceEquals(target,Read(destination.Wgo,"Inventory")) || Count(output,recipe.Id)!=recipe.Yield) return false;
            int old=DirectStock(target,recipe.Id),started=0;
            bool complete=false;
            try {
                foreach(LeafDebit debit in plan) {
                    started++;
                    debit.Stacks=(IList)removeItems.Invoke(debit.Chest.Inventory,new object[]{LeafId,debit.Take,null,null,true});
                    if(debit.Before-DirectStock(debit.Chest.Inventory,LeafId)!=debit.Take) return false;
                }
                addCargo.Invoke(target,new object[]{output,null,true});
                if(DirectStock(target,recipe.Id)-old!=recipe.Yield) return false;
                complete=true;
            } finally {
                if(!complete) {
                    int added=DirectStock(target,recipe.Id)-old;
                    if(added>recipe.Yield) throw new InvalidOperationException("Unexpected change to output inventory");
                    if(added>0) {
                        removeItems.Invoke(target,new object[]{recipe.Id,added,null,null,true});
                        if(DirectStock(target,recipe.Id)!=old) throw new InvalidOperationException("Leaf output rollback failed");
                    }
                    for(int j=started-1;j>=0;j--) RestoreLeaves(plan[j]);
                }
            }
            foreach(LeafDebit debit in plan) debit.Chest.Available-=debit.Take;
            recipe.Stock+=recipe.Yield; recipe.Made+=recipe.Yield;
            leafUsed+=recipe.Cost; leafStock-=recipe.Cost;
            return true;
        }

        void RefreshLeaves()
        {
            if(leafBusy || recycleLeaves==null || (!LeavesEnabled && !(open && tab==LeafTab))) return;
            if(leafFault || !InSession()) return;
            leafBusy=true;
            try {
                if(!ReferenceEquals(dispatcher,this) || removeItems==null || !itemDefs.ContainsKey(LeafId)) {
                    leafStatus="Brak dostępu do skrzyń lub definicji liścia. Sprawdź LogOutput.log."; return;
                }
                leafRecipes[1].Id=itemDefs.ContainsKey("fertilizer:peat") ? "fertilizer:peat" :
                    itemDefs.ContainsKey("fertilizer_peat") ? "fertilizer_peat" : "fertilizer:peat";
                var bins=LeafChests(itemDefs[LeafId]);
                bool assigned=modEnabled.Value && engineerId.Length>0 && workers.Any(w=>w.Id==engineerId);
                bool paused=Flag(Read(mainType,"IsGamePaused"))!=false;
                bool due=Time.realtimeSinceStartup>=nextLeafPass;
                List<LeafBudget>[] budgets;
                try { budgets=LeafBudgets(LeavesEnabled && assigned && !paused && due); }
                catch(Exception ex) {
                    Warn("leaf F6",ex); leafStatus="Oczekiwanie na wiarygodny odczyt limitów F6."; return;
                }
                if(!LeavesEnabled) { leafStatus="Wyłączone. Zaznacz automatyczne przetwarzanie i zapisz ustawienia."; return; }
                if(!assigned) {
                    leafStatus="Wyznacz inżyniera w zakładce Wybór inżyniera."; return;
                }
                if(paused) { leafStatus="Gra wstrzymana."; return; }
                int reserve=useF6Leaves.Value ? liveLeafCap ?? -1 : keepLeaves.Value;
                if(useF6Leaves.Value && reserve<=0) { leafStatus="Ustaw dodatni limit liści w F6 lub wybierz własny zapas."; return; }
                if(reserve<0 || leafRecipes.Any(r=>r.Weight.Value<1 || r.Weight.Value>9 || r.Cap.Value< -1)) {
                    leafStatus="Popraw ustawienia i zapisz je w F9."; return;
                }
                // Interleave weighted batches. A capped product relinquishes
                // its turn. Continue from the same cursor on the next refresh.
                var turns=new List<int>();
                for(int round=0;round<9;round++)
                    for(int i=0;i<leafRecipes.Length;i++)
                        if(leafRecipes[i].Enabled.Value && leafRecipes[i].Weight.Value>round) turns.Add(i);
                if(turns.Count==0) { leafStatus="Zaznacz przynajmniej jeden produkt."; return; }
                long available=Math.Min(Math.Max(0L,leafStock-reserve),bins.Sum(b=>(long)b.Available));
                var blocked=new bool[leafRecipes.Length];
                for(int i=0;i<leafRecipes.Length;i++) {
                    var r=leafRecipes[i];
                    if(!r.Enabled.Value) r.Note="Wyłączono";
                    else if(!itemDefs.ContainsKey(r.Id)) r.Note="Brak definicji";
                    else if((int)Read(itemDefs[r.Id],"stackCount")<r.Yield) r.Note="Za mały stos";
                    blocked[i]=r.Note.Length>0;
                }
                if(!due) { leafStatus="Oczekiwanie na kolejny cykl."; return; }
                nextLeafPass=Time.realtimeSinceStartup+RefreshSeconds;
                long before=leafUsed;
                int skipped=0,done=0;
                while(done<MaxLeafBatches && skipped<turns.Count) {
                    int i=turns[leafCursor%turns.Count];
                    leafCursor=(leafCursor+1)%turns.Count;
                    skipped++;
                    LeafRecipe r=leafRecipes[i];
                    if(blocked[i]) continue;
                    if(r.Cap.Value>=0 && r.Stock+r.Yield>r.Cap.Value) r.Note="Limit F9";
                    else if(budgets[i].Any(b=>b.Remaining<r.Yield)) r.Note="Limit F6";
                    else if(available<r.Cost) r.Note="Za mało liści";
                    if(r.Note.Length>0) { blocked[i]=true; continue; }
                    var target=Destination(bins,r,itemDefs[r.Id]);
                    if(target==null) { blocked[i]=true; r.Note="Brak miejsca"; continue; }
                    if(!MakeLeafBatch(r,bins,target)) { blocked[i]=true; r.Note="Cofnięto partię"; continue; }
                    foreach(LeafBudget b in budgets[i]) b.Remaining-=r.Yield;
                    available-=r.Cost; done++; skipped=0;
                }
                if(done>0) {
                    leafStatus="Zużyto "+(leafUsed-before)+" liści. Liczba partii w tym cyklu — "+done+".";
                    Logger.LogInfo("ZombieEngineer leaves used="+(leafUsed-before)+" remaining="+leafStock+" reserve="+reserve);
                } else if(available<50) leafStatus=leafStock<=reserve ? "Zapas chroniony. Czekam na nadwyżkę." :
                    "Za mało wolnych liści na partię po uwzględnieniu zapasu i rezerwacji.";
                else leafStatus="Brak dostępnej partii. Sprawdź limity, ilość liści i miejsce w skrzyniach.";
            } catch(Exception ex) {
                leafFault=true; leafStatus="Przetwarzanie wstrzymane po błędzie. Sprawdź LogOutput.log i zapasy przed wznowieniem.";
                Warn("leaf recycling",ex);
            } finally { leafBusy=false; }
        }

        static string CapText(int? n) { return !n.HasValue?"—":n.Value==0?"STOP":n.Value.ToString(); }
        void DrawLeaves()
        {
            DrawCrystals();
            GUILayout.BeginVertical(cardStyle);
            GUILayout.BeginHorizontal();
            Header("Automatyczne przetwarzanie nadwyżek");
            GUILayout.Label(leafFault?"WSTRZYMANE":LeavesEnabled?"WŁĄCZONE":"WYŁĄCZONE",leafFault?redStyle:LeavesEnabled?greenStyle:mutedStyle,GUILayout.Width(140));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            draftRecycling=GUILayout.Toggle(draftRecycling,"Przetwarzaj liście w tle",toggleStyle,GUILayout.Width(250));
            GUILayout.Label("Zostaw liści",boldStyle,GUILayout.Width(112));
            bool wasEnabled=GUI.enabled;
            GUI.enabled=wasEnabled && !draftF6;
            draftKeep=GUILayout.TextField(draftKeep,inputStyle,GUILayout.Width(130));
            GUI.enabled=wasEnabled;
            draftF6=GUILayout.Toggle(draftF6,"Użyj limitu liści z F6 ("+CapText(liveLeafCap)+")",toggleStyle,GUILayout.ExpandWidth(true));
            GUILayout.EndHorizontal();
            Hint("Zapas dotyczy wspólnych skrzyń łącznie. Własne 0 pozwala zużyć wszystkie pełne partie. W trybie F6 brak limitu lub STOP wstrzymuje pracę.");
            GUILayout.BeginHorizontal();
            if(Btn("Zapisz ustawienia",GUILayout.Width(200))) ApplyLeafDraft();
            if(Btn("Cofnij zmiany",GUILayout.Width(170))) { LoadLeafDraft(); leafMessage="Wczytano zapisane ustawienia."; }
            if(Btn("Wyłącz teraz",GUILayout.Width(155))) {
                try {
                    recycleLeaves.Value=false; Config.Save(); LoadLeafDraft();
                    leafMessage="Wyłączono przetwarzanie."; next=0;
                } catch(Exception ex) { leafFault=true; leafMessage="Błąd zapisu. Sprawdź log."; Warn("disable leaves",ex); }
            }
            GUILayout.Label(leafMessage,mutedStyle,GUILayout.ExpandWidth(true));
            GUILayout.EndHorizontal(); GUILayout.EndVertical();

            GUILayout.BeginVertical(cardStyle); Header("Produkty i limity");
            Hint("Partie od 1 do 9 określają proporcje. Puste pole limitu F9 znosi własny limit, 0 zatrzymuje produkt. Obowiązuje niższy z limitów F9 i F6.");
            GUILayout.BeginHorizontal();
            string[] headings={"Produkt","Liście → wynik","Partie","Limit F9","Limit F6","W skrzyniach","Wytworzono","Stan"};
            int[] widths={161,141,65,112,95,115,117,166};
            for(int i=0;i<headings.Length;i++) GUILayout.Label(headings[i],mutedStyle,GUILayout.Width(widths[i]));
            GUILayout.EndHorizontal();
            foreach(LeafRecipe r in leafRecipes) {
                GUILayout.BeginHorizontal();
                r.DraftEnabled=GUILayout.Toggle(r.DraftEnabled,r.Name,toggleStyle,GUILayout.Width(widths[0]));
                GUILayout.Label(r.Cost+" → "+r.Yield,bodyStyle,GUILayout.Width(widths[1]));
                r.DraftWeight=GUILayout.TextField(r.DraftWeight,inputStyle,GUILayout.Width(widths[2]));
                r.DraftCap=GUILayout.TextField(r.DraftCap,inputStyle,GUILayout.Width(widths[3]));
                GUILayout.Label(CapText(r.F6Cap),bodyStyle,GUILayout.Width(widths[4]));
                GUILayout.Label(r.Stock.ToString(),bodyStyle,GUILayout.Width(widths[5]));
                GUILayout.Label(r.Made.ToString(),greenStyle,GUILayout.Width(widths[6]));
                GUILayout.Label(r.Note.Length==0?"—":r.Note,amberStyle,GUILayout.Width(widths[7]));
                GUILayout.EndHorizontal();
            }
            GUILayout.EndVertical();
            GUILayout.BeginVertical(cardStyle); Header("Raport od wczytania gry");
            GUILayout.Label("Liście w skrzyniach  "+leafStock+"     •     Chroniony zapas  "+
                (useF6Leaves.Value?CapText(liveLeafCap):keepLeaves.Value.ToString())+"     •     Przetworzono  "+leafUsed+" liści",boldStyle);
            GUILayout.Label(leafStatus,leafFault?redStyle:LeavesEnabled?blueStyle:mutedStyle);
            Hint("Produkty trafiają do wspólnych skrzyń w strefach z liśćmi. Zmiany w polach obowiązują po zapisaniu.");
            GUILayout.EndVertical();
        }
    }
}

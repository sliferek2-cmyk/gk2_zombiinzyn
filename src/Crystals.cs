using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Configuration;
using UnityEngine;

namespace GK2.ZombieEngineer
{
    public sealed partial class Plugin
    {
        ConfigEntry<bool> collectCrystals;
        ConfigEntry<string> crystalItemOverride;
        readonly CrystalSchedule crystalSchedule=new CrystalSchedule();
        readonly HashSet<string> crystalAttempted=new HashSet<string>(StringComparer.Ordinal);
        int crystalDay=-1, crystalTotal;
        float nextCrystalClock;
        string crystalStatus="Wyłączone.", crystalDiagnostic="";
        bool crystalFault;

        /// <summary>Bind the opt-in task; the override is useful if a translated item name changes.</summary>
        void BindCrystals()
        {
            collectCrystals=Config.Bind("Engineer","CollectBlueCrystals",false,"Collect only the existing blue crystal stack in the swamp on Envy day into shared chests; respects F6.");
            crystalItemOverride=Config.Bind("Engineer","BlueCrystalItemId","","Exact native blue crystal item ID override; blank resolves the exact localized item name.");
        }
        bool CrystalsEnabled { get { return collectCrystals!=null && collectCrystals.Value; } }

        /// <summary>Forget references and daily bookkeeping on world replacement.</summary>
        void ResetCrystals()
        {
            crystalSchedule.Reset(); crystalAttempted.Clear(); crystalDay=-1; crystalTotal=0; nextCrystalClock=0f;
            crystalDiagnostic=""; crystalFault=false; crystalStatus="Oczekiwanie na dzień Zazdrości.";
        }

        /// <summary>Resolve the exact item, failing closed on ambiguity (never synthesize an ID).</summary>
        string CrystalItemId()
        {
            string configured=crystalItemOverride.Value.Trim();
            if(configured.Length>0) return itemDefs.ContainsKey(configured)?configured:"";
            var ids=itemDefs.Keys.Where(k=>CrystalPolicy.IsCrystal(k,ItemName(k))).Take(2).ToArray();
            return ids.Length==1?ids[0]:"";
        }

        /// <summary>Use the actual balance constant, just as the game's day-selector Flow node does.</summary>
        bool CrystalDay(out int actual,out int number,out int envy)
        {
            actual=number=envy=-1;
            object data=Read(Read(Read(mainType,"Instance"),"GameSave"),"environmentData");
            if(data==null) return false;
            Type c=mainType.Assembly.GetType("ConstDef",false);
            if(c==null) return false;
            MethodInfo get=c.GetMethod("Get",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static,null,new[]{typeof(string)},null);
            if(get==null) return false;
            object value=Read(get.Invoke(null,new object[]{"day_envy"}),"IntValue");
            object a=Read(data,"Day"), n=Read(data,"CurrentDayNumber");
            if(!(value is int)||!(a is int)||!(n is int)) return false;
            actual=(int)a;number=(int)n;envy=(int)value;return envy>=1 && envy<=6;
        }

        /// <summary>Restrict discovery to actual swamp zones instead of enumerating all map objects.</summary>
        bool CrystalSwampZone(object zone)
        {
            if(CrystalPolicy.Swamp(Text(Read(zone,"id")))) return true;
            object def=Read(zone,"Definition");
            if(def==null) return false;
            MethodInfo name=def.GetType().GetMethod("GetHeader",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance,null,Type.EmptyTypes,null);
            return name!=null && CrystalPolicy.Swamp(Text(name.Invoke(def,null)));
        }

        /// <summary>Read the current F6 item AND quality-group cap; missing/unmeasurable active cap prevents collection.</summary>
        long CrystalBudget(string id)
        {
            Type f6Type=AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType("GK2.GlobalStockManager.Plugin",false)).FirstOrDefault(t=>t!=null);
            object f6=f6Type==null?null:Read(f6Type,"Me");
            if(f6Type!=null && f6==null) return 0;
            if(f6==null || Flag(Read(f6,"Active"))==false) return Int64.MaxValue;
            if(Flag(Read(f6,"Active"))!=true) return 0;
            IDictionary caps=Read(f6,"Limits") as IDictionary;
            if(caps==null) return 0;
            Type type=f6.GetType();
            if(!caps.Contains(id) && !caps.Keys.Cast<object>().Any(k=>Text(k).StartsWith("group:",StringComparison.Ordinal))) return Int64.MaxValue;
            // Scan initializes the native stock catalog before looking up group membership.
            if(!(bool)Method(type,"Scan",typeof(bool),typeof(bool)).Invoke(f6,new object[]{false}) || !ReferenceEquals(Read(f6,"scannedWorld"),world)) return 0;
            string group=Text(Method(type,"GroupKey",typeof(string),typeof(string)).Invoke(f6,new object[]{id}));
            var keys=new[]{id,group}.Where(k=>k.Length>0 && caps.Contains(k)).Distinct().ToArray();
            if(keys.Length==0) return Int64.MaxValue;
            long available=Int64.MaxValue;
            foreach(string k in keys) {
                if(!(bool)Method(type,"IsMeasured",typeof(bool),typeof(string)).Invoke(f6,new object[]{k})) return 0;
                long count=(long)Method(type,"Amount",typeof(long),typeof(string)).Invoke(f6,new object[]{k});
                available=Math.Min(available,Math.Max(0L,(long)(int)caps[k]-count));
            }
            return available;
        }

        /// <summary>Choose only a native shared chest with adequate space, preferring the engineer's own zone.</summary>
        object CrystalDestination(string id,int amount,object engineer)
        {
            object def=itemDefs[id], home=ZoneOf(engineer);
            var seen=new HashSet<object>(new RefComparer());
            return Chests().Where(w=>{
                object zone=ZoneOf(w),root=Data(w);
                return root!=null && seen.Add(root) && Active(zone) && Usable(w,zone) && IsChest(w) && IsShared(zone,w) && Accepts(w,def) &&
                    (int)capacity.Invoke(root,new object[]{def,amount,true,null,true})>=amount;
            }).OrderByDescending(w=>ReferenceEquals(ZoneOf(w),home)).ThenByDescending(w=>DirectStock(Read(w,"Inventory"),id)>0).FirstOrDefault();
        }

        /// <summary>Transfer the native item itself: native AddItem mutates source count, as PlayerData.CollectDrop does.</summary>
        int MoveCrystalStack(object item,string id,object target,int limit)
        {
            int count=Count(item,id);
            object inventory=Read(target,"Inventory");
            if(!CrystalPolicy.Fits(count,limit,(int)capacity.Invoke(Data(target),new object[]{itemDefs[id],count,true,null,true}))) return 0;
            int before=DirectStock(inventory,id);
            try { addCargo.Invoke(inventory,new object[]{item,null,true}); }
            finally {
                int sent=count-Count(item,id), received=DirectStock(inventory,id)-before;
                if(sent!=received || sent<0 || sent>count) { crystalFault=true; throw new InvalidOperationException("Niezgodne liczniki stosu i skrzyni: "+sent+" / "+received); }
            }
            return count-Count(item,id);
        }

        /// <summary>Native TakeAll source: transfer the sole real stack and disable interaction only when empty.</summary>
        int CollectCrystalPile(object pile,string id,object engineer)
        {
            if(Text(Read(Read(pile,"Definition"),"interactionType"))!="TakeAll" || Flag(Read(pile,"IsInteractable"))!=true) return 0;
            object inv=Read(pile,"Inventory");
            var stacks=Many(Read(Read(inv,"Data"),"Inventory")).Cast<object>().Where(x=>!Empty(x)).Take(2).ToArray();
            if(stacks.Length!=1) return 0;
            int count=Count(stacks[0],id);
            if(count<=0 || count>CrystalPolicy.Batch) return 0;
            if(!CrystalPolicy.Fits(count,Math.Min(CrystalBudget(id),crystalSchedule.Remaining),count)) { crystalStatus="Limit F6 lub tygodniowy nie pozwala na pełny stos."; return 0; }
            object target=CrystalDestination(id,count,engineer);
            if(target==null) { crystalStatus="Brak miejsca we wspólnej skrzyni."; return 0; }
            int moved=MoveCrystalStack(stacks[0],id,target,count);
            if(moved>0 && Count(stacks[0],id)==0) {
                Method(inv.GetType(),"Clear",typeof(void)).Invoke(inv,null);
                PropertyInfo interact=Find(pile.GetType(),"IsInteractable") as PropertyInfo;
                if(interact==null) throw new MissingMemberException("IsInteractable");
                interact.SetValue(pile,false,null);
            }
            return moved;
        }

        /// <summary>Use the actual fixed, non-grouped four-crystal output definition; no RNG roll or item construction.</summary>
        bool FixedCrystalOutput(object output,object source,string id)
        {
            if(output==null || Many(Read(output,"groupChanceOutputItems")).Cast<object>().Any()) return false;
            var items=Many(Read(output,"chanceOutputItems")).Cast<object>().Take(2).ToArray();
            if(items.Length!=1 || Text(Read(items[0],"id"))!=id || Flag(Read(items[0],"isStarGroup"))!=false) return false;
            object cnt=Read(items[0],"count"), chance=Read(items[0],"chance");
            if(cnt==null || chance==null || Flag(Read(Read(items[0],"minValue"),"HasExpression"))!=false || Flag(Read(cnt,"HasExpression"))!=true) return false;
            return (int)Method(cnt.GetType(),"EvaluateInt",typeof(int),wgoType).Invoke(cnt,new[]{source})==CrystalPolicy.Batch &&
                (Flag(Read(chance,"HasExpression"))==false || (float)Method(chance.GetType(),"EvaluateFloat",typeof(float),wgoType).Invoke(chance,new[]{source})>=1f);
        }

        /// <summary>Collect a tool-free native Work node only with a verified exclusive four-crystal death output.</summary>
        bool StartCrystalWork(object source,string id)
        {
            object def=Read(source,"Definition"), hp=Read(source,"HpComponent");
            if(Text(Read(def,"interactionType"))!="Work" || !FixedCrystalOutput(Read(def,"deathChanceItems"),source,id) || hp==null ||
                Flag(Read(def,"hasInfiniteHp"))!=false || Flag(Read(def,"dropInventoryOnDeath"))!=false || Flag(Read(hp,"IsImmuneToDamage"))!=false ||
                Flag(Read(hp,"isDeathDelayed"))!=false) return false;
            string tool=Text(Read(Read(def,"toolAction"),"actionableTool"));
            if(tool!="None" && tool!="Hand") return false;
            object lockValue=Read(def,"MasteryLock");
            if(!(lockValue is int) || (int)lockValue>0) return false;
            object points=Read(hp,"Hp"); if(!(points is int) || (int)points<=0) return false;
            bool wasFull=Flag(Read(hp,"HasFullHp"))==true;
            Method(hp.GetType(),"ApplyDamage",typeof(void),typeof(int)).Invoke(hp,new[]{points});
            Method(wgoType,"NotifyApplyTool",typeof(void),typeof(bool)).Invoke(source,new object[]{wasFull});
            return true;
        }

        /// <summary>Execute only a genuine consumable, no-input collection recipe in the swamp. Native start/finish retains scripts and drops.</summary>
        bool StartCrystalCraft(object source,string id,object engineer)
        {
            object component=Read(source,"CraftComponent");
            if(component==null || Flag(Read(component,"HasCraftsInQueue"))!=false || Read(component,"CurrentCraftElement")!=null) return false;
            string interaction=Text(Read(Read(source,"Definition"),"interactionType"));
            if(interaction!="Craft" && interaction!="Work") return false;
            var recipes=Many(Read(component,"AvailableCrafts")).Cast<object>().Where(r=>
                Flag(Read(r,"isAuto"))==false && Flag(Read(r,"isHidden"))==false && Flag(Read(r,"isStarCraft"))==false &&
                Flag(Read(r,"isFuelCraft"))==false && Flag(Read(r,"isAutopsyCraft"))==false &&
                !Many(Read(r,"needItems")).Cast<object>().Any() && !Many(Read(r,"needItemsFromWgo")).Cast<object>().Any() &&
                (Flag(Read(r,"isObjDestroyCraft"))==true || Text(Read(r,"replaceWgoId")).Length>0 || Flag(Read(r,"isOneTimeCraft"))==true) &&
                FixedCrystalOutput(Read(r,"outputItems"),source,id)).Take(2).ToArray();
            if(recipes.Length!=1) return false;
            string recipe=Text(Read(recipes[0],"id"));
            Type pars=mainType.Assembly.GetType("CraftParamsData",true), kind=mainType.Assembly.GetType("CraftParamsType",true), element=mainType.Assembly.GetType("CraftElement",true);
            object parameters=Activator.CreateInstance(pars,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,new[]{(object)recipe,source,Enum.Parse(kind,"Common"),-1},null);
            PropertyInfo worker=Find(pars,"WorkerOverride") as PropertyInfo;
            if(worker==null) return false;
            worker.SetValue(parameters,engineer,null);
            object job=Activator.CreateInstance(element,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,new[]{(object)recipe,1,parameters},null);
            try {
                Type baseElement=mainType.Assembly.GetType("CraftElementBase",true);
                Method(baseElement,"DoBeforeStartCalculations",typeof(void),mainType.Assembly.GetType("ICraftable",true)).Invoke(job,new[]{source});
                if(!(bool)Method(component.GetType(),"TryStartCraft",typeof(bool),baseElement).Invoke(component,new[]{job})) return false;
                object ongoing=Read(component,"CurrentCraftElement");
                if(ReferenceEquals(ongoing,job) && Flag(Read(job,"IsStarted"))==true) {
                    int ticks=(int)Read(job,"TotalProgressTicks")-(int)Read(job,"ProgressTicks");
                    if(ticks>0) Method(component.GetType(),"UpdateManual",typeof(void),typeof(int)).Invoke(component,new object[]{ticks});
                    if(ReferenceEquals(Read(component,"CurrentCraftElement"),job) && Flag(Read(component,"HasPreFinishUpdate"))==true)
                        Method(component.GetType(),"PreFinishUpdate",typeof(void),typeof(float)).Invoke(component,new object[]{0.61f});
                }
                return true;
            } finally { worker.SetValue(parameters,null,null); }
        }

        /// <summary>Collect actual same-day drops from this swamp zone. Do not collect player-dropped or resource/tech drops.</summary>
        int CollectCrystalDrops(object scene,object zone,string id,int day,object engineer)
        {
            object bounds=Read(zone,"wholeZoneRect"); if(!(bounds is Rect)) return 0;
            foreach(object d in Many(Read(scene,"droppedItems")).Cast<object>().Concat(Many(Read(scene,"queuedDrops")).Cast<object>()).ToArray()) {
                if(d==null || Flag(Read(d,"IsRemoving"))!=false || Flag(Read(d,"IsDroppedFromPlayer"))!=false || Flag(Read(d,"IsResDrop"))!=false ||
                    !Equals(Read(d,"SpawnedAtDay"),day) || Text(Read(d,"Id"))!=id) continue;
                object pos=Read(d,"Position"); if(!(pos is Vector3)) continue;
                Vector3 p=(Vector3)pos;if(!((Rect)bounds).Contains(new Vector2(p.x,p.z))) continue;
                object item=Read(d,"Item");int count=Count(item,id);
                if(!CrystalPolicy.Fits(count,Math.Min(CrystalBudget(id),crystalSchedule.Remaining),count)) { crystalStatus="Limit F6 lub tygodniowy nie pozwala na pełny stos."; continue; }
                object target=CrystalDestination(id,count,engineer); if(target==null) { crystalStatus="Brak miejsca we wspólnej skrzyni."; continue; }
                int added=0;
                try { added=MoveCrystalStack(item,id,target,count); }
                finally {
                    if(Count(item,id)==0) Method(scene.GetType(),"RemoveDrop",typeof(void),d.GetType()).Invoke(scene,new[]{d});
                    else if(Count(item,id)!=count) Method(d.GetType(),"NotifyCountChanged",typeof(void)).Invoke(d,null);
                }
                if(added>0) return added;
            }
            return 0;
        }

        /// <summary>Resolve the selected registered engineer only when a scan is actually due.</summary>
        object CrystalEngineer()
        {
            if(engineerId.Length==0) return null;
            object system=Read(mainType,"ZombieSystemData");
            foreach(object guid in Many(Read(system,"zombieOnSceneWgoIds"))) if(GuidId(guid)==engineerId) {
                object z=getZombie.Invoke(system,new[]{guid});
                if(z!=null && zombieType.IsInstanceOfType(z) && Flag(Read(z,"isTempObject"))==false) return z;
            }
            return null;
        }

        /// <summary>One scheduled pass: check only the clock off-day, not the dashboard or world. Scan on Envy day at most every ten seconds.</summary>
        void RefreshCrystals()
        {
            if(!CrystalsEnabled || crystalFault || world==null || Time.realtimeSinceStartup<nextCrystalClock) return;
            nextCrystalClock=Time.realtimeSinceStartup+2f;
            try {
                if(Flag(Read(mainType,"IsGamePaused"))!=false || !InSession()) return;
                if(engineerId.Length==0) { crystalStatus="Wyznacz inżyniera."; return; }
                int day,number,envy;
                if(!CrystalDay(out day,out number,out envy)) { crystalStatus="Nie odczytano dnia Zazdrości."; return; }
                if(day!=crystalDay) { crystalDay=day;crystalAttempted.Clear();crystalDiagnostic="";crystalStatus="Oczekiwanie na stos."; }
                if(number!=envy) { crystalStatus="Oczekiwanie na dzień Zazdrości."; return; }
                if(!crystalSchedule.Due(day,number,envy,Time.realtimeSinceStartup)) return;
                object eng=CrystalEngineer();
                if(eng==null || getWgo==null || addCargo==null || capacity==null) { crystalStatus="Wyznacz inżyniera; wymagane natywne API skrzyń."; return; }
                EnsureItemNames(); porterChests=null;
                string id=CrystalItemId(); if(id.Length==0) { crystalStatus="Nie rozpoznano jednoznacznie niebieskiego kryształu."; CrystalNote("Crystal scan: no unique blue-crystal item ID"); return; }
                crystalStatus="Szukam natywnego stosu na bagnach.";
                int matchedZones=0;
                foreach(object scene in Many(Read(world,"gameSceneDataList"))) foreach(object zone in Many(Read(scene,"worldZones"))) {
                    if(!Active(zone)||(!CrystalSwampZone(zone)&&!CrystalPolicy.Swamp(Text(Read(scene,"id"))))) continue;
                    matchedZones++;
                    int moved=CollectCrystalDrops(scene,zone,id,day,eng);
                    if(moved>0) { RecordCrystals(moved,id); return; }
                    foreach(object guid in Many(Read(zone,"wgoDataList")).Cast<object>().ToArray()) {
                        object source=getWgo.Invoke(world,new[]{guid});
                        if(source==null || !ReferenceEquals(ZoneOf(source),zone) || !Usable(source,zone) || Flag(Read(source,"IsInteractable"))!=true || Read(source,"Worker")!=null) continue;
                        moved=CollectCrystalPile(source,id,eng);
                        if(moved>0) { RecordCrystals(moved,id); return; }
                        string sourceId=GuidId(Read(source,"UniqueId"));
                        if(sourceId.Length==0 || crystalAttempted.Contains(sourceId) || crystalSchedule.Remaining<CrystalPolicy.Batch) continue;
                        // Read the cap and chest capacity only for plausible native collection objects.
                        object def=Read(source,"Definition");
                        string interaction=Text(Read(def,"interactionType"));
                        if(interaction!="Work" && interaction!="Craft") continue;
                        object component=Read(source,"CraftComponent");
                        bool candidate=FixedCrystalOutput(Read(def,"deathChanceItems"),source,id) ||
                            (component!=null && Many(Read(component,"AvailableCrafts")).Cast<object>().Any(r=>FixedCrystalOutput(Read(r,"outputItems"),source,id)));
                        if(!candidate) continue;
                        CrystalNote("Crystal candidate: id="+Text(Read(source,"id"))+" zone="+Text(Read(zone,"id"))+" interaction="+Text(Read(def,"interactionType"))+" item="+id);
                        if(CrystalBudget(id)<CrystalPolicy.Batch) {crystalStatus="Limit F6 nie pozwala na pełny stos.";continue;}
                        if(CrystalDestination(id,CrystalPolicy.Batch,eng)==null) {crystalStatus="Brak miejsca na 4 kryształy.";continue;}
                        crystalAttempted.Add(sourceId);
                        if(StartCrystalWork(source,id)||StartCrystalCraft(source,id,eng)) {
                            crystalStatus="Natywne zbieranie rozpoczęte. Oczekiwanie na rzeczywisty zrzut."; return;
                        }
                        crystalStatus="Rozpoznano źródło, lecz nie potwierdzono bezpiecznej akcji zbioru.";
                    }
                }
                if(matchedZones==0) crystalStatus="Nie rozpoznano aktywnej strefy bagien.";
                CrystalNote("Crystal scan: day="+day+" item="+id+" zones="+matchedZones+" status="+crystalStatus);
            } catch(Exception ex) { crystalFault=true; crystalStatus="Wstrzymano zbiór kryształów. Sprawdź LogOutput.log."; Warn("crystals",ex); }
        }

        /// <summary>Report changing outcomes only (no spam during unsuccessful retries).</summary>
        void CrystalNote(string note)
        {
            if(note==crystalDiagnostic) return; crystalDiagnostic=note; Logger.LogInfo("ZombieEngineer "+note);
        }
        /// <summary>Only count a verified destination delta, not created or predicted drops.</summary>
        void RecordCrystals(int n,string id)
        {
            crystalSchedule.Delivered(n);crystalTotal+=n;crystalStatus="Zebrano "+n+" kryształy do wspólnej skrzyni.";
            CrystalNote("Crystal collected: "+id+" x"+n+"; session total="+crystalTotal);
        }
        /// <summary>Expose a separate opt-in control and report in the existing F9 background-task panel.</summary>
        void DrawCrystals()
        {
            GUILayout.BeginVertical(cardStyle); Header("Niebieskie kryształy — dzień Zazdrości");
            bool value=GUILayout.Toggle(CrystalsEnabled,"Zbieraj kryształy na bagnach w tle",toggleStyle);
            if(value!=CrystalsEnabled) { collectCrystals.Value=value; Config.Save(); crystalFault=false; crystalSchedule.Wake(); nextCrystalClock=0f; next=0f; }
            Hint("Tylko istniejący stos; wspólne skrzynie; z zachowaniem limitów F6. Zbiór tygodniowy maks. 4 sztuki.");
            GUILayout.Label(CrystalsEnabled?crystalStatus+"  •  Zebrano w sesji: "+crystalTotal:"Wyłączone",crystalFault?redStyle:CrystalsEnabled?blueStyle:mutedStyle);
            GUILayout.EndVertical();
        }
    }
}

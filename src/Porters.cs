using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace GK2.ZombieEngineer
{
    public sealed partial class Plugin
    {
        // Portable inventory and route belong to this porter. Only the two
        // inventories for this trip change, never the station's shared definition.
        const string AtStation="is_staying_at_porter_station";
        const string ToNormalTarget="is_moving_to_target_world_zone";
        sealed class PorterRun
        {
            public Trip Job;
            public Worker Porter;
            public object Home, Origin, Bag, SourceRoot, TargetRoot, Rest, Start, End;
            public bool Returning;
            public object PathId;
        }
        ConfigEntry<bool> porterDeliveries;
        Harmony porterHarmony;
        bool porterReady;
        MethodInfo startPath, forceStop, getPoint, readFlag, writeFlag, syncBag, animate;
        object positionDestination, gdGraph;
        readonly Dictionary<object,PorterRun> porterRuns=new Dictionary<object,PorterRun>(new RefComparer());
        readonly HashSet<object> checkedPorters=new HashSet<object>(new RefComparer());
        readonly Dictionary<string,float> blockedRoutes=new Dictionary<string,float>();
        List<object> porterChests;
        readonly List<string> chestIds=new List<string>();
        object chestBalance;

        void InstallPorters(Assembly game)
        {
            try {
                Type movement=game.GetType("MovementComponent",true);
                Type moveType=game.GetType("MovementType",true);
                Type dest=movement.GetNestedType("DestinationType",Api);
                positionDestination=Enum.Parse(dest,"Position");
                gdGraph=Enum.Parse(moveType,"GDGraph");
                startPath=movement.GetMethods(Api).Single(m=>m.Name=="StartPath" &&
                    m.GetParameters().Length==10 && m.GetParameters()[1].ParameterType==typeof(string)
                    && m.GetParameters()[3].ParameterType==moveType && m.GetParameters()[8].ParameterType==dest);
                readFlag=Method(wgoType,"GetGameResInt",typeof(int),typeof(string));
                writeFlag=Method(wgoType,"SetGameRes",typeof(void),typeof(string),typeof(int));
                animate=Method(wgoType,"SetTriggerToAnimator",typeof(void),typeof(string));
                syncBag=Method(zombieType,"SyncPorterBackpackLayer",typeof(void));
                getPoint=Method(game.GetType("GdPointsData",true),"GetGDPointDataById",game.GetType("GDPointData",true),typeof(string));
                if(Find(zombieType,"porterInventory")==null || Find(movement,"status")==null)
                    throw new MissingMemberException("Porter inventory / navigation graphs");
                forceStop=Method(movement,"ForceStop",typeof(void));
                if(Find(balanceType,"porterStationDefs")==null) throw new MissingMemberException("porterStationDefs");

                porterHarmony=new Harmony("pl.gk2.zombieengineer.porter");
                porterHarmony.Patch(Method(zombieType,"PorterCheckDeliveryStart",typeof(bool)),
                    prefix:new HarmonyMethod(typeof(Plugin).GetMethod("BeforePorterAction",Members)),
                    postfix:new HarmonyMethod(typeof(Plugin).GetMethod("AfterPorterCheck",Members)));
                porterHarmony.Patch(Method(zombieType,"PorterOnPathComplete",typeof(void),movement),
                    prefix:new HarmonyMethod(typeof(Plugin).GetMethod("BeforePorterAction",Members)));
                porterHarmony.Patch(Method(game.GetType("GameSave",true),"PrepareToSave",typeof(void),game.GetType("SaveSlotData",true)),
                    prefix:new HarmonyMethod(typeof(Plugin).GetMethod("BeforePorterSave",Members)));
                porterReady=true;
                Logger.LogInfo("ZombieEngineer porter: ready, enabled="+porterDeliveries.Value);
            } catch(Exception ex) {
                RemovePorters();
                Warn("porter unavailable",ex);
            }
        }
        void ResetPorters()
        {
            porterRuns.Clear(); checkedPorters.Clear(); blockedRoutes.Clear(); porterChests=null;
        }
        void RemovePorters()
        {
            porterReady=false;
            try { if(porterHarmony!=null) porterHarmony.UnpatchSelf(); }
            catch(Exception ex) { Warn("porter unpatch",ex); }
        }
        // A trip has no serialized plan. Before the current world is saved,
        // settle only our trips, leaving the built-in save process untouched.
        static void BeforePorterSave(object __instance)
        {
            Plugin p=dispatcher;
            if(p==null || !p.porterReady || p.porterRuns.Count==0 || !p.InSession()) return;
            try {
                if(!ReferenceEquals(Read(__instance,"WorldData"),p.world)) return;
                foreach(PorterRun run in p.porterRuns.Values.ToArray()) {
                    try {
                        object movement=Read(run.Job.Courier,"MovementComponent");
                        if(p.SamePorter(run) && Text(Read(movement,"status"))!="None")
                            p.forceStop.Invoke(movement,null);
                        p.Finish(run);
                    } catch(Exception ex) { p.Warn("porter before save",ex); }
                }
                p.checkedPorters.Clear();
            } catch(Exception ex) { p.Warn("porter save check",ex); }
        }
        static bool BeforePorterAction(object __instance)
        {
            Plugin p=dispatcher;
            PorterRun run;
            if(p==null || !p.porterReady || !p.porterRuns.TryGetValue(__instance,out run) || !p.InSession()) return true;
            try { return !p.SamePorter(run); }
            catch(Exception ex) { p.Warn("porter ownership",ex); return true; }
        }
        // An ordinary delivery gets first refusal. Check the actual motion, role,
        // station and empty backpack again on the next engineer refresh.
        static void AfterPorterCheck(object __instance,bool __result)
        {
            Plugin p=dispatcher;
            if(p==null || !p.porterReady || !p.porterDeliveries.Value || !p.DeliveriesEnabled
                || p.engineerId.Length==0 || p.world==null || System.Threading.Thread.CurrentThread.ManagedThreadId!=p.mainThread
                || p.porterRuns.ContainsKey(__instance)) return;
            if(__result) p.checkedPorters.Remove(__instance); else p.checkedPorters.Add(__instance);
        }
        static string Scene(object wgo) { return Text(Read(wgo,"WorldId")); }
        static object ZoneOf(object wgo) { return Read(wgo,"WorldZoneData"); }
        static string ZoneName(object zone) { return Friendly(Text(Read(zone,"id"))); }
        static float DistanceSquared(object a,object b)
        {
            Vector3 from=(Vector3)Read(a,"Position"), to=(Vector3)Read(b,"Position");
            return (from-to).sqrMagnitude;
        }
        static bool Active(object zone)
        {
            return zone!=null && (Flag(Read(zone,"IsContainer"))!=true || Flag(Read(zone,"IsActive"))==true);
        }
        static bool BagEmpty(object bag)
        {
            object root=Read(bag,"Data");
            IEnumerable contents=Read(root,"Inventory") as IEnumerable;
            return contents!=null && !contents.Cast<object>().Any(i=>!Empty(i));
        }
        bool IdlePorter(Worker w)
        {
            object z=w.Zombie, home=w.StationObject;
            if(w.Role!="Porter" || !w.Station.StartsWith("porter_station",StringComparison.Ordinal)
                || w.Station=="porter_station_conveyor_storage" || porterRuns.ContainsKey(z)
                || !checkedPorters.Contains(z) || !Usable(home,ZoneOf(home)) || !Active(ZoneOf(home))
                || Scene(z).Length==0 || Scene(z)!=Scene(home) || !ReferenceEquals(ZoneOf(z),ZoneOf(home))
                || (int)readFlag.Invoke(z,new object[]{AtStation})!=1 || (int)readFlag.Invoke(z,new object[]{ToNormalTarget})!=0
                || Text(Read(Read(z,"MovementComponent"),"status"))!="None") return false;
            return BagEmpty(Read(z,"porterInventory")) && StationDefinition(w.Station)!=null;
        }
        object StationDefinition(string id)
        {
            return Many(Read(nameBalance,"porterStationDefs")).Cast<object>().FirstOrDefault(d=>Text(Read(d,"id"))==id);
        }

        IEnumerable<string> PorterLines(Worker w)
        {
            foreach(PorterRun run in porterRuns.Values) {
                Trip t=run.Job;
                if(t.Producer.Id!=w.Id || !ReferenceEquals(t.Producer.Element,w.Element) || run.Returning) continue;
                yield return WorkerLabel(run.Porter)+" • "+ItemName(t.ItemId)+" × "+t.Count+
                    " ("+ZoneName(run.Origin)+" → "+ZoneName(t.Zone)+")";
            }
        }
        bool PorterIncoming(Trip t)
        {
            return porterRuns.Values.Any(r=>!r.Returning && !ReferenceEquals(r.Job,t)
                && ReferenceEquals(r.Job.Zone,t.Zone) && r.Job.ItemId==t.ItemId && r.Job.ToStation==t.ToStation
                && (!t.ToStation || ReferenceEquals(t.Producer.Craftable,r.Job.Producer.Craftable)));
        }
        int Stored(object inv,string id)
        {
            object root=Read(inv,"Data");
            return root==null?0:Math.Max(0,(int)countItem.Invoke(root,new object[]{id,null,false}));
        }
        int Room(object inv,object def)
        {
            object root=Read(inv,"Data");
            return root==null?0:Math.Max(0,(int)capacity.Invoke(root,new object[]{def,Int32.MaxValue,true,null,false}));
        }
        // Ordinary porters may already be carrying this exact ingredient.
        // Match native custom targets by inventory identity, otherwise by zone.
        long NativeIncoming(Trip t)
        {
            long n=0;
            foreach(Worker w in workers) {
                if(w.Role!="Porter" || porterRuns.ContainsKey(w.Zombie)) continue;
                int cargo=Stored(Read(w.Zombie,"porterInventory"),t.ItemId);
                if(cargo==0) continue;
                object route=StationDefinition(w.Station);
                IList targets=Read(route,"customTargets") as IList;
                if(route==null || targets==null) { n+=cargo; continue; }
                if(targets.Count==0) {
                    if(Text(Read(route,"targetWorldZone"))==Text(Read(t.Zone,"id"))) n+=cargo;
                } else foreach(string id in targets) {
                    object target=getLinkedStore.Invoke(world,new object[]{id});
                    if(target!=null && (ReferenceEquals(Data(target),Data(t.Target)) ||
                        (!t.ToStation && IsShared(t.Zone,target)))) { n+=cargo; break; }
                }
            }
            return n;
        }
        // Index actual chests once per planning pass, including the vineyard
        // chest even when no zombie happens to be registered in its zone.
        IEnumerable<object> Chests()
        {
            if(porterChests!=null) return porterChests;
            if(!ReferenceEquals(chestBalance,nameBalance)) {
                chestIds.Clear();
                foreach(object def in Many(Read(nameBalance,"wgoDefs")))
                    if(Text(Read(def,"interactionType"))=="Chest" && Flag(Read(def,"hasRefToOtherWgoInventory"))==false)
                        chestIds.Add(Text(Read(def,"id")));
                chestBalance=nameBalance;
            }
            porterChests=new List<object>();
            foreach(string id in chestIds) {
                var entries=((WorldData)world).GetWgoDataList(id);
                if(entries!=null) foreach(object store in entries) if(store!=null) porterChests.Add(store);
            }
            return porterChests;
        }
        int Exportable(Trip t,object source)
        {
            object origin=ZoneOf(source), root=Data(source), def=Read(source,"Definition");
            if(origin==null || ReferenceEquals(origin,t.Zone) || root==null || !IsChest(source)
                || Scene(source)!=Scene(t.Target) || !Usable(source,origin) || !Accepts(source,t.Definition)
                || Flag(Read(def,"hasRefToOtherWgoInventory"))!=false
                || !Active(origin) || ReferenceEquals(root,Data(t.Target))
                || Many(Read(t.Zone,"MultiInventoryWgoDatas")).Cast<object>().Any(x=>ReferenceEquals(root,Data(x)))) return 0;
            bool shared=IsShared(origin,source);
            if(!shared && Flag(Read(def,"OpenInMultiInventory"))!=false) return 0;
            int stock=Stored(Read(source,"Inventory"),t.ItemId);
            if(stock==0) return 0;
            long keep=Reserved(origin,t,null);
            // Do not empty a chest needed by an unstarted local recipe.
            if(shared) foreach(Worker w in workers.Where(w=>w.NotStarted==true && ReferenceEquals(ZoneOf(w.StationObject),origin)))
                foreach(Ingredient i in w.Ingredients.Where(i=>!i.FromStation && i.Id==t.ItemId))
                    keep+=i.Required ?? Int32.MaxValue;
            return (int)Math.Max(0L,stock-keep);
        }
        int PorterNeed(Trip t)
        {
            if(!Usable(t.Target,t.Zone) || !Active(t.Zone) || PorterIncoming(t) || Reserved(t.Zone,t,null)>=Int32.MaxValue ||
                !workers.Any(w=>ReferenceEquals(w.Zombie,t.Producer.Zombie) && ReferenceEquals(w.Element,t.Producer.Element)
                    && EligibleProducer(w))) return 0;
            long lack=LiveMissing(t)-NativeIncoming(t);
            return (int)Math.Max(0L,Math.Min(lack,Math.Min(Space(t),(int)Read(t.Definition,"stackCount"))));
        }
        bool LocalSupply(Trip t)
        {
            long reserved=Reserved(t.Zone,t,null);
            IEnumerable<object> candidates=ExtraStores();
            if(t.ToStation) candidates=Many(Read(t.Zone,"MultiInventoryWgoDatas")).Cast<object>().Concat(candidates);
            return candidates.Any(source=>Available(t,source,reserved)>0);
        }

        void PlanPorter(Worker w,Ingredient i,List<Worker> idle)
        {
            object def;
            if(!itemDefs.TryGetValue(i.Id,out def) || Text(Read(def,"itemSize"))=="Big") return;
            object zone=ZoneOf(w.StationObject);
            if(zone==null || Scene(w.StationObject).Length==0) return;
            var t=new Trip { Producer=w, Zone=zone, Definition=def, ItemId=i.Id, ToStation=i.FromStation };
            if(PorterIncoming(t)) return;
            IEnumerable<object> targets=t.ToStation ? new[]{w.Craftable} : Many(Read(zone,"MultiInventoryWgoDatas")).Cast<object>();
            foreach(object target in targets) {
                t.Target=target;
                if(Scene(target)==Scene(w.StationObject) && Space(t)>0) break;
                t.Target=null;
            }
            if(t.Target==null) { w.PorterNote="Brak miejsca na dostawę w strefie produkcji."; return; }
            int need=PorterNeed(t);
            if(need<=0) return;
            if(LocalSupply(t)) {
                w.PorterNote="Zapas jest na miejscu. Sprawdź dostępność lokalnego dostawcy.";
                return;
            }
            string targetId=Text(Read(zone,"id"));
            var stores=Chests().Where(s=>Scene(s)==Scene(t.Target) && !ReferenceEquals(ZoneOf(s),zone)
                && Stored(Read(s,"Inventory"),i.Id)>0)
                .OrderByDescending(s=>targetId.StartsWith(Text(Read(ZoneOf(s),"id"))+"_",StringComparison.Ordinal))
                .ThenBy(s=>DistanceSquared(s,t.Target));
            w.PorterNote="Brak dostępnej nadwyżki w skrzyniach na tej mapie.";
            foreach(object source in stores) {
                int count=Math.Min(need,Exportable(t,source));
                if(count<=0) continue;
                t.Source=source;
                object origin=ZoneOf(source);
                w.PorterNote="Zapas: "+ZoneName(origin)+". Potrzebny wolny tragarz z miejscem w plecaku.";
                foreach(Worker porter in idle.Where(p=>Scene(p.Zombie)==Scene(source))
                    .OrderByDescending(p=>ReferenceEquals(ZoneOf(p.StationObject),origin))
                    .ThenBy(p=>DistanceSquared(p.StationObject,source))) {
                    object bag=Read(porter.Zombie,"porterInventory");
                    int size=Math.Min(count,Room(bag,def));
                    if(size<=0 || ReferenceEquals(Read(bag,"Data"),Data(source)) || ReferenceEquals(Read(bag,"Data"),Data(t.Target))) continue;
                    if(blockedRoutes.ContainsKey(porter.Id)) { w.PorterNote="Trasa tragarza niedostępna. Ponowna próba za chwilę."; continue; }
                    t.Courier=porter.Zombie; t.Count=size;
                    var run=new PorterRun { Job=t, Porter=porter, Home=porter.StationObject, Origin=origin, Bag=bag,
                        SourceRoot=Data(source),TargetRoot=Data(t.Target),Rest=Read(t.Courier,"Position") };
                    if(!Depart(run)) {
                        w.PorterNote="Brak drogi na trasie stacji tragarza. Ponowna próba za chwilę.";
                        continue;
                    }
                    w.PorterNote="";
                    Logger.LogInfo("ZombieEngineer porter: assigned "+t.ItemId+" x"+t.Count+" "+Text(Read(origin,"id"))+
                        " -> "+targetId+" porter="+porter.Id);
                    return;
                }
            }
        }

        // The game routes a porter along its station's GD graph, not between
        // chest positions. Vineyard and VineyardBasement use separate navigation
        // graphs. The special shipment is unloaded only after a successful walk.
        bool Walk(PorterRun r,object goal)
        {
            object z=r.Job.Courier, movement=Read(z,"MovementComponent");
            if(Scene(z).Length==0 || Text(Read(movement,"status"))!="None") return false;
            r.PathId=null;
            string result=Text(startPath.Invoke(movement,new object[]{goal,Scene(z),Scene(z),gdGraph,1.5f,"",null,null,positionDestination,false}));
            r.PathId=Read(movement,"pathRequestId");
            return result=="Started";
        }
        object StationPoint(object zone,string key,string scene)
        {
            string id=Text(Read(Read(zone,"Definition"),key));
            if(id.Length==0) return null;
            object point=getPoint.Invoke(Read(world,"gdPointsData"),new object[]{id});
            return Text(Read(point,"GameSceneDataId"))==scene ? Read(point,"Position") : null;
        }
        bool Depart(PorterRun r)
        {
            Trip t=r.Job;
            object z=t.Courier;
            r.Start=StationPoint(ZoneOf(r.Home),"porterStartPoint",Scene(z));
            r.End=StationPoint(ZoneOf(r.Home),"porterEndPoint",Scene(z));
            if(r.Start==null || r.End==null || r.Start.Equals(r.End)) {
                BlockRoute(r);
                return false;
            }
            porterRuns.Add(z,r);
            try {
                Set(z,"Position",r.Start);
                if(!Walk(r,r.End)) {
                    Set(z,"Position",r.Rest);
                    porterRuns.Remove(z);
                    BlockRoute(r);
                    return false;
                }
                writeFlag.Invoke(z,new object[]{AtStation,0});
                animate.Invoke(r.Home,new object[]{"path_anim"});
                syncBag.Invoke(z,null);
                t.Count=Transfer(Read(t.Source,"Inventory"),r.Bag,t,t.Count);
                return true;
            } catch {
                if(Text(Read(Read(z,"MovementComponent"),"status"))=="None") Finish(r);
                throw;
            }
        }

        // Only move the actual stacks returned by RemoveItemById. The native
        // insertion mutates Count. Put any remainder back in the same inventory.
        int Transfer(object from,object to,Trip t,int requested)
        {
            int before=Stored(from,t.ItemId);
            int n=Math.Min(requested,Math.Min(before,Room(to,t.Definition)));
            if(n<=0 || ReferenceEquals(Read(from,"Data"),Read(to,"Data"))) return 0;
            var stacks=(IList)removeItems.Invoke(from,new object[]{t.ItemId,n,null,null,false});
            if(stacks==null) throw new InvalidOperationException("No returned stacks for "+t.ItemId);
            int debit=before-Stored(from,t.ItemId);
            if(debit<=0) return 0;
            if(stacks.Cast<object>().Sum(x=>Count(x,t.ItemId))!=debit) {
                foreach(object stack in stacks) if(!Empty(stack)) addCargo.Invoke(from,new object[]{stack,null,false});
                throw new InvalidOperationException("Unexpected inventory debit for "+t.ItemId);
            }
            int moved=0;
            foreach(object stack in stacks) {
                int available=Count(stack,t.ItemId);
                if(available==0) continue;
                try { addCargo.Invoke(to,new object[]{stack,null,false}); }
                catch(Exception ex) { Warn("porter insertion",ex); }
                int remaining=Count(stack,t.ItemId);
                moved+=available-remaining;
                if(remaining>0) {
                    addCargo.Invoke(from,new object[]{stack,null,false});
                    if(!Empty(stack)) throw new InvalidOperationException("Could not restore rejected stack "+t.ItemId);
                }
            }
            return moved;
        }

        void BlockRoute(PorterRun r)
        {
            blockedRoutes[r.Porter.Id]=Time.realtimeSinceStartup+30f;
            Logger.LogInfo("ZombieEngineer porter: path unavailable item="+r.Job.ItemId+" porter="+r.Porter.Id);
        }
        bool SamePorter(PorterRun r)
        {
            object z=r.Job.Courier;
            return Text(Read(z,"ZombieType"))=="Porter" && ReferenceEquals(Read(z,"AttachedWgoData"),r.Home)
                && ReferenceEquals(Read(z,"porterInventory"),r.Bag) && Scene(z)==Scene(r.Home)
                && (r.PathId==null || r.PathId.Equals(Read(Read(z,"MovementComponent"),"pathRequestId")));
        }
        void Finish(PorterRun r)
        {
            Trip t=r.Job;
            object z=t.Courier;
            try {
                if(!SamePorter(r)) return;
                if(!BagEmpty(r.Bag) && Usable(t.Source,r.Origin) && ReferenceEquals(Data(t.Source),r.SourceRoot))
                    Transfer(r.Bag,Read(t.Source,"Inventory"),t,t.Count);
                if(!BagEmpty(r.Bag)) Logger.LogWarning("ZombieEngineer porter: return blocked, cargo remains in backpack");
            } finally {
                porterRuns.Remove(z);
                if(SamePorter(r)) {
                    writeFlag.Invoke(z,new object[]{AtStation,1});
                    Set(z,"Position",r.Rest);
                    syncBag.Invoke(z,null);
                    animate.Invoke(r.Home,new object[]{"with_zombie"});
                }
            }
        }
        void Advance(PorterRun r)
        {
            Trip t=r.Job;
            object z=t.Courier;
            if(!SamePorter(r)) { porterRuns.Remove(z); return; }
            object movement=Read(z,"MovementComponent");
            if(Text(Read(movement,"status"))!="None") return;
            bool arrived=Text(Read(movement,"Completion"))=="Success";
            if(!arrived) BlockRoute(r);
            if(!arrived || r.Returning) { Finish(r); return; }
            int need=ReferenceEquals(Data(t.Target),r.TargetRoot) && Scene(t.Target)==Scene(z) ? PorterNeed(t) : 0;
            int deliver=Math.Min(t.Count,need);
            if(deliver>0) {
                int moved=Transfer(r.Bag,Read(t.Target,"Inventory"),t,deliver);
                Logger.LogInfo("ZombieEngineer porter: delivered "+t.ItemId+" x"+moved+" -> "+t.Producer.Station);
            }
            r.Returning=true;
            if(!Walk(r,r.Start)) { BlockRoute(r); Finish(r); }
        }

        void RefreshPorters()
        {
            if(!porterReady || !InSession()) return;
            try {
                foreach(string key in blockedRoutes.Where(kv=>kv.Value<=Time.realtimeSinceStartup).Select(kv=>kv.Key).ToArray())
                    blockedRoutes.Remove(key);
                foreach(PorterRun run in porterRuns.Values.ToArray()) {
                    try { Advance(run); }
                    catch(Exception ex) {
                        try { Finish(run); } catch(Exception recovery) { Warn("porter return",recovery); }
                        Warn("porter trip stopped",ex);
                    }
                }
                if(!DispatchEnabled || !porterDeliveries.Value) return;
                var idle=workers.Where(IdlePorter).ToList();
                // With no available courier, a closed panel has no reason to scan chests for advisory messages.
                if (!NativePerformancePolicy.ShouldPlan(open,idle.Count)) return;
                foreach(Worker w in workers.Where(EligibleProducer)) {
                    foreach(Ingredient i in Shortages(w)) {
                        PlanPorter(w,i,idle);
                        idle.RemoveAll(x=>porterRuns.ContainsKey(x.Zombie));
                        if (!NativePerformancePolicy.ShouldPlan(open,idle.Count)) return;
                    }
                }
            } catch(Exception ex) { Warn("porter planning",ex); }
            finally { checkedPorters.Clear(); }
        }
    }
}

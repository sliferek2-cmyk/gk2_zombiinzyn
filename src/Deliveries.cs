using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;

namespace GK2.ZombieEngineer
{
    public sealed partial class Plugin
    {
        // Distinct from Smart Stock. The native order can survive a save, the plan cannot.
        const string DeliveryMarker = "5a454e47-494e-";
        const string DeliveryPatchId = "pl.gk2.zombieengineer.delivery";
        const BindingFlags Api = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        static Plugin dispatcher;
        ConfigEntry<bool> deliveries;
        Harmony deliveryHarmony;
        Type deliveryType, executorType;
        ConstructorInfo newDelivery, newItem, newId;
        MethodInfo findOrder, placeOrder, removeOrder, startOrder, abortPickup, moveToTarget;
        MethodInfo lifted, containsItem, countItem, capacity, addCargo, removeItems, getWgo, getLinkedStore;
        readonly HashSet<object> scannedZones = new HashSet<object>(new RefComparer());
        readonly Dictionary<string,Trip> trips = new Dictionary<string,Trip>(StringComparer.OrdinalIgnoreCase);
        object storeCatalog;
        readonly List<string> extraStoreIds = new List<string>();
        List<object> extraStores;
        bool dispatching;

        sealed class Trip
        {
            public Worker Producer;
            public object Zone, Courier, Source, Target, Definition;
            public string ItemId;
            public bool ToStation;
            public int Count;
        }

        bool DeliveriesEnabled { get { return ReferenceEquals(dispatcher,this) && deliveries.Value; } }
        bool DispatchEnabled { get { return DeliveriesEnabled && modEnabled.Value && engineerId.Length>0 && workers.Any(w=>w.Id==engineerId); } }

        string DeliveryStatus()
        {
            if (!ReferenceEquals(dispatcher,this)) return "Dostawy niedostępne. Sprawdź LogOutput.log. Raport działa niezależnie.";
            string status = !deliveries.Value ? "wyłączone" : !DispatchEnabled ? "wymagają wyznaczonego inżyniera" : "włączone";
            string porters = !porterReady ? "niedostępni (sprawdź log)" : !porterDeliveries.Value ? "wyłączeni" : "kursy w toku: "+porterRuns.Count;
            return "Dostawy składników: "+status+"  •  Kursy lokalne: "+trips.Count+"  •  Tragarze: "+porters;
        }
        string DeliveryFor(Worker w)
        {
            var lines = trips.Values.Where(t=>t.Producer.Id==w.Id && ReferenceEquals(t.Producer.Element,w.Element))
                .Select(t=>ItemName(t.ItemId)+" × "+t.Count).Concat(PorterLines(w)).ToArray();
            return lines.Length==0 ? "" : "W dostawie: "+String.Join(", ",lines);
        }
        void ResetDeliveries()
        {
            extraStores=null; scannedZones.Clear(); trips.Clear(); ResetPorters();
        }
        void RefreshDeliveries()
        {
            extraStores=null; porterChests=null; scannedZones.Clear();
            foreach(var pair in trips.ToArray())
                if (ObjectId(Safe(pair.Value.Courier,"CaretakerExecutingOrder"))!=pair.Key) trips.Remove(pair.Key);
            RefreshPorters();
        }

        static MethodInfo Method(Type type, string name, Type result, params Type[] args)
        {
            MethodInfo method=type.GetMethod(name,Api,null,args,null);
            if(method==null || (result!=null && method.ReturnType!=result)) throw new MissingMethodException(type.FullName,name);
            return method;
        }
        static ConstructorInfo Constructor(Type type, params Type[] args)
        {
            var ctor=type.GetConstructor(Api,null,args,null);
            if(ctor==null) throw new MissingMethodException(type.FullName,".ctor");
            return ctor;
        }
        static void Set(object target,string key,object value)
        {
            MemberInfo m=Find(target.GetType(),key);
            if(m is FieldInfo) ((FieldInfo)m).SetValue(target,value);
            else ((PropertyInfo)m).SetValue(target,value,null);
        }
        void Hook(MethodInfo method,string prefix,string postfix=null)
        {
            HarmonyMethod before=prefix==null?null:new HarmonyMethod(typeof(Plugin).GetMethod(prefix,Members));
            HarmonyMethod after=postfix==null?null:new HarmonyMethod(typeof(Plugin).GetMethod(postfix,Members));
            // Vanilla first, then production shortages, then optional restocking.
            if(postfix=="AfterFindOrder") after.before=new[]{"pl.smartstock.gk2"};
            deliveryHarmony.Patch(method,prefix:before,postfix:after);
        }
        void InstallDeliveries(Assembly game)
        {
            try {
                Type zone=game.GetType("WorldZoneData",true), worldData=game.GetType("WorldData",true);
                Type order=game.GetType("OrderBase",true), item=game.GetType("Item",true);
                Type itemDef=game.GetType("ItemDef",true), inv=game.GetType("Inventory",true);
                deliveryType=game.GetType("DeliveryOrder",true);
                executorType=game.GetType("ZombieCaretakerOrderExecutor",true);
                newDelivery=Constructor(deliveryType,guidType,item);
                newItem=Constructor(item,typeof(string),typeof(int));
                newId=Constructor(guidType,typeof(string));
                findOrder=Method(zone,"GetOrderForCaretaker",order,zombieType);
                placeOrder=Method(zone,"PlaceNewOrder",typeof(void),order);
                removeOrder=Method(zone,"RemoveOrder",typeof(void),guidType);
                startOrder=Method(zombieType,"CaretakerTryStartOrderExecutionOrGoToStation",typeof(void));
                abortPickup=Method(zombieType,"CaretakerAbortPickUpFromMissingInventory",typeof(void));
                moveToTarget=Method(zombieType,"CaretakerTryMoveToCurrentTarget",typeof(void));
                lifted=Method(game.GetType("BuildMoveHelper",true),"IsLifted",typeof(bool),guidType);
                containsItem=Method(game.GetType("ItemFilter",true),"Contains",typeof(bool),itemDef);
                countItem=Method(item,"GetTotalCountInInventory",typeof(int),typeof(string),item,typeof(bool));
                capacity=Method(item,"CanAddItemCountToInventory",typeof(int),itemDef,typeof(int),typeof(bool),item,typeof(bool));
                addCargo=Method(inv,"AddItemToInventory",typeof(bool),item,item,typeof(bool));
                removeItems=Method(inv,"RemoveItemById",typeof(List<>).MakeGenericType(item),
                    typeof(string),typeof(int),item,item,typeof(bool));
                getWgo=Method(worldData,"GetWgoData",wgoType,guidType);
                getLinkedStore=Method(worldData,"GetWgoData",wgoType,typeof(string));
                foreach(string n in new[]{"HasCaretakerExecutingOrder","CaretakerExecutingOrder","CaretakerPortableItem",
                    "caretakerExecutingOrder","caretakerCurrentTargetUniqueId","CaretakerCurrentTarget","CaretakerState"})
                    if(Find(zombieType,n)==null) throw new MissingMemberException(zombieType.FullName,n);
                foreach(string n in new[]{"uniqueId","UniqueId","ExecutorUniqueId","TargetWgoData","Item"})
                    if(Find(order,n)==null) throw new MissingMemberException(order.FullName,n);

                deliveryHarmony=new Harmony(DeliveryPatchId);
                Hook(Method(deliveryType,"CanBeTakenBy",typeof(bool),zombieType),"BeforeCanTake");
                Hook(Method(deliveryType,"IsStaleWorkbenchDelivery",typeof(bool)),"BeforeStale");
                Hook(Method(zombieType,"CaretakerTryMoveToNearestInventoryWithRequiredItemCountToPickUp",typeof(void)),"BeforeSource");
                Hook(Method(zombieType,"CaretakerTryPickUpFromInventory",typeof(void),typeof(float)),"BeforePickup");
                Hook(Method(order,"TryExecuteOrder",typeof(bool),game.GetType("IOrderExecutor",true),typeof(string).MakeByRefType()),"BeforeExecute");
                Hook(Method(zombieType,"CaretakerTryStopOrderExecution",typeof(void)),"BeforeStop","AfterStop");
                Hook(Method(zombieType,"CaretakerTryGetNewOrder",typeof(void)),null,"AfterFindOrder");
                dispatcher=this;
                InstallPorters(game);
                Logger.LogInfo("ZombieEngineer delivery: ready, enabled="+deliveries.Value);
            } catch(Exception ex) {
                RemoveDeliveries();
                Warn("delivery unavailable",ex);
            }
        }
        void RemoveDeliveries()
        {
            if(ReferenceEquals(dispatcher,this)) dispatcher=null;
            RemovePorters();
            ResetDeliveries();
            try { if(deliveryHarmony!=null) deliveryHarmony.UnpatchSelf(); }
            catch(Exception ex) { Warn("delivery unpatch",ex); }
        }

        static string ObjectId(object obj) { return Text(Read(Read(obj,"UniqueId"),"Id")); }
        static object Data(object wgo) { return Read(Read(wgo,"Inventory"),"Data"); }
        static bool Empty(object item) { return item==null || Flag(Read(item,"IsEmpty"))==true; }
        static int Count(object item,string id)
        {
            if(Empty(item) || Text(Read(item,"id"))!=id) return 0;
            return Math.Max(0,(int)Read(item,"Count"));
        }
        bool Usable(object wgo,object zone)
        {
            return wgo!=null && zone!=null && !zombieType.IsInstanceOfType(wgo)
                && ReferenceEquals(Read(wgo,"WorldZoneData"),zone) && Flag(Read(wgo,"IsHidden"))==false
                && Flag(Read(wgo,"isTempObject"))==false && GuidId(Read(wgo,"UniqueId")).Length>0
                && !(bool)lifted.Invoke(null,new[]{Read(wgo,"UniqueId")})
                && ReferenceEquals(getWgo.Invoke(world,new[]{Read(wgo,"UniqueId")}),wgo);
        }
        bool Accepts(object wgo,object def)
        {
            object d=Read(wgo,"Definition"), white=Read(d,"inventoryWhiteList"), black=Read(d,"inventoryBlackList");
            return white!=null && black!=null && Flag(Read(d,"isFuelContainer"))==false
                && (bool)containsItem.Invoke(white,new[]{def}) && !(bool)containsItem.Invoke(black,new[]{def});
        }
        static bool IsChest(object wgo) { return Text(Read(Read(wgo,"Definition"),"interactionType"))=="Chest"; }
        static bool IsShared(object zone,object wgo)
        {
            return Many(Read(zone,"MultiInventoryWgoDatas")).Cast<object>().Any(x=>ReferenceEquals(x,wgo));
        }
        bool Supplier(object z,object zone)
        {
            object station=Read(z,"AttachedWgoData");
            string id=Text(Read(station,"id"));
            return Text(Read(z,"ZombieType"))=="Caretaker" && Flag(Read(z,"isTempObject"))==false
                && (id=="zombie_supplier_station" || id=="zombie_supplier_station_mini")
                && ReferenceEquals(Read(z,"WorldZoneData"),zone) && Usable(station,zone);
        }
        bool Idle(object z,object zone)
        {
            if(!Supplier(z,zone) || Flag(Read(z,"HasCaretakerExecutingOrder"))!=false
                || Read(z,"CaretakerExecutingOrder")!=null || !Empty(Read(z,"CaretakerPortableItem"))
                || Flag(Read(Read(z,"MovementComponent"),"IsMoving"))!=false || Flag(Read(z,"IsWorking"))==true) return false;
            switch(Text(Read(z,"CaretakerState"))) {
                case "OnStation": case "Idle": case "WaitingForOrder": case "WaitForOrder":
                case "WaitingForTask": case "WaitForTask": return true;
                default: return false;
            }
        }

        // The dashboard is a hint. Re-read the current batch, ownership and physical
        // stock before dispatch, at pickup and at the destination, bypassing its cache.
        long LiveMissing(Trip t)
        {
            Worker w=t.Producer;
            if(!Usable(w.StationObject,t.Zone) || !ReferenceEquals(Read(w.Zombie,"AttachedWgoData"),w.StationObject)
                || !ReferenceEquals(Read(w.Component,"CurrentCraftElement"),w.Element)
                || !ReferenceEquals(Read(w.Component,"CraftableObject"),w.Craftable)
                || !ReferenceEquals(Read(w.Craftable,"WorldZoneData") ?? Read(w.StationObject,"WorldZoneData"),t.Zone)
                || Flag(Read(w.Element,"IsFinished"))!=false || Flag(Read(w.Component,"IsPreFinishHeld"))==true
                || Flag(Read(w.Component,"IsFinishDelayed"))==true || Pause(w.Component)==true) return 0;
            bool? elementStarted=Flag(Read(w.Element,"IsStarted")), componentStarted=Flag(Read(w.Component,"IsStarted"));
            if((elementStarted ?? componentStarted)!=false || componentStarted==true) return 0;
            object owner=Read(Read(w.Element,"ParamsData"),"WorkerForParams") ?? Read(w.Craftable,"CraftableAttachedWorker") ?? Read(w.Craftable,"Worker");
            if(!SameWorker(owner,w.Zombie)) return 0;
            var live=new Worker { NotStarted=true };
            ApplyStartReading(w.Component,w.Element,live);
            if(live.F6StartBlock || live.StartStatus=="NotEnoughSpaceInMultiInventory" || MatchingLimits(w).Any()) return 0;
            object def=Read(w.Element,"Def");
            if(def==null || Text(Read(def,"id"))!=w.RecipeId ||
                !ReadNeedList(def,t.ToStation?"needItemsFromWgo":"needItems",t.ToStation,w.Craftable,live)) return 0;
            var need=live.Ingredients.FirstOrDefault(i=>i.Id==t.ItemId && i.Group==false);
            if(need==null) return 0;
            need.Local=MeasureStock(t.ToStation?w.Craftable:t.Zone,t.ToStation).Get(t.ItemId);
            return need.Missing ?? 0;
        }

        // A zone shortfall cannot be reduced by moving items between two stores
        // already counted by MultiInventory. Look up local extra chests/access
        // points by definition only when a real shortage exists.
        IEnumerable<object> ExtraStores()
        {
            if(!ReferenceEquals(storeCatalog,nameBalance)) {
                extraStoreIds.Clear();
                foreach(object def in Many(Read(nameBalance,"wgoDefs"))) {
                    string id=Text(Read(def,"id"));
                    if(id.Length==0 || !(id.EndsWith("_TOP",StringComparison.Ordinal)
                        || (Text(Read(def,"interactionType"))=="Chest" && Flag(Read(def,"OpenInMultiInventory"))==false))) continue;
                    extraStoreIds.Add(id);
                }
                storeCatalog=nameBalance;
            }
            if(extraStores==null) {
                extraStores=new List<object>();
                foreach(string id in extraStoreIds) {
                    var entries=((WorldData)world).GetWgoDataList(id);
                    if(entries!=null) foreach(object entry in entries) if(entry!=null) extraStores.Add(entry);
                }
            }
            foreach(object store in extraStores) yield return store;
        }
        // Exclude the current order when validating a trip. A pending delivery
        // to the same inventory or shared pool must never trigger a second run.
        long Reserved(object zone,Trip t,object own)
        {
            IEnumerable orders=Read(zone,"Orders") as IEnumerable;
            if(orders==null) return Int32.MaxValue;
            long total=0;
            foreach(object o in orders) {
                if(!deliveryType.IsInstanceOfType(o) || ReferenceEquals(o,own)) continue;
                int n=Count(Read(o,"Item"),t.ItemId);
                if(n==0) continue;
                object target=Read(o,"TargetWgoData");
                if(target==null || (t.ToStation && ReferenceEquals(target,t.Producer.StationObject))
                    || ReferenceEquals(Data(target),Data(t.Target))
                    || (!t.ToStation && ReferenceEquals(zone,t.Zone) && IsShared(zone,target))) return Int32.MaxValue;
                total+=n;
            }
            return Math.Min(total,Int32.MaxValue);
        }
        int Space(Trip t)
        {
            object target=t.Target;
            if(t.ToStation ? !ReferenceEquals(target,t.Producer.Craftable) : !IsChest(target) || !IsShared(t.Zone,target)) return 0;
            if(!Usable(target,t.Zone) || !Accepts(target,t.Definition) || Data(target)==null
                || Flag(Read(Read(target,"Definition"),"hasRefToOtherWgoInventory"))!=false) return 0;
            return (int)capacity.Invoke(Data(target),new object[]{t.Definition,Int32.MaxValue,true,null,false});
        }
        int Available(Trip t,object source,long reserved)
        {
            if(!Usable(source,t.Zone) || ReferenceEquals(source,t.Producer.StationObject)) return 0;
            object data=Data(source), def=Read(source,"Definition");
            if(data==null || ReferenceEquals(data,Data(t.Target)) || ReferenceEquals(data,Data(t.Producer.Craftable))) return 0;
            bool shared=IsShared(t.Zone,source);
            if(!t.ToStation && (shared || Many(Read(t.Zone,"MultiInventoryWgoDatas")).Cast<object>().Any(x=>ReferenceEquals(data,Data(x))))) return 0;
            if(Flag(Read(def,"hasRefToOtherWgoInventory"))==true) {
                // A local surface entrance is usable only if the underlying store
                // really shares its inventory. The courier walks to the entrance.
                string link=Text(Read(def,"refToOtherWgoInventory"));
                if(link.Length==0 || Text(Read(source,"id"))!=link+"_TOP") return 0;
                object store=getLinkedStore.Invoke(world,new object[]{link}), other=Read(store,"WorldZoneData");
                string zoneId=Text(Read(other,"id"));
                if((zoneId!="conveyor" && zoneId!="conveyor_storage") || ReferenceEquals(other,t.Zone)
                    || !Usable(store,other) || Text(Read(store,"id"))!=link || !ReferenceEquals(Data(store),data)
                    || !Accepts(store,t.Definition)) return 0;
                reserved+=Reserved(other,t,null);
            } else {
                if(!shared && (!IsChest(source) || Flag(Read(def,"OpenInMultiInventory"))!=false)) return 0;
                if(!Accepts(source,t.Definition)) return 0;
            }
            int have=(int)countItem.Invoke(data,new object[]{t.ItemId,null,false});
            return (int)Math.Max(0L,have-reserved);
        }

        static bool EligibleProducer(Worker w)
        {
            return w.RecipeComplete && w.Element!=null && !w.F6StartBlock && w.Status!=State.Moving
                && w.Status!=State.Waiting && w.Native!="WaitingForOutput" && w.Native!="CanNotPutItemToInventory"
                && w.Native!="Paused" && w.Native!="FailedToFindPath" && w.StartStatus!="NotEnoughSpaceInMultiInventory";
        }
        Trip Plan(object z,object zone)
        {
            var shared=Read(zone,"MultiInventoryWgoDatas") as IEnumerable;
            if(shared==null) return null;
            foreach(Worker w in workers) {
                if(!EligibleProducer(w) || !ReferenceEquals(Read(w.StationObject,"WorldZoneData"),zone)) continue;
                foreach(Ingredient i in Shortages(w)) {
                    object def;
                    if(!itemDefs.TryGetValue(i.Id,out def)) continue;
                    var t=new Trip {Producer=w,Zone=zone,Courier=z,ItemId=i.Id,Definition=def,ToStation=i.FromStation};
                    if(PorterIncoming(t)) continue;
                    long missing=Math.Min(LiveMissing(t),(int)Read(def,"stackCount"));
                    if(missing<=0) continue;
                    IEnumerable<object> targets=t.ToStation ? new[]{w.Craftable} : shared.Cast<object>();
                    int limit=0;
                    object destination=null;
                    foreach(object target in targets) {
                        t.Target=target;
                        int room=(int)Math.Min(missing,Space(t));
                        if(room>limit) { limit=room; destination=target; }
                        if(limit==missing) break;
                    }
                    if(destination==null) continue;
                    t.Target=destination;
                    long reserved=Reserved(zone,t,null);
                    if(reserved>=Int32.MaxValue) continue;
                    IEnumerable<object> sources=t.ToStation ? shared.Cast<object>().Concat(ExtraStores()) : ExtraStores();
                    foreach(object source in sources) {
                        int amount=Math.Min(limit,Available(t,source,reserved));
                        if(amount>t.Count) { t.Source=source; t.Count=amount; }
                        if(t.Count==limit) break;
                    }
                    if(t.Count>0) return t;
                }
            }
            return null;
        }

        static void AfterFindOrder(object __instance)
        {
            Plugin p=dispatcher;
            if(p==null || p.dispatching || !p.DeliveriesEnabled || !p.InSession() || !p.DispatchEnabled) return;
            try {
                object zone=Read(__instance,"WorldZoneData");
                if(zone==null || p.scannedZones.Contains(zone) || !p.Idle(__instance,zone)
                    || !p.workers.Any(w=>ReferenceEquals(w.Zombie,__instance))) return;
                p.dispatching=true;
                try {
                    if(p.findOrder.Invoke(zone,new[]{__instance})!=null) return;
                    object system=Read(p.mainType,"ZombieSystemData");
                    Worker engineer=p.workers.First(w=>w.Id==p.engineerId);
                    if(system==null || !ReferenceEquals(engineer.Zombie,p.getZombie.Invoke(system,new[]{Read(engineer.Zombie,"UniqueId")}))) return;
                    p.scannedZones.Add(zone);
                    p.RemoveAbandoned(zone,system);
                    Trip trip=p.Plan(__instance,zone);
                    if(trip==null) return;
                    if(p.Assign(trip)) p.scannedZones.Remove(zone); // other items may have a free courier too
                } finally { p.dispatching=false; }
            } catch(Exception ex) { p.Warn("delivery dispatch",ex); }
        }
        void RemoveAbandoned(object zone,object system)
        {
            foreach(object order in Many(Read(zone,"Orders")).Cast<object>().Where(IsOurs).ToArray()) {
                object executor=Read(order,"ExecutorUniqueId");
                object z=executor==null || Flag(Read(executor,"IsEmpty"))==true ? null : getZombie.Invoke(system,new[]{executor});
                if(z==null || !ReferenceEquals(Read(z,"CaretakerExecutingOrder"),order))
                    RemoveTrip(zone,order);
            }
        }
        void RemoveTrip(object zone,object order)
        {
            trips.Remove(ObjectId(order));
            if(zone!=null && Many(Read(zone,"Orders")).Cast<object>().Any(o=>ReferenceEquals(o,order)))
                removeOrder.Invoke(zone,new[]{Read(order,"UniqueId")});
        }
        bool Assign(Trip t)
        {
            object z=t.Courier, previous=Read(z,"caretakerExecutingOrder");
            // This Item describes the request only. Only native pickup can supply cargo.
            object request=newItem.Invoke(new object[]{t.ItemId,t.Count});
            object order=newDelivery.Invoke(new[]{Read(t.Target,"UniqueId"),request});
            string id=DeliveryMarker+Guid.NewGuid().ToString("D").Substring(DeliveryMarker.Length);
            Set(order,"uniqueId",newId.Invoke(new object[]{id}));
            bool started=false;
            try {
                placeOrder.Invoke(t.Zone,new[]{order});
                if(!Idle(z,t.Zone) || !ReferenceEquals(Read(order,"TargetWgoData"),t.Target)
                    || !Many(Read(t.Zone,"Orders")).Cast<object>().Any(o=>ReferenceEquals(o,order))) return false;
                Set(z,"caretakerExecutingOrder",Read(order,"UniqueId"));
                Set(order,"ExecutorUniqueId",Read(z,"UniqueId"));
                if(!ReferenceEquals(Read(z,"CaretakerExecutingOrder"),order)) return false;
                trips.Add(ObjectId(order),t);
                startOrder.Invoke(z,null);
                started=ReferenceEquals(Read(z,"CaretakerExecutingOrder"),order);
                if(started) Logger.LogInfo("ZombieEngineer delivery: assigned "+t.ItemId+" x"+t.Count+" -> "+t.Producer.Station+" courier="+ObjectId(z));
                return started;
            } finally {
                if(!started) {
                    if(GuidId(Read(z,"caretakerExecutingOrder"))==ObjectId(order)) Set(z,"caretakerExecutingOrder",previous);
                    RemoveTrip(t.Zone,order);
                }
            }
        }

        bool InSession()
        {
            if(System.Threading.Thread.CurrentThread.ManagedThreadId!=mainThread) return false;
            try { return world!=null && ReferenceEquals(world,Session()); }
            catch(Exception ex) { Warn("delivery session",ex); return false; }
        }
        bool IsOurs(object order)
        {
            return deliveryType.IsInstanceOfType(order) && ObjectId(order).StartsWith(DeliveryMarker,StringComparison.OrdinalIgnoreCase);
        }
        static Plugin Owner(object order)
        {
            Plugin p=dispatcher;
            if(p==null) return null;
            try { return p.IsOurs(order) && p.InSession() ? p : null; }
            catch(Exception ex) { p.Warn("delivery identity",ex); return null; }
        }
        static bool BeforeCanTake(object __instance,ref bool __result)
        {
            if(Owner(__instance)==null) return true;
            __result=false;
            return false;
        }
        static bool BeforeStale(object __instance,ref bool __result)
        {
            if(Owner(__instance)==null) return true;
            object executor=Read(__instance,"ExecutorUniqueId");
            __result=executor==null || Flag(Read(executor,"IsEmpty"))==true;
            return false;
        }
        Trip CurrentTrip(object order,object zombie)
        {
            Trip t;
            if(!trips.TryGetValue(ObjectId(order),out t) || !ReferenceEquals(zombie,t.Courier)
                || !Supplier(zombie,t.Zone) || !ReferenceEquals(Read(zombie,"CaretakerExecutingOrder"),order)
                || GuidId(Read(order,"ExecutorUniqueId"))!=ObjectId(zombie) || !ReferenceEquals(Read(order,"TargetWgoData"),t.Target)
                || Count(Read(order,"Item"),t.ItemId)!=t.Count || LiveMissing(t)<t.Count || Space(t)<t.Count) return null;
            return t;
        }
        // Keep native pathfinding, pickup timer, removal and return of unused cargo.
        static bool BeforeSource(object __instance) { return Pickup(__instance,true); }
        static bool BeforePickup(object __instance) { return Pickup(__instance,false); }
        static bool Pickup(object z,bool chooseSource)
        {
            Plugin p=dispatcher;
            if(p==null) return true;
            object order=p.Safe(z,"CaretakerExecutingOrder");
            if(Owner(order)==null) return true;
            try {
                Trip t=p.CurrentTrip(order,z);
                object cargo=Read(z,"CaretakerPortableItem");
                if(t!=null && Empty(cargo) && p.Available(t,t.Source,p.Reserved(t.Zone,t,order))>=t.Count) {
                    if(chooseSource) {
                        Set(z,"caretakerCurrentTargetUniqueId",Read(t.Source,"UniqueId"));
                        p.moveToTarget.Invoke(z,null);
                        return false;
                    }
                    if(ReferenceEquals(Read(z,"CaretakerCurrentTarget"),t.Source)) return true;
                }
            } catch(Exception ex) { p.Warn("delivery pickup",ex); }
            try { p.abortPickup.Invoke(z,null); }
            catch(Exception ex) { p.Warn("delivery abort",ex); }
            return false;
        }
        static bool BeforeExecute(object __instance,object __0,ref string __1,ref bool __result)
        {
            Plugin p=Owner(__instance);
            if(p==null) return true;
            __result=false;
            __1="Zombie Engineer: dostawa nieaktualna";
            try {
                if(!p.executorType.IsInstanceOfType(__0)) return false;
                object z=Read(__0,"Zombie");
                Trip t=p.CurrentTrip(__instance,z);
                if(t==null || !ReferenceEquals(Read(z,"CaretakerCurrentTarget"),t.Target)
                    || p.Reserved(t.Zone,t,__instance)>=Int32.MaxValue) return false;
                object cargo=Read(z,"CaretakerPortableItem");
                if(Count(cargo,t.ItemId)!=t.Count) return false;
                // Pass the actual carried stack, never the order's request Item.
                // AddItemToInventory decrements it. Vanilla handles the remainder.
                p.addCargo.Invoke(Read(t.Target,"Inventory"),new object[]{cargo,null,false});
                Set(z,"CaretakerPortableItem",cargo);
                int moved=t.Count-Count(cargo,t.ItemId);
                if(moved>0) {
                    __1=null; __result=true;
                    p.Logger.LogInfo("ZombieEngineer delivery: delivered "+t.ItemId+" x"+moved+" -> "+t.Producer.Station);
                }
            } catch(Exception ex) { p.Warn("delivery unload",ex); }
            return false;
        }
        sealed class Stopping { public object Zone,Order; }
        static void BeforeStop(object __instance,out Stopping __state)
        {
            __state=null;
            Plugin p=dispatcher;
            if(p==null) return;
            object order=p.Safe(__instance,"CaretakerExecutingOrder");
            if(Owner(order)!=null) __state=new Stopping { Zone=p.Safe(__instance,"WorldZoneData"), Order=order };
        }
        static void AfterStop(Stopping __state)
        {
            Plugin p=dispatcher;
            if(p==null || __state==null || !p.InSession()) return;
            try { p.RemoveTrip(__state.Zone,__state.Order); }
            catch(Exception ex) { p.Warn("delivery stop",ex); }
        }
    }
}

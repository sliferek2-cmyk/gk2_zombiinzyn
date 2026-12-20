using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using BepInEx.Configuration;

namespace GK2.ZombieEngineer
{
    public sealed partial class Plugin
    {
        static int checks;
        static void Check(bool ok,string name)
        {
            if(!ok) throw new Exception("FAILED: "+name);
            checks++;
        }
        sealed class Fixture
        {
            public Plugin p=new Plugin();
            public WorldZoneData zone=new WorldZoneData();
            public WgoData bench, chest, extra;
            public ZombieWgoData crafter, courier, second;
            public NeedItemData need=new NeedItemData();
            public WgoData Store(string id,int amount,bool shared=false)
            {
                var store=new WgoData {id=id,WorldZoneData=zone};
                store.Definition.id=id;
                store.Definition.OpenInMultiInventory=shared;
                store.Inventory.Data.Inventory.Add(new Item("grain",amount));
                if(shared) zone.MultiInventoryWgoDatas.Add(store);
                WorldData.Objects.Add(store);
                GameBalance.Me.wgoDefs.Add(store.Definition);
                return store;
            }
            public ZombieWgoData Register(WgoData station,string role)
            {
                var z=new ZombieWgoData {AttachedWgoData=station,WorldZoneData=zone,ZombieType=role};
                WorldData.Objects.Add(z);
                MainGame.ZombieSystemData.zombieOnSceneWgoIds.Add(z.UniqueId);
                station.Worker=z;
                station.Definition.interactionType="Work";
                return z;
            }
            public Fixture(bool local=true)
            {
                WorldData.Objects.Clear();
                GameBalance.Me=new GameBalance();
                MainGame.Instance.WorldData=new WorldData();
                MainGame.ZombieSystemData=new ZombieSystemData();
                LazyNetwork.NetworkManager.IsCoopGame=false;
                bench=Store("millstone",local?2:0);
                crafter=Register(bench,"Crafter");
                courier=Register(Store("zombie_supplier_station",0),"Caretaker");
                second=Register(Store("zombie_supplier_station_mini",0),"Caretaker");
                chest=Store("shared",local?8:2,true);
                extra=Store("other",local?0:8);
                bench.Craft=new CraftComponent {CraftableObject=bench};
                var def=bench.Craft.CurrentCraftElement.Def;
                (local?def.needItemsFromWgo:def.needItems).Add(need);
                p.world=MainGame.Instance.WorldData;
                p.mainType=typeof(MainGame); p.networkType=typeof(LazyNetwork);
                p.systemType=typeof(ZombieSystemData); p.zombieType=typeof(ZombieWgoData);
                p.guidType=typeof(SGuid); p.craftType=typeof(CraftComponent); p.needType=typeof(NeedItemData);
                p.balanceType=typeof(GameBalance); p.wgoType=typeof(WgoData);
                p.getZombie=p.systemType.GetMethod("GetZombie");
                p.ready=true; p.mainThread=Thread.CurrentThread.ManagedThreadId;
                p.interval=new ConfigEntry<float>{Value=2};
                p.notifications=new ConfigEntry<bool>{Value=false};
                p.porterDeliveries=new ConfigEntry<bool>{Value=true};
                p.deliveries=new ConfigEntry<bool>{Value=true}; p.modEnabled=new ConfigEntry<bool>{Value=true};
                p.engineerId=crafter.UniqueId.Id;
                p.BindLeaves();
                p.InstallDeliveries(Assembly.GetExecutingAssembly());
                p.Refresh(p.world);
            }
            public void Dispatch() {AfterFindOrder(courier);}
            public void Skip(string label) {Dispatch(); Check(!courier.started,label);}
            public void Arrive()
            {
                Dispatch();
                Check(courier.started && !BeforeSource(courier) && courier.MovementComponent.IsMoving,"native movement");
                courier.MovementComponent.IsMoving=false;
            }
            public void PickupCargo()
            {
                Arrive();
                Check(BeforePickup(courier),"allow native pickup");
                courier.CaretakerTryPickUpFromInventory(1);
            }
            public bool Unload()
            {
                bool result=false;
                string msg=null;
                bool vanilla=BeforeExecute(courier.CaretakerExecutingOrder,new ZombieCaretakerOrderExecutor {Zombie=courier},ref msg,ref result);
                Check(!vanilla,"no second execution");
                return result;
            }
            public void Stop()
            {
                Stopping stopping;
                BeforeStop(courier,out stopping);
                courier.CaretakerTryStopOrderExecution();
                AfterStop(stopping);
                Check(zone.Orders.Count==0 && p.trips.Count==0,"release reservation");
            }
        }

        public static void Main()
        {
#if HARMONYX
            RunPatched();
#else
            var f=new Fixture();
            Check(f.p.Monitoring && f.p.DispatchEnabled,"closed F9, notifications off");
            f.Dispatch();
            Check(f.courier.started && f.zone.Orders.Single().Item.Count==3,"5 required, 2 present, 3 ordered");
            Check(f.chest.Stock==8 && f.bench.Stock==2 && f.courier.CaretakerPortableItem==null,"no instant transfer");
            AfterFindOrder(f.second);
            Check(!f.second.started && f.zone.Orders.Count==1,"no duplicate");
            Check(!BeforeSource(f.courier) && f.courier.CaretakerCurrentTarget==f.chest,"walk to chest");
            Check(BeforePickup(f.courier),"native pickup");
            f.courier.CaretakerTryPickUpFromInventory(1);
            Check(f.Unload() && f.bench.Stock==5 && f.chest.Stock==5 && f.courier.CaretakerPortableItem.IsEmpty,"real cargo conserved");
            Check(!f.Unload() && f.bench.Stock==5,"cannot unload twice");
            f.Stop();
            f=new Fixture(false);
            f.PickupCargo();
            Check(f.Unload() && f.chest.Stock==5 && f.extra.Stock==5 && f.bench.Stock==0,"refill shared inventory");
            f.Stop();
            f=new Fixture(false);
            f.extra.Inventory.Data=f.chest.Inventory.Data;
            f.Skip("no loop through alias");
            f=new Fixture(false);
            f.extra.Definition.OpenInMultiInventory=true;
            f.Skip("suspended storage");
            f=new Fixture(false);
            f.extra.WorldZoneData=new WorldZoneData();
            f.Skip("no remote pickup");
            f=new Fixture(false);
            var depot=f.Store("depot",8);
            depot.WorldZoneData=new WorldZoneData {id="conveyor"};
            f.extra.id=f.extra.Definition.id="depot_TOP";
            f.extra.Definition.hasRefToOtherWgoInventory=true;
            f.extra.Definition.refToOtherWgoInventory="depot";
            f.extra.Inventory=depot.Inventory;
            f.PickupCargo();
            Check(f.Unload() && depot.Stock==5 && f.chest.Stock==5,"verified surface access");
            f=new Fixture();
            AfterFindOrder(f.second);
            Check(f.second.started,"mini supplier station");
            f=new Fixture();
            f.courier.ZombieType="Free"; f.Skip("free role");
            f.courier.ZombieType="Porter"; f.Skip("porter");
            f.courier.ZombieType="Caretaker";
            f.courier.AttachedWgoData.id="porter_station_sawmill"; f.Skip("wrong station");
            f.courier.AttachedWgoData.id="zombie_supplier_station";
            f.courier.MovementComponent.IsMoving=true; f.Skip("moving");
            f.courier.MovementComponent.IsMoving=false;
            f.courier.CaretakerState=CaretakerState.WaitingOtherCaretakersOnInventory; f.Skip("waiting on another worker");
            f.courier.CaretakerState=CaretakerState.OnStation;
            f.courier.CaretakerPortableItem=new Item("other",1); f.Skip("loaded");
            f.courier.CaretakerPortableItem=null;
            f.zone.native=new OrderBase(); f.Skip("native priority");
            f.zone.Orders.Add(f.zone.native); f.courier.caretakerExecutingOrder=f.zone.native.UniqueId;
            f.zone.native=null; f.Skip("already assigned");
            Check(BeforeSource(f.courier) && BeforePickup(f.courier),"foreign hooks pass through");
            f=new Fixture();
            f.p.deliveries.Value=false; f.Skip("switch");
            f.p.deliveries.Value=true; f.p.engineerId="missing"; f.Skip("unregistered engineer");
            f.p.engineerId=f.crafter.UniqueId.Id; LazyNetwork.NetworkManager.IsCoopGame=true; f.Skip("co-op");
            LazyNetwork.NetworkManager.IsCoopGame=false; MainGame.Instance.WorldData=new WorldData(); f.Skip("different save");
            f=new Fixture(); f.need.IsGroup=true; f.Skip("unknown variant");
            f=new Fixture(); f.bench.Craft.IsStarted=true; f.Skip("started since refresh");
            f=new Fixture(); f.bench.Craft.CurrentCraftElement.IsFinished=true; f.Skip("finished");
            f=new Fixture(); f.bench.Craft.paused=true; f.Skip("paused");
            f=new Fixture(); f.p.workers.Single(w=>w.Zombie==f.crafter).F6StartBlock=true; f.Skip("F6 block");
            f=new Fixture(); f.chest.IsHidden=true; f.Skip("hidden");
            f=new Fixture(); f.chest.Definition.inventoryBlackList.allowed=true; f.Skip("source filter");
            f=new Fixture(); f.bench.Definition.inventoryWhiteList.allowed=false; f.Skip("destination filter");
            f=new Fixture(); f.bench.Inventory.Data.room=0; f.Skip("full target");
            f=new Fixture(); f.chest.Inventory.Data.Inventory.Clear(); f.Skip("no stock");
            f=new Fixture(); f.bench.Inventory.Data.room=1; f.Dispatch();
            Check(f.zone.Orders.Single().Item.Count==1,"free space");
            f=new Fixture(); GameBalance.Me.itemDefs[0].stackCount=2; f.Dispatch();
            Check(f.zone.Orders.Single().Item.Count==2,"stack size");
            f=new Fixture(); f.zone.Orders.Add(new DeliveryOrder(f.extra.UniqueId,new Item("grain",7))); f.Dispatch();
            Check(f.courier.CaretakerExecutingOrder.Item.Count==1,"reserved elsewhere");
            f=new Fixture(); f.zone.Orders.Add(new DeliveryOrder(f.bench.UniqueId,new Item("grain",3))); f.Skip("already incoming");
            f=new Fixture(); f.Arrive(); f.chest.Inventory.Data.Inventory.Clear();
            Check(!BeforePickup(f.courier) && f.courier.aborted && f.bench.Stock==2,"lost source abort");
            f=new Fixture(); f.Arrive(); BuildMoveHelper.moved=f.bench.UniqueId;
            Check(!BeforePickup(f.courier) && f.courier.aborted,"moved station");
            f=new Fixture(); f.PickupCargo(); f.bench.Craft.CurrentCraftElement=new CraftElement();
            Check(!f.Unload() && f.courier.CaretakerPortableItem.Count==3 && f.bench.Stock==2,"new batch, keep cargo for native return");
            f=new Fixture(); f.PickupCargo(); f.bench.Inventory.Data.room=0;
            Check(!f.Unload() && f.courier.CaretakerPortableItem.Count==3,"no space on arrival");
            f=new Fixture(); f.PickupCargo(); f.p.deliveries.Value=false;
            Check(f.Unload(),"finish active trip when disabled");
            f=new Fixture(); f.PickupCargo(); f.p.ResetDeliveries();
            Check(!f.Unload() && f.courier.CaretakerPortableItem.Count==3,"reloaded job without plan");
            f=new Fixture();
            f.bench.Craft.CurrentCraftElement.Def.needItemsFromWgo.Add(new NeedItemData { id="salt",count=2 });
            GameBalance.Me.itemDefs.Add(new ItemDef { id="salt" });
            f.chest.Inventory.Data.Inventory.Add(new Item("salt",3));
            f.p.nameBalance=null;
            f.p.Refresh(f.p.world);
            f.Dispatch(); AfterFindOrder(f.second);
            Check(f.zone.Orders.Count==2 && f.courier.CaretakerExecutingOrder.Item.id=="grain"
                && f.second.CaretakerExecutingOrder.Item.id=="salt","two couriers for independent ingredients");
            f.p.Refresh(f.p.world);
            Check(f.p.trips.Count==2 && f.p.DeliveryFor(f.p.workers.Single(w=>w.Zombie==f.crafter)).Contains("salt"),"active trips visible after refresh");
            f=new Fixture(false);
            f.Store("second_chest",0,true);
            f.Dispatch(); AfterFindOrder(f.second);
            Check(f.zone.Orders.Count==1 && !f.second.started,"shared deficit reserved across all destinations");
            f=new Fixture(); f.Arrive();
            WorldData.Objects.Remove(f.chest);
            Check(!BeforePickup(f.courier) && f.courier.aborted,"destroyed source");
            f=new Fixture(); WorldData.Objects.Remove(f.crafter); f.Skip("engineer disappeared since refresh");
            f=new Fixture(); f.bench.Inventory.Data.Inventory[0].Count=5; f.Skip("supplied since refresh");
            f=new Fixture(); f.bench.Craft.CurrentCraftElement.Def.needItemsFromWgo.Add(new NeedItemData {count=2});
            f.p.Refresh(f.p.world); f.Dispatch();
            Check(f.courier.CaretakerExecutingOrder.Item.Count==5,"combine repeated requirements");
            f=new Fixture(); f.Dispatch(); f.courier.CaretakerTryStopOrderExecution();
            f.p.Refresh(f.p.world); AfterFindOrder(f.second);
            Check(f.zone.Orders.Count==1 && f.second.started && f.p.trips.Count==1,"replace abandoned reservation");
            RunPorterTests();
            RunLeavesTests();
            RunRosterTests();
            Check(BepInEx.Log.Warnings.Count==0,String.Join("\n",BepInEx.Log.Warnings.ToArray()));
            f=new Fixture(); f.courier.fail=true; f.Dispatch();
            Check(f.zone.Orders.Count==0 && !f.courier.HasCaretakerExecutingOrder && f.p.trips.Count==0,"rollback failed start");
            Check(BepInEx.Log.Warnings.Count==1 && BepInEx.Log.Warnings[0].Contains("Test start failure"),"expected failure logged");
            RunLeavesFailureTests();
            Console.WriteLine("OK: "+checks+" checks");
#endif
        }
#if HARMONYX
        static bool restockSawOrder;
        static void RestockObserver(ZombieWgoData __instance) { restockSawOrder=__instance.HasCaretakerExecutingOrder; }
        static void RunPatched() {
            // Install a competing postfix first to exercise ordering independently of load order.
            var stock=new HarmonyLib.Harmony("pl.smartstock.gk2");
            stock.Patch(typeof(ZombieWgoData).GetMethod("CaretakerTryGetNewOrder"),
                postfix:new HarmonyLib.HarmonyMethod(typeof(Plugin).GetMethod("RestockObserver",Members)));
            var f=new Fixture();
            var z=f.courier;
            Check(f.p.DispatchEnabled,"hooks installed");
            z.CaretakerTryGetNewOrder();
            Check(z.started && f.zone.Orders.Single().Item.Count==3,"dispatch patched");
            Check(restockSawOrder,"production before optional restock");
            var order=(DeliveryOrder)z.CaretakerExecutingOrder;
            var foreign=new DeliveryOrder(f.chest.UniqueId,new Item("grain",2));
            Check(foreign.CanBeTakenBy(z) && !foreign.IsStaleWorkbenchDelivery(),"foreign order unaffected");
            Check(!order.CanBeTakenBy(f.second) && !order.IsStaleWorkbenchDelivery(),"private order");
            z.CaretakerTryMoveToNearestInventoryWithRequiredItemCountToPickUp();
            Check(z.MovementComponent.IsMoving && z.CaretakerCurrentTarget==f.chest,"move patched");
            z.MovementComponent.IsMoving=false;
            z.CaretakerTryPickUpFromInventory(1);
            string msg;
            Check(order.TryExecuteOrder(new ZombieCaretakerOrderExecutor {Zombie=z},out msg),"unload patched");
            Check(f.bench.Stock==5 && f.chest.Stock==5,"stock");
            z.CaretakerTryStopOrderExecution();
            Check(f.zone.Orders.Count==0 && f.p.trips.Count==0,"stop patched");
            f.p.RemoveDeliveries();
            Check(order.CanBeTakenBy(f.second),"unpatch");
            z.CaretakerTryGetNewOrder();
            Check(!restockSawOrder,"other postfix remains installed");
            stock.UnpatchSelf();
            RunPatchedPorter();
            Console.WriteLine("OK HarmonyX: "+checks+" checks");
        }
#endif
    }
}

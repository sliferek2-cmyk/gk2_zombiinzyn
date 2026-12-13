using System;
using System.Linq;
using UnityEngine;

namespace GK2.ZombieEngineer
{
    public sealed partial class Plugin
    {
        sealed class Vineyard
        {
            public Fixture f=new Fixture(false);
            public Plugin P {get{return f.p;}}
            public WorldZoneData origin=new WorldZoneData {id="vineyard"};
            public WgoData source,home;
            public ZombieWgoData z;
            public int Grapes(Inventory inv) {return inv.Data.GetTotalCountInInventory("grape",null,false);}
            public int Cellar {get{return Grapes(f.chest.Inventory);}}
            public int Farm {get{return Grapes(source.Inventory);}}
            public int Bag {get{return Grapes(z.porterInventory);}}
            public Worker Producer {get{return P.workers.Single(w=>w.Zombie==f.crafter);}}
            public Vineyard() {
                f.zone.id="vineyard_basement";
                f.need.id="grape"; f.need.count=6;
                f.bench.id="vine_press";
                f.chest.Inventory.Data.Inventory.Add(new Item("grape",4));
                GameBalance.Me.itemDefs.Add(new ItemDef {id="grape"});
                source=f.Store("farm_chest",0);
                source.Definition.OpenInMultiInventory=true;
                source.WorldZoneData=origin;
                source.Inventory.Data.Inventory.Add(new Item("grape",10));
                origin.MultiInventoryWgoDatas.Add(source);
                z=Porter();
                home=z.AttachedWgoData;
                P.nameBalance=null;
                P.storeCatalog=null;
                P.chestBalance=null;
                Check(P.porterReady,"porter hooks loaded");
            }
            public ZombieWgoData Porter() {
                var station=f.Store("porter_station_vineyard",0);
                station.WorldZoneData=origin;
                var porter=f.Register(station,"Porter");
                porter.WorldZoneData=origin;
                return porter;
            }
            public void Tick() { P.Refresh(P.world); }
            public void Start() {AfterPorterCheck(z,false); Tick();}
            public void Skip(string label) {
                int previous=z.atStation;
                Start();
                Check(P.porterRuns.Count==0 && Farm==10 && z.atStation==previous,label);
            }
            public void Arrive(bool success=true) {
                var move=z.MovementComponent;
                z.Position=move.goal;
                move.status=MovementComponent.Status.None;
                move.Completion=success?"Success":"Fail";
                Tick();
            }
        }
        static void RunPorterTests()
        {
            var v=new Vineyard();
            v.Tick();
            Check(v.P.porterRuns.Count==0 && v.Producer.PorterNote.Contains("Winnica"),"await ordinary dispatch");
            var second=v.Porter();
            second.AttachedWgoData.Position=new Vector3(15,0,0);
            AfterPorterCheck(second,false);
            v.Start();
            Check(v.P.porterRuns.Count==1 && v.Bag==2 && v.Farm==8 && v.Cellar==4,"one porter for two missing grapes");
            Check(v.z.atStation==0 && v.z.backpack && v.home.anim=="path_anim" && v.z.MovementComponent.goal.x==25,"own station route");
            Check(v.P.DeliveryFor(v.Producer).Contains("Winnica → Piwnica winnicy") && v.P.DeliveryFor(v.Producer).Contains("× 2"),"F9 source and destination");
            v.Tick();
            Check(v.Cellar==4 && v.Bag==2 && !BeforePorterAction(v.z) && BeforePorterAction(second),"path building, private hooks");
            v.z.MovementComponent.status=MovementComponent.Status.Moving;
            v.Tick();
            Check(v.Cellar==4 && v.Bag==2,"no early unload");
            v.Arrive();
            Check(v.Cellar==6 && v.Farm==8 && v.Bag==0 && v.z.MovementComponent.goal.x==3,"unload and return");
            v.Arrive();
            Check(v.P.porterRuns.Count==0 && v.z.atStation==1 && !v.z.backpack && v.z.Position.x==0 && v.home.anim=="with_zombie","release station");
            v.Start();
            Check(v.P.porterRuns.Count==0 && v.Cellar==6 && v.Farm==8,"no repeats");
            v=new Vineyard(); v.z.atStation=0; v.Skip("away on ordinary trip");
            v=new Vineyard(); v.z.movingToTarget=1; v.Skip("ordinary trip pending");
            v=new Vineyard(); v.z.MovementComponent.status=MovementComponent.Status.PathBuilding; v.Skip("ordinary path pending");
            v=new Vineyard(); v.z.porterInventory.Data.Inventory.Add(new Item("other",1)); v.Skip("full hands");
            v=new Vineyard(); v.home.id="porter_station_conveyor_storage"; v.Skip("factory");
            v=new Vineyard(); v.source.WorldId="Town"; v.Skip("different scene");
            v=new Vineyard(); v.source.IsHidden=true; v.Skip("hidden");
            v=new Vineyard(); v.source.Definition.inventoryBlackList.allowed=true; v.Skip("filtered chest");
            v=new Vineyard(); v.f.chest.Inventory.Data.room=0; v.Skip("full cellar");
            v=new Vineyard(); v.origin.IsActive=false; v.Skip("inactive warehouse");
            v=new Vineyard(); v.f.need.IsGroup=true; v.Skip("ambiguous ingredient");
            v=new Vineyard(); v.P.porterDeliveries.Value=false; v.Skip("porter option");
            v=new Vineyard(); v.P.deliveries.Value=false; v.Skip("delivery option");
            v=new Vineyard(); v.P.engineerId=""; v.Skip("no engineer");
            v=new Vineyard(); LazyNetwork.NetworkManager.IsCoopGame=true; v.Skip("co-op");
            v=new Vineyard(); v.f.extra.Inventory.Data.Inventory.Add(new Item("grape",5));
            v.Skip("local supplier priority");
            v.f.Dispatch();
            Check(v.f.courier.started,"local delivery remains available");
            v=new Vineyard(); v.f.zone.Orders.Add(new DeliveryOrder(v.f.chest.UniqueId,new Item("grape",2))); v.Skip("pending local order");
            v=new Vineyard(); v.origin.Orders.Add(new DeliveryOrder(v.home.UniqueId,new Item("grape",10))); v.Skip("reserved source");
            v=new Vineyard(); v.Porter().porterInventory.Data.Inventory.Add(new Item("grape",2)); v.Skip("ordinary cargo incoming");
            v=new Vineyard(); v.Porter().porterInventory.Data.Inventory.Add(new Item("grape",2));
            GameBalance.Me.porterStationDefs[0].customTargets.Add(v.f.chest.id); v.Skip("custom target already supplied");
            v=new Vineyard(); v.Porter().porterInventory.Data.Inventory.Add(new Item("grape",1)); v.Start();
            Check(v.Bag==1 && v.Farm==9,"only unreserved missing amount");
            v=new Vineyard(); v.Tick(); v.Producer.F6StartBlock=true;
            AfterPorterCheck(v.z,false); v.P.RefreshPorters();
            Check(v.Farm==10 && v.P.porterRuns.Count==0,"F6 start block");
            v=new Vineyard(); v.z.MovementComponent.fail=true; v.Skip("rejected start");
            v.z.MovementComponent.fail=false; v.Skip("path retry cooldown");
            v=new Vineyard(); v.origin.Definition.porterEndPoint=""; v.Skip("no native route");
            v=new Vineyard(); v.Start(); v.Arrive(false);
            Check(v.Farm==10 && v.Cellar==4 && v.Bag==0 && v.z.atStation==1 && v.P.porterRuns.Count==0,"failed path returns stock");
            v=new Vineyard(); v.Start(); v.f.chest.Inventory.Data.Inventory.Add(new Item("grape",1)); v.Arrive();
            Check(v.Cellar==6 && v.Bag==1,"player delivered one, retain surplus");
            v.Arrive();
            Check(v.Farm==9 && v.Bag==0,"return surplus on arrival at station");
            v=new Vineyard(); v.Start(); v.f.bench.Craft.CurrentCraftElement=new CraftElement(); v.Arrive(); v.Arrive();
            Check(v.Cellar==4 && v.Farm==10,"batch changed");
            v=new Vineyard(); v.Start(); v.f.chest.Inventory.Data.room=0; v.Arrive(); v.Arrive();
            Check(v.Cellar==4 && v.Farm==10,"destination filled on trip");
            v=new Vineyard(); v.Start(); v.f.chest.Inventory.accept=1; v.Arrive(); v.Arrive();
            Check(v.Cellar==5 && v.Farm==9 && v.Bag==0,"partial insertion");
            v=new Vineyard(); v.z.porterInventory.Data.room=1; v.Start();
            Check(v.Farm==9 && v.Bag==1,"backpack capacity");
            v=new Vineyard(); v.Start(); v.P.deliveries.Value=false; v.P.porterDeliveries.Value=false;
            Check(v.P.Monitoring,"finish even when toggled off");
            v.Arrive(); v.Arrive();
            Check(v.Cellar==6 && v.P.porterRuns.Count==0 && !v.P.Monitoring,"finished disabled");
            v=new Vineyard(); v.Start(); v.z.MovementComponent.pathRequestId++;
            Check(BeforePorterAction(v.z),"external replacement path is not intercepted");
            v.Arrive();
            Check(v.Cellar==4 && v.Bag==2 && v.P.porterRuns.Count==0,"replacement path cannot deliver");
            v=new Vineyard(); v.Start(); v.P.ResetDeliveries();
            Check(v.P.porterRuns.Count==0 && BeforePorterAction(v.z) && v.Bag==2 && v.Cellar==4,"no stale plan after reset");
            v=new Vineyard(); v.f.bench.Craft.CurrentCraftElement.Def.needItems.Clear();
            v.f.bench.Craft.CurrentCraftElement.Def.needItemsFromWgo.Add(v.f.need);
            v.f.chest.Inventory.Data.Inventory.Clear();
            v.Start(); v.Arrive();
            Check(v.Grapes(v.f.bench.Inventory)==6 && v.Farm==4,"station-specific input");
            v=new Vineyard(); var other=v.f.Store("winery",0);
            other.WorldZoneData=v.origin; other.Craft=new CraftComponent {CraftableObject=other};
            other.Craft.CurrentCraftElement.Def.needItems.Add(new NeedItemData {id="grape",count=10});
            v.f.Register(other,"Crafter").WorldZoneData=v.origin;
            v.Skip("protect source production");
        }
#if HARMONYX
        static void RunPatchedPorter()
        {
            var v=new Vineyard();
            v.z.nativeTrip=true; v.z.PorterCheckDeliveryStart(); v.Tick();
            Check(v.P.porterRuns.Count==0,"ordinary game trip gets priority");
            v.z.nativeTrip=false; v.z.PorterCheckDeliveryStart(); v.Tick();
            Check(v.P.porterRuns.Count==1 && v.Bag==2,"patched porter dispatch");
            v.z.PorterCheckDeliveryStart();
            v.z.PorterOnPathComplete(v.z.MovementComponent);
            Check(v.z.checks==2 && v.z.arrivals==0,"intercept only special trip");
            v.Arrive(); v.Arrive();
            v.z.PorterOnPathComplete(v.z.MovementComponent);
            Check(v.z.arrivals==1 && v.Cellar==6,"ordinary behavior restored");
            v.f.chest.Inventory.Data.Inventory.Last().Count=0;
            v.z.PorterCheckDeliveryStart(); v.Tick();
            var save=new GameSave {WorldData=new WorldData()};
            save.PrepareToSave(new SaveSlotData());
            Check(save.saved && v.Bag==2,"leave other saves alone");
            save.WorldData=MainGame.Instance.WorldData;
            save.saved=false;
            save.PrepareToSave(new SaveSlotData());
            Check(save.saved && v.Bag==0 && v.Farm==8 && v.P.porterRuns.Count==0 && v.z.atStation==1,
                "cancel in-flight special delivery before saving");
            v.P.RemoveDeliveries();
            Check(BepInEx.Log.Warnings.Count==0,"no unexpected warnings");
        }
#endif
    }
}

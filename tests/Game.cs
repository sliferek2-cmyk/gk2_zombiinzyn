// Small in-memory model of the API used by F9. Native movement, pathfinding
// and saving are deliberately not emulated.
using System;
using System.Collections.Generic;
using System.Linq;

public class SGuid {
    public string Id;
    public SGuid(string id) { Id=id; }
    public bool IsEmpty {get{return String.IsNullOrEmpty(Id);}}
}
public class ItemDef { public string id="grain"; public int stackCount=20; }
public class ItemFilter { public bool allowed; public bool Contains(ItemDef d) {return allowed;} }
public class Item {
    public string id;
    public int Count, room=100;
    public List<Item> Inventory=new List<Item>();
    public Item(string name,int n) {id=name; Count=n;}
    public bool IsEmpty {get{return Count<=0;}}
    public int GetTotalCountInInventory(string key,Item ignored,bool mode) {
        return Inventory.Where(x=>x.id==key).Sum(x=>x.Count);
    }
    public int CanAddItemCountToInventory(ItemDef d,int n,bool a,Item b,bool c) {return room;}
}
public class Inventory {
    public Item Data=new Item("root",1);
    public bool AddItemToInventory(Item item,Item other,bool flag) {
        int n=Math.Min(Data.room,item.Count);
        Data.Inventory.Add(new Item(item.id,n));
        item.Count-=n;
        Data.room-=n;
        return item.IsEmpty;
    }
}
public class WGODef {
    public string id,interactionType="Chest",refToOtherWgoInventory;
    public bool isFuelContainer,hasRefToOtherWgoInventory,OpenInMultiInventory;
    public ItemFilter inventoryWhiteList=new ItemFilter {allowed=true}, inventoryBlackList=new ItemFilter();
}
public class WgoData {
    public SGuid UniqueId=new SGuid(Guid.NewGuid().ToString());
    public string id;
    public bool IsHidden,isTempObject;
    public WorldZoneData WorldZoneData;
    public Inventory Inventory=new Inventory();
    public WGODef Definition=new WGODef();
    public ZombieWgoData Worker;
    public CraftComponent Craft;
    public int Stock {get{return Inventory.Data.GetTotalCountInInventory("grain",null,false);}}
}
public class BuildMoveHelper {
    public static SGuid moved;
    public static bool IsLifted(SGuid id) {return moved==id;}
}
public class NeedItemData { public string id="grain"; public bool IsGroup; public int count=5; }
public class CraftDef {
    public string id="flour";
    public List<NeedItemData> needItems=new List<NeedItemData>(),needItemsFromWgo=new List<NeedItemData>();
}
public class CraftElement { public bool IsStarted,IsFinished; public CraftDef Def=new CraftDef(); }
public class CraftComponent {
    public WgoData CraftableObject;
    public CraftElement CurrentCraftElement=new CraftElement();
    public bool IsStarted,IsPreFinishHeld,IsFinishDelayed,paused;
    public bool IsWorkPausedByMove() {return paused;}
}
public class Movement { public bool IsMoving; }
public enum CaretakerState { OnStation, WaitingOtherCaretakersOnInventory, PickingUpOrderItemFromInventory }
public class ZombieWgoData : WgoData {
    public string ZombieType="Caretaker";
    public Movement MovementComponent=new Movement();
    public WgoData AttachedWgoData;
    public Item CaretakerPortableItem;
    public SGuid caretakerExecutingOrder, caretakerCurrentTargetUniqueId;
    public bool IsWorking,started,aborted,fail;
    public CaretakerState CaretakerState;
    public WgoData CaretakerCurrentTarget {get{return WorldData.Objects.FirstOrDefault(x=>x.UniqueId==caretakerCurrentTargetUniqueId);}}
    public OrderBase CaretakerExecutingOrder {get{return WorldZoneData.Orders.FirstOrDefault(o=>o.UniqueId==caretakerExecutingOrder);}}
    public bool HasCaretakerExecutingOrder {get{return CaretakerExecutingOrder!=null;}}
    public void CaretakerTryGetNewOrder() {}
    public void CaretakerTryStartOrderExecutionOrGoToStation() {if(fail) throw new Exception("Test start failure"); started=true;}
    public void CaretakerTryMoveToCurrentTarget() {MovementComponent.IsMoving=true;}
    public void CaretakerTryMoveToNearestInventoryWithRequiredItemCountToPickUp() {}
    public void CaretakerTryPickUpFromInventory(float delta) {
        Item request=CaretakerExecutingOrder.Item;
        Item stock=CaretakerCurrentTarget.Inventory.Data.Inventory.First(i=>i.id==request.id);
        int n=Math.Min(request.Count,stock.Count);
        stock.Count-=n;
        CaretakerPortableItem=new Item(request.id,n);
        caretakerCurrentTargetUniqueId=CaretakerExecutingOrder.TargetWgoData.UniqueId;
    }
    public void CaretakerTryStopOrderExecution() {caretakerExecutingOrder=null;}
    public void CaretakerAbortPickUpFromMissingInventory() {aborted=true;}
}
public interface IOrderExecutor {}
public class ZombieCaretakerOrderExecutor : IOrderExecutor {public ZombieWgoData Zombie;}
public class OrderBase {
    public SGuid uniqueId=new SGuid(Guid.NewGuid().ToString()),ExecutorUniqueId;
    public SGuid UniqueId {get{return uniqueId;}}
    public WgoData TargetWgoData;
    public Item Item;
    public bool TryExecuteOrder(IOrderExecutor executor,out string message) {message=null; return false;}
}
public class DeliveryOrder : OrderBase {
    public DeliveryOrder(SGuid target,Item item) {
        TargetWgoData=WorldData.Objects.Single(o=>o.UniqueId==target);
        Item=item;
    }
    public bool CanBeTakenBy(ZombieWgoData z) {return true;}
    public bool IsStaleWorkbenchDelivery() {return false;}
}
public class WorldZoneData {
    public string id="yard";
    public List<OrderBase> Orders=new List<OrderBase>();
    public List<WgoData> MultiInventoryWgoDatas=new List<WgoData>();
    public OrderBase native;
    public OrderBase GetOrderForCaretaker(ZombieWgoData z) {return native;}
    public void PlaceNewOrder(OrderBase order) {Orders.Add(order);}
    public void RemoveOrder(SGuid id) {Orders.RemoveAll(o=>o.UniqueId==id);}
}
public class ZombieSystemData {
    public List<SGuid> zombieOnSceneWgoIds=new List<SGuid>();
    public ZombieWgoData GetZombie(SGuid id) {return WorldData.Objects.OfType<ZombieWgoData>().FirstOrDefault(z=>z.UniqueId==id);}
}
public class WorldData {
    public static List<WgoData> Objects=new List<WgoData>();
    public List<WgoData> GetWgoDataList(string id) {return Objects.Where(o=>o.id==id).ToList();}
    public WgoData GetWgoData(SGuid id) {return Objects.FirstOrDefault(o=>o.UniqueId==id);}
    public WgoData GetWgoData(string id) {return Objects.FirstOrDefault(o=>o.id==id);}
}
public class GameBalance {
    public static GameBalance Me;
    public List<ItemDef> itemDefs=new List<ItemDef>{new ItemDef()};
    public List<WGODef> wgoDefs=new List<WGODef>();
}
public class LazyNetwork {
    public static bool IsInitialized=true;
    public static LazyNetwork NetworkManager=new LazyNetwork();
    public bool IsCoopGame;
}
public class MainGame {
    public static MainGame Instance=new MainGame();
    public static MainGame PlayerData=Instance;
    public static ZombieSystemData ZombieSystemData;
    public string gameState="InGame",currentGameSceneId="scene";
    public MainGame GameSave {get{return this;}}
    public WorldData WorldData;
}

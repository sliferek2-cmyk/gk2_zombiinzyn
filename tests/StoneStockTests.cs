using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using GK2.ZombieEngineer;
using HarmonyLib;

// Minimal native API doubles: production StoneStockGuard is compiled unchanged.
// They model real inventory identity, filters, occupancy and competing backpacks.
namespace HarmonyLib
{
    internal sealed class CodeInstruction
    {
        public OpCode opcode;
        public object operand;
        public CodeInstruction(OpCode opcode, object operand = null) { this.opcode=opcode; this.operand=operand; }
    }
    internal sealed class HarmonyMethod { public HarmonyMethod(MethodInfo method) {} }
    internal sealed class Harmony
    {
        public static int Patches;
        public Harmony(string id) {}
        public void Patch(MethodBase method, HarmonyMethod transpiler) { Patches++; }
        public void UnpatchSelf() { Patches=0; }
    }
}
internal sealed class SGuid { internal readonly string Id; internal SGuid(string id) {Id=id;} }
internal sealed class ItemDef
{
    public string id;
    public string itemSize = "Big";
}
internal sealed class NeedItemData
{
    public string id;
    public ItemDef ItemDef;
    public NeedItemData(string key, string size = "Big") { id=key; ItemDef=new ItemDef{id=key,itemSize=size}; }
}
internal sealed class Item
{
    public static int CapacityQueries;
    public int Slots;
    public string Filter;
    public Dictionary<string,int> Amounts=new Dictionary<string,int>();
    /// <summary>Simulate native item's count in this inventory.</summary>
    public int GetTotalCountInInventory(string id, Item ignored, bool deep) {int n;return Amounts.TryGetValue(id,out n)?n:0;}
    /// <summary>Simulate native filter and shared-space capacity in units.</summary>
    public int CanAddItemCountToInventory(ItemDef def,int n,bool slots,Item ignored,bool deep)
    {
        CapacityQueries++;
        if(Filter!=null && Filter!=def.id)return 0;
        int occupied=0;foreach(int i in Amounts.Values)occupied+=i;
        return Math.Min(n,Math.Max(0,Slots-occupied));
    }
}
internal sealed class Inventory { public Item Data=new Item(); }
internal class WgoData { public string id; public Inventory Inventory=new Inventory(); }
internal sealed class WorldZoneData { public List<Inventory> Inventories=new List<Inventory>(); }
internal sealed class MultiInventory
{
    public List<Inventory> inventoryList;
    public MultiInventory(WorldZoneData zone,WgoData owner,bool arg){inventoryList=zone.Inventories;}
}
internal sealed class PorterStationDef
{
    public List<string> customTargets=new List<string>();
    public string targetWorldZone;
    public List<NeedItemData> items=new List<NeedItemData>();
}
internal sealed class ZombieWgoData:WgoData
{
    public string ZombieType="Porter";
    public WgoData AttachedWgoData;
    public Inventory porterInventory=new Inventory();
    public void PorterTryTakeItemFromInventory(Inventory src,NeedItemData need){}
    public void PorterTryFillEmptySlotsFromInventory(Inventory src,NeedItemData need,int slots){}
}
internal class GameBalanceBase
{
    public Dictionary<string,object> Definitions=new Dictionary<string,object>();
    public T GetData<T>(string id) where T:class {object d;return Definitions.TryGetValue(id,out d)?d as T:null;}
}
internal sealed class GameBalance:GameBalanceBase { public static GameBalance Me; }
internal sealed class WorldData
{
    public Dictionary<string,WgoData> Objects=new Dictionary<string,WgoData>();
    public Dictionary<string,WorldZoneData> Zones=new Dictionary<string,WorldZoneData>();
    public WgoData GetWgoData(string id){WgoData w;return Objects.TryGetValue(id,out w)?w:null;}
    public WorldZoneData GetWorldZoneDataById(string id){WorldZoneData z;return Zones.TryGetValue(id,out z)?z:null;}
}
internal sealed class ZombieSystemData
{
    public List<SGuid> zombieOnSceneWgoIds=new List<SGuid>();
    public ZombieWgoData GetZombie(SGuid id){return MainGame.World.GetWgoData(id.Id) as ZombieWgoData;}
}
internal static class MainGame {public static WorldData World;public static ZombieSystemData ZombieSystemData;}

internal static class StoneStockTests
{
    private static NeedItemData stone=new NeedItemData("stone_block"), marble=new NeedItemData("marble_block");
    private static bool enabled=true, singlePlayer=true;
    private static StoneStockGuard guard;
    private static int assertions, sessionCalls;
    private static double now=100;

    /// <summary>Advance the deterministic monotonic test clock without waiting in CI.</summary>
    private static void Advance() { now+=1.01; }

    /// <summary>Count session queries to prove unrelated materials take the cheap path.</summary>
    private static object Session() { sessionCalls++; return singlePlayer?MainGame.World:null; }

    /// <summary>Exercise cache bounds, route separation, metadata inheritance and session invalidation.</summary>
    private static void Caches()
    {
        Check(NativePerformancePolicy.ShouldPlan(true,0) && NativePerformancePolicy.ShouldPlan(false,1) && !NativePerformancePolicy.ShouldPlan(false,0),
            "no background chest planning without an idle porter; open panel still diagnosed");
        Check(NativeMemberCache.Find(typeof(ZombieWgoData),"id")!=null &&
              Object.ReferenceEquals(NativeMemberCache.Find(typeof(ZombieWgoData),"id"),NativeMemberCache.Find(typeof(ZombieWgoData),"id")),
            "metadata reused for inherited members");
        Check(NativeMemberCache.Find(typeof(ZombieWgoData),"absent")==null && NativeMemberCache.Find(typeof(ZombieWgoData),"absent")==null,
            "missing optional member safely cached");
        var cache=new StonePauseCache();var world=new object();cache.Session(world);
        cache.Block("a","stone",now);
        Check(cache.IsBlocked("a","stone",now+0.99) && !cache.IsBlocked("a","stone",now+1.0),"negative cache expires in one second");
        Check(!cache.IsBlocked("b","stone",now) && !cache.IsBlocked("a","marble",now),"negative cache isolated by route and item");
        cache.Session(world);Check(cache.IsBlocked("a","stone",now),"same world keeps negative decision");
        cache.Session(new object());Check(!cache.IsBlocked("a","stone",now),"world replacement clears negative cache");
    }

    /// <summary>Fail the executable for every broken assertion.</summary>
    private static void Check(bool success,string label)
    {
        if(!success)throw new Exception("FAIL: "+label);
        assertions++;Console.WriteLine("OK: "+label);
    }

    /// <summary>Construct a root inventory accessible through the native world index.</summary>
    private static WgoData Store(string id,int slots,string filter)
    {
        var w=new WgoData{id=id};w.Inventory.Data.Slots=slots;w.Inventory.Data.Filter=filter;
        MainGame.World.Objects.Add(id,w);return w;
    }

    /// <summary>Build a station with a real route and register its porter.</summary>
    private static ZombieWgoData Porter(string id,string station,PorterStationDef route)
    {
        var p=new ZombieWgoData{id=id,AttachedWgoData=new WgoData{id=station}};
        GameBalance.Me.Definitions[station]=route;
        MainGame.World.Objects[id]=p;MainGame.ZombieSystemData.zombieOnSceneWgoIds.Add(new SGuid(id));
        return p;
    }

    /// <summary>Simulate only vanilla's actual pickup after the production limit has been applied.</summary>
    private static int Pickup(ZombieWgoData porter,WgoData source,NeedItemData need,int bagRoom)
    {
        Item from=source.Inventory.Data, bag=porter.porterInventory.Data;
        int count=from.GetTotalCountInInventory(need.id,null,false);
        int n=Math.Min(bagRoom,guard.Limit(count,porter,need,source.Inventory));
        from.Amounts[need.id]=count-n;
        bag.Amounts[need.id]=bag.GetTotalCountInInventory(need.id,null,false)+n;
        return n;
    }

    /// <summary>Model native unload: already carried items may still be delivered up to physical capacity.</summary>
    private static int Arrive(ZombieWgoData porter,WgoData target,NeedItemData need)
    {
        Item bag=porter.porterInventory.Data, to=target.Inventory.Data;
        int held=bag.GetTotalCountInInventory(need.id,null,false);
        int n=Math.Min(held,to.CanAddItemCountToInventory(need.ItemDef,held,true,null,false));
        bag.Amounts[need.id]=held-n;
        to.Amounts[need.id]=to.GetTotalCountInInventory(need.id,null,false)+n;
        return n;
    }

    /// <summary>Test exact threshold, in-flight reservations, odd capacities, and type matching.</summary>
    private static void Policy()
    {
        Check(StoneStockPolicy.IsCargo("stone_block","Big") && StoneStockPolicy.IsCargo("stone","Small"),"native raw stone ID matching");
        Check(!StoneStockPolicy.IsCargo("marble_stone","Big") && !StoneStockPolicy.IsCargo("stone_piece","Small") && !StoneStockPolicy.IsCargo("gemstone","Big"),"unrelated cargo unchanged");
        Check(StoneStockPolicy.Allowance(20,0,10,0)==5,"empty target sends up to 50%");
        Check(StoneStockPolicy.Allowance(20,4,6,0)==1,"49%/below ceiling sends only deficit");
        Check(StoneStockPolicy.Allowance(20,5,5,0)==0 && StoneStockPolicy.Allowance(20,7,3,0)==0,"50% and above stop");
        Check(StoneStockPolicy.Allowance(20,0,9,0)==4,"odd capacity rounds down");
        Check(StoneStockPolicy.Allowance(20,3,7,2)==0 && StoneStockPolicy.Allowance(20,0,10,4)==1,"incoming reserved");
        Check(StoneStockPolicy.Allowance(20,9,0,0)==0 && StoneStockPolicy.Allowance(20,-1,20,0)==0,"no physical/valid capacity stops");
        Check(StoneStockPolicy.Allowance(Int32.MaxValue,Int64.MaxValue,Int64.MaxValue,0)==0,"overflow safe");
    }

    /// <summary>Inspect the actual transpiler's two pickup paths and reject unsupported IL.</summary>
    private static void Hooks()
    {
        MethodInfo count=typeof(Item).GetMethod("GetTotalCountInInventory");
        MethodInfo take=typeof(ZombieWgoData).GetMethod("PorterTryTakeItemFromInventory");
        MethodInfo fill=typeof(ZombieWgoData).GetMethod("PorterTryFillEmptySlotsFromInventory");
        var two=new List<CodeInstruction>{new CodeInstruction(OpCodes.Callvirt,count),new CodeInstruction(OpCodes.Callvirt,count)};
        var result=new List<CodeInstruction>(guard.Rewrite(two,take));
        Check(result.Count==10 && result[1].opcode==OpCodes.Ldarg_0 && result[2].opcode==OpCodes.Ldarg_2 && result[3].opcode==OpCodes.Ldarg_1 && ((MethodInfo)result[4].operand).Name=="Cap","both original count branches capped");
        Check(new List<CodeInstruction>(guard.Rewrite(new[]{two[0]},fill)).Count==5,"second pickup method capped");
        bool fail=false;try{guard.Rewrite(new CodeInstruction[0],take);}catch(InvalidOperationException){fail=true;}
        Check(fail,"unexpected native IL rejected");
        guard.Install();Check(guard.Ready && Harmony.Patches==2,"install both independent hooks");
        guard.Remove();Check(!guard.Ready && Harmony.Patches==0,"teardown removes own hooks");
    }

    /// <summary>Drive the real guard through a complete two-porter stone/marble transport regression.</summary>
    public static void Main()
    {
        Policy(); Caches();
        MainGame.World=new WorldData();MainGame.ZombieSystemData=new ZombieSystemData();GameBalance.Me=new GameBalance();
        var source=Store("quarry",100,null); source.Inventory.Data.Amounts[stone.id]=20;source.Inventory.Data.Amounts[marble.id]=20;
        var target=Store("stone_container",10,stone.id);
        var alias=Store("stone_container_TOP",0,stone.id);alias.Inventory=target.Inventory;
        var marbleStock=Store("marble_container",10,marble.id);
        var unrelated=Store("other_stone_container",10,stone.id);
        var zone=new WorldZoneData();zone.Inventories.Add(target.Inventory);zone.Inventories.Add(alias.Inventory);zone.Inventories.Add(marbleStock.Inventory);
        MainGame.World.Zones["yard"]=zone;
        var route=new PorterStationDef{targetWorldZone="yard"};route.items.Add(stone);route.items.Add(marble);
        var explicitRoute=new PorterStationDef{targetWorldZone="yard"};explicitRoute.customTargets.Add(alias.id);explicitRoute.customTargets.Add(target.id);
        var otherRoute=new PorterStationDef();otherRoute.customTargets.Add(unrelated.id);
        var a=Porter("a","porter_station_quarry",route);
        var b=Porter("b","porter_station_quarry_2",explicitRoute);
        var c=Porter("c","porter_station_other",otherRoute);
        c.porterInventory.Data.Amounts[stone.id]=5;
        guard=new StoneStockGuard(typeof(StoneStockTests).Assembly,Session,()=>enabled,Console.WriteLine,s=>{throw new Exception(s);},()=>false,()=>now);
        Hooks();
        target.Inventory.Data.Amounts[stone.id]=3;
        Check(guard.Limit(20,a,stone,source.Inventory)==2,"shared aliases deduplicated and marble-only storage excluded");
        Check(Pickup(a,source,stone,1)==1,"first porter picks only useful stone");
        Check(Pickup(b,source,stone,4)==1,"second porter reserves first backpack, not separate destination");
        Check(guard.Limit(20,a,stone,source.Inventory)==0,"repeated pickup reserves own backpack");
        Check(Arrive(a,target,stone)==1 && Arrive(b,target,stone)==1,"native unloading preserves all cargo");
        Check(target.Inventory.Data.Amounts[stone.id]==5,"stone stops at 50%");
        Check(Pickup(a,source,stone,4)==0 && Pickup(a,source,marble,4)==4 && Arrive(a,marbleStock,marble)==4,"next trip carries and unloads marble instead of stone");
        target.Inventory.Data.Amounts[stone.id]=4;
        Check(guard.Limit(20,a,stone,source.Inventory)==0,"brief negative wait after real consumption");
        Advance();
        Check(Pickup(a,source,stone,4)==1 && Arrive(a,target,stone)==1,"stone resumes after consumption");
        target.Inventory.Data.Amounts[stone.id]=10;a.porterInventory.Data.Amounts[stone.id]=2;
        Check(guard.Limit(20,a,stone,source.Inventory)==0 && Arrive(a,target,stone)==0 && a.porterInventory.Data.Amounts[stone.id]==2,"full storage does not delete existing stone");
        target.Inventory.Data.Amounts[stone.id]=8;
        Check(Arrive(a,target,stone)==2 && a.porterInventory.Data.Amounts[stone.id]==0,"legacy backpack unloads after physical space frees, even above ceiling");
        Check(guard.Limit(20,a,stone,source.Inventory)==0,"new stone remains blocked after legacy unload");
        Check(guard.Limit(20,a,marble,source.Inventory)==20,"marble delegated to Smart Stock");
        target.Inventory.Data.Amounts[stone.id]=0;
        Check(guard.Limit(20,b,stone,alias.Inventory)==0,"never pull stock from same linked destination");
        explicitRoute.customTargets.Clear();explicitRoute.customTargets.Add("missing");
        Check(guard.Limit(20,b,stone,source.Inventory)==0,"missing destination fails closed only for stone");
        enabled=false;Check(guard.Limit(20,b,stone,source.Inventory)==20,"F9 toggle restores vanilla");
        enabled=true;singlePlayer=false;Check(guard.Limit(20,b,stone,source.Inventory)==20,"multiplayer/invalid session unchanged");
        singlePlayer=true;
        var factory=Porter("f","porter_station_conveyor_storage",route);
        Check(guard.Limit(20,factory,stone,source.Inventory)==20,"factory order route untouched");
        a.ZombieType="Quarryman";Check(guard.Limit(20,a,stone,source.Inventory)==20,"unrelated zombie role unchanged");
        a.ZombieType="Porter";Advance();
        target.Inventory.Data.Amounts[stone.id]=5;
        int reads=Item.CapacityQueries, sc=sessionCalls;
        for(int i=0;i<1000;i++)
            if(guard.Limit(20,a,marble,source.Inventory)!=20)throw new Exception("non-stone changed");
        Check(sessionCalls==sc && Item.CapacityQueries==reads,"1000 marble reads: zero session or capacity reads");
        for(int i=0;i<1000;i++)
            if(guard.Limit(20,a,stone,source.Inventory)!=0)throw new Exception("blocked stone dispatched");
        int nativeScans=Item.CapacityQueries-reads;
        Check(nativeScans==2,"1000 blocked stone reads: only one two-inventory scan");
        Console.WriteLine("PERF: blocked 1000 calls -> "+nativeScans+" native capacity queries (vs 2000 without negative cache)");
        target.Inventory.Data.Amounts[stone.id]=0;
        Advance();
        Check(guard.Limit(20,a,stone,source.Inventory)==5,"negative cache expires and pickup resumes");
        target.Inventory.Data.Amounts[stone.id]=5;
        Check(guard.Limit(20,a,stone,source.Inventory)==0,"positive allowance never cached; immediate recheck after inventory change");
        Advance();target.Inventory.Data.Amounts[stone.id]=0;
        Check(guard.Limit(20,a,stone,target.Inventory)==0 && guard.Limit(20,a,stone,source.Inventory)==5,
            "self-source refusal does not block a valid source");
        Console.WriteLine("PASS: "+assertions+" assertions");
    }
}

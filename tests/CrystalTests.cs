using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using GK2.ZombieEngineer;
using UnityEngine;

// Model the native API used by production CrystalPolicy/Crystals.cs. No actual Unity game is loaded.
namespace BepInEx.Configuration {
    public class ConfigEntry<T> { public T Value; }
    public class ConfigFile { public ConfigEntry<T> Bind<T>(string a,string b,T v,string d) { return new ConfigEntry<T>{Value=v}; } public void Save() {} }
}
namespace UnityEngine {
    public struct Vector2 { public float x,y; public Vector2(float x,float y){this.x=x;this.y=y;} }
    public struct Vector3 { public float x,y,z; public Vector3(float x,float y,float z){this.x=x;this.y=y;this.z=z;} }
    public struct Rect { public bool Contains(Vector2 p){return p.x>=0 && p.x<10 && p.y>=0 && p.y<10;} }
    public static class Time { public static float realtimeSinceStartup; }
    public static class GUILayout { public static void BeginVertical(object o) {} public static void EndVertical() {} public static bool Toggle(bool v,string label,object style){return v;} public static void Label(string s,object style){} }
}
public class ConstDef { public int IntValue; public static ConstDef Get(string k){return k=="day_envy"?new ConstDef{IntValue=4}:null;} }
public class DayData { public int Day=4, CurrentDayNumber=4; }
public class Save { public DayData environmentData=new DayData(); }
public class Game { public Save GameSave=new Save(); public static Game Instance=new Game(); public static bool IsGamePaused; public static Registry ZombieSystemData=new Registry(); }
public class Registry { public List<string> zombieOnSceneWgoIds=new List<string>(); public WgoData Worker; public WgoData GetZombie(string key){return Worker!=null&&Worker.UniqueId==key?Worker:null;} }
public class ItemDef { public string id; }
public class Item { public string id; public int Count; public bool IsEmpty {get{return Count==0;}} public int CanAddItemCountToInventory(ItemDef def,int n,bool slots,Item other,bool deep){return Math.Min(n,Count);} public List<Item> Inventory=new List<Item>(); }
public class Inventory { public Item Data=new Item{Count=40}; public bool AddItemToInventory(Item stack,Item other,bool deep) {int n=stack.Count;if(n>Data.Count)return false; Data.Inventory.Add(new Item{id=stack.id,Count=n});stack.Count=0;return true;} public void Clear(){Data.Inventory.Clear();} }
public class Definition { public string interactionType="TakeAll"; public object deathChanceItems; public string id; public bool hasInfiniteHp,dropInventoryOnDeath; public Tool toolAction=new Tool(); public int MasteryLock; }
public class Tool { public string actionableTool="Hand"; }
public class Expr { public bool HasExpression; public int Num; public int EvaluateInt(WgoData w){return Num;} public float EvaluateFloat(WgoData w){return Num;} }
public class Chance { public string id="blue_crystal";public bool isStarGroup;public Expr count=new Expr{HasExpression=true,Num=4},chance=new Expr(),minValue=new Expr(); }
public class Output { public List<Chance> chanceOutputItems=new List<Chance>{new Chance()};public List<object> groupChanceOutputItems=new List<object>(); }
public class HpModel {public bool IsImmuneToDamage,isDeathDelayed;public int HpValue=2;public int Hp{get{return HpValue;}}public bool HasFullHp{get{return Hp==2;}}public void ApplyDamage(int n){HpValue-=n;}}
public interface ICraftable{}
public enum CraftParamsType { Common }
public class CraftParamsData {public object WorkerOverride{get;set;}public CraftParamsData(string recipe,WgoData w,CraftParamsType kind,int mastery){}}
public class CraftElementBase {public CraftParamsData Params;public bool IsStarted;public int TotalProgressTicks=3,ProgressTicks;public bool Calculated;public void DoBeforeStartCalculations(ICraftable x){Calculated=true;}}
public class CraftElement:CraftElementBase{public CraftElement(string id,int n,CraftParamsData p){Params=p;}}
public class Recipe { public string id="collect_tears",replaceWgoId="empty_tears";public bool isAuto,isHidden,isStarCraft,isFuelCraft,isAutopsyCraft,isObjDestroyCraft,isOneTimeCraft;public List<object> needItems=new List<object>(),needItemsFromWgo=new List<object>();public Output outputItems=new Output(); }
public class CraftComponent {public List<Recipe> AvailableCrafts=new List<Recipe>{new Recipe()};public CraftElementBase CurrentCraftElement;public bool HasCraftsInQueue{get{return CurrentCraftElement!=null;}}public bool HasPreFinishUpdate;public int Finishes;public CraftElementBase Finished;public bool TryStartCraft(CraftElementBase e){if(!e.Calculated)return false;e.IsStarted=true;CurrentCraftElement=e;return true;} public void UpdateManual(int ticks){CurrentCraftElement.ProgressTicks+=ticks;HasPreFinishUpdate=CurrentCraftElement.ProgressTicks==CurrentCraftElement.TotalProgressTicks;}public void PreFinishUpdate(float time){if(HasPreFinishUpdate && time>=0.6f){Finished=CurrentCraftElement;CurrentCraftElement=null;HasPreFinishUpdate=false;Finishes++;}}}

public class WgoData:ICraftable { public string UniqueId,id; public HpModel HpComponent; public bool Notified; public void NotifyApplyTool(bool wasFull){Notified=wasFull;} public Zone WorldZoneData; public Definition Definition=new Definition(); public Inventory Inventory=new Inventory(); public object Worker, CraftComponent; public bool IsInteractable{get;set;} public bool isTempObject,IsHidden; }
public class ZombieWgoData:WgoData { }
public class Zone { public string id="swamp_center"; public Rect wholeZoneRect=new Rect(); public List<string> wgoDataList=new List<string>(); }
public class SceneData { public string id="world"; public List<Zone> worldZones=new List<Zone>(); public List<Drop> droppedItems=new List<Drop>(),queuedDrops=new List<Drop>(); public void RemoveDrop(Drop d){d.IsRemoving=true;droppedItems.Remove(d);queuedDrops.Remove(d);} }
public class Drop { public Item Item;public bool IsRemoving,IsDroppedFromPlayer,IsResDrop;public int SpawnedAtDay=4;public string Id {get{return Item.id;}}public Vector3 Position=new Vector3(1,0,1);public void NotifyCountChanged(){} }
public class World { public List<SceneData> gameSceneDataList=new List<SceneData>(); public Dictionary<string,WgoData> Objects=new Dictionary<string,WgoData>(); public WgoData GetWgoData(string guid){return Objects.ContainsKey(guid)?Objects[guid]:null;} }
namespace GK2.GlobalStockManager {
    public class Plugin { public static Plugin Me; public bool Active=true; public Dictionary<string,int> Limits=new Dictionary<string,int>(); public object scannedWorld; public long Stock; public string GroupKey(string id){return "group:blue";} public bool Scan(bool force){return true;} public bool IsMeasured(string key){return true;} public long Amount(string key){return Stock;} }
}
namespace GK2.ZombieEngineer {
    public sealed partial class Plugin {
        object world; Type mainType=typeof(Game),wgoType=typeof(WgoData),zombieType=typeof(ZombieWgoData);
        MethodInfo getZombie=typeof(Registry).GetMethod("GetZombie"),getWgo=typeof(World).GetMethod("GetWgoData"),addCargo=typeof(Inventory).GetMethod("AddItemToInventory"),capacity=typeof(Item).GetMethod("CanAddItemCountToInventory");
        string engineerId="eng"; bool usable=true; float next;
        readonly Dictionary<string,object> itemDefs=new Dictionary<string,object>{{"blue_crystal",new ItemDef{id="blue_crystal"}}};
        readonly BepInEx.Configuration.ConfigFile Config=new BepInEx.Configuration.ConfigFile();
        readonly List<object> testChests=new List<object>();
        readonly object cardStyle=new object(),toggleStyle=new object(),redStyle=new object(),blueStyle=new object(),mutedStyle=new object();
        sealed class RefComparer:IEqualityComparer<object>{public new bool Equals(object a,object b){return ReferenceEquals(a,b);}public int GetHashCode(object a){return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(a);}}
        sealed class Log { public void LogInfo(string s) {} } readonly Log Logger=new Log();
        static MemberInfo Find(Type t,string n){return (MemberInfo)t.GetProperty(n,BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance)??t.GetField(n,BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance);}
        static object Read(object o,string n){if(o==null)return null;Type t=o as Type??o.GetType();var m=Find(t,n);var p=m as PropertyInfo;var f=m as FieldInfo;return p!=null?p.GetValue(o is Type?null:o,null):f!=null?f.GetValue(o is Type?null:o):null;}
        static MethodInfo Method(Type t,string n,Type ret,params Type[] args){var m=t.GetMethod(n,BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance,null,args,null);if(m==null||m.ReturnType!=ret)throw new MissingMethodException(n);return m;}
        static string Text(object o){return Convert.ToString(o)??"";}static bool? Flag(object o){return o is bool?(bool?)o:null;}
        static IEnumerable Many(object o){return o as IEnumerable??new object[0];} static string GuidId(object o){return Text(o);} static object ZoneOf(object o){return Read(o,"WorldZoneData");}
        static object Data(object w){return Read(Read(w,"Inventory"),"Data");} static bool Active(object z){return z!=null;}
        bool Usable(object o,object z){return usable&&o!=null&&z!=null;} static bool IsChest(object o){return Text(Read(Read(o,"Definition"),"interactionType"))=="Chest";} static bool IsShared(object a,object b){return true;}
        bool Accepts(object a,object b){return true;} IEnumerable<object> Chests(){return testChests;} object porterChests;
        static bool Empty(object i){return i==null||((Item)i).IsEmpty;} static int Count(object o,string id){var item=o as Item;return item!=null&&item.id==id?item.Count:0;}
        int DirectStock(object o,string id){return ((Inventory)o).Data.Inventory.Where(i=>i.id==id).Sum(i=>i.Count);}
        string ItemName(string id){return "Niebieski kryształ";} void EnsureItemNames(){} bool InSession(){return world!=null;}
        void Warn(string k,Exception e){Console.WriteLine("TEST WARNING "+k+": "+e); } void Header(string s){}void Hint(string s){}
        /// <summary>Exercise production scheduler and runtime collector end to end on a native API model.</summary>
        public static void Integration(Action<bool,string> check){
            var p=new Plugin();p.BindCrystals();p.collectCrystals.Value=true;var w=new World();p.world=w;var scene=new SceneData();w.gameSceneDataList.Add(scene);var swamp=new Zone();scene.worldZones.Add(swamp);
            var worker=new ZombieWgoData{UniqueId="eng",WorldZoneData=swamp};Game.ZombieSystemData.Worker=worker;Game.ZombieSystemData.zombieOnSceneWgoIds.Add("eng");
            var chest=new WgoData{UniqueId="ch",WorldZoneData=swamp,Definition=new Definition{interactionType="Chest"}};p.testChests.Add(chest);
            var pile=new WgoData{UniqueId="p",id="tears",WorldZoneData=swamp,IsInteractable=true};pile.Inventory.Data.Inventory.Add(new Item{id="blue_crystal",Count=4});w.Objects.Add("p",pile);swamp.wgoDataList.Add("p");
            GK2.GlobalStockManager.Plugin.Me=new GK2.GlobalStockManager.Plugin{scannedWorld=w};GK2.GlobalStockManager.Plugin.Me.Limits["blue_crystal"]=3;
            Game.Instance.GameSave.environmentData.CurrentDayNumber=2;Time.realtimeSinceStartup=2;p.RefreshCrystals();check(p.DirectStock(chest.Inventory,"blue_crystal")==0&&pile.IsInteractable,"wrong day leaves existing pile intact");
            Game.Instance.GameSave.environmentData.CurrentDayNumber=4;Time.realtimeSinceStartup=4;p.RefreshCrystals();check(p.DirectStock(chest.Inventory,"blue_crystal")==0&&pile.IsInteractable,"F6 headroom smaller than full pile prevents collecting");
            GK2.GlobalStockManager.Plugin.Me.Limits["blue_crystal"]=100;GK2.GlobalStockManager.Plugin.Me.Limits["group:blue"]=3;Time.realtimeSinceStartup=15;p.RefreshCrystals();check(p.DirectStock(chest.Inventory,"blue_crystal")==0,"F6 quality-group cap also enforced");
            GK2.GlobalStockManager.Plugin.Me.Limits["group:blue"]=100;chest.Inventory.Data.Count=3;Time.realtimeSinceStartup=26;p.RefreshCrystals();check(pile.IsInteractable&&p.DirectStock(chest.Inventory,"blue_crystal")==0,"full destination preserves pile");
            chest.Inventory.Data.Count=40;Time.realtimeSinceStartup=37;p.RefreshCrystals();check(!p.crystalFault&&!pile.IsInteractable&&p.DirectStock(chest.Inventory,"blue_crystal")==4&&p.crystalTotal==4,"native TakeAll stack moved into chest without copying; source disabled");
            Time.realtimeSinceStartup=50;p.RefreshCrystals();check(p.DirectStock(chest.Inventory,"blue_crystal")==4,"repeat refresh never duplicates same pile");
            Game.Instance.GameSave.environmentData.Day=10;var owned=new Drop{Item=new Item{id="blue_crystal",Count=4},IsDroppedFromPlayer=true,SpawnedAtDay=10};scene.droppedItems.Add(owned);
            var newDrop=new Drop{Item=new Item{id="blue_crystal",Count=4},SpawnedAtDay=10};scene.droppedItems.Add(newDrop);Time.realtimeSinceStartup=61;p.RefreshCrystals();check(scene.droppedItems.Contains(owned)&&newDrop.IsRemoving&&p.DirectStock(chest.Inventory,"blue_crystal")==8,"next native day collects real drop but never the player's dropped stack");
            var source=new WgoData{IsInteractable=true,WorldZoneData=swamp,Definition=new Definition{interactionType="Work",deathChanceItems=new Output()},HpComponent=new HpModel()};
            check(p.FixedCrystalOutput(source.Definition.deathChanceItems,source,"blue_crystal"),"fixed native four-quantity expression with no explicit chance recognized");
            ((Output)source.Definition.deathChanceItems).chanceOutputItems[0].id="red_crystal";
            check(!p.StartCrystalWork(source,"blue_crystal") && source.HpComponent.Hp==2,"other death output never damaged");
            ((Output)source.Definition.deathChanceItems).chanceOutputItems[0].id="blue_crystal";
            check(p.StartCrystalWork(source,"blue_crystal") && source.HpComponent.Hp==0 && source.Notified,"tool-free actual crystal node follows native HP and notification APIs");
            var craft=new CraftComponent();var craftSource=new WgoData{IsInteractable=true,WorldZoneData=swamp,Definition=new Definition{interactionType="Craft"},CraftComponent=craft};
            craft.AvailableCrafts[0].needItems.Add(new object());check(!p.StartCrystalCraft(craftSource,"blue_crystal",worker)&&craft.Finishes==0,"recipe requiring inputs never started");
            craft.AvailableCrafts[0].needItems.Clear();check(p.StartCrystalCraft(craftSource,"blue_crystal",worker)&&craft.Finishes==1&&craft.Finished.Params.WorkerOverride==null,"safe collection recipe uses native start, manual progress and prefinish; clears worker override");
            p.DrawCrystals();check(p.collectCrystals.Value,"UI model retains enabled setting");
        }
    }
}
internal static class CrystalTests {
    static int checks;
    static void Check(bool ok,string text){if(!ok)throw new Exception("FAIL: "+text);checks++;Console.WriteLine("OK: "+text);}
    public static void Main(){
        Check(CrystalPolicy.IsCrystal("unknown","Niebieski kryształ")&&CrystalPolicy.IsCrystal("blue_crystal","x")&&CrystalPolicy.IsCrystal("x","Blue Crystals"),"exact localized and native identity");
        Check(!CrystalPolicy.IsCrystal("blue_tech","Blue research points")&&!CrystalPolicy.IsCrystal("red_crystal","Red Crystal"),"unrelated items never matched");
        Check(CrystalPolicy.Swamp("Środek bagien")&&CrystalPolicy.Swamp("swamp_center")&&!CrystalPolicy.Swamp("factory"),"swamp area only");
        Check(CrystalPolicy.Fits(4,4,4)&&!CrystalPolicy.Fits(4,3,4)&&!CrystalPolicy.Fits(4,4,3)&&!CrystalPolicy.Fits(5,100,100)&&!CrystalPolicy.Fits(0,100,100),"native stack must fit cap and storage");
        var schedule=new CrystalSchedule();Check(!schedule.Due(2,2,4,0)&&schedule.Due(4,4,4,1)&&!schedule.Due(4,4,4,2),"schedule detects day and throttles");schedule.Delivered(4);Check(!schedule.Due(4,4,4,40)&&schedule.Due(10,4,4,40),"one weekly stack and next weekly cycle");schedule.Wake();Check(schedule.Due(10,4,4,41),"enable requests immediate retry");schedule.Reset();Check(schedule.Due(10,4,4,0),"new save resets schedule");
        Plugin.Integration(Check);Console.WriteLine("PASS: "+checks+" assertions");
    }
}

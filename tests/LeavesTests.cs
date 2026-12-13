using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

// The stock adapter is discovered through the same reflection path as F6 0.1.5.
namespace GK2.GlobalStockManager
{
    public class Plugin
    {
        public static Plugin Me;
        public bool Active=true,success=true;
        public int scans;
        public object scannedWorld;
        public Dictionary<string,int> Limits=new Dictionary<string,int>();
        public Dictionary<string,string> GroupFor=new Dictionary<string,string>();
        public Dictionary<string,long> stock=new Dictionary<string,long>();
        public string Label(string key) {return key;}
        public bool Scan(bool force) {
            scans++;
            if(!force) throw new Exception("Stale stock");
            scannedWorld=MainGame.Instance.WorldData;
            return success;
        }
        public string GroupKey(string id) {return GroupFor.ContainsKey(id)?GroupFor[id]:null;}
        public bool IsMeasured(string key) {return stock.ContainsKey(key);}
        public long Amount(string key) {return stock[key];}
    }
}
namespace GK2.ZombieEngineer
{
    public sealed partial class Plugin
    {
        const string Peat="fertilizer:peat",Paper="clean_paper";
        sealed class Garden
        {
            public Fixture f;
            public Plugin P {get{return f.p;}}
            public WgoData Bin {get{return f.chest;}}
            public Inventory Inv {get{return Bin.Inventory;}}
            public Garden(int leaves=1700) {
                GK2.GlobalStockManager.Plugin.Me=null;
                MainGame.IsGamePaused=false;
                f=new Fixture(false);
                f.zone.id="garden";
                foreach(string id in new[]{LeafId,"coal",Peat,Paper})
                    GameBalance.Me.itemDefs.Add(new ItemDef {id=id,stackCount=99});
                P.nameBalance=null; P.chestBalance=null;
                P.deliveries.Value=false; P.porterDeliveries.Value=false;
                for(int n=leaves;n>0;n-=99) Inv.Data.Inventory.Add(new Item(LeafId,Math.Min(99,n)));
            }
            public int CountOf(string id) {return Inv.Data.GetTotalCountInInventory(id,null,false);}
            public void Tick() {
                Time.realtimeSinceStartup+=3;
                P.Refresh(P.world);
            }
            public void Start() {
                P.draftRecycling=true;
                Check(P.ApplyLeafDraft(),"save settings");
                Tick();
            }
            public GK2.GlobalStockManager.Plugin F6() {
                return GK2.GlobalStockManager.Plugin.Me=new GK2.GlobalStockManager.Plugin();
            }
        }
        static void RunLeavesFailureTests()
        {
            foreach(bool withdrawal in new[]{true,false}) {
                var g=new Garden(650);
                if(withdrawal) g.Inv.throwAfterRemove=LeafId; else g.Inv.throwAfterAdd="coal";
                g.Start(); g.Tick();
                Check(g.P.leafFault && g.P.leafUsed==0 && g.CountOf(LeafId)==650 && g.CountOf("coal")==0,
                    "restore both stacks after inventory event failure and stop");
                Check(BepInEx.Log.Warnings.Last().Contains(withdrawal?"Test withdrawal callback":"Test output callback"),
                    "failure diagnostics");
            }
            var unavailable=new Garden(650);
            var f6=unavailable.F6(); f6.Limits["coal"]=100; f6.success=false;
            unavailable.Start();
            Check(unavailable.CountOf(LeafId)==650 && unavailable.P.leafStatus.Contains("F6"),"failed F6 scan pauses recycling");
            f6.success=true; f6.stock["coal"]=95; unavailable.Tick();
            Check(unavailable.CountOf("coal")==0 && unavailable.CountOf(LeafId)==500,"recover after F6 becomes available");
            GK2.GlobalStockManager.Plugin.Me=null;
        }
        static void RunLeavesTests()
        {
            var g=new Garden();
            g.Tick();
            Check(!g.P.Monitoring && g.CountOf(LeafId)==1700,"opt-in only");
            g.P.open=true; g.P.tab=LeafTab; g.Tick();
            Check(g.P.leafStock==1700 && g.P.leafUsed==0,"preview without mutation");
            g.P.open=false;
            g.Start();
            Check(g.P.Monitoring && g.CountOf(LeafId)==500 && g.P.leafUsed==1200,"closed F9, keep 500");
            Check(g.CountOf("coal")==60 && g.CountOf(Peat)==120 && g.CountOf(Paper)==30,"six rounds all products");
            Check(g.P.leafRecipes.Select(r=>r.Made).SequenceEqual(new long[]{60,120,30}),"report totals");
            g.Tick(); Check(g.P.leafUsed==1200 && g.CountOf(LeafId)==500,"repeat cycle cannot spend reserve");
            g.P.ResetLeaves(); Check(g.P.leafUsed==0 && g.P.leafRecipes.All(r=>r.Made==0),"session counters reset");

            g=new Garden(549); g.Start(); Check(g.CountOf(LeafId)==549,"no fractional batch");
            g=new Garden(550); g.Start(); Check(g.CountOf(LeafId)==500 && g.CountOf("coal")==10,"exact boundary");
            g.Inv.Data.Inventory.Add(new Item(LeafId,50));
            g.P.Refresh(g.P.world); Check(g.CountOf(LeafId)==550,"manual refresh does not accelerate");
            g.Tick(); Check(g.CountOf(Paper)==5 && g.CountOf(LeafId)==500,"small surpluses rotate");
            g=new Garden(700); g.P.draftKeep="650"; g.Start();
            Check(g.CountOf(LeafId)==650 && g.P.keepLeaves.Value==650,"custom reserve");
            g=new Garden(250); g.P.draftKeep="0"; g.P.leafRecipes[0].DraftWeight="2"; g.Start();
            Check(g.CountOf("coal")==20 && g.CountOf(Peat)==20 && g.CountOf(Paper)==5 && g.CountOf(LeafId)==0,"2:1:1, no reserve");
            g=new Garden(700); g.P.leafRecipes[0].DraftCap="0"; g.P.leafRecipes[1].DraftEnabled=false; g.Start();
            Check(g.CountOf(Paper)==20 && g.CountOf("coal")==0 && g.CountOf(Peat)==0,"redirect all to paper");
            g=new Garden(700); g.P.leafRecipes[0].DraftCap="19"; g.P.leafRecipes[1].DraftCap="0"; g.Start();
            Check(g.CountOf("coal")==10 && g.CountOf(Paper)==15,"per-product cap checked for whole batch");
            g=new Garden(700); foreach(var r in g.P.leafRecipes) r.DraftEnabled=false;
            g.Start(); Check(g.CountOf(LeafId)==700,"all disabled");
            g=new Garden(); g.P.draftRecycling=true;
            foreach(string invalid in new[]{"","-1","12.5","99999999999","abc"}) {
                g.P.draftKeep=invalid;
                Check(!g.P.ApplyLeafDraft() && !g.P.LeavesEnabled && g.P.keepLeaves.Value==500,"invalid reserve");
            }
            g.P.draftKeep="200"; g.P.leafRecipes[2].DraftWeight="10";
            Check(!g.P.ApplyLeafDraft() && g.P.keepLeaves.Value==500,"invalid weight rejects entire edit");
            g.P.leafRecipes[2].DraftWeight="2"; g.P.leafRecipes[2].DraftCap="-1";
            Check(!g.P.ApplyLeafDraft() && !g.P.LeavesEnabled,"invalid cap");
            g.P.LoadLeafDraft(); Check(g.P.draftKeep=="500" && g.P.leafRecipes[2].DraftCap=="","revert unsaved changes");

            g=new Garden(700); var f6=g.F6();
            f6.Limits["coal"]=15; f6.stock["coal"]=6;
            f6.Limits[Peat]=0; f6.stock[Peat]=0;
            f6.Limits[Paper]=15; f6.stock[Paper]=0;
            g.P.leafRecipes[2].DraftCap="10"; g.Start();
            Check(f6.scans==1 && g.CountOf("coal")==0 && g.CountOf(Peat)==0 && g.CountOf(Paper)==10
                && g.CountOf(LeafId)==600,"F6 measured, F9 stricter, no overshoot");
            g=new Garden(800); f6=g.F6();
            f6.Limits[LeafId]=650; f6.Limits["group:all"]=25; f6.stock["group:all"]=10;
            foreach(var r in g.P.leafRecipes) f6.GroupFor[r.Id]="group:all";
            g.P.draftF6=true; g.Start();
            Check(g.CountOf("coal")==10 && g.CountOf(Peat)==0 && g.CountOf(Paper)==5 && g.CountOf(LeafId)==700,
                "F6 group budget shared among outputs");
            f6.Limits.Remove("group:all"); f6.GroupFor.Clear(); g.Tick();
            Check(g.CountOf(LeafId)==650,"F6 reserve");
            f6.Limits[LeafId]=550; g.Tick(); Check(g.CountOf(LeafId)==550,"F6 limit edit picked up");
            f6.Limits[LeafId]=0; g.Tick(); Check(g.CountOf(LeafId)==550,"F6 STOP reserve");
            GK2.GlobalStockManager.Plugin.Me=null; g.Tick(); Check(g.CountOf(LeafId)==550,"no missing F6 fallback");
            g=new Garden(600); f6=g.F6(); f6.Limits["coal"]=100; f6.Active=false;
            g.Start(); Check(g.CountOf(LeafId)==500,"disabled F6, manual threshold");

            g=new Garden(40); var second=g.f.Store("other_shared",0,true);
            second.Inventory.Data.Inventory.Add(new Item(LeafId,510));
            g.Start();
            Check(g.CountOf(LeafId)==0 && second.Inventory.Data.GetTotalCountInInventory(LeafId,null,false)==500,"multi-chest reserve");
            g=new Garden(510); second=g.f.Store("alias",0,true); second.Inventory=g.Inv;
            g.Start(); Check(g.CountOf(LeafId)==510 && g.P.leafStock==510,"aliased inventory counted once");
            g=new Garden(520); g.f.extra.Inventory.Data.Inventory.Add(new Item(LeafId,200));
            g.Start(); Check(g.CountOf(LeafId)==520 && g.P.leafStock==520,"private storage ignored");
            g=new Garden(600); g.Bin.IsHidden=true; g.Start(); Check(g.CountOf(LeafId)==600,"hidden chest");
            g=new Garden(600); g.Bin.Definition.inventoryBlackList.allowed=true; g.Start(); Check(g.CountOf(LeafId)==600,"filters");
            g=new Garden(600); g.Inv.Data.room=0; g.Start(); Check(g.CountOf(LeafId)==600,"no space");
            g=new Garden(600); g.Inv.Data.room=0; second=g.f.Store("empty_shared",0,true);
            g.Start(); Check(second.Inventory.Data.GetTotalCountInInventory("coal",null,false)==10 && g.CountOf(LeafId)==500,
                "same-zone overflow storage");
            g=new Garden(600); g.Inv.accept=3; g.Start();
            Check(g.CountOf(LeafId)==600 && g.CountOf("coal")==0 && g.CountOf(Paper)==0 && g.P.leafUsed==0,
                "partial insert rolled back");
            g=new Garden(600); g.f.zone.Orders.Add(new DeliveryOrder(g.f.bench.UniqueId,new Item(LeafId,570)));
            g.Start(); Check(g.CountOf(LeafId)==600,"delivery committed stock");
            g=new Garden(600); g.f.need.id=LeafId; g.f.need.count=570;
            g.Start(); Check(g.CountOf(LeafId)==600,"protect unstarted recipe");
            g=new Garden(700); g.P.engineerId="missing"; g.Start(); Check(g.CountOf(LeafId)==700,"require assigned engineer");
            g=new Garden(700); MainGame.IsGamePaused=true; g.Start(); Check(g.CountOf(LeafId)==700,"pause");
            g=new Garden(700); LazyNetwork.NetworkManager.IsCoopGame=true; g.Start(); Check(g.CountOf(LeafId)==700,"co-op");
            g=new Garden(700); MainGame.Instance.WorldData=new WorldData(); g.Start(); Check(g.CountOf(LeafId)==700,"foreign world");
            g=new Garden(4000); g.Start(); Check(g.P.leafUsed==1800,"bounded cycle");
            g.Tick(); Check(g.CountOf(LeafId)==500 && g.P.leafUsed==3500,"carry on next cycle");
            g=new Garden(700); GameBalance.Me.itemDefs.RemoveAll(i=>i.id==Peat);
            g.Start(); Check(g.CountOf(Peat)==0 && g.CountOf(LeafId)==500 && g.P.leafRecipes[1].Note=="Brak definicji",
                "unknown id cannot be created");
            GK2.GlobalStockManager.Plugin.Me=null;
        }
    }
}

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;
using HarmonyLib;

namespace GK2.ZombieEngineer
{
    [BepInPlugin("pl.gk2.zombieengineer", "Zombie Engineer", "0.4.4")]
    public sealed partial class Plugin : BaseUnityPlugin
    {
        const string ExpectedSha = "7f8170ceee77ca3750aae1532a989f696742ecccb16491090dffb3f52099dfa4";
        const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        ConfigEntry<bool> modEnabled;
        ConfigEntry<bool> stoneStockEnabled, performanceDiagnostics;
        long refreshProfileTicks, refreshLongest;
        int refreshProfileCount;
        float nextRefreshProfile;
        StoneStockGuard stoneStock;

        /// <summary>Install the native stone guard independently of selected engineer and dispatch jobs.</summary>
        void InstallStoneStock(Assembly game)
        {
            try {
                stoneStock = new StoneStockGuard(game, Session,
                    () => ready && modEnabled.Value && stoneStockEnabled.Value && System.Threading.Thread.CurrentThread.ManagedThreadId == mainThread,
                    message => Logger.LogInfo("ZombieEngineer " + message), message => Logger.LogWarning("ZombieEngineer " + message),
                    () => performanceDiagnostics.Value);
                stoneStock.Install();
            } catch (Exception ex) { Warn("stone stock unavailable", ex); }
        }

        /// <summary>Remove stone hooks without preventing other plugin cleanup.</summary>
        void RemoveStoneStock()
        {
            try { if (stoneStock != null) stoneStock.Remove(); }
            catch (Exception ex) { Warn("stone stock unpatch", ex); }
            finally { stoneStock = null; }
        }
        ConfigEntry<KeyCode> hotkey;
        ConfigEntry<float> interval, sustained, panelScale;
        ConfigEntry<string> savedEngineer;
        ConfigEntry<bool> notifications, observeStart;
        ConfigEntry<float> alertInterval;
        const string ProbeId = "pl.gk2.zombieengineer.observe";
        const string StockId = "pl.gk2.globalstockmanager";
        Harmony probeHarmony; MethodInfo probeTarget;
        bool probeReady; int mainThread;
        static Plugin probeOwner;
        readonly Dictionary<object, StartReading> startReadings = new Dictionary<object, StartReading>(new RefComparer());
        readonly HashSet<string> stateSchemas = new HashSet<string>();
        sealed class StartReading { public object Element, World; public string Before, After; public bool F6; public float Time; }
        sealed class ProbeCall { public object World; public string Before; }
        Type mainType, networkType, systemType, zombieType, guidType, craftType;
        MethodInfo getZombie;
        bool ready, open, oldInput = true;
        Type keyboardType;
        float nextKeyboardProbe;
        string keyboardKey;
        KeyCode keyboardKeyCode;
        float next, sampledAt;
        object world;
        string engineerId = "", error = "", stockInfo = "", selectedZone = "";
        int unresolved, tab;
        string engineerQuery = "", alertTitle = "", alertBody = "", alertKey = "", selectionNotice = "";
        bool idleFilter;
        string expandedIssue = "", pendingIssue;
        float alertUntil, nextAlert;
        // A report is delivered once per continuously observed issue, not every refresh.
        readonly HashSet<string> delivered = new HashSet<string>(StringComparer.Ordinal);
        Vector2 scroll, reportRightScroll;
        Type balanceType, needType, expressionType, wgoType;
        object nameBalance;
        readonly Dictionary<string,object> itemDefs = new Dictionary<string,object>(StringComparer.Ordinal);
        readonly Dictionary<string,string> itemNames = new Dictionary<string,string>(StringComparer.Ordinal);
        readonly Dictionary<object, InventorySnapshot> zoneSnapshots = new Dictionary<object, InventorySnapshot>(new RefComparer());
        readonly Dictionary<object, InventorySnapshot> stationSnapshots = new Dictionary<object, InventorySnapshot>(new RefComparer());
        readonly List<Worker> workers = new List<Worker>();
        readonly List<Limit> limits = new List<Limit>();
        readonly Dictionary<string, Observation> history = new Dictionary<string, Observation>(StringComparer.Ordinal);
        readonly Dictionary<Type, List<MemberInfo>> craftMembers = new Dictionary<Type, List<MemberInfo>>();
        readonly HashSet<string> warned = new HashSet<string>();
        readonly HashSet<string> diagnostic = new HashSet<string>(StringComparer.Ordinal);
        string lastRecipeSummary = "";
        enum State { Unknown, Idle, Assigned, Moving, Working, Blocked, Waiting, AtStation, Unassigned }
        sealed class Worker
        {
            public string Id, Role, Zone, Station, StationKey, Name, Native, Reason;
            public string Area, Workplace, Search, Number = "";
            public string PorterNote = "";
            public string RecipeId = "", RecipeInfo = "Nie odczytano bieżącej receptury.";
            public bool? NotStarted;
            public bool RecipeComplete;
            public object Zombie, StationObject, Craftable, Component, Element;
            public string StartStatus = "", StartBefore = "";
            public bool F6StartBlock;
            public float StartAge;
            public readonly List<Ingredient> Ingredients = new List<Ingredient>();
            public State Status;
            public float Duration;
            public readonly HashSet<string> Products = new HashSet<string>(StringComparer.Ordinal);
        }
        sealed class Ingredient
        {
            public string Id, Label;
            public bool FromStation;
            public bool? Group;
            public long? Required, Local, Global;
            public long? Missing { get { return Required.HasValue && Local.HasValue ? (long?)Math.Max(0L, Required.Value - Local.Value) : null; } }
        }
        sealed class InventorySnapshot
        {
            public bool Complete = true;
            public readonly Dictionary<string,long> Amounts = new Dictionary<string,long>(StringComparer.Ordinal);
            public long? Get(string id) { long n; return Complete ? (Amounts.TryGetValue(id,out n) ? (long?)n : 0L) : null; }
        }
        sealed class RefComparer : IEqualityComparer<object>
        {
            public new bool Equals(object a, object b) { return System.Object.ReferenceEquals(a,b); }
            public int GetHashCode(object a) { return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(a); }
        }
        sealed class Observation { public string Signature; public float First, Last; }
        sealed class Limit { public string Key, Label; public int Cap; public long? Amount; }

        void Awake()
        {
            modEnabled = Config.Bind("General", "Enabled", true, "Enable Zombie Engineer.");
            hotkey = Config.Bind("General", "OpenKey", KeyCode.F9, "Open / close engineer dashboard.");
            panelScale = Config.Bind("Panel", "WindowScale", 1.15f, "Preferred UI scale; fit to screen.");
            interval = Config.Bind("Analysis", "RefreshSeconds", 2f, "Refresh interval while dashboard is open or engineer is assigned (1-10 s).");
            savedEngineer = Config.Bind("Engineer", "SelectedId", "", "Last selected registered zombie ID; restored only on an exact registry match.");
            deliveries = Config.Bind("Engineer", "Deliveries", true, "Allow idle supplier station caretakers to deliver missing ingredients while an engineer is assigned.");
            porterDeliveries = Config.Bind("Engineer", "PorterDeliveries", true, "Allow idle porters to fetch missing ingredients from chests in other zones of the same scene.");
            performanceDiagnostics = Config.Bind("Analysis", "PerformanceDiagnostics", false, "Log aggregate F9/stone timings every 15 seconds and stone decisions; disabled by default.");
            stoneStockEnabled = Config.Bind("Engineer", "LimitStoneStock", true, "Limit new native stone deliveries to 50% of destination capacity, including incoming backpacks.");
            BindLeaves();
            BindCrystals();
            notifications = Config.Bind("Engineer", "Notifications", true, "Show advisory notifications during single-player gameplay.");
            alertInterval = Config.Bind("Engineer", "NotificationIntervalSeconds", 45f, "Minimum gap between notifications (15-300 s).");
            sustained = Config.Bind("Analysis", "PersistentSeconds", 20f, "Observed continuous state before persistent warning (10-120 s).");
            observeStart = Config.Bind("Analysis", "ObserveCraftStart", true, "Observe existing GetStartCraftStatus calls without changing their result. Restart to install/remove hooks.");
            try {
                string dll = Path.Combine(Application.dataPath, "Managed", "Assembly-CSharp.dll");
                using (var hash = SHA256.Create()) using (var input = File.OpenRead(dll)) {
                    string actual = BitConverter.ToString(hash.ComputeHash(input)).Replace("-", "").ToLowerInvariant();
                    if (actual != ExpectedSha) throw new InvalidOperationException("Unsupported Assembly-CSharp SHA-256: " + actual);
                }
                Assembly game = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "Assembly-CSharp") ?? Assembly.Load("Assembly-CSharp");
                mainType = game.GetType("MainGame", true); systemType = game.GetType("ZombieSystemData", true);
                zombieType = game.GetType("ZombieWgoData", true); guidType = game.GetType("SGuid", true);
                craftType = game.GetType("CraftComponent", true);
                balanceType = game.GetType("GameBalance", false); needType = game.GetType("NeedItemData", false);
                expressionType = game.GetType("LazyExpression", false); wgoType = game.GetType("WgoData", false);
                networkType = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("LazyNetwork", false)).FirstOrDefault(t => t != null);
                getZombie = systemType.GetMethod("GetZombie", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, new Type[] { guidType }, null);
                if (getZombie == null || getZombie.ReturnType != zombieType || Find(systemType, "zombieOnSceneWgoIds") == null || Find(mainType, "ZombieSystemData") == null || networkType == null)
                    throw new MissingMemberException("Zombie registry or single-player guard API");
                ready = true;
                Logger.LogInfo("Zombie Engineer 0.4.4 alpha: F9, registry validated.");
                mainThread = System.Threading.Thread.CurrentThread.ManagedThreadId;
                if (observeStart.Value) InstallProbe(game);
                InstallStoneStock(game);
                InstallDeliveries(game);
            } catch (Exception ex) { ready = false; error = "Niezgodna wersja gry lub API. Sprawdź LogOutput.log."; Logger.LogError(ex); }
        }
        void InstallProbe(Assembly game)
        {
            try {
                Type element = game.GetType("CraftElementBase",true), multi = game.GetType("MultiInventory",true);
                probeTarget = craftType.GetMethod("GetStartCraftStatus",Members,null,new[]{element,multi},null);
                if (probeTarget == null || probeTarget.ReturnType != typeof(CraftStatus)) throw new MissingMethodException("GetStartCraftStatus(CraftElementBase, MultiInventory):CraftStatus");
                probeHarmony = new Harmony(ProbeId); probeOwner = this;
                var prefix = new HarmonyMethod(typeof(Plugin).GetMethod("ObserveBegin",Members));
                var before = new HarmonyMethod(typeof(Plugin).GetMethod("ObserveBeforeF6",Members));
                before.priority = Priority.First; before.before = new[]{StockId};
                var after = new HarmonyMethod(typeof(Plugin).GetMethod("ObserveAfterF6",Members));
                after.priority = Priority.Last; after.after = new[]{StockId};
                probeHarmony.Patch(probeTarget,prefix:prefix,postfix:before);
                probeHarmony.Patch(probeTarget,postfix:after);
                probeReady=true;
                Logger.LogInfo("ZombieEngineer start probe: observing native calls; no result modifications.");
            } catch(Exception ex) {
                probeReady=false; probeOwner=null;
                try { if(probeHarmony!=null) probeHarmony.UnpatchSelf(); } catch { }
                Warn("start probe unavailable; fallback to registry",ex);
            }
        }
        static void ObserveBegin(object __instance,object __0,out ProbeCall __state)
        {
            __state=null; Plugin p=probeOwner;
            if(p==null||!p.probeReady||!p.modEnabled.Value||!p.observeStart.Value||System.Threading.Thread.CurrentThread.ManagedThreadId!=p.mainThread||p.world==null||!p.Monitoring) return;
            try {
                if(__0==null||!System.Object.ReferenceEquals(p.Safe(__instance,"CurrentCraftElement"),__0)) return;
                __state=new ProbeCall{World=p.world};
            } catch(Exception ex) { p.Warn("start probe prefix",ex); }
        }
        static void ObserveBeforeF6(CraftStatus __result,ProbeCall __state)
        {
            if(__state!=null) __state.Before=__result.ToString();
        }
        bool OnlyF6BetweenObservers()
        {
            // Verify live patch list at the moment of a transition. Other postfixes
            // make attribution uncertain even if the status matches F6's pattern.
            var info=Harmony.GetPatchInfo(probeTarget);
            if(info==null||info.Postfixes.Count!=3) return false;
            int ours=0, stock=0;
            foreach(var patch in info.Postfixes) {
                if(patch.owner==ProbeId&&patch.PatchMethod!=null&&patch.PatchMethod.DeclaringType==typeof(Plugin)&&(patch.PatchMethod.Name=="ObserveBeforeF6"||patch.PatchMethod.Name=="ObserveAfterF6")) ours++;
                else if(patch.owner==StockId&&patch.PatchMethod!=null&&patch.PatchMethod.DeclaringType!=null&&patch.PatchMethod.DeclaringType.FullName=="GK2.GlobalStockManager.Hooks"&&patch.PatchMethod.Name=="AfterStartStatus") stock++;
                else return false;
            }
            return ours==2&&stock==1;
        }
        static void ObserveAfterF6(object __instance,object __0,CraftStatus __result,ProbeCall __state)
        {
            Plugin p=probeOwner;
            if(p==null||__state==null||__state.Before==null||!System.Object.ReferenceEquals(__state.World,p.world)) return;
            try {
                string after=__result.ToString();
                bool f6=__state.Before=="OK"&&after=="NotEnoughSpaceInMultiInventory"&&p.OnlyF6BetweenObservers();
                if(p.startReadings.Count>=512&&!p.startReadings.ContainsKey(__instance)) p.startReadings.Clear();
                p.startReadings[__instance]=new StartReading{World=p.world,Element=__0,Before=__state.Before,After=after,F6=f6,Time=Time.realtimeSinceStartup};
            } catch(Exception ex) { p.Warn("start probe postfix",ex); }
        }
        void ApplyStartReading(object component,object element,Worker w)
        {
            if(!probeReady||!observeStart.Value||w.NotStarted!=true||component==null) return;
            StartReading r; if(!startReadings.TryGetValue(component,out r)) return;
            float age=Time.realtimeSinceStartup-r.Time;
            if(!System.Object.ReferenceEquals(r.World,world)||!System.Object.ReferenceEquals(r.Element,element)||age<0f||age>Mathf.Max(15f,3f*RefreshSeconds)) return;
            w.StartStatus=r.After; w.StartBefore=r.Before; w.F6StartBlock=r.F6; w.StartAge=age;
            string key="start:"+w.Role+":"+w.StartBefore+":"+w.StartStatus+":"+w.F6StartBlock;
            if(diagnostic.Count<200&&diagnostic.Add(key)) Logger.LogInfo("ZombieEngineer start status role="+w.Role+"; before="+w.StartBefore+"; after="+w.StartStatus+"; f6="+w.F6StartBlock);
        }
        /// <summary>Reuse metadata lookups for the dashboard's repeated native reads.</summary>
        static MemberInfo Find(Type type, string name) { return NativeMemberCache.Find(type, name); }
        static object Read(object target, string name)
        {
            if (target == null) return null;
            Type type = target as Type ?? target.GetType(); object instance = target is Type ? null : target;
            MemberInfo m = Find(type, name); PropertyInfo p = m as PropertyInfo; FieldInfo f = m as FieldInfo;
            if (p != null && (instance != null || p.GetGetMethod(true).IsStatic)) return p.GetValue(p.GetGetMethod(true).IsStatic ? null : instance, null);
            if (f != null && (instance != null || f.IsStatic)) return f.GetValue(f.IsStatic ? null : instance);
            return null;
        }
        object Safe(object target, string name)
        {
            try { return Read(target, name); }
            catch (Exception ex) { Warn("read:" + name + ":" + (target == null ? "null" : target.GetType().FullName), ex); return null; }
        }
        void Warn(string key, Exception ex) { if (warned.Count < 120 && warned.Add(key)) Logger.LogWarning("ZombieEngineer " + key + ": " + ex); }
        static string Text(object o) { return o == null ? "" : Convert.ToString(o, System.Globalization.CultureInfo.InvariantCulture); }
        static bool? Flag(object o) { return o is bool ? (bool?)o : null; }
        static IEnumerable Many(object o) { return o as IEnumerable ?? new object[0]; }
        static readonly Dictionary<string,string> PlaceNames = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) {
            {"vineyard","Winnica"},{"yard","Podwórze"},{"mine","Kopalnia"},{"garden","Ogród"},{"vineyard_basement","Piwnica winnicy"},
            {"conveyor","Fabryka"},{"conveyor_storage","Magazyn fabryki"},{"warehouse","Magazyn"},
            {"home","Dom"},{"alchemy_lab","Laboratorium alchemiczne"},{"basement_writing","Piwnica – pisarstwo"},
            {"vine_press","Prasa do winogron"},{"garden_carrot_ready","Marchew – gotowa do zbioru"},
            {"mine_ore_coal_crafter","Wydobycie węgla"},{"millstone","Kamień młyński"},
            {"porter_station_conveyor_storage","Stacja tragarzy fabryki"},{"zombie_supplier_station","Stacja dostawcy"},
            {"zombie_supplier_station_mini","Mała stacja dostawcy"},
            {"conveyor_assemblybench_t2","Stanowisko montażowe II"},{"chopping_spot","Stanowisko rąbania drewna"},
            {"conv_box_iron_ingot","Pakowanie sztabek żelaza"},{"porter_station_sawmill","Stacja tragarzy tartaku"},
            {"porter_station_sawmill_2","Stacja tragarzy tartaku II"},{"porter_station_vineyard","Stacja tragarzy winnicy"},
            {"sawmill","Tartak"},{"sawmill_wood_crafter","Obróbka drewna"},{"weaving_loom","Krosno"},
            {"vineyard_crafter","Stanowisko w winnicy"},{"warehouse_cellar","Piwnica magazynu"},
            {"astrologer_tower","Wieża astrologa"},{"bathhouse","Łaźnia"},{"carrier","Tragarze"},
            {"church","Kościół"},{"graveyard","Cmentarz"},{"morgue","Kostnica"}
        };
        static string Friendly(string s) { string label; return String.IsNullOrEmpty(s) ? "Nieodczytane" : PlaceNames.TryGetValue(s,out label) ? label : s.Replace('_',' '); }
        static string RoleLabel(string s) {
            switch (s) { case "Crafter": return "Rzemieślnik"; case "Porter": return "Tragarz"; case "Caretaker": return "Dostawca"; case "Gardener": return "Ogrodnik"; case "Fisher": return "Rybak"; case "Fighter": return "Wojownik"; case "Quarryman": return "Kamieniarz"; case "ConveyorCrafter": return "Rzemieślnik fabryki"; case "ConveyorTransporter": return "Transporter fabryki"; case "Free": return "Wolny"; default: return Friendly(s); }
        }
        static string StateLabel(State s) {
            switch(s) { case State.Idle: return "Brak operacji"; case State.Working: return "Pracuje"; case State.Moving: return "W drodze"; case State.Assigned: return "Ma zadanie"; case State.Blocked: return "Wstrzymany"; case State.Waiting: return "Oczekuje"; case State.AtStation: return "Na stanowisku"; case State.Unassigned: return "Wolna rola"; default: return "Brak odczytu stanu"; }
        }
        object Session()
        {
            if (!ready) return null;
            object main = Read(mainType, "Instance");
            if (main == null || Text(Read(main, "gameState")) != "InGame") return null;
            bool? initialized = Flag(Read(networkType, "IsInitialized"));
            if (!initialized.HasValue) return null;
            if (initialized.Value) {
                object net = Read(networkType, "NetworkManager");
                if (net == null || Flag(Read(net, "IsCoopGame")) != false) return null;
            }
            object player = Read(mainType, "PlayerData");
            if (player == null || String.IsNullOrEmpty(Text(Read(player, "currentGameSceneId")))) return null;
            return Read(Read(main, "GameSave"), "WorldData");
        }
        /// <summary>Read the current key state every frame, but resolve the optional InputSystem type and key name only when needed.</summary>
        bool KeyPressed()
        {
            KeyCode key = hotkey.Value;
            if (oldInput) { try { if (Input.GetKeyDown(key)) return true; } catch { oldInput = false; } }
            try {
                if (keyboardType == null) {
                    float now = Time.realtimeSinceStartup;
                    if (now < nextKeyboardProbe) return false;
                    nextKeyboardProbe = now + 5f;
                    keyboardType = Type.GetType("UnityEngine.InputSystem.Keyboard, Unity.InputSystem");
                    if (keyboardType == null) return false;
                }
                if (keyboardKey == null || keyboardKeyCode != key) {
                    keyboardKeyCode = key;
                    keyboardKey = key.ToString().ToLowerInvariant() + "Key";
                }
                return Flag(Safe(Safe(Safe(keyboardType, "current"), keyboardKey), "wasPressedThisFrame")) == true;
            } catch { return false; }
        }
        void Reset(bool clearEngineer)
        {
            ResetDeliveries(); ResetLeaves(); ResetCrystals();
            workers.Clear(); limits.Clear(); history.Clear(); zoneSnapshots.Clear(); stationSnapshots.Clear(); startReadings.Clear(); world = null; sampledAt = 0f; next = 0f; unresolved = 0;
            ClearAlerts(); expandedIssue = ""; pendingIssue = null;
            if (clearEngineer) { engineerId = ""; selectedZone = ""; engineerQuery = ""; idleFilter = false; showWorkerIds = false; rosterSort = RosterSort.Name; selectionNotice = ""; }
        }
        void ClearAlerts()
        {
            delivered.Clear(); alertTitle = ""; alertBody = ""; alertKey = ""; alertUntil = 0f; nextAlert = 0f;
        }
        void SetEngineer(string id)
        {
            if (engineerId == id) return;
            engineerId = id; history.Clear(); startReadings.Clear(); expandedIssue = ""; pendingIssue = null; ClearAlerts(); next = 0f;
            try {
                savedEngineer.Value = id; Config.Save();
                selectionNotice = id.Length == 0 ? "Odwołano inżyniera." : "Wyznaczono inżyniera. Wybór zapisany.";
                Logger.LogInfo("Zombie Engineer: selection " + (id.Length == 0 ? "cleared" : id));
            } catch (Exception ex) { selectionNotice = "Wybór zmieniony w sesji, ale zapis konfiguracji nieudany. Sprawdź log."; Warn("save engineer config", ex); }
        }
        void TogglePanel()
        {
            open = !open; next = 0f; scroll = Vector2.zero; reportRightScroll = Vector2.zero; alertUntil = 0f;
            if (!open && engineerId.Length == 0) { workers.Clear(); limits.Clear(); history.Clear(); sampledAt = 0f; }
        }
        float AlertIntervalSeconds { get { float f = alertInterval.Value; return Single.IsNaN(f) || Single.IsInfinity(f) ? 45f : Mathf.Clamp(f, 15f, 300f); } }
        float RefreshSeconds { get { float f = interval.Value; return Single.IsNaN(f) || Single.IsInfinity(f) ? 2f : Mathf.Clamp(f, 1f, 10f); } }
        float PersistentSeconds { get { float f = sustained.Value; return Single.IsNaN(f) || Single.IsInfinity(f) ? 20f : Mathf.Clamp(f, 10f, 120f); } }
        bool Monitoring { get { return open || porterRuns.Count>0 || (engineerId.Length > 0 && (notifications.Value || DeliveriesEnabled || LeavesEnabled)); } }
        void Update()
        {
            if(pendingIssue!=null) { expandedIssue=pendingIssue; pendingIssue=null; }
            if (!ready || !modEnabled.Value) { open = false; Reset(true); return; }
            try {
                if (KeyPressed()) TogglePanel();
                object active = Session();
                if (active == null) { if (world != null) Reset(true); open = false; return; }
                if (!System.Object.ReferenceEquals(active, world)) {
                    Reset(true); world = active;
                    // The ID is only a candidate until it appears in the current registry.
                    engineerId = savedEngineer.Value ?? "";
                }
                RefreshCrystals();
                if (!Monitoring) { alertUntil = 0f; history.Clear(); startReadings.Clear(); return; }
                if (!notifications.Value) alertUntil = 0f;
                if (Time.realtimeSinceStartup < next) return;
                RefreshProfiled(active);
                error = "";
                UpdateAlerts();
            } catch (Exception ex) {
                workers.Clear(); limits.Clear(); history.Clear(); startReadings.Clear(); ClearAlerts(); sampledAt = 0f; next = Time.realtimeSinceStartup + 5f;
                error = "Raport niedostępny: błąd odczytu. Sprawdź log."; Warn("refresh", ex);
            }
        }
        /// <summary>Measure the existing dashboard refresh only when diagnostics are explicitly enabled.</summary>
        void RefreshProfiled(object active)
        {
            if (!performanceDiagnostics.Value) { Refresh(active); return; }
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            try { Refresh(active); }
            finally {
                long ticks = System.Diagnostics.Stopwatch.GetTimestamp() - start;
                refreshProfileCount++; refreshProfileTicks += ticks; refreshLongest = Math.Max(refreshLongest, ticks);
                float now = Time.realtimeSinceStartup;
                if (nextRefreshProfile == 0f) nextRefreshProfile = now + 15f;
                else if (now >= nextRefreshProfile) {
                    double factor = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                    Logger.LogInfo("ZombieEngineer F9 perf: refreshes=" + refreshProfileCount + " workers=" + workers.Count +
                        " avg_ms=" + (refreshProfileTicks * factor / refreshProfileCount).ToString("F2") +
                        " max_ms=" + (refreshLongest * factor).ToString("F2"));
                    refreshProfileCount = 0; refreshProfileTicks = refreshLongest = 0; nextRefreshProfile = now + 15f;
                }
            }
        }
        string GuidId(object guid)
        {
            if (guid == null || !guidType.IsInstanceOfType(guid)) return "";
            string id = Text(Safe(guid, "Id"));
            return id == "00000000-0000-0000-0000-000000000000" ? "" : id;
        }
        bool SameWorker(object candidate, object zombie)
        {
            if (candidate == null || !zombieType.IsInstanceOfType(candidate)) return false;
            if (System.Object.ReferenceEquals(candidate, zombie)) return true;
            string a = GuidId(Safe(candidate, "UniqueId")), b = GuidId(Safe(zombie, "UniqueId"));
            return a.Length > 0 && a == b;
        }
        List<MemberInfo> CraftMembers(Type type)
        {
            List<MemberInfo> list; if (craftMembers.TryGetValue(type, out list)) return list;
            list = new List<MemberInfo>(); var seen = new HashSet<string>();
            for (Type t = type; t != null && t != typeof(object); t = t.BaseType) foreach (MemberInfo m in t.GetMembers(Members)) {
                FieldInfo f = m as FieldInfo; PropertyInfo p = m as PropertyInfo; Type mt = null;
                if (f != null && !f.IsStatic) mt = f.FieldType;
                else if (p != null && p.GetIndexParameters().Length == 0 && p.GetGetMethod(true) != null && !p.GetGetMethod(true).IsStatic) mt = p.PropertyType;
                string name = m.Name.Replace("_", "").ToLowerInvariant();
                if (mt != null && (craftType.IsAssignableFrom(mt) || name == "craftcomponent" || name == "craft") && seen.Add(m.Name)) list.Add(m);
            }
            craftMembers[type] = list; return list;
        }
        void AddCraft(object target, List<object> list)
        {
            if (target == null) return;
            if (craftType.IsInstanceOfType(target)) { if (!list.Any(o => System.Object.ReferenceEquals(o, target))) list.Add(target); return; }
            foreach (MemberInfo m in CraftMembers(target.GetType())) {
                object c = Safe(target, m.Name);
                if (c != null && craftType.IsInstanceOfType(c) && !list.Any(o => System.Object.ReferenceEquals(o, c))) list.Add(c);
            }
        }
        bool? Pause(object component)
        {
            try {
                MethodInfo m = component.GetType().GetMethod("IsWorkPausedByMove", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
                return m != null && m.ReturnType == typeof(bool) ? Flag(m.Invoke(component, null)) : null;
            } catch (Exception ex) { Warn("craft pause", ex); return null; }
        }
        void AddProduct(HashSet<string> target, string id) { if (!String.IsNullOrEmpty(id)) target.Add(id); }
        void DefinitionProducts(object output, HashSet<string> target)
        {
            foreach (object e in Many(Safe(output, "chanceOutputItems"))) {
                string id = Text(Safe(e, "id")); if (id.Length > 0) AddProduct(target, (Flag(Safe(e, "isStarGroup")) == true ? "group:" : "") + id);
            }
            foreach (object group in Many(Safe(output, "groupChanceOutputItems"))) foreach (object e in Many(Safe(group, "chanceItems"))) {
                string id = Text(Safe(e, "id")); if (id.Length > 0) AddProduct(target, (Flag(Safe(e, "isStarGroup")) == true ? "group:" : "") + id);
            }
        }
        void ReadProducts(object element, HashSet<string> products)
        {
            // Potential output only. Never invoke game RNG, start/finish recipes or reserve materials.
            object def = Safe(element, "Def");
            DefinitionProducts(Safe(def, "outputItems"), products); DefinitionProducts(Safe(def, "addItemsToWgoOnFinish"), products);
            // Custom outputs are already present in native data. Do not query or generate pre-output properties.
            if (Flag(Safe(element, "HasCustomCraftOutput")) == true)
                foreach (object e in Many(Safe(element, "customCraftOutput"))) AddProduct(products, Text(Safe(e, "id")));
        }
        // Recipe requirements use the same named API as Smart Stock LocalCoal.
        // Never start a recipe, call a native craft status (other mods patch it),
        // allocate materials, roll outputs, or change the game inventory.
        void EnsureItemNames()
        {
            try {
                object balance = Safe(balanceType,"Me");
                if (balance == null || System.Object.ReferenceEquals(nameBalance,balance)) return;
                itemNames.Clear(); itemDefs.Clear();
                foreach (object d in Many(Read(balance,"itemDefs"))) {
                    string id = Text(Safe(d,"id")); if (id.Length == 0) continue;
                    string name = id;
                    try { MethodInfo m = d.GetType().GetMethod("GetHeader",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance,null,Type.EmptyTypes,null);
                        if (m != null && m.ReturnType == typeof(string)) { string n = (string)m.Invoke(d,null); if (!String.IsNullOrEmpty(n)) name = n; }
                    } catch { }
                    itemNames[id] = name; itemDefs[id] = d;
                }
                nameBalance = balance;
            } catch (Exception ex) { Warn("item catalog",ex); }
        }
        string ItemName(string id) { string n; return itemNames.TryGetValue(id,out n) ? n : Friendly(id); }
        long? NeedQuantity(object need, object craftable)
        {
            try {
                object value = Read(need,"count");
                if (value is int) return (int)value >= 0 ? (long?)(int)value : null;
                if (value == null || expressionType == null || !expressionType.IsInstanceOfType(value)) return null;
                // Smart Stock confirms the parameterless EvaluateInt() on LazyExpression.
                // Prefer the WgoData overload when an actual WgoData context exists.
                MethodInfo m = null; object[] args = null;
                if (wgoType != null && craftable != null && wgoType.IsInstanceOfType(craftable)) {
                    m = expressionType.GetMethod("EvaluateInt",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance,null,new[]{wgoType},null);
                    if (m != null) args = new[]{craftable};
                }
                if (m == null) m = expressionType.GetMethod("EvaluateInt",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance,null,Type.EmptyTypes,null);
                if (m == null || m.ReturnType != typeof(int)) return null;
                int n = (int)m.Invoke(value,args); return n >= 0 ? (long?)n : null;
            } catch (Exception ex) { Warn("recipe count",ex); return null; }
        }
        bool ReadNeedList(object def, string member, bool station, object craftable, Worker w)
        {
            try {
                if (Find(def.GetType(),member) == null) return false;
                object data = Read(def,member);
                if (data == null) return true; // present member with null list = no entries
                IEnumerable list = data as IEnumerable;
                if (list == null || data is string) return false;
                bool complete = true;
                foreach (object n in list) {
                    if (n == null || needType == null || !needType.IsInstanceOfType(n)) { complete = false; continue; }
                    string id = Text(Read(n,"id"));
                    if (id.Length == 0) { complete = false; continue; }
                    bool? group = Flag(Read(n,"IsGroup")); long? required = NeedQuantity(n,craftable);
                    if (!group.HasValue || !required.HasValue) complete = false;
                    Ingredient previous = w.Ingredients.FirstOrDefault(x => x.Id == id && x.FromStation == station && x.Group == group);
                    if (previous != null) previous.Required = previous.Required.HasValue && required.HasValue ? (long?)(previous.Required.Value + required.Value) : null;
                    else w.Ingredients.Add(new Ingredient { Id = id, Label = ItemName(id), FromStation = station, Group = group, Required = required });
                }
                return complete;
            } catch (Exception ex) { Warn("recipe "+member,ex); return false; }
        }
        void ReadInventory(object wgo, InventorySnapshot snapshot, HashSet<object> roots)
        {
            try {
                if (wgo == null) { snapshot.Complete = false; return; }
                object inv = Read(wgo,"Inventory"); object root = Read(inv,"Data");
                if (root == null) { snapshot.Complete = false; return; }
                if (!roots.Add(root)) return; // TOP access aliases can point to the same Item
                if (Find(root.GetType(),"Inventory") == null) { snapshot.Complete = false; return; }
                object raw = Read(root,"Inventory");
                if (raw == null) return;
                IEnumerable items = raw as IEnumerable;
                if (items == null || raw is string) { snapshot.Complete = false; return; }
                foreach (object item in items) {
                    if (item == null || Flag(Read(item,"IsEmpty")) == true) continue;
                    string id = Text(Read(item,"id")); object count = Read(item,"Count");
                    if (id.Length == 0 || !(count is int) || (int)count < 0) { snapshot.Complete = false; continue; }
                    long before; snapshot.Amounts.TryGetValue(id,out before); snapshot.Amounts[id] = before + (int)count;
                }
            } catch (Exception ex) { snapshot.Complete = false; Warn("recipe inventory",ex); }
        }
        InventorySnapshot StockAt(object source, bool station)
        {
            if (source == null) return null;
            var cache = station ? stationSnapshots : zoneSnapshots;
            InventorySnapshot result;
            if (cache.TryGetValue(source,out result)) return result;
            result = MeasureStock(source,station);
            cache[source] = result;
            return result;
        }
        InventorySnapshot MeasureStock(object source, bool station)
        {
            var result = new InventorySnapshot();
            var roots = new HashSet<object>(new RefComparer());
            try {
                if (station) ReadInventory(source,result,roots);
                else {
                    // Same native index used by Smart Stock. Physical counts only:
                    // no claim that all items are usable by this particular worker.
                    IEnumerable entries = Read(source,"MultiInventoryWgoDatas") as IEnumerable;
                    if (entries == null) result.Complete = false;
                    else foreach (object e in entries) {
                        if (e == null || zombieType.IsInstanceOfType(e)) continue;
                        ReadInventory(e,result,roots);
                    }
                }
            } catch (Exception ex) { result.Complete = false; Warn("zone inventory",ex); }
            return result;
        }
        void ReadRecipe(object element, object craftable, object zone, Worker w)
        {
            object def = Safe(element,"Def"); if (def == null) return;
            w.RecipeId = Text(Safe(def,"id"));
            bool a = ReadNeedList(def,"needItems",false,craftable,w);
            bool b = ReadNeedList(def,"needItemsFromWgo",true,craftable,w);
            w.RecipeComplete = a && b;
            w.RecipeInfo = w.RecipeComplete ? (w.Ingredients.Count == 0 ? "Brak składników w odczytanych listach receptury." : "Składniki jednej partii według definicji gry.") : "Niepełny odczyt wymagań receptury.";
            foreach (Ingredient i in w.Ingredients) {
                // IsGroup describes alternatives; a sum of star qualities is not always valid.
                if (i.Group != false) continue;
                InventorySnapshot snapshot = StockAt(i.FromStation ? craftable : zone,i.FromStation);
                i.Local = snapshot == null ? null : snapshot.Get(i.Id);
            }
        }
        IEnumerable<Ingredient> Shortages(Worker w)
        {
            // Started recipes may have already consumed the ingredients.
            return w.NotStarted == true && w.Status != State.Working ? w.Ingredients.Where(i => i.Group == false && i.Missing.HasValue && i.Missing.Value > 0) : Enumerable.Empty<Ingredient>();
        }
        string ShortageText(Worker w)
        {
            return String.Join(", ",Shortages(w).Take(3).Select(i => i.Label+" − "+i.Missing.Value+" szt. ("+(i.FromStation?"stanowisko":"strefa")+")").ToArray());
        }
        State CraftState(object zombie, object station, Worker row, out string reason)
        {
            reason = ""; var candidates = new List<object>();
            AddCraft(station, candidates); AddCraft(zombie, candidates); AddCraft(Safe(station, "CraftableObject"), candidates); AddCraft(Safe(zombie, "CraftableObject"), candidates);
            State best = State.Unknown; object foundElement = null, foundCraftable = null, foundComponent = null; bool ambiguous = false;
            foreach (object c in candidates) {
                object element = Safe(c, "CurrentCraftElement"); if (element == null) continue;
                object craftable = Safe(c, "CraftableObject");
                object owner = Safe(Safe(element, "ParamsData"), "WorkerForParams") ?? Safe(craftable, "CraftableAttachedWorker") ?? Safe(craftable, "Worker");
                if (owner == null && System.Object.ReferenceEquals(craftable, station)) owner = Safe(station, "Worker");
                if (!SameWorker(owner, zombie)) continue;
                ReadProducts(element, row.Products);
                bool? es = Flag(Safe(element, "IsStarted")), cs = Flag(Safe(c, "IsStarted")), finished = Flag(Safe(element, "IsFinished"));
                bool? notStarted = !(es.HasValue && cs.HasValue && es != cs) && (es ?? cs) == false && finished == false ? (bool?)true : null;
                if (foundElement != null && (!System.Object.ReferenceEquals(foundElement,element) || !System.Object.ReferenceEquals(foundCraftable,craftable) || !System.Object.ReferenceEquals(foundComponent,c) || row.NotStarted != notStarted)) ambiguous = true;
                foundElement = element; foundCraftable = craftable; foundComponent = c; row.NotStarted = notStarted;
                bool? held = Flag(Safe(c, "IsPreFinishHeld")), delayed = Flag(Safe(c, "IsFinishDelayed")), paused = Pause(c);
                State value = State.Unknown; string why = "";
                if (held == true) { value = State.Blocked; why = "CraftComponent.IsPreFinishHeld"; }
                else if (paused == true) { value = State.Blocked; why = "CraftComponent.IsWorkPausedByMove"; }
                else if (delayed == true) { value = State.Assigned; why = "CraftComponent.IsFinishDelayed"; }
                else if (es.HasValue && cs.HasValue && es != cs) continue;
                else if ((es ?? cs) == true && finished == false) { value = State.Working; why = "Rozpoczęta i niezakończona receptura"; }
                else if ((es ?? cs) == false && finished == false) { value = State.Assigned; why = "Receptura jeszcze nierozpoczęta"; }
                if (value == State.Unknown) continue;
                if (best != State.Unknown && best != value) { reason = "Sprzeczne dane komponentów"; row.NotStarted = null; return State.Unknown; }
                best = value; reason = why;
            }
            if (foundElement != null && !ambiguous) {
                row.Craftable=foundCraftable; row.Component=foundComponent; row.Element=foundElement;
                ReadRecipe(foundElement,foundCraftable,Safe(foundCraftable,"WorldZoneData") ?? Safe(station,"WorldZoneData") ?? Safe(zombie,"WorldZoneData"),row);
                ApplyStartReading(foundComponent,foundElement,row);
            }
            else if (ambiguous) { row.NotStarted = null; row.RecipeInfo = "Niejednoznaczny wybór bieżącej receptury."; }
            return best;
        }
        State Classify(object zombie, object station, Worker row)
        {
            string role = row.Role;
            object native = role.Length == 0 ? null : Safe(zombie, role + "State") ?? Safe(zombie, Char.ToLowerInvariant(role[0]) + role.Substring(1) + "State");
            row.Native = native != null && native.GetType().IsEnum ? Text(native) : "";
            string why; State craft = CraftState(zombie, station, row, out why);
            switch(row.Native) {
                case "FailedToFindPath": case "WaitingForItems": case "WaitingForOutput": case "Blocked": case "Paused": row.Reason = row.Native; return State.Blocked;
                case "CanNotPutItemToInventory": row.Reason = "Gra: nie można odłożyć przedmiotu do inwentarza"; return State.Blocked;
                case "WaitingForStorage": row.Reason = "Gra: oczekiwanie na magazyn"; return State.Waiting;
            }
            if (craft == State.Blocked) { row.Reason = why; return craft; }
            if (Flag(Safe(Safe(zombie, "MovementComponent"), "IsMoving")) == true) { row.Reason = "MovementComponent.IsMoving"; return State.Moving; }
            if(role=="Porter" && porterReady) {
                PorterRun run;
                if(porterRuns.TryGetValue(zombie,out run)) {
                    row.Reason=run.Returning ? "Wraca na stację tragarza" : "Dostawa do strefy "+ZoneName(run.Job.Zone);
                    return State.Assigned;
                }
                if((int)readFlag.Invoke(zombie,new object[]{AtStation})==1 && BagEmpty(Read(zombie,"porterInventory"))) {
                    row.Reason="Tragarz czeka na stacji z pustym plecakiem";
                    return State.AtStation;
                }
            }
            if (craft == State.Working) { row.Reason = why; return craft; }
            if (row.F6StartBlock && row.NotStarted==true) { row.Reason = "Zaobserwowano blokadę startu przez F6"; return State.Blocked; }
            if (row.StartStatus.Length>0 && row.StartStatus!="OK" && row.NotStarted==true) { row.Reason = "Gra/mod zwrócił odmowę startu: "+row.StartStatus; return State.Blocked; }
            switch(row.Native) {
                case "WaitingOtherCaretakersOnInventory": row.Reason="Gra: oczekuje na innych dostawców przy inwentarzu"; return State.Waiting;
                case "WaitingForWgoDeath": row.Reason="Gra: oczekuje na zmianę stanu obiektu ogrodniczego"; return State.Waiting;
                case "GatheringPlants": case "PlantingSeeds": case "Mining": case "PickingUpOrderItemFromInventory":
                    row.Reason="Natywny stan operacji: "+row.Native; return State.Working;
            }
            if (craft == State.Assigned) { row.Reason = why; return craft; }
            if (why == "Sprzeczne dane komponentów") { row.Reason = why; return State.Unknown; }
            if (Flag(Safe(zombie, "IsWorking")) == true) { row.Reason = "IsWorking"; return State.Working; }
            if (role.Length > 0 && Flag(Safe(zombie, "Has" + role + "ExecutingOrder")) == true) { row.Reason = "Aktywne zlecenie"; return State.Assigned; }
            switch(row.Native) {
                case "GoToInventoryToPickUpOrderItem": row.Reason = row.Native; return State.Assigned;
                case "Idle": case "WaitingForOrder": case "WaitForOrder": case "WaitingForTask": case "WaitForTask": row.Reason = row.Native; return State.Idle;
            }
            if (Flag(Safe(zombie, "IsIdle")) == true) { row.Reason = "IsIdle"; return State.Idle; }
            if (row.Native=="OnStation") { row.Reason="Gra: na stanowisku; nie potwierdzono operacji"; return State.AtStation; }
            if (role=="Free") { row.Reason="Rola Free; nie oznacza potwierdzonej bezczynności"; return State.Unassigned; }
            if (row.Native.StartsWith("GoTo",StringComparison.Ordinal)) { row.Reason="Gra: zadanie dojścia; ruch niepotwierdzony"; return State.Assigned; }
            row.Reason = "Brak jednoznacznego stanu"; return State.Unknown;
        }
        Worker Describe(object z, string id)
        {
            object station = Safe(z, "AttachedWgoData"), zone = Safe(z, "WorldZoneData");
            string zoneId = Text(Safe(zone, "id")), scene = Text(Safe(z, "WorldId"));
            var w = new Worker { Zombie = z, StationObject = station, Id = id, Role = Text(Safe(z, "ZombieType")), Zone = Friendly(zoneId) + (scene.Length == 0 ? "" : " / " + scene), Station = Text(Safe(station, "id")), StationKey = GuidId(Safe(station, "UniqueId")), Name = "" };
            ReadWorkerLabels(w, zoneId);
            w.Status = Classify(z, station, w);
            string key="state:"+w.Role+":"+w.Native+":"+w.Status+":"+w.Reason;
            if(diagnostic.Count<100 && diagnostic.Add(key)) Logger.LogInfo("ZombieEngineer activity role="+w.Role+"; native="+w.Native+"; status="+w.Status+"; source="+w.Reason);
            if(w.Status==State.Unknown&&stateSchemas.Count<25&&stateSchemas.Add(w.Role+":"+z.GetType().FullName)) {
                var names=new List<string>();
                for(Type t=z.GetType();t!=null&&t!=typeof(object);t=t.BaseType) foreach(MemberInfo m in t.GetMembers(Members)) {
                    var f=m as FieldInfo; var prop=m as PropertyInfo;
                    Type mt=f!=null?f.FieldType:prop!=null?prop.PropertyType:null;
                    if(mt==null) continue;
                    string k=m.Name.ToLowerInvariant();
                    if(mt.IsEnum||k.Contains("state")||k.Contains("order")||k.Contains("work")||k.Contains("idle")) names.Add(t.Name+"."+m.Name+":"+mt.Name);
                }
                Logger.LogInfo("ZombieEngineer unknown schema role="+w.Role+"; members="+String.Join(", ",names.Distinct().Take(80).ToArray()));
            }
            return w;
        }
        void Refresh(object active)
        {
            float now = Time.realtimeSinceStartup; next = now + RefreshSeconds;
            foreach(object key in startReadings.Where(x=>!System.Object.ReferenceEquals(x.Value.World,active)||now-x.Value.Time>Mathf.Max(15f,3f*RefreshSeconds)).Select(x=>x.Key).ToArray()) startReadings.Remove(key);
            zoneSnapshots.Clear(); stationSnapshots.Clear(); EnsureItemNames();
            object system = Read(mainType, "ZombieSystemData");
            if (system == null || !systemType.IsInstanceOfType(system)) throw new InvalidOperationException("Zombie system unavailable");
            IEnumerable ids = Read(system, "zombieOnSceneWgoIds") as IEnumerable;
            if (ids == null) throw new InvalidOperationException("Zombie registry unavailable");
            var seen = new HashSet<string>(StringComparer.Ordinal); var updated = new List<Worker>(); unresolved = 0;
            foreach (object guid in ids) {
                string id = GuidId(guid); if (id.Length == 0) { unresolved++; continue; } if (!seen.Add(id)) continue;
                try {
                    object z = getZombie.Invoke(system, new object[] { guid });
                    if (z == null || !zombieType.IsInstanceOfType(z)) { unresolved++; continue; }
                    if (Flag(Safe(z, "isTempObject")) == true) continue;
                    Worker w = Describe(z, id);
                    string signature = w.Status + "|" + w.Reason + "|" + w.Zone + "|" + w.Station + "|" + w.StationKey + "|" + w.RecipeId + "|" + String.Join(",", w.Products.OrderBy(x => x).ToArray());
                    Observation obs;
                    if (!history.TryGetValue(id, out obs) || obs.Signature != signature || now - obs.Last > RefreshSeconds * 2.5f) { obs = new Observation { Signature = signature, First = now }; history[id] = obs; }
                    obs.Last = now; w.Duration = Mathf.Max(0f, now - obs.First); updated.Add(w);
                } catch (Exception ex) { unresolved++; Warn("worker", ex); }
            }
            IndexRoster(updated);
            var activeIds = new HashSet<string>(updated.Select(w => w.Id));
            foreach(string id in history.Keys.ToArray()) if (!activeIds.Contains(id)) history.Remove(id);
            workers.Clear(); workers.AddRange(updated.OrderBy(w => w.Status == State.Blocked ? 0 : w.Status == State.Idle ? 1 : 2).ThenBy(w => w.Zone).ThenBy(w => w.Id));
            ReadStock(active); zoneSnapshots.Clear(); stationSnapshots.Clear(); sampledAt = now;
            RefreshDeliveries();
            RefreshLeaves();
            string summary = "recipes complete="+workers.Count(w=>w.RecipeComplete)+"; partial="+workers.Count(w=>!w.RecipeComplete&&w.Ingredients.Count>0)+"; quantity read="+workers.Sum(w=>w.Ingredients.Count(i=>i.Required.HasValue))+"; local read="+workers.Sum(w=>w.Ingredients.Count(i=>i.Local.HasValue))+"; unknown workers="+workers.Count(w=>w.Status==State.Unknown);
            if(summary!=lastRecipeSummary && diagnostic.Count<150 && diagnostic.Add(summary)) { lastRecipeSummary=summary; Logger.LogInfo("ZombieEngineer materials: "+summary); }
        }
        void ReadStock(object active)
        {
            stockAdapter=null; stockReadFailed=false;
            limits.Clear(); stockInfo = "Global Stock Manager nieudostępnił danych; analiza pracy działa niezależnie.";
            try {
                Type t = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("GK2.GlobalStockManager.Plugin", false)).FirstOrDefault(x => x != null);
                if (t == null) return;
                object plugin = Read(t, "Me");
                stockAdapter=plugin;
                if (plugin == null) return;
                IDictionary caps = Read(plugin, "Limits") as IDictionary; if (caps == null) return;
                bool activeGuard = Flag(Read(plugin, "Active")) == true;
                bool sameWorld = System.Object.ReferenceEquals(Read(plugin, "scannedWorld"), active);
                MethodInfo measured = t.GetMethod("IsMeasured", Members, null, new Type[] { typeof(string) }, null);
                MethodInfo amount = t.GetMethod("Amount", Members, null, new Type[] { typeof(string) }, null);
                MethodInfo label = t.GetMethod("Label", Members, null, new Type[] { typeof(string) }, null);
                if (measured == null || amount == null || measured.ReturnType != typeof(bool) || amount.ReturnType != typeof(long)) return;
                stockInfo = activeGuard ? "F6: odczyt limitów i dostępnej pamięci podręcznej skrzyń (wiek pomiaru nieznany)." : "F6: kontrola limitów nieaktywna lub brak ustawionych limitów.";
                if (!sameWorld && activeGuard) stockInfo += " Brak potwierdzonego pomiaru dla tego świata.";
                // Cached F6 values for ingredients are optional and never trigger a rescan.
                MethodInfo panelMeasured = t.GetMethod("PanelMeasured",Members,null,new[]{typeof(string)},null);
                MethodInfo panelAmount = t.GetMethod("PanelAmount",Members,null,new[]{typeof(string)},null);
                if (sameWorld) {
                    var amounts = new Dictionary<string,long?>(StringComparer.Ordinal);
                    foreach (Ingredient i in workers.SelectMany(w => w.Ingredients)) {
                        if (i.Group != false) continue;
                        long? n;
                        if (!amounts.TryGetValue(i.Id,out n)) {
                            n = null;
                            if (Flag(measured.Invoke(plugin,new object[]{i.Id})) == true) n = (long)amount.Invoke(plugin,new object[]{i.Id});
                            else if (panelMeasured != null && panelAmount != null && panelMeasured.ReturnType == typeof(bool) && panelAmount.ReturnType == typeof(long) && Flag(panelMeasured.Invoke(plugin,new object[]{i.Id})) == true) n = (long)panelAmount.Invoke(plugin,new object[]{i.Id});
                            amounts[i.Id] = n;
                        }
                        i.Global = n;
                    }
                }
                if (!activeGuard) return;
                foreach (DictionaryEntry kv in caps) {
                    string key = kv.Key as string; if (key == null || !(kv.Value is int) || (int)kv.Value < 0) continue;
                    string name = label == null ? key : Text(label.Invoke(plugin, new object[] { key }));
                    long? n = null;
                    if (sameWorld && Flag(measured.Invoke(plugin, new object[] { key })) == true) n = (long)amount.Invoke(plugin, new object[] { key });
                    limits.Add(new Limit { Key = key, Label = name, Cap = (int)kv.Value, Amount = n });
                }
                // Group association is read-only. Add group keys only when native F6 mapping exists.
                IDictionary groups = Read(plugin, "GroupFor") as IDictionary;
                if (groups != null) foreach (Worker w in workers) foreach (string p in w.Products.ToArray()) if (groups.Contains(p) && groups[p] is string) w.Products.Add((string)groups[p]);
            } catch (Exception ex) { stockReadFailed=true; limits.Clear(); stockInfo = "Odczyt F6 niedostępny; sprawdź log. Nie przypisano żadnej przyczyny limitu."; Warn("stock adapter", ex); }
        }
        IEnumerable<Limit> MatchingLimits(Worker w)
        {
            return limits.Where(l=>w.Products.Contains(l.Key)&&(l.Cap==0||(l.Amount.HasValue&&l.Amount.Value>=l.Cap)));
        }
        bool HasMeasuredMaterials(Worker w) { return w.NotStarted==true&&w.RecipeComplete&&w.Ingredients.Count>0&&w.Ingredients.All(i=>i.Group==false&&i.Required.HasValue&&i.Local.HasValue); }
        bool ExpectedLimit(Worker w) { return w.F6StartBlock && w.Status==State.Blocked && w.Reason=="Zaobserwowano blokadę startu przez F6"; }
        string Advice(Worker w)
        {
            if(ExpectedLimit(w)) return "Limit F6 zatrzymał start receptury w ostatnim pomiarze. Jeżeli limit jest zamierzony, nie trzeba naprawiać stanowiska; zwiększ go tylko przy rzeczywistym zapotrzebowaniu.";
            if(w.Native=="CanNotPutItemToInventory") return "Zombie nie może odłożyć przedmiotu. Sprawdź wolne miejsca, filtry przyjmowania oraz trasę odbioru; gra nie podała dokładnej przyczyny odmowy.";
            if(w.Native=="WaitingForStorage") return "Sprawdź dostępny magazyn urobku i odbiór przez tragarzy; oczekiwanie nie musi oznaczać awarii.";
            string lack = ShortageText(w);
            if (lack.Length > 0) return "Brak w odczytanym zapasie: " + lack + ". Sprawdź dostawę przed uruchomieniem partii; to nie dowód przyczyny postoju.";
            if(w.StartStatus=="NotEnoughSpaceInMultiInventory") return "Ostatnia kontrola startu zwróciła brak miejsca w inwentarzu zbiorczym. Sprawdź odbiór produktu, filtry i limity F6; bez potwierdzenia nie przypisujemy winy konkretnemu modowi.";
            if(w.StartStatus.Length>0&&w.StartStatus!="OK") return "Gra/mod odmówił startu ("+w.StartStatus+"). Sprawdź warunek podany przez grę przy stanowisku; dokładna semantyka tego kodu nie została jeszcze potwierdzona.";
            if (w.Status == State.Blocked) {
                if (w.Native == "FailedToFindPath") return "Sprawdź dostęp i przejście do stanowiska.";
                if (w.Native == "WaitingForItems") return "Sprawdź składniki, lokalny magazyn i dostawy.";
                if (w.Native == "WaitingForOutput") return "Sprawdź miejsce na wyjściu i odbiór wyrobów.";
                if (w.Reason == "CraftComponent.IsPreFinishHeld") return "Sprawdź odbiór produktu, miejsce i aktywne limity F6. Przyczyna wstrzymania nie jest potwierdzona.";
                if (w.Reason == "CraftComponent.IsWorkPausedByMove") return "Sprawdź przesuwanie / przestawianie stanowiska.";
                return "Sprawdź stan stanowiska i aktywne zadanie; przyczyna nieustalona.";
            }
            if (w.Status == State.Idle) return "Jeśli nie czeka celowo, rozważ inne zadanie lub obsadę potrzebnego stanowiska.";
            if(w.Status==State.Assigned) {
                if(MatchingLimits(w).Any()) return "Produkt osiągnął limit F6. Jeśli limit jest zamierzony, nie zwiększaj produkcji bez potrzeby. Blokada startu przez F6 niepotwierdzona.";
                if(HasMeasuredMaterials(w)&&!Shortages(w).Any()) return "Ilości składników wystarczają na jedną partię. Sprawdź rezerwacje, filtry, odbiór wyrobów i inne warunki startu; fizyczny zapas nie gwarantuje dostępności.";
                if(w.RecipeComplete&&w.Ingredients.Count==0) return "Listy składników są puste. Sprawdź odbiór wyrobów, warunki stanowiska i limit zapasu zamiast szukać brakujących składników.";
                return "Jeśli stan się utrzymuje, sprawdź start receptury i dostępność surowców.";
            }
            return "";
        }
        // The dashboard and notifications share the same conservative report criteria.
        IEnumerable<Worker> Issues(bool persistentBlocked)
        {
            return workers.Where(w => w.Id != engineerId &&
                (!persistentBlocked||!ExpectedLimit(w)) &&
                ((w.Status == State.Blocked && (!persistentBlocked || w.Duration >= PersistentSeconds)) ||
                 ((w.Status == State.Idle || w.Status == State.Assigned || w.Native=="WaitingForStorage") && w.Duration >= PersistentSeconds)))
                .OrderBy(w => ExpectedLimit(w)?2:w.Status == State.Blocked ? 0 : 1).ThenByDescending(w => Shortages(w).Any()).ThenByDescending(w => w.Duration).ThenBy(w => w.Id);
        }
        static string IssueKey(Worker w) { return w.Id + "|" + w.Status + "|" + w.Reason + "|" + w.Zone + "|" + w.Station + "|" + w.StationKey + "|" + w.RecipeId + "|" + w.StartStatus + "|" + w.F6StartBlock; }
        void UpdateAlerts()
        {
            float now = Time.realtimeSinceStartup;
            Worker eng = workers.FirstOrDefault(w => w.Id == engineerId);
            if (eng == null || !notifications.Value) { alertUntil = 0f; delivered.Clear(); return; }
            // Forget resolved issues. No notice for unknown status or the designated engineer.
            var issues = Issues(true).ToList();
            var keys = new HashSet<string>(issues.Select(IssueKey), StringComparer.Ordinal);
            delivered.IntersectWith(keys);
            if (!keys.Contains(alertKey)) alertUntil = 0f;
            if (open || now < nextAlert) return;
            Worker issue = issues.FirstOrDefault(w => !delivered.Contains(IssueKey(w)));
            if (issue == null) return;
            alertKey = IssueKey(issue); delivered.Add(alertKey);
            alertTitle = "INŻYNIER: " + WorkerLabel(eng);
            alertBody = Friendly(issue.Station) + " — " + IssueTitle(issue) + "\n" + NextAction(issue);
            if(Shortages(issue).Any()) alertBody += "\n"+ShortageText(issue);
            Limit match = limits.FirstOrDefault(l => issue.Products.Contains(l.Key) && (l.Cap == 0 || (l.Amount.HasValue && l.Amount.Value >= l.Cap)));
            if (match != null) alertBody += "\nSprawdź też limit F6: " + match.Label + ".";
            alertUntil = now + 9f; nextAlert = now + AlertIntervalSeconds;
            Logger.LogInfo("Zombie Engineer notice: " + issue.Id + " / " + issue.Status + " / " + issue.Station + " / start=" + issue.StartStatus);
        }
        void DrawAlert()
        {
            if (!notifications.Value || alertUntil <= Time.realtimeSinceStartup || world == null || engineerId.Length == 0) return;
            // This is a mod overlay, not a native dialogue. It does not intercept clicks.
            if (Event.current.type != EventType.Repaint) return;
            float width = Mathf.Min(460f, Screen.width - 24f);
            if (width <= 0f || Screen.height < 130) return;
            GUIStyle body = new GUIStyle(GUI.skin.label); body.richText = false; body.wordWrap = true; body.normal.textColor = Color.white;
            GUIStyle title = new GUIStyle(body); title.normal.textColor = new Color(1f, .85f, .48f);
            float titleHeight = Mathf.Max(22f, title.CalcHeight(new GUIContent(alertTitle), width - 24f));
            float height = Mathf.Max(48f, body.CalcHeight(new GUIContent(alertBody), width - 24f));
            Rect panel = new Rect(Screen.width - width - 12f, 48f, width, titleHeight + height + 42f);
            Color prior = GUI.color;
            try {
                GUI.color = new Color(.07f, .08f, .09f, 1f); GUI.DrawTexture(panel, Texture2D.whiteTexture);
                GUI.color = Color.white;
                GUI.Label(new Rect(panel.x+12f,panel.y+8f,width-24f,titleHeight),alertTitle,title);
                GUI.Label(new Rect(panel.x+12f,panel.y+12f+titleHeight,width-24f,height),alertBody,body);
                GUI.Label(new Rect(panel.x+12f,panel.y+16f+titleHeight+height,width-24f,20f),"F9 — pełny raport",title);
            } finally { GUI.color = prior; }
        }
        // Opaque IMGUI skin: actual controls, not a screenshot. Gold trim, status
        // cards and separate scrollable columns; texture resources are built once.
        static readonly Color Gold = new Color(.90f,.75f,.45f,1f);
        static readonly Color Cream = new Color(.96f,.93f,.86f,1f);
        static readonly Color Muted = new Color(.74f,.75f,.75f,1f);
        static readonly Color Green = new Color(.60f,.84f,.47f,1f);
        static readonly Color Amber = new Color(1f,.77f,.32f,1f);
        static readonly Color Red = new Color(1f,.47f,.40f,1f);
        static readonly Color Blue = new Color(.53f,.78f,.95f,1f);
        readonly List<Texture2D> uiTextures = new List<Texture2D>();
        GUIStyle panelStyle, cardStyle, rowStyle, titleStyle, sectionStyle, bodyStyle, mutedStyle, boldStyle, buttonStyle, selectedStyle, inputStyle, toggleStyle;
        GUIStyle greenStyle, amberStyle, redStyle, blueStyle, neutralStyle, numberStyle, numberHeader, numberGreen, numberRed, numberNeutral;
        GUIStyle greenBadge, amberBadge, redBadge, blueBadge, grayBadge;
        Texture2D gearIcon, reportIcon, stationIcon, stockIcon, workerIcon;
        Texture2D Surface(Color top, Color bottom, Color edge)
        {
            var tex = new Texture2D(16,16,TextureFormat.RGBA32,false);
            tex.hideFlags = HideFlags.HideAndDontSave;
            tex.filterMode = FilterMode.Point; tex.wrapMode = TextureWrapMode.Clamp;
            for (int y=0;y<16;y++) for (int x=0;x<16;x++) {
                bool outer = x==0||x==15||y==0||y==15;
                tex.SetPixel(x,y,outer?edge:Color.Lerp(bottom,top,y/15f));
            }
            tex.Apply(false,true); uiTextures.Add(tex); return tex;
        }
        Texture2D PixelIcon(string[] pattern, Color accent)
        {
            int n=pattern.Length; var tex=new Texture2D(n,n,TextureFormat.RGBA32,false);
            tex.hideFlags=HideFlags.HideAndDontSave; tex.filterMode=FilterMode.Point; tex.wrapMode=TextureWrapMode.Clamp;
            for(int y=0;y<n;y++) for(int x=0;x<n;x++) {
                char c=pattern[n-1-y][x]; tex.SetPixel(x,y,c=='+'?accent:c=='#'?new Color(.56f,.40f,.19f,1f):c=='o'?new Color(.98f,.90f,.67f,1f):new Color(0,0,0,0));
            }
            tex.Apply(false,true); uiTextures.Add(tex); return tex;
        }
        GUIStyle Frame(Color top,Color bottom,Color edge,int pad)
        {
            var st=new GUIStyle(); st.normal.background=Surface(top,bottom,edge);
            st.border=new RectOffset(2,2,2,2); st.padding=new RectOffset(pad,pad,pad,pad);
            st.margin=new RectOffset(3,3,3,3); return st;
        }
        GUIStyle LabelStyle(int size,Color text,bool bold)
        {
            var st=new GUIStyle(GUI.skin.label); st.fontSize=size;
            st.fontStyle=bold?FontStyle.Bold:FontStyle.Normal;
            st.normal.textColor=text; st.wordWrap=true; st.richText=false; st.imagePosition=ImagePosition.ImageLeft;
            st.margin=new RectOffset(1,1,1,2); st.padding=new RectOffset(2,2,2,2);
            return st;
        }
        GUIStyle Btn(bool active)
        {
            var st=new GUIStyle(GUI.skin.button); st.fontSize=16; st.fontStyle=FontStyle.Bold; st.wordWrap=false; st.imagePosition=ImagePosition.ImageLeft;
            st.normal.background=Surface(active?new Color(.44f,.30f,.13f):new Color(.23f,.22f,.20f),active?new Color(.25f,.16f,.08f):new Color(.12f,.12f,.13f),active?Gold:new Color(.46f,.40f,.30f));
            st.hover.background=Surface(new Color(.41f,.31f,.18f),new Color(.24f,.18f,.12f),Gold);
            st.active.background=st.hover.background; st.normal.textColor=Cream; st.hover.textColor=Color.white; st.active.textColor=Color.white;
            st.border=new RectOffset(3,3,3,3); st.padding=new RectOffset(9,9,7,7); st.margin=new RectOffset(3,3,2,2); return st;
        }
        GUIStyle Badge(Color tint)
        {
            var st=Frame(new Color(tint.r*.20f+.04f,tint.g*.20f+.04f,tint.b*.20f+.04f,1f),new Color(.09f,.09f,.09f,1f),tint,7);
            st.fontSize=16; st.fontStyle=FontStyle.Bold; st.alignment=TextAnchor.MiddleCenter; st.normal.textColor=tint; st.wordWrap=true; return st;
        }
        void EnsureSkin()
        {
            if(panelStyle!=null) return;
            panelStyle=Frame(new Color(.13f,.12f,.11f,1f),new Color(.075f,.076f,.08f,1f),Gold,12);
            cardStyle=Frame(new Color(.16f,.15f,.14f,1f),new Color(.105f,.106f,.11f,1f),new Color(.54f,.43f,.27f,1f),10);
            rowStyle=Frame(new Color(.19f,.18f,.17f,1f),new Color(.13f,.13f,.14f,1f),new Color(.37f,.32f,.25f,1f),8);
            titleStyle=LabelStyle(24,Gold,true); sectionStyle=LabelStyle(19,Gold,true); bodyStyle=LabelStyle(16,Cream,false);
            mutedStyle=LabelStyle(14,Muted,false); boldStyle=LabelStyle(17,Cream,true);
            greenStyle=LabelStyle(16,Green,true); amberStyle=LabelStyle(16,Amber,true); redStyle=LabelStyle(16,Red,true); blueStyle=LabelStyle(16,Blue,true); neutralStyle=LabelStyle(16,Muted,true);
            numberStyle=LabelStyle(15,Cream,true); numberStyle.alignment=TextAnchor.MiddleRight; numberStyle.wordWrap=false;
            numberHeader=LabelStyle(13,Muted,false); numberHeader.alignment=TextAnchor.MiddleRight; numberHeader.wordWrap=false;
            numberGreen=new GUIStyle(numberStyle); numberGreen.normal.textColor=Green;
            numberRed=new GUIStyle(numberStyle); numberRed.normal.textColor=Red;
            numberNeutral=new GUIStyle(numberStyle); numberNeutral.normal.textColor=Muted;
            buttonStyle=Btn(false); selectedStyle=Btn(true);
            inputStyle=new GUIStyle(GUI.skin.textField); inputStyle.fontSize=16; inputStyle.normal.background=Surface(new Color(.12f,.12f,.13f,1f),new Color(.09f,.09f,.10f,1f),Gold); inputStyle.focused.background=inputStyle.normal.background; inputStyle.normal.textColor=Cream; inputStyle.focused.textColor=Color.white; inputStyle.padding=new RectOffset(7,7,6,6); inputStyle.border=new RectOffset(3,3,3,3);
            toggleStyle=new GUIStyle(GUI.skin.toggle); toggleStyle.fontSize=15; toggleStyle.normal.textColor=Cream; toggleStyle.onNormal.textColor=Cream; toggleStyle.hover.textColor=Cream; toggleStyle.onHover.textColor=Cream;
            gearIcon=PixelIcon(new[]{"....##......","....oo......",".##++++##...",".#++++++#...","..++..++....","##++..++##..","oo++..++oo..","..++++++....",".##++++##...","....oo......","....##......","............"},Gold);
            reportIcon=PixelIcon(new[]{"...####.....","..#oooo#....",".##++++##...",".#++++++#...",".#++oo++#...",".#++++++#...",".#++ooo+#...",".#++++++#...",".#++oo++#...",".#++++++#...",".########...","............"},Gold);
            stationIcon=PixelIcon(new[]{".......##...","......#oo#..",".....#oo#...","....#oo#....","...#oo#.....","..#++#......",".#++#.......","#++#........","##..#####...","...#+++++#..","...#######..","............"},Gold);
            stockIcon=PixelIcon(new[]{"............","..########..",".##oooooo##.",".#++++++++#.",".#++####++#.",".##oooooo##.",".#++++++++#.",".#++++++++#.",".#++++++++#.",".##########.","............","............"},Gold);
            workerIcon=PixelIcon(new[]{"...######...","..#++++++#..","..#++++++#..","..#o+oo+o#..","..#++++++#..","...#++++#...","....####....","...#++++#...","..#++++++#..",".#++++++++#.",".##########.","............"},Gold);
            greenBadge=Badge(Green); amberBadge=Badge(Amber); redBadge=Badge(Red); blueBadge=Badge(Blue); grayBadge=Badge(Muted);
        }
        void OnDestroy() { RemoveStoneStock(); RemoveDeliveries(); probeReady=false; if(System.Object.ReferenceEquals(probeOwner,this)) probeOwner=null; try { if(probeHarmony!=null) probeHarmony.UnpatchSelf(); } catch { } startReadings.Clear(); foreach(Texture2D t in uiTextures) if(t!=null) UnityEngine.Object.Destroy(t); uiTextures.Clear(); }
        void Header(string title) { Texture2D icon=title.StartsWith("Stan załogi")||title.StartsWith("Wyznacz")?workerIcon:title.StartsWith("Potencjalne")||title.StartsWith("Global Stock")||title.StartsWith("Zapotrzebowanie")?stockIcon:title.StartsWith("Stanowiska")?stationIcon:title.StartsWith("Legenda")?reportIcon:gearIcon; GUILayout.Label(new GUIContent(title,icon),sectionStyle); }
        void Body(string text) { GUILayout.Label(text,bodyStyle); }
        void Hint(string text) { GUILayout.Label(text,mutedStyle); }
        GUIStyle StatusStyle(State state) { switch(state) { case State.Working: return greenStyle; case State.Blocked: return redStyle; case State.Idle: return amberStyle; case State.Assigned: case State.Moving: return blueStyle; case State.Waiting: return amberStyle; case State.AtStation: case State.Unassigned: return neutralStyle; default: return neutralStyle; } }
        bool Btn(string text,params GUILayoutOption[] opts) { return GUILayout.Button(text,buttonStyle,opts); }
        static string Qty(long? x) { return x.HasValue?x.Value.ToString("0"):"—"; }
        void DrawIngredients(Worker w, bool narrow)
        {
            if (w.Ingredients.Count == 0) { if(w.RecipeId.Length>0) Hint("Receptura: "+Friendly(w.RecipeId)); Hint(w.RecipeInfo); return; }
            if (w.RecipeId.Length>0) Hint("Receptura: " + Friendly(w.RecipeId));
            Hint(w.RecipeInfo + (w.NotStarted == true && w.Status != State.Working ? " Jeszcze nierozpoczęta." : " Materiały mogły już zostać zużyte."));
            // Fixed numeric columns; the ingredient label flexes and wraps.
            float col = narrow ? 72f : 96f;
            GUILayout.BeginHorizontal(); GUILayout.Label("Surowiec / źródło",mutedStyle,GUILayout.ExpandWidth(true));
            GUILayout.Label("Potrzeba",numberHeader,GUILayout.Width(col)); GUILayout.Label("Lokalnie",numberHeader,GUILayout.Width(col)); GUILayout.Label("Brakuje",numberHeader,GUILayout.Width(col)); GUILayout.Label("F6",numberHeader,GUILayout.Width(col)); GUILayout.EndHorizontal();
            foreach(Ingredient i in w.Ingredients) {
                GUILayout.BeginHorizontal();
                GUILayout.BeginVertical(GUILayout.ExpandWidth(true)); GUILayout.Label(i.Label,boldStyle); Hint(i.FromStation?"Stanowisko":"Strefa"); if(i.Group!=false) Hint("Grupa / wariant nieustalony"); GUILayout.EndVertical();
                GUILayout.Label(Qty(i.Required),numberStyle,GUILayout.Width(col)); GUILayout.Label(Qty(i.Local),numberStyle,GUILayout.Width(col));
                long? missing=w.NotStarted==true&&w.Status!=State.Working?i.Missing:null;
                GUILayout.Label(Qty(missing),missing.HasValue?(missing.Value>0?numberRed:numberGreen):numberNeutral,GUILayout.Width(col));
                GUILayout.Label(Qty(i.Global),numberStyle,GUILayout.Width(col)); GUILayout.EndHorizontal();
                GUILayout.Space(2);
            }
            Hint("Lokalnie = policzony zapas indeksu strefy lub inwentarza stanowiska, nie gwarancja dostępności. F6 = cache skrzyń. — = brak odczytu / nie dotyczy.");
        }
        string IssueTitle(Worker w)
        {
            if(ExpectedLimit(w)) return "Limit F6";
            if(w.Native=="CanNotPutItemToInventory") return "Nie można odłożyć wyrobu";
            if(w.Native=="WaitingForStorage") return "Czeka na magazyn";
            if(Shortages(w).Any()) return "Brakuje surowca";
            if(w.Native=="WaitingForOutput") return "Czeka na odbiór wyrobu";
            if(w.StartStatus=="NotEnoughSpaceInMultiInventory") return "Start zablokowany: miejsce / limit";
            if(w.Native=="FailedToFindPath") return "Brak drogi do celu";
            if(w.Native=="WaitingForItems") return "Czeka na surowce";
            if(w.Status==State.Blocked) return "Praca wstrzymana";
            if(w.Status==State.Idle) return "Brak operacji";
            if(MatchingLimits(w).Any()) return "Możliwy limit F6";
            if(HasMeasuredMaterials(w)) return "Zapas jest, brak startu";
            return "Czeka na rozpoczęcie pracy";
        }
        string NextAction(Worker w)
        {
            if(ExpectedLimit(w)) return "Nic nie zmieniaj, jeśli limit jest zamierzony.";
            if(w.Native=="CanNotPutItemToInventory" || w.Native=="WaitingForStorage" || w.Native=="WaitingForOutput") return "Sprawdź miejsce w magazynie i odbiór wyrobów.";
            if(w.StartStatus=="NotEnoughSpaceInMultiInventory") return "Sprawdź odbiór wyrobu i limit F6.";
            string trip = DeliveryFor(w);
            if(trip.Length>0) return trip;
            if(w.PorterNote.Length>0) return w.PorterNote;
            if(Shortages(w).Any() && DispatchEnabled) return "Sprawdź dostawcę, źródło surowca i miejsce na dostawę w tej strefie.";
            if(Shortages(w).Any()) return "Uzupełnij wskazane braki w odpowiednim miejscu.";
            if(w.Native=="FailedToFindPath") return "Udrożnij drogę do stanowiska.";
            if(w.Native=="WaitingForItems") return "Sprawdź dostawy surowców.";
            if(w.Reason=="CraftComponent.IsWorkPausedByMove") return "Sprawdź, czy stanowisko nie jest przesuwane.";
            if(w.Status==State.Idle) return "Jeśli nie czeka celowo, przydziel inne zadanie.";
            if(MatchingLimits(w).Any()) return "Sprawdź limit w F6; nie zwiększaj go bez potrzeby.";
            if(w.StartStatus.Length>0&&w.StartStatus!="OK") return "Sprawdź warunek startu w oknie stanowiska.";
            if(HasMeasuredMaterials(w)) return "Sprawdź rezerwacje, filtry i odbiór wyrobu.";
            if(w.RecipeComplete&&w.Ingredients.Count==0) return "Sprawdź odbiór i warunki stanowiska.";
            return "Sprawdź aktywne zadanie i warunki startu.";
        }
        void DrawIssue(Worker w)
        {
            GUILayout.BeginVertical(rowStyle);
            GUIStyle tone=ExpectedLimit(w)?blueStyle:w.Status==State.Blocked||Shortages(w).Any()?redStyle:amberStyle;
            GUILayout.Label(Friendly(w.Station),boldStyle);
            GUILayout.Label(IssueTitle(w),tone);
            // Compact quantities only, with full table and technical evidence on demand.
            var missing=Shortages(w).ToList();
            if(!ExpectedLimit(w)&&missing.Count>0) {
                foreach(Ingredient i in missing.Take(3))
                    GUILayout.Label(i.Label+": brakuje "+i.Missing.Value+" szt. ("+Qty(i.Local)+" / "+Qty(i.Required)+"; "+(i.FromStation?"stanowisko":"strefa")+")",redStyle);
                if(missing.Count>3) Hint("Pozostałe braki: "+(missing.Count-3)+" w szczegółach.");
            } else if(!ExpectedLimit(w)&&HasMeasuredMaterials(w)) GUILayout.Label("Zapas ilościowo wystarcza na 1 partię.",greenStyle);
            if(ExpectedLimit(w)||(!missing.Any()&&MatchingLimits(w).Any())) {
                foreach(Limit l in MatchingLimits(w).Take(2)) Hint(l.Label+": "+(l.Cap==0?"STOP":Qty(l.Amount)+" / "+l.Cap));
            }
            Body("Co zrobić: "+NextAction(w));
            GUILayout.BeginHorizontal(); Hint(w.Zone+"  |  "+w.Duration.ToString("0")+" s");
            if(Btn(expandedIssue==w.Id?"Zwiń":"Szczegóły",GUILayout.Width(110),GUILayout.Height(30))) pendingIssue=expandedIssue==w.Id?"":w.Id;
            GUILayout.EndHorizontal();
            if(expandedIssue==w.Id) {
                GUILayout.Space(4); Hint(WorkerLabel(w)+"  |  "+StateLabel(w.Status)); Hint(w.Reason);
                Body(Advice(w)); DrawStartStatus(w); DrawMatchingLimits(w); DrawIngredients(w,true);
            }
            GUILayout.EndVertical();
        }
        void DrawReport()
        {
            // Keep the crew counters visible while the two report columns scroll.
            GUILayout.BeginVertical(cardStyle); Header("Stan załogi");
            GUILayout.BeginHorizontal(); GUILayout.Label("Praca: "+workers.Count(w=>w.Status==State.Working),greenBadge,GUILayout.ExpandWidth(true));
            GUILayout.Label("Wstrzymani: "+workers.Count(w=>w.Status==State.Blocked),redBadge,GUILayout.ExpandWidth(true));
            GUILayout.Label("Brak operacji: "+workers.Count(w=>w.Status==State.Idle),amberBadge,GUILayout.ExpandWidth(true)); GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal(); GUILayout.Label("W drodze / zadanie: "+workers.Count(w=>w.Status==State.Assigned||w.Status==State.Moving),blueBadge,GUILayout.ExpandWidth(true));
            GUILayout.Label("Oczekują / na stanowisku: "+workers.Count(w=>w.Status==State.Waiting||w.Status==State.AtStation),amberBadge,GUILayout.ExpandWidth(true));
            GUILayout.Label("Wolna rola: "+workers.Count(w=>w.Status==State.Unassigned),grayBadge,GUILayout.ExpandWidth(true));
            GUILayout.Label("Nieustaleni: "+workers.Count(w=>w.Status==State.Unknown),grayBadge,GUILayout.ExpandWidth(true)); GUILayout.EndHorizontal();
            Hint("Wpisy rejestru, nie miara wydajności. Brak odczytu ≠ bezczynność."); GUILayout.EndVertical();
            GUILayout.BeginHorizontal(GUILayout.ExpandHeight(true));
            scroll=GUILayout.BeginScrollView(scroll,GUILayout.Width(592),GUILayout.ExpandHeight(true));
            GUILayout.BeginVertical(cardStyle); Header("Rekomendacje inżyniera");
            var issues=Issues(false).ToList(); if(issues.Count==0) Body("Brak wykrytych problemów w dostępnych danych.");
            else Hint("Rozwiń szczegóły, aby zobaczyć recepturę i pomiary.");
            foreach(Worker w in issues) DrawIssue(w);
            GUILayout.EndVertical(); GUILayout.EndScrollView();
            reportRightScroll=GUILayout.BeginScrollView(reportRightScroll,GUILayout.ExpandWidth(true),GUILayout.ExpandHeight(true));
            GUILayout.BeginVertical(cardStyle); Header("Potencjalne ograniczenia zapasów");
            var capped=limits.Where(l=>l.Cap==0||(l.Amount.HasValue&&l.Amount.Value>=l.Cap)).OrderBy(l=>l.Label).ToList();
            if(capped.Count==0) Hint("Brak potwierdzonych osiągniętych limitów. "+stockInfo);
            foreach(Limit l in capped) DrawLimit(l,true);
            GUILayout.EndVertical();
            GUILayout.BeginVertical(cardStyle); Header("Zapotrzebowanie na surowce");
            var missing=workers.Where(w=>Shortages(w).Any()).ToList();
            if(missing.Count==0) Hint("Brak liczbowo wykazanych niedoborów dla nierozpoczętych receptur. Nie oznacza to pełnego zaopatrzenia.");
            foreach(Worker w in missing) { GUILayout.BeginVertical(rowStyle); GUILayout.Label(Friendly(w.Station),boldStyle); GUILayout.Label(ShortageText(w),redStyle); Hint(w.Zone); string trip=DeliveryFor(w); if(trip.Length>0) GUILayout.Label(trip,blueStyle); else if(w.PorterNote.Length>0) Hint(w.PorterNote); GUILayout.EndVertical(); }
            Hint("Niedobory są liczone osobno dla każdej partii; nie sumujemy ich bez danych o rezerwacjach."); GUILayout.EndVertical();
            GUILayout.BeginVertical(cardStyle); Header("Legenda"); GUILayout.Label("Pracuje — aktywna operacja",greenStyle); GUILayout.Label("Obserwacja — oczekiwanie / brak operacji",amberStyle); GUILayout.Label("Postój / niedobór — sprawdź przyczynę",redStyle); GUILayout.Label("Zadanie / transport / potwierdzony limit F6",blueStyle); GUILayout.Label("Na stanowisku / wolna rola / brak odczytu",neutralStyle); GUILayout.EndVertical();
            GUILayout.EndScrollView(); GUILayout.EndHorizontal();
        }
        void DrawStartStatus(Worker w)
        {
            if(w.StartStatus.Length==0) return;
            string observed="Start: "+w.StartBefore+" → "+w.StartStatus+" (pomiar "+w.StartAge.ToString("0")+" s temu)";
            if(w.F6StartBlock) GUILayout.Label(observed+" — zaobserwowana zmiana przez F6.",blueStyle);
            else GUILayout.Label(observed,w.StartStatus=="OK"?greenStyle:amberStyle);
        }
        void DrawMatchingLimits(Worker w)
        {
            foreach (Limit l in MatchingLimits(w))
                GUILayout.Label((w.F6StartBlock?"Pasujący limit F6: ":"Możliwy związek z F6: ") + l.Label + " — " + (l.Cap == 0 ? "STOP (0)" : l.Amount + " / " + l.Cap) + (w.F6StartBlock?". Nie wskazujemy konkretnego limitu jako przyczyny bez dodatkowych danych.":". To korelacja, nie dowód przyczyny."),w.F6StartBlock?blueStyle:amberStyle);
        }
        void DrawLimit(Limit l,bool capped)
        {
            GUILayout.BeginVertical(rowStyle); GUILayout.BeginHorizontal(); GUILayout.Label(l.Label,boldStyle,GUILayout.ExpandWidth(true));
            GUILayout.Label(l.Cap==0?"STOP (0)":Qty(l.Amount)+" / "+l.Cap,capped?redStyle:l.Amount.HasValue?greenStyle:neutralStyle,GUILayout.Width(132)); GUILayout.EndHorizontal();
            if(l.Cap>0 && l.Amount.HasValue) {
                Rect r=GUILayoutUtility.GetRect(20,7,GUILayout.ExpandWidth(true)); Color old=GUI.color;
                GUI.color=new Color(.32f,.31f,.28f,1f); GUI.DrawTexture(r,Texture2D.whiteTexture);
                GUI.color=capped?Red:Green; GUI.DrawTexture(new Rect(r.x,r.y,r.width*Mathf.Clamp01((float)l.Amount.Value/l.Cap),r.height),Texture2D.whiteTexture); GUI.color=old;
            }
            if(capped) Hint("Limit osiągnięty. Nie musi oznaczać postoju.");
            GUILayout.EndVertical();
        }
        void DrawStations()
        {
            GUILayout.BeginVertical(cardStyle); Header("Stanowiska i receptury"); Hint("Tylko stanowiska obsadzone przez zarejestrowane zombie. Wymagania dotyczą bieżącej receptury, nie pełnej kolejki.");
            GUILayout.BeginHorizontal(); GUILayout.Label("Szukaj",bodyStyle,GUILayout.Width(72)); selectedZone=GUILayout.TextField(selectedZone??"",inputStyle,GUILayout.ExpandWidth(true)); if(Btn("Wyczyść",GUILayout.Width(100))) selectedZone=""; GUILayout.EndHorizontal(); GUILayout.EndVertical();
            foreach(var group in workers.Where(w=>String.IsNullOrEmpty(selectedZone)||(w.Zone+" "+w.Station+" "+Friendly(w.Station)+" "+WorkerLabel(w)+" "+String.Join(" ",w.Ingredients.Select(i=>i.Label).ToArray())).IndexOf(selectedZone,StringComparison.OrdinalIgnoreCase)>=0).GroupBy(w=>w.Zone+" | "+Friendly(w.Station)).OrderBy(g=>g.Key)) {
                GUILayout.BeginVertical(cardStyle); Header(group.Key+" — obsada: "+group.Count());
                foreach(Worker w in group) { GUILayout.BeginVertical(rowStyle); GUILayout.Label(WorkerLabel(w)+"  |  "+StateLabel(w.Status)+"  |  "+w.Duration.ToString("0")+" s",StatusStyle(w.Status)); Hint(w.Reason);
                    if(w.Products.Count>0) Body("Możliwe wyroby: "+String.Join(", ",w.Products.OrderBy(x=>x).Select(ItemName).ToArray()));
                    DrawStartStatus(w); DrawIngredients(w,false); DrawMatchingLimits(w); GUILayout.EndVertical(); }
                GUILayout.EndVertical();
            }
        }
        void DrawStock()
        {
            GUILayout.BeginVertical(cardStyle); Header("Global Stock Manager — zapasy F6"); Body(stockInfo); Hint("Limit to górna granica zapasu skrzyń, nie prognoza popytu. Przed przetworzeniem liści sprawdzamy aktywne limity F6. Ustawienia F6 pozostają bez zmian.");
            foreach(Limit l in limits.OrderBy(x=>x.Cap==0||(x.Amount.HasValue&&x.Amount.Value>=x.Cap)?0:1).ThenBy(x=>x.Label)) DrawLimit(l,l.Cap==0||(l.Amount.HasValue&&l.Amount.Value>=l.Cap));
            GUILayout.EndVertical();
        }
        void OnGUI()
        {
            if(!ready||!modEnabled.Value||world==null) return;
            if(!open) { try { DrawAlert(); } catch(Exception ex) { alertUntil=0f; Warn("notice GUI",ex); } return; }
            Matrix4x4 old=GUI.matrix; Color oldColor=GUI.color, oldBackground=GUI.backgroundColor, oldContent=GUI.contentColor; int oldDepth=GUI.depth; bool oldEnabled=GUI.enabled;
            try {
                EnsureSkin(); GUI.color=Color.white; GUI.backgroundColor=Color.white; GUI.contentColor=Color.white; GUI.depth=-100; GUI.enabled=true;
                float pref=panelScale.Value; if(Single.IsNaN(pref)||Single.IsInfinity(pref)) pref=1.15f;
                float scale=Mathf.Min(Mathf.Clamp(pref,.65f,1.8f),Mathf.Min((Screen.width-16f)/1120f,(Screen.height-16f)/780f)); if(scale<=0f) return;
                GUI.matrix=Matrix4x4.TRS(new Vector3((Screen.width-1120f*scale)/2f,(Screen.height-780f*scale)/2f,0),Quaternion.identity,new Vector3(scale,scale,1f));
                GUILayout.BeginArea(new Rect(0,0,1120,780),panelStyle);
                GUILayout.BeginHorizontal(); GUILayout.Label(new GUIContent("GILDIA / ZOMBIE INŻYNIER  •  0.4.4 alpha",gearIcon),titleStyle,GUILayout.ExpandWidth(true));
                if(Btn("−",GUILayout.Width(35))) panelScale.Value=Mathf.Max(.65f,scale-.1f);
                if(Btn("+",GUILayout.Width(35))) panelScale.Value=Mathf.Min(1.8f,scale+.1f);
                bool close=Btn("Zamknij F9",GUILayout.Width(130)); GUILayout.EndHorizontal();
                GUILayout.BeginVertical(rowStyle); Worker eng=workers.FirstOrDefault(w=>w.Id==engineerId);
                GUILayout.Label(eng==null?(engineerId.Length==0?"Nie wybrano inżyniera — raport diagnostyczny.":"Inżynier poza rejestrem — automatyzacja wstrzymana."):"Inżynier: "+EngineerLabel(eng),boldStyle);
                Hint(eng==null?"Wyznacz zombie w zakładce Wybór inżyniera.":(notifications.Value?"Monitoruje produkcję także po zamknięciu F9.":"Powiadomienia wyłączone.")+"  Funkcja dodatkowa — zachowuje dotychczasowe zadanie."); GUILayout.EndVertical();
                GUILayout.BeginHorizontal(); string[] tabs={"Raport","Stanowiska / receptury","Zapasy F6","Wybór inżyniera","Nadwyżki"};
                Texture2D[] tabIcons={reportIcon,stationIcon,stockIcon,workerIcon,gearIcon};
                for(int i=0;i<tabs.Length;i++) if(GUILayout.Button(new GUIContent(tabs[i],tabIcons[i]),tab==i?selectedStyle:buttonStyle,GUILayout.ExpandWidth(true),GUILayout.Height(39))) {tab=i;scroll=Vector2.zero;reportRightScroll=Vector2.zero;if(i==LeafTab) next=0f;}
                if(Btn("Odśwież",GUILayout.Width(118),GUILayout.Height(39))) next=0f; GUILayout.EndHorizontal();
                Hint(sampledAt==0f?"Brak aktualnego pomiaru.":"Odczytano: "+workers.Count+"  |  Nieodczytane: "+unresolved+"  |  Pomiar: "+Mathf.Max(0,Time.realtimeSinceStartup-sampledAt).ToString("0.0")+" s temu  |  Receptury odczytane: "+workers.Count(w=>w.RecipeComplete)+" / "+workers.Count+"  |  Start: "+(probeReady&&observeStart.Value?"obserwacja":"bez sondy"));
                if(error.Length>0) GUILayout.Label(error,redStyle);
                if(tab==0) DrawReport();
                else if(tab==3) DrawEngineer();
                else {
                    scroll=GUILayout.BeginScrollView(scroll,GUILayout.ExpandHeight(true));
                    if(tab==1) DrawStations(); else if(tab==2) DrawStock(); else DrawLeaves();
                    GUILayout.EndScrollView();
                }
                GUILayout.BeginVertical(rowStyle); Hint(DeliveryStatus()); GUILayout.EndVertical(); GUILayout.EndArea(); if(close) TogglePanel();
            } catch(Exception ex) { Warn("GUI",ex); open=false; history.Clear(); }
            finally { GUI.matrix=old; GUI.color=oldColor; GUI.backgroundColor=oldBackground; GUI.contentColor=oldContent; GUI.depth=oldDepth; GUI.enabled=oldEnabled; }
        }
    }
}

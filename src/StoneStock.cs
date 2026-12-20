using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace GK2.ZombieEngineer
{
    /// <summary>Hard ceiling for new stone deliveries; never restrict unloading cargo already in transit.</summary>
    internal static class StoneStockPolicy
    {
        internal const int Percent = 50;

        /// <summary>Match unprocessed stone cargo by native ID and size, not translated names or marble.</summary>
        internal static bool IsCargo(string id, string size)
        {
            if (String.IsNullOrEmpty(id)) return false;
            string normalized = id.ToLowerInvariant();
            if (normalized.IndexOf("marble", StringComparison.Ordinal) >= 0) return false;
            if (normalized == "stone" || normalized == "stones") return true;
            if (size != "Big") return false;
            foreach (string part in normalized.Split('_', '-'))
                if (part == "stone" || part == "stones") return true;
            return false;
        }

        /// <summary>Cap at floor(50% of native stone capacity), less stored and reserved units.</summary>
        internal static int Allowance(int available, long stored, long free, long incoming)
        {
            if (available <= 0 || stored < 0 || free < 0 || incoming < 0) return 0;
            // Equivalent to floor((stored+free)/2), without overflow.
            long ceiling = stored / 2 + free / 2 + (stored % 2 + free % 2) / 2;
            if (ceiling <= stored || ceiling - stored <= incoming) return 0;
            return (int)Math.Min((long)available, Math.Min(free, ceiling - stored - incoming));
        }
    }

    /// <summary>Read the native porter destination and cap pickup at the two original source-count reads.</summary>
    internal sealed class StoneStockGuard
    {
        private const string PatchId = "pl.gk2.zombieengineer.stonestock";
        private const BindingFlags Api = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        private static StoneStockGuard active;
        private readonly Func<object> session;
        private readonly Func<bool> enabled;
        private readonly Action<string> log, warn;
        private readonly Type balanceType, mainType;
        private readonly ConstructorInfo multiCtor;
        private readonly MethodInfo getStation, getWgo, getZone, count, capacity, getZombie, take, fill;
        private readonly Dictionary<string, string> last = new Dictionary<string, string>();
        private object lastWorld;
        private Harmony harmony;
        private bool reportedError;
        internal bool Ready { get; private set; }

        /// <summary>Verify the same version-specific API used by vanilla unloading before installing hooks.</summary>
        internal StoneStockGuard(Assembly game, Func<object> session, Func<bool> enabled, Action<string> log, Action<string> warn)
        {
            this.session = session; this.enabled = enabled; this.log = log; this.warn = warn;
            mainType = game.GetType("MainGame", true);
            balanceType = game.GetType("GameBalance", true);
            Type station = game.GetType("PorterStationDef", true), zombie = game.GetType("ZombieWgoData", true);
            Type zone = game.GetType("WorldZoneData", true), world = game.GetType("WorldData", true);
            Type wgo = game.GetType("WgoData", true), inv = game.GetType("Inventory", true);
            Type item = game.GetType("Item", true), itemDef = game.GetType("ItemDef", true), need = game.GetType("NeedItemData", true);
            Type multi = game.GetType("MultiInventory", true), system = game.GetType("ZombieSystemData", true);
            getStation = DefinitionLookup(balanceType).MakeGenericMethod(station);
            getWgo = Method(world, "GetWgoData", wgo, typeof(string));
            getZone = Method(world, "GetWorldZoneDataById", zone, typeof(string));
            getZombie = Method(system, "GetZombie", zombie, game.GetType("SGuid", true));
            count = Method(item, "GetTotalCountInInventory", typeof(int), typeof(string), item, typeof(bool));
            capacity = Method(item, "CanAddItemCountToInventory", typeof(int), itemDef, typeof(int), typeof(bool), item, typeof(bool));
            take = Method(zombie, "PorterTryTakeItemFromInventory", typeof(void), inv, need);
            fill = Method(zombie, "PorterTryFillEmptySlotsFromInventory", typeof(void), inv, need, typeof(int));
            multiCtor = multi.GetConstructor(Api, null, new[] {zone, wgo, typeof(bool)}, null);
            if (multiCtor == null) throw new MissingMethodException("MultiInventory(WorldZoneData,WgoData,bool)");
            Require(mainType, "ZombieSystemData"); Require(balanceType, "Me");
            Require(zombie, "ZombieType"); Require(zombie, "AttachedWgoData"); Require(zombie, "porterInventory");
            Require(wgo, "id"); Require(wgo, "Inventory"); Require(inv, "Data");
            Require(station, "customTargets"); Require(station, "targetWorldZone"); Require(station, "items");
            Require(multi, "inventoryList"); Require(system, "zombieOnSceneWgoIds");
            Require(need, "id"); Require(need, "ItemDef"); Require(itemDef, "itemSize");
        }

        /// <summary>Resolve an exact native method contract.</summary>
        private static MethodInfo Method(Type type, string name, Type result, params Type[] args)
        {
            MethodInfo method = type.GetMethod(name, Api, null, args, null);
            if (method == null || method.ReturnType != result) throw new MissingMethodException(type.FullName, name);
            return method;
        }

        /// <summary>Find the inherited generic game-balance definition lookup.</summary>
        private static MethodInfo DefinitionLookup(Type type)
        {
            for (Type t = type; t != null; t = t.BaseType)
                foreach (MethodInfo m in t.GetMethods(Api | BindingFlags.DeclaredOnly))
                {
                    ParameterInfo[] p = m.GetParameters();
                    if (m.Name == "GetData" && !m.IsStatic && m.IsGenericMethodDefinition && m.GetGenericArguments().Length == 1
                        && p.Length == 1 && p[0].ParameterType == typeof(string) && m.ReturnType == m.GetGenericArguments()[0]) return m;
                }
            throw new MissingMethodException(type.FullName, "GetData<T>(string)");
        }

        /// <summary>Locate a required field/property including private inherited members.</summary>
        private static MemberInfo Require(Type type, string name)
        {
            for (Type t = type; t != null; t = t.BaseType)
            {
                FieldInfo f = t.GetField(name, Api | BindingFlags.DeclaredOnly);
                if (f != null) return f;
                PropertyInfo p = t.GetProperty(name, Api | BindingFlags.DeclaredOnly);
                if (p != null && p.GetIndexParameters().Length == 0) return p;
            }
            throw new MissingMemberException(type.FullName, name);
        }

        /// <summary>Read only; callers pass a Type for static members.</summary>
        private static object Read(object target, string name)
        {
            if (target == null) return null;
            Type type = target as Type ?? target.GetType();
            object instance = target is Type ? null : target;
            MemberInfo m = Require(type, name);
            FieldInfo f = m as FieldInfo;
            return f != null ? f.GetValue(instance) : ((PropertyInfo)m).GetValue(instance, null);
        }

        /// <summary>Install atomically; if either IL pattern differs, remove both hooks.</summary>
        internal void Install()
        {
            if (active != null) throw new InvalidOperationException("Stone stock guard already installed.");
            harmony = new Harmony(PatchId);
            active = this;
            try
            {
                HarmonyMethod patch = new HarmonyMethod(typeof(StoneStockGuard).GetMethod("Transpiler", Api));
                harmony.Patch(take, transpiler: patch);
                harmony.Patch(fill, transpiler: patch);
                Ready = true;
                log("StoneStock: gotowy; limit=50%; rozladunek natywny bez zmian.");
            }
            catch { Remove(); throw; }
        }

        /// <summary>Remove only this feature's Harmony hooks and transient diagnostics.</summary>
        internal void Remove()
        {
            Ready = false;
            try { if (harmony != null) harmony.UnpatchSelf(); }
            finally { if (ReferenceEquals(active, this)) active = null; harmony = null; last.Clear(); lastWorld = null; }
        }

        /// <summary>Clamp both vanilla pickup branches, including the big-item loop that bypasses PorterAddTakenItems.</summary>
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            if (active == null) throw new InvalidOperationException("Stone stock guard missing.");
            return active.Rewrite(instructions, __originalMethod);
        }

        /// <summary>Inject a stack-balanced int-to-int adapter immediately after each original source count.</summary>
        internal IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var output = new List<CodeInstruction>();
            MethodInfo cap = typeof(StoneStockGuard).GetMethod("Cap", Api);
            int found = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                output.Add(instruction);
                if ((instruction.opcode != OpCodes.Call && instruction.opcode != OpCodes.Callvirt) || !Equals(instruction.operand, count)) continue;
                output.Add(new CodeInstruction(OpCodes.Ldarg_0));
                output.Add(new CodeInstruction(OpCodes.Ldarg_2));
                output.Add(new CodeInstruction(OpCodes.Ldarg_1));
                output.Add(new CodeInstruction(OpCodes.Call, cap));
                found++;
            }
            int expected = original.Name == take.Name ? 2 : original.Name == fill.Name ? 1 : -1;
            if (found != expected) throw new InvalidOperationException("Stone stock unexpected IL: " + original.Name + " " + found + "/" + expected);
            return output;
        }

        /// <summary>Harmony entry point: retain native behavior when the feature is not installed.</summary>
        private static int Cap(int original, object zombie, object need, object source)
        {
            return active == null || !active.Ready ? original : active.Limit(original, zombie, need, source);
        }

        /// <summary>Use exact native route inventories; aliases sharing the same Item root are counted once.</summary>
        private List<object> Route(object world, object balance, object zombie)
        {
            if (Convert.ToString(Read(zombie, "ZombieType")) != "Porter") return null;
            string stationId = Read(Read(zombie, "AttachedWgoData"), "id") as string;
            if (String.IsNullOrEmpty(stationId) || !stationId.StartsWith("porter_station", StringComparison.Ordinal)
                || stationId == "porter_station_conveyor_storage") return null;
            object definition = getStation.Invoke(balance, new object[] {stationId});
            if (definition == null) return null;
            var roots = new List<object>();
            IList targets = Read(definition, "customTargets") as IList;
            if (targets == null) throw new InvalidOperationException("Native customTargets missing.");
            if (targets.Count > 0)
            {
                foreach (string id in targets)
                    AddRoot(roots, Read(getWgo.Invoke(world, new object[] {id}), "Inventory"));
            }
            else
            {
                string zoneId = Read(definition, "targetWorldZone") as string;
                object zone = String.IsNullOrEmpty(zoneId) ? null : getZone.Invoke(world, new object[] {zoneId});
                if (zone != null)
                {
                    object multi = multiCtor.Invoke(new object[] {zone, null, false});
                    IEnumerable inventories = Read(multi, "inventoryList") as IEnumerable;
                    if (inventories == null) throw new InvalidOperationException("Native inventoryList missing.");
                    foreach (object inventory in inventories) AddRoot(roots, inventory);
                }
            }
            return roots;
        }

        /// <summary>Deduplicate physically linked targets by their real data object.</summary>
        private static void AddRoot(List<object> roots, object inventory)
        {
            object root = Read(inventory, "Data");
            if (root != null && !HasRoot(roots, root)) roots.Add(root);
        }

        /// <summary>Reference equality is required because linked access points share one inventory.</summary>
        private static bool HasRoot(List<object> roots, object root)
        {
            if (roots == null || root == null) return false;
            foreach (object other in roots) if (ReferenceEquals(root, other)) return true;
            return false;
        }

        /// <summary>Compare destination sets without merging independent routes.</summary>
        private static bool Overlap(List<object> a, List<object> b)
        {
            if (a == null || b == null) return false;
            foreach (object root in a) if (HasRoot(b, root)) return true;
            return false;
        }

        /// <summary>Read a native item count, ignoring unrelated stacks and fake porter filler.</summary>
        private int Stored(object root, string id)
        {
            return root == null ? 0 : Math.Max(0, (int)count.Invoke(root, new object[] {id, null, false}));
        }

        /// <summary>Read the actual free stone units respecting native filters, stack sizes and occupancy.</summary>
        private int Free(object root, object def)
        {
            return Math.Max(0, (int)capacity.Invoke(root, new object[] {def, Int32.MaxValue, true, null, false}));
        }

        /// <summary>Count real backpacks on overlapping native routes, including repeated calls for the current porter.</summary>
        private long Incoming(object world, object balance, object zombie, string id, List<object> roots)
        {
            long sum = Stored(Read(Read(zombie, "porterInventory"), "Data"), id);
            var seen = new List<object> {zombie};
            object system = Read(mainType, "ZombieSystemData");
            IEnumerable ids = Read(system, "zombieOnSceneWgoIds") as IEnumerable;
            if (ids == null) throw new InvalidOperationException("Native zombie registry missing.");
            foreach (object guid in ids)
            {
                object other = getZombie.Invoke(system, new[] {guid});
                if (other == null || HasRoot(seen, other) || Convert.ToString(Read(other, "ZombieType")) != "Porter") continue;
                seen.Add(other);
                int carried = Stored(Read(Read(other, "porterInventory"), "Data"), id);
                if (carried > 0 && Overlap(roots, Route(world, balance, other))) sum += carried;
            }
            return sum;
        }

        /// <summary>Keep diagnostics per route/item, including stops, without logging on every native tick.</summary>
        private void Decision(object world, object zombie, string id, long stored, long free, long incoming, int send)
        {
            if (!ReferenceEquals(world, lastWorld)) { last.Clear(); lastWorld = world; }
            string key = Convert.ToString(Read(Read(zombie, "AttachedWgoData"), "id")) + "|" + id;
            string message = "StoneStock: stacja=" + key + " stan=" + stored + " wolne=" + free + " w_drodze=" + incoming + " pobierz=" + send + " limit=50%";
            string previous;
            if (last.TryGetValue(key, out previous) && previous == message) return;
            if (last.Count >= 256) last.Clear();
            last[key] = message;
            log(message);
        }

        /// <summary>Limit new raw stone only; preserve all other cargo, native movement and the destination's normal unload.</summary>
        internal int Limit(int original, object zombie, object need, object source)
        {
            if (original <= 0) return original;
            bool scoped = false;
            try
            {
                if (!enabled()) return original;
                object world = session();
                if (world == null) return original;
                string id = Read(need, "id") as string;
                object def = Read(need, "ItemDef");
                if (def == null || !StoneStockPolicy.IsCargo(id, Convert.ToString(Read(def, "itemSize")))) return original;
                if (Convert.ToString(Read(zombie, "ZombieType")) != "Porter") return original;
                string station = Read(Read(zombie, "AttachedWgoData"), "id") as string;
                if (String.IsNullOrEmpty(station) || !station.StartsWith("porter_station", StringComparison.Ordinal)
                    || station == "porter_station_conveyor_storage") return original;
                scoped = true;
                object balance = Read(balanceType, "Me");
                if (balance == null) return 0;
                List<object> roots = Route(world, balance, zombie);
                if (roots == null || roots.Count == 0 || source == null || HasRoot(roots, Read(source, "Data"))) return 0;
                long stored = 0, free = 0;
                foreach (object root in roots) { stored += Stored(root, id); free += Free(root, def); }
                long incoming = StoneStockPolicy.Allowance(original, stored, free, 0) > 0 ? Incoming(world, balance, zombie, id, roots) : 0;
                int send = StoneStockPolicy.Allowance(original, stored, free, incoming);
                Decision(world, zombie, id, stored, free, incoming, send);
                return send;
            }
            catch (Exception ex)
            {
                if (!reportedError) { reportedError = true; warn("StoneStock: " + ex); }
                return scoped ? 0 : original;
            }
        }
    }
}

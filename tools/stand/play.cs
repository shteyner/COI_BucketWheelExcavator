using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Remoting.Messaging;
using System.Runtime.Remoting.Proxies;
using Mafi;
using Mafi.Collections;
using Mafi.Core;
using Mafi.Core.Mods;
using Mafi.Core.Prototypes;

public sealed class Stub : RealProxy {
    public Stub(Type t) : base(t) { }
    public override IMessage Invoke(IMessage m) {
        var c = (IMethodCallMessage)m;
        Type r = ((MethodInfo)c.MethodBase).ReturnType;
        object v = null;
        if (c.MethodName == "GetHashCode") v = 1;
        else if (c.MethodName == "Equals") v = false;
        else if (c.MethodName == "GetType") v = typeof(Stub);
        else if (r == typeof(string)) v = "";
        else if (r == typeof(Mafi.Core.SaveGame.GameSaveInfo)) v = new Mafi.Core.SaveGame.GameSaveInfo(default(GameDate), "stand", 1, 1, 1, 1, "", new Vector2i(0, 0), new byte[0], false);
        else if (r != typeof(void) && r.IsValueType) v = Activator.CreateInstance(r);
        var outs = c.MethodBase.GetParameters().Select(p => p.ParameterType.IsByRef && p.ParameterType.GetElementType().IsValueType ? Activator.CreateInstance(p.ParameterType.GetElementType()) : null).ToArray();
        return new ReturnMessage(v, outs, outs.Length, c.LogicalCallContext, c);
    }
}
public static partial class Sim {
    static bool s_patched, s_noPower;
    static object priv3(object o, string m) { return o.GetType().GetMethod(m, All).Invoke(o, null); }
    static string removal() {
        var em = Resolver.Resolve<Mafi.Core.Entities.EntitiesManager>();
        var ms = ((System.Collections.IEnumerable)priv(Station, "Machines")).Cast<object>().ToList(); var pad = priv(Station, "Pad");
        return "station " + (Station.IsDestroyed ? "GONE" : "" + Station.ConstructionState) + " removing " + priv(Station, "IsBeingRemoved") + " subs " + string.Join(",", em.GetAllEntitiesOfType<BucketWheelExcavator.BweSubstation>().Select(q => q.ConstructionState.ToString()))
            + " machines " + ms.Count(q => q != null) + " (leaving " + ms.Count(q => q != null && (bool)priv(q, "IsLeaving")) + ") all on map " + em.GetAllEntitiesOfType<Mafi.Core.Vehicles.Excavators.Excavator>().Count(q => q.Prototype.Id.Value.StartsWith("Bucket")) + " pad " + priv(pad, "Delivered") + " progress " + priv(pad, "Progress");
    }
    static bool noRecharge(Mafi.Core.Factory.ElectricPower.ElectricityConsumer __instance) { if (!s_noPower || __instance.Entity != (object)Station) return true; __instance.RechargeSkipped(); return false; }
    static void priv2(object o, string f, object v) { o.GetType().GetField(f, All).SetValue(o, v); }
    static void extra(DependencyResolverBuilder b) {
        b.RegisterInstance(new Mafi.Core.Game.GameNameConfig("stand")).AsSelf();
        foreach (string n in File.ReadAllLines(Path.Combine(Path.GetDirectoryName(typeof(Sim).Assembly.Location), "stubs.txt"))) {
            Type t = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(n.Trim(), false)).FirstOrDefault(x => x != null);
            if (t == null) { Console.WriteLine("no type " + n); continue; }
            if (!t.IsInterface) {
                object r = b.RegisterInstance(System.Runtime.Serialization.FormatterServices.GetUninitializedObject(t));
                r.GetType().GetMethod("AsSelf").Invoke(r, null);
                continue;
            }
            object reg = b.RegisterInstance(new Stub(t).GetTransparentProxy());
            reg.GetType().GetMethods().First(m => m.Name == "As" && m.IsGenericMethodDefinition).MakeGenericMethod(t).Invoke(reg, null);
        }
    }
    static object s_runner; static Mafi.Core.Simulation.SimLoopEvents s_loop;
    internal static BucketWheelExcavator.BweStation Station; internal static Mafi.Core.Vehicles.Excavators.Excavator Machine;
    static object priv(object o, string n) {
        for (Type t = o.GetType(); t != null; t = t.BaseType) {
            var f = t.GetField(n, All | BindingFlags.DeclaredOnly); if (f != null) return f.GetValue(o);
            var p = t.GetProperty(n, All | BindingFlags.DeclaredOnly); if (p != null) return p.GetValue(o, null);
        }
        throw new Exception("no " + n);
    }
    static void step() {
        var u = s_runner.GetType().GetMethod("Update", All);
        u.Invoke(s_runner, new object[] { (Fix32)priv(s_runner, "SimUpdateDurationMs") });
        s_runner.GetType().GetMethod("BlockUntilSimStepDone", All).Invoke(s_runner, null);
    }
    static int Play(string[] a) {
        Type rt = typeof(IMod).Assembly.GetType("Mafi.Core.GameLoop.GameRunner", true);
        s_runner = Resolver.Resolve(rt);
        rt.GetProperty("RunSimulationInBackgroundThread").SetValue(s_runner, false, null);
        s_loop = Resolver.Resolve<Mafi.Core.Simulation.SimLoopEvents>();
        var em = Resolver.Resolve<Mafi.Core.Entities.EntitiesManager>();
        Station = em.GetAllEntitiesOfType<BucketWheelExcavator.BweStation>().First();
        Machine = machines().First();
        s_loop.SetSimPause(false);
        string flat = Environment.GetEnvironmentVariable("FLAT");      // x0,y0,x1,y1,height
        if (flat != null) {
            int[] v = flat.Split(',').Select(int.Parse).ToArray();
            var dm = Resolver.Resolve<Mafi.Core.Terrain.Designation.TerrainDesignationsManager>();
            var proto = Resolver.Resolve<ProtosDb>().All<Mafi.Core.Terrain.Designation.TerrainDesignationProto>().First(x => x.Id.Value == "MiningDesignator");
            int n = 0;
            for (int x = v[0]; x < v[2]; x += 4) for (int y = v[1]; y < v[3]; y += 4)
                if (dm.AddOrReplaceDesignation(proto, new Mafi.Core.Terrain.Designation.DesignationData(new Tile2i(x, y), new HeightTilesI(v[4])))) n++;
            Console.WriteLine("designations added " + n + ", managed " + Station.ManagedDesignations.AsEnumerable().Count() + " area " + Station.Area);
        }
        int recover = int.Parse(Environment.GetEnvironmentVariable("RECOVER") ?? "-1");
        int ticks = a.Length > 4 ? int.Parse(a[4]) : 10;
        string last = "";
        for (int i = 0; i < ticks; i++) {
            Script(i);
            step();
            if (i == recover) {
                var up = Resolver.Resolve<Mafi.Core.Population.UpointsManager>();
                Mafi.Localization.LocStrFormatted err;
                var vm = Resolver.Resolve<Mafi.Core.Vehicles.VehiclesManager>();
                Console.WriteLine("RECOVER unity " + up.Quantity + " can " + vm.CanRecoverVehicle(Machine, out err) + " '" + err + "' result " + Machine.TryRequestRecovery() + " unity " + up.Quantity + " " + state() + "; again " + Machine.TryRequestRecovery());
            }
            foreach (var k in Station.AllVehicles.AsEnumerable().OfType<Mafi.Core.Vehicles.Trucks.Truck>())
                if (!k.HasJobs && k.Cargo.Quantity.Value > 0) k.ClearCargoImmediately();
            string now = state();
            if (now != last && Verbose) { Console.WriteLine(s_loop.CurrentStep.Value + " " + now); last = now; }
            if (i % Every == 0) {
                var open = Station.ManagedDesignations.AsEnumerable().Where(d => !d.IsMiningFulfilled).ToList();
                Console.WriteLine("== " + s_loop.CurrentStep.Value + " dug " + Machine.LifetimeLoadedQuantity.Value + " open " + open.Count + " ready " + open.Count(d => d.IsReadyToBeMined(Machine.Prototype)) + " | " + now + " | " + string.Join(" ", trucksNow()));
                if (P) Console.WriteLine("   " + slotsNow() + " | " + partsNow());
                if (Environment.GetEnvironmentVariable("CREWS") == "1") Console.WriteLine("   crews " + crewsNow());
                if (machines().Count > 1 || s_depot != null || padState().Contains("S")) { Console.WriteLine("   " + padState()); foreach (var e in machines().Skip(1)) { Machine = e; Console.WriteLine("   + " + state() + " dug " + e.LifetimeLoadedQuantity.Value); } Machine = machines().FirstOrDefault() ?? Machine; }
            }
        }
        Console.WriteLine("tick " + s_loop.CurrentStep.Value + " paused " + s_loop.IsSimPaused);
        if (Environment.GetEnvironmentVariable("NOMAP") == null) Map(Machine.GroundPositionTile2i, 34);
        return 0;
    }
    static int Every = int.Parse(Environment.GetEnvironmentVariable("EVERY") ?? "100");
    static bool P = Environment.GetEnvironmentVariable("P") == "1";
    static bool Verbose = Environment.GetEnvironmentVariable("V") == "1";
    static IEnumerable<string> trucksNow() { return Station.AllVehicles.AsEnumerable().OfType<Mafi.Core.Vehicles.Trucks.Truck>().Select(k => k.GroundPositionTile2i + ":" + k.Cargo.Quantity.Value + (k.HasJobs ? "" : "-")); }
    static string crewsNow() {
        var crews = Station.GetType().GetProperty("Crews", All); if (crews == null) return string.Join(" ", machines().Select(m => m.TruckQueue.WaitingTrucksCount + "+" + m.TruckQueue.ArrivingTrucksCount).ToArray());
        object c = crews.GetValue(Station, null); var of = c.GetType().GetMethod("CrewOf", All);
        return string.Join(" ", ((System.Collections.IEnumerable)priv(Station, "Machines")).Cast<object>().Where(x => x != null).Select(x => { var m = (Mafi.Core.Vehicles.Excavators.Excavator)priv(x, "Excavator"); return of.Invoke(c, new object[] { x }) + "(" + m.TruckQueue.WaitingTrucksCount + "+" + m.TruckQueue.ArrivingTrucksCount + "/" + priv(x, "QueueLimit") + ")"; }).ToArray());
    }
    static string state() {
        var m = Machine;
        return m.GroundPositionTile2i + " " + m.State + " job " + (m.CurrentJob.HasValue ? m.CurrentJob.Value.GetType().Name : "-") + " pf " + m.PfState + " cargo " + m.TotalCargoQuantity.Value / 40
            + " queue " + m.TruckQueue.IsEnabled + " " + m.TruckQueue.WaitingTrucksCount + "+" + m.TruckQueue.ArrivingTrucksCount + " lane " + (BucketWheelLane(m) != null);
    }
    static List<Mafi.Core.Vehicles.Excavators.Excavator> machines() {
        return ((System.Collections.IEnumerable)priv(Station, "Machines")).Cast<object>().Where(x => x != null).Select(x => (Mafi.Core.Vehicles.Excavators.Excavator)priv(x, "Excavator")).ToList();
    }
    static object BucketWheelLane(Mafi.Core.Vehicles.Excavators.Excavator e) {
        foreach (object x in (System.Collections.IEnumerable)priv(Station, "Machines")) if (x != null && priv(x, "Excavator") == e) return priv(x, "Lane");
        return null;
    }
    static string last_error;
    static void Script(int i) {
        string s = Environment.GetEnvironmentVariable("SCRIPT"); if (s == null) return;
        foreach (string line in s.Split(';')) {
            string[] w = line.Trim().Split(' '); if (int.Parse(w[0]) != i) continue;
            int n = 0; if (w.Length > 2) int.TryParse(w[2], out n);
            var em = Resolver.Resolve<Mafi.Core.Entities.EntitiesManager>();
            var db = Resolver.Resolve<ProtosDb>();
            var constr = Resolver.Resolve<Mafi.Core.Entities.Static.IConstructionManager>();
            var a = typeof(BucketWheelExcavator.BweStation).Assembly;
            string res = "";
            if (w[1] == "sub") {
                var proto = db.All<BucketWheelExcavator.BweSubstationProto>().First();
                var tr = (Mafi.Core.TileTransform)typeof(BucketWheelExcavator.BweStationProto).GetMethod("SlotTransform", All).Invoke(null, new object[] { Station, proto, n });
                var cmd = new Mafi.Core.Entities.Static.Commands.CreateStaticEntityCmd(proto.Id, tr);
                Resolver.Resolve<Mafi.Core.Input.IInputScheduler>().ScheduleInputCmd(cmd);
                for (int k = 0; k < 5 && !cmd.IsProcessed; k++) step();
                res = tr + " " + cmd.HasError + " " + cmd.ErrorMessage + " unlocked " + Resolver.Resolve<UnlockedProtosDb>().IsUnlocked(proto);
            } else if (w[1] == "wrongsub") {
                var proto = db.All<BucketWheelExcavator.BweSubstationProto>().First();
                var cmd = new Mafi.Core.Entities.Static.Commands.CreateStaticEntityCmd(proto.Id, new Mafi.Core.TileTransform(Station.CenterTile + new RelTile3i(60, 0, 0)));
                Resolver.Resolve<Mafi.Core.Input.IInputScheduler>().ScheduleInputCmd(cmd);
                for (int k = 0; k < 5 && !cmd.IsProcessed; k++) step();
                res = cmd.HasError + " " + cmd.ErrorMessage;
            } else if (w[1] == "built") {
                foreach (var e in em.GetAllEntitiesOfType<BucketWheelExcavator.BweSubstation>().ToList()) if (!e.IsConstructed) { constr.MarkConstructed(e); res += e.Id + " " + e.IsConstructed + " "; }
            } else if (w[1] == "order") {
                var proto = db.All<Mafi.Core.Vehicles.Excavators.ExcavatorProto>().First(x => x.Id.Value == "BucketWheelExcavator_Excavator");
                var depots = em.GetAllEntitiesOfType<Mafi.Core.Buildings.VehicleDepots.VehicleDepotBase>().ToList();
                var d = depots.FirstOrDefault(x => x.Prototype.BuildableEntities.Contains(proto));
                res = depots.Count + " depots, " + (d == null ? "none fits: " + string.Join(",", depots.Select(x => x.Prototype.Id.Value)) : d.Prototype.Id.Value + " " + d.AddVehicleToBuildQueue(proto) + " cost " + proto.CostToBuild + " unlocked " + Resolver.Resolve<UnlockedProtosDb>().IsUnlocked(proto));
                if (d != null) s_depot = d;
            } else if (w[1] == "finish") {
                s_depot.GetType().GetMethod("Cheat_FinishBuildOfCurrentVehicle", All).Invoke(s_depot, null);
            } else if (w[1] == "remove") {
                var e = em.GetAllEntitiesOfType<BucketWheelExcavator.BweSubstation>().ToList()[n];
                res = "can " + e.CanStartDeconstruction().IsSuccess; constr.StartDeconstruction(e); constr.MarkDeconstructed(e);
            } else if (w[1] == "canstation") {
                var v = Station.CanStartDeconstruction(); res = v.IsSuccess + " " + v.ErrorMessageForPlayer;
            } else if (w[1] == "trucks") {
                foreach (var k in em.GetAllEntitiesOfType<Mafi.Core.Vehicles.Trucks.Truck>()) res += k.Prototype.Id.Value + "@" + (k.AssignedTo.HasValue ? k.AssignedTo.Value.GetType().Name : "-") + (k.CurrentJob.HasValue ? ":" + k.CurrentJob.Value.GetType().Name : "") + " ";
            } else if (w[1] == "unassign") {
                foreach (var k in Station.AllVehicles.AsEnumerable().OfType<Mafi.Core.Vehicles.Trucks.Truck>().Take(n).ToList()) Station.UnassignVehicle(k);
            } else if (w[1] == "minus" || w[1] == "plus") {
                var proto = Machine.Prototype; var sch = Resolver.Resolve<Mafi.Core.Input.IInputScheduler>();
                Mafi.Core.Input.InputCommand cmd;
                if (w[1] == "minus") { var c = new Mafi.Core.Vehicles.Commands.UnassignVehicleFromEntityCmd(proto, Station); sch.ScheduleInputCmd(c); cmd = c; }
                else { var c = new Mafi.Core.Vehicles.Commands.AssignVehicleTypeToEntityCmd(proto, Station); sch.ScheduleInputCmd(c); cmd = c; }
                for (int k = 0; k < 5 && !cmd.IsProcessed; k++) step();
                res = "error " + cmd.HasError + " " + cmd.ErrorMessage + "; assigned " + Station.AssignedExcavatorsTotal + " plus possible " + Station.CanVehicleBeAssigned(proto)
                    + " slots " + string.Join(",", Enumerable.Range(0, 4).Select(k => typeof(BucketWheelExcavator.BweStation).GetMethod("StateOf", All).Invoke(Station, new object[] { k }).ToString()).ToArray());
            } else if (w[1] == "scrap") {
                var m = machines()[n];
                var cmd = new Mafi.Core.Vehicles.Commands.ToggleVehicleScrapCmd(m.Id);
                res = "button " + Resolver.Resolve<Mafi.Core.Vehicles.VehiclesManager>().CanScrapVehicle(m);
                Resolver.Resolve<Mafi.Core.Input.IInputScheduler>().ScheduleInputCmd(cmd);
                for (int k = 0; k < 5 && !cmd.IsProcessed; k++) step();
                res += " error " + cmd.HasError + " " + cmd.ErrorMessage + " on way " + m.IsOnWayToDepotForScrap;
            } else if (w[1] == "noway") {
                object job = machines()[n].CurrentJob.Value; var fs = job.GetType().GetField("m_state", All);
                res = job.GetType().Name + " " + fs.GetValue(job); fs.SetValue(job, Enum.ToObject(fs.FieldType, 5));
            } else if (w[1] == "job") {
                object job = machines()[n].CurrentJob.ValueOrNull; res = state() + (job is BucketWheelExcavator.BweScrapJob ? " " + job.GetType().GetField("m_state", All).GetValue(job) : "");
            } else if (w[1] == "newstation") {
                var proto = db.All<BucketWheelExcavator.BweStationProto>().First();
                for (int d = 40; d < 400 && res == ""; d += 20) foreach (var v in new[] { new RelTile3i(d, 0, 0), new RelTile3i(-d, 0, 0), new RelTile3i(0, d, 0), new RelTile3i(0, -d, 0) }) {
                    var cmd = new Mafi.Core.Entities.Static.Commands.CreateStaticEntityCmd(proto.Id, new Mafi.Core.TileTransform(Station.CenterTile + v));
                    Resolver.Resolve<Mafi.Core.Input.IInputScheduler>().ScheduleInputCmd(cmd);
                    for (int k = 0; k < 5 && !cmd.IsProcessed; k++) step();
                    if (!cmd.HasError) { res = "built at " + v + ", stations " + em.GetAllEntitiesOfType<BucketWheelExcavator.BweStation>().Count(); break; }
                    last_error = cmd.ErrorMessage;
                }
                if (res == "") res = "NOT built: " + last_error;
            } else if (w[1] == "reach") {      // reach <tiles>: the largest area, and how far its designations are
                if (n > 0) typeof(BucketWheelExcavator.BweStationProto).GetProperty("Reach", All).SetValue(Station.Prototype, n.Tiles()); else n = Station.Prototype.Reach.Value; priv2(Station, "m_knownReach", n);
                Station.SetNewArea(Mafi.Core.Terrain.PolygonTerrainArea2i.FromRectOriginSize(Station.CenterTile.Xy - new RelTile2i(375, 375), new RelTile2i(750, 750)));
                var all = Resolver.Resolve<Mafi.Core.Terrain.Designation.TerrainDesignationsManager>().Designations.AsEnumerable().Select(d => d.CenterTileCoord.DistanceTo(Station.CenterTile.Xy).ToDouble()).ToList();
                var own = Station.ManagedDesignations.AsEnumerable().Select(d => d.CenterTileCoord.DistanceTo(Station.CenterTile.Xy).ToDouble()).ToList();
                res = "all " + all.Count + " farthest " + all.DefaultIfEmpty(-1).Max().ToString("0") + ", own " + own.Count + " farthest " + own.DefaultIfEmpty(-1).Max().ToString("0") + ", within reach of all " + all.Count(d => d <= n);
            } else if (w[1] == "tube") {
                res = "centre " + Station.Position2f + " transform " + Station.Transform.Position + " under " + string.Join(",", new[]{0,30}.Select(q => typeof(BucketWheelExcavator.BweStation).GetMethod("IsUnder", All).Invoke(Station, new object[]{ Station.Position2f + new RelTile2f(q, 0) }).ToString()).ToArray());
                TubeDump.Write(Station, w[2]);
            } else if (w[1] == "cable") {
                var o = new System.IO.StreamWriter(AppDomain.CurrentDomain.BaseDirectory + "cable_" + w[2] + ".txt"); var t = Machine.Terrain;
                o.WriteLine("S " + Station.Position2f.X + " " + Station.Position2f.Y);
                foreach (object x in (System.Collections.IEnumerable)priv(Station, "Machines")) { if (x == null) continue; var e = (Mafi.Core.Vehicles.Excavators.Excavator)priv(x, "Excavator");
                    var pts = ((IEnumerable<Tile2f>)priv(priv(x, "Cable"), "Points")).ToList(); double len = 0; for (int k = 1; k < pts.Count; k++) len += pts[k].DistanceTo(pts[k - 1]).ToDouble();
                    o.WriteLine("M " + e.Position2f.X + " " + e.Position2f.Y + " " + e.Direction.Degrees); o.WriteLine("C " + string.Join(" ", pts.Select(q => q.X + " " + q.Y).ToArray()));
                    res += pts.Count + " points " + len.ToString("0") + " long, straight " + (pts.Count > 0 ? pts[0].DistanceTo(e.Position2f).ToDouble().ToString("0") : "-") + "; "; }
                var c0 = Station.Position2f.Tile2i; for (int y = -130; y < 130; y += 2) o.WriteLine("H " + string.Join(" ", Enumerable.Range(-130, 260).Select(q => { var z = c0 + new RelTile2i(q, y); return (t.GetHeight(z).Value.ToDouble() + (Machine.IsPathable(z) ? 0 : 1000)).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture); }).ToArray()));
                o.Close();
            } else if (w[1] == "machine") {
                res = "" + typeof(BucketWheelExcavator.BweStation).GetMethod("releaseExcavator", All).Invoke(Station, new object[] { n });
            } else if (w[1] == "info") {
                var pdb9 = Resolver.Resolve<ProtosDb>();
                foreach (var e in pdb9.All<Mafi.Core.Entities.EntityProto>().Where(q => q.Id.Value.StartsWith("BucketWheel") || q.Id == Mafi.Base.Ids.Vehicles.ExcavatorT3H || q.Id == Mafi.Base.Ids.Buildings.VehiclesDepotT3))
                    Console.WriteLine("  " + e.Id + ": " + e.Costs.BaseConstructionCost + "; workers " + e.Costs.Workers + "; upkeep " + e.Costs.Maintenance.Product + " " + e.Costs.Maintenance.MaintenancePerMonth);
                foreach (var q in Resolver.Resolve<Mafi.Core.Research.ResearchManager>().AllNodes.AsEnumerable().Where(q => q.Proto.Id.Value.StartsWith("BucketWheel") || q.Proto.Id == Mafi.Base.Ids.Research.VehicleAssembly3 || q.Proto.Id == Mafi.Base.Ids.Research.MaintenanceProductionInc))
                    Console.WriteLine("  " + q.Proto.Id + " '" + q.Proto.GetName(q.TimesResearched) + "' at " + q.GridPosition + " months " + q.Proto.ResearchDuration.Months + " cost " + q.ScienceCost + " levels " + q.TimesResearched + "/" + q.Proto.MaxResearchCount + " space " + q.Proto.SpacePointsRequiredFromLevel + " " + q.State + " parents " + string.Join(",", q.Parents.AsEnumerable().Select(z => z.Proto.Id.Value)) + " : " + q.Proto.GetDescForTimesResearched(q.TimesResearched + 1)
                        + " | costs " + string.Join(" ", Enumerable.Range(0, 5).Select(z => q.Proto.CostFn(q.BaseScienceCost, z).ToString())));
                res = "reach " + Station.Prototype.Reach + " base " + Station.Prototype.BaseReach + " max edge " + Station.Prototype.Area.MaxAreaEdgeSize;
            } else if (w[1] == "level") {
                var rm = Resolver.Resolve<Mafi.Core.Research.ResearchManager>(); var q = rm.AllNodes.AsEnumerable().First(z => z.Proto.Id.Value == "BucketWheelExcavator_CablesResearch");
                int had = Station.ManagedDesignations.AsEnumerable().Count();
                for (int k = 0; k < n; k++) ((Mafi.Core.Research.IResearchNodeFriend)q).ResearchOneLevelAndApply(Resolver.Resolve<UnlockedProtosDb>(), Resolver.Resolve<Mafi.Core.UnlockingTree.INodeUnlocker>(), Resolver.Resolve<Mafi.Core.PropertiesDb.IPropertiesDb>());
                step(); step();
                res = "level " + q.TimesResearched + " " + q.State + " reach " + Station.Prototype.Reach + ", designations " + had + " -> " + Station.ManagedDesignations.AsEnumerable().Count();
            } else if (w[1] == "demolish") {
                var cmd = new Mafi.Core.Entities.Static.Commands.StartDeconstructionOfStaticEntityCmd(Station, Mafi.Core.Entities.EntityRemoveReason.Remove);
                Resolver.Resolve<Mafi.Core.Input.IInputScheduler>().ScheduleInputCmd(cmd);
                for (int k = 0; k < 5 && !cmd.IsProcessed; k++) step();
                res = "error '" + cmd.ErrorMessage + "'; " + removal();
            } else if (w[1] == "starve") {      // no trucks until the first excavator waits for one with rock on board
                foreach (var v in Station.AllVehicles.AsEnumerable().Where(q => q is Mafi.Core.Vehicles.Trucks.Truck).ToList()) Station.UnassignVehicle(v);
                var x = machines()[0]; int k = 0;
                for (; k < 6000 && !(x.State == Mafi.Core.Vehicles.Excavators.ExcavatorState.WaitingForTruck && x.IsNotEmpty); k++) step();
                res = "after " + k + " ticks " + x.State + " cargo " + x.TotalCargoQuantity.Value;
            } else if (w[1] == "only") {        // what the station accepts, and trucks that were assigned before that rule
                var ts = db.All<Mafi.Core.Vehicles.Trucks.TruckProto>().ToList();
                res = "accepts " + string.Join(",", ts.Where(q => Station.CanVehicleBeAssigned(q)).Select(q => q.Id.Value)) + " refuses " + string.Join(",", ts.Where(q => !Station.CanVehicleBeAssigned(q)).Select(q => q.Id.Value));
                foreach (var v in em.GetAllEntitiesOfType<Mafi.Core.Vehicles.Trucks.Truck>().Where(q => q.AssignedTo.IsNone).Take(n).ToList()) Station.AssignVehicle(v);
                Func<string> own = () => string.Join(",", Station.AllVehicles.AsEnumerable().GroupBy(q => q.Prototype.Id.Value).Select(q => q.Count() + "x" + q.Key));
                res += " | before " + own(); for (int k = 0; k < 30; k++) step(); res += " | after " + own();
            } else if (w[1] == "stay") {
                res = "cancelled " + priv3(Station, "CancelRemoval") + "; " + removal();
            } else if (w[1] == "removal") {
                res = removal();
            } else if (w[1] == "noinsta") {
                var ib = Resolver.Resolve<Mafi.Core.Utils.IInstaBuildManager>(); bool was = ib.IsInstaBuildEnabled;
                var f = ib.GetType().GetProperty("IsInstaBuildEnabled", All); f.SetValue(ib, false, null); res = "was " + was + " now " + ib.IsInstaBuildEnabled;
            } else if (w[1] == "nopower") {
                if (!s_patched) { s_patched = true; new HarmonyLib.Harmony("stand").Patch(typeof(Mafi.Core.Factory.ElectricPower.ElectricityConsumer).GetMethod("Recharge", All), new HarmonyLib.HarmonyMethod(typeof(Sim).GetMethod("noRecharge", All))); }
                s_noPower = n > 0; res = "station has " + (s_noPower ? "no power" : "power");
            } else if (w[1] == "crane") {
                var pad = priv(Station, "Pad"); var c = (Mafi.Core.Factory.ElectricPower.IElectricityConsumer)priv(Station, "m_electricity");
                res = "progress " + priv(pad, "Progress") + " needs " + priv(pad, "NeedsCrane") + " assembling " + priv(pad, "IsAssembling") + " required " + c.PowerRequired + " consumed " + c.DidConsumeLastTick + " warning " + c.NotEnoughPower + " machines " + machines().Count();
            } else if (w[1] == "total") {
                res = "ready " + Station.ManagedDesignations.AsEnumerable().Count(d => !d.IsMiningFulfilled && d.IsReadyToBeMined(Machine.Prototype)) + " TOTAL " + machines().Sum(m => (long)m.LifetimeLoadedQuantity.Value) + " = " + string.Join(" ", machines().Select(m => m.LifetimeLoadedQuantity.Value + "@" + m.GroundPositionTile2i).ToArray());
            } else if (w[1] == "slots") {
                res = string.Join(",", Enumerable.Range(0, 4).Select(k => typeof(BucketWheelExcavator.BweStation).GetMethod("StateOf", All).Invoke(Station, new object[] { k }).ToString()).ToArray())
                    + " steel " + Resolver.Resolve<Mafi.Core.Products.ProductsManager>().GetStatsFor(db.All<Mafi.Core.Products.ProductProto>().First(x => x.Id.Value == "Product_Steel")).GlobalQuantity.Value;
            } else if (w[1] == "addtrucks" || w[1] == "addmine" || w[1] == "addt1") {
                var proto = db.All<Mafi.Core.Vehicles.Trucks.TruckProto>().First(x => x.Id.Value == (w[1] == "addmine" ? "TruckT3LooseH" : w[1] == "addt1" ? "TruckT1" : "TruckT2"));
                for (int k = 0; k < n; k++) {
                    Mafi.Core.Entities.Dynamic.Vehicle v;
                    if (!Resolver.Resolve<Mafi.Core.Entities.EntitiesCreator>().TryCreateVehicle(proto, out v)) { res += "not made "; continue; }
                    v.SetLogisticsZone(Station.Context.LogisticsZonesManager.GetDefaultLogisticsZoneFor(Station));
                    var ar = em.TryAddEntity(v); if (ar.IsError) { res += ar.ErrorMessage; continue; }
                    v.Spawn((Tile2f)priv(Station, "ExitPosition") + new RelTile2f(6 * k, -8), AngleDegrees1f.Zero);
                    if (w[1] == "addmine") Station.AssignVehicle(v);
                    res += v.Id + " ";
                }
            } else if (w[1] == "do") {      // do <action> <slot | depot index+1 | 0>
                object act = Enum.Parse(a.GetType("BucketWheelExcavator.BweAction"), w[2], true); int v; int.TryParse(w.Length > 3 ? w[3] : "0", out v);
                var deps = depotsAll();
                Mafi.Core.Entities.IEntity target = Station;
                if (act.ToString() == "Recycle") target = deps[v];
                if (act.ToString() == "ChooseDepot" && v > 0) v = deps[v - 1].Id.Value;
                var cmd = (Mafi.Core.Input.InputCommand)Activator.CreateInstance(typeof(BucketWheelExcavator.BweCommand), All, null, new object[] { target, act, v }, null);
                Resolver.Resolve<Mafi.Core.Input.IInputScheduler>().ScheduleInputCmd((BucketWheelExcavator.BweCommand)cmd);
                for (int k = 0; k < 5 && !cmd.IsProcessed; k++) step();
                res = "error " + cmd.HasError + " " + cmd.ErrorMessage + " | " + slotsNow() + " | " + partsNow();
            } else if (w[1] == "parts") {
                res = slotsNow() + " | " + partsNow();
            } else if (w[1] == "newdepot") {
                var proto = db.All<Mafi.Core.Buildings.VehicleDepots.VehicleDepotBaseProto>().First(x => x.BuildableEntities.Any(y => y.Id.Value == "BucketWheelExcavator_Excavator"));
                for (int d = 40; d < 400 && res == ""; d += 20) foreach (var v in new[] { new RelTile3i(d, 0, 0), new RelTile3i(-d, 0, 0), new RelTile3i(0, d, 0), new RelTile3i(0, -d, 0) }) {
                    var cmd = new Mafi.Core.Entities.Static.Commands.CreateStaticEntityCmd(proto.Id, new Mafi.Core.TileTransform(Station.CenterTile + v));
                    Resolver.Resolve<Mafi.Core.Input.IInputScheduler>().ScheduleInputCmd(cmd);
                    for (int k = 0; k < 5 && !cmd.IsProcessed; k++) step();
                    if (!cmd.HasError) { res = "depot at " + v; foreach (var e in em.GetAllEntitiesOfType<Mafi.Core.Buildings.VehicleDepots.VehicleDepotBase>().ToList()) if (!e.IsConstructed) constr.MarkConstructed(e); break; }
                    last_error = cmd.ErrorMessage;
                }
                if (res == "") res = "NOT built: " + last_error;
            } else if (w[1] == "killdepot") {
                var e = depotsAll()[n]; constr.StartDeconstruction(e); constr.MarkDeconstructed(e); res = "destroyed " + e.IsDestroyed + " " + partsNow();
            } else if (w[1] == "save") {
                Save(w[2]); res = "saved";
            }
            Console.WriteLine("## " + i + " " + line + ": " + res);
        }
    }
    static List<Mafi.Core.Buildings.VehicleDepots.VehicleDepotBase> depotsAll() { return Resolver.Resolve<Mafi.Core.Entities.EntitiesManager>().GetAllEntitiesOfType<Mafi.Core.Buildings.VehicleDepots.VehicleDepotBase>().Where(d => (bool)depots("CanMake", d)).ToList(); }
    static object depots(string m, object d) { return typeof(BucketWheelExcavator.BweStation).Assembly.GetType("BucketWheelExcavator.BweDepots").GetMethod(m, All).Invoke(null, new object[] { d }); }
    static string slotsNow() { return string.Join(",", Enumerable.Range(0, 4).Select(k => typeof(BucketWheelExcavator.BweStation).GetMethod("StateOf", All).Invoke(Station, new object[] { k }).ToString()).ToArray()); }
    static string partsNow() {
        var em = Resolver.Resolve<Mafi.Core.Entities.EntitiesManager>(); object pad = priv(Station, "Pad"); object ret = priv(Station, "Returns");
        var target = (Mafi.Core.Entities.IEntity)priv(ret, "m_target");
        var stat = Resolver.Resolve<Mafi.Core.Products.ProductsManager>().GetStatsFor(Resolver.Resolve<ProtosDb>().All<Mafi.Core.Products.ProductProto>().First(x => x.Id.Value == "BucketWheelExcavator_Parts"));
        return "pad " + priv(pad, "m_mode") + " " + priv(pad, "Delivered") + " asm " + priv(pad, "m_assembled")
            + " trucks " + string.Join(",", em.GetAllEntitiesOfType<Mafi.Core.Vehicles.Trucks.Truck>().Where(k => k.Cargo.Quantity.Value > 0 && k.Cargo.Product.Id.Value == "BucketWheelExcavator_Parts").Select(k => k.Prototype.Id.Value + "x" + k.Cargo.Quantity.Value + (k.HasJobs ? "" : "!")).ToArray())
            + " depots " + string.Join(",", depotsAll().Select(d => "#" + d.Id.Value + "=" + depots("PartsIn", d)).ToArray())
            + " to " + (target == null ? "-" : "#" + target.Id.Value) + " total " + stat.GlobalQuantity.Value;
    }
    static Mafi.Core.Buildings.VehicleDepots.VehicleDepotBase s_depot;
    static void Save(string name) {
        using (var f = File.Create(Path.Combine(Path.GetDirectoryName(typeof(Sim).Assembly.Location), name + ".save")))
            Resolver.Resolve<Mafi.Core.SaveGame.SaveManager>().SaveGame(f, Mafi.Core.SaveGame.SaveCompressionType.Gzip);
    }
    static string padState() {
        object pad = priv(Station, "Pad");
        string subs = string.Join("", Enumerable.Range(0, 4).Select(i => { var x = priv(Station, "m_substations"); var e = (BucketWheelExcavator.BweSubstation)((Array)x).GetValue(i); return e == null ? "-" : e.IsConstructed ? "S" : "s"; }));
        string dep = s_depot == null ? "" : " depot " + s_depot.CurrentState + " " + string.Join(",", s_depot.Buffers.Where(b => b.Quantity.IsPositive).Select(b => b.Product.Id.Value + "=" + b.Quantity.Value));
        return "slots " + subs + " pad " + priv(pad, "Delivered") + " asm " + priv(pad, "m_assembled") + " door " + priv(Station, "m_doorTicks") + dep;
    }
    static void Map(Tile2i c, int r) {
        var trucks = Station.AllVehicles.AsEnumerable().OfType<Mafi.Core.Vehicles.Trucks.Truck>().ToList();
        var t = trucks[0]; var ter = Machine.Terrain;
        // tiles the trucks reach from the way out of the station
        var from = ((Tile2f)priv(Station, "ExitPosition")).Tile2i;
        var seen = new HashSet<Tile2i>(); var q = new Queue<Tile2i>(); q.Enqueue(from); seen.Add(from);
        while (q.Count > 0) { var x = q.Dequeue(); foreach (var d in new[] { new RelTile2i(1, 0), new RelTile2i(-1, 0), new RelTile2i(0, 1), new RelTile2i(0, -1) }) { var y = x + d; if (!ter.IsOffLimitsOrInvalid(y) && t.IsPathable(y) && seen.Add(y)) q.Enqueue(y); } }
        Console.WriteLine("station out " + from + " reached tiles " + seen.Count + ", machine " + c + " facing " + Machine.CabinDirection);
        foreach (var k in trucks) Console.WriteLine("truck " + k.Id.Value + " at " + k.GroundPositionTile2i + " in " + seen.Contains(k.GroundPositionTile2i) + " " + (k.CurrentJob.HasValue ? k.CurrentJob.Value.GetType().Name : "-") + " cargo " + k.Cargo.Quantity.Value);
        var mines = Station.ManagedDesignations.AsEnumerable().ToDictionary(d => d.OriginTileCoord, d => d);
        for (int y = r; y >= -r; y--) {
            string l = "", h = "";
            for (int x = -r; x <= r; x++) {
                var p = c + new RelTile2i(x, y);
                l += x == 0 && y == 0 ? 'M' : trucks.Any(k => k.GroundPositionTile2i == p) ? 'T' : seen.Contains(p) ? '.' : t.IsPathable(p) ? 'o' : '#';
                if ((x + r) % 4 == 0 && (y + r) % 2 == 0) h += ter.GetHeight(p).Value.ToFloat().ToString("0.0").PadLeft(6);
            }
            Console.WriteLine((c.Y + y) + " " + l + h);
        }
        for (int y = r; y >= -r; y -= 4) {
            string l = "";
            for (int x = -r; x <= r; x += 4) {
                var p = c + new RelTile2i(x, y);
                var o = new Tile2i(p.X.FloorDiv(4) * 4, p.Y.FloorDiv(4) * 4);
                Mafi.Core.Terrain.Designation.TerrainDesignation d;
                l += !mines.TryGetValue(o, out d) ? "     ." : ((d.IsMiningFulfilled ? "f" : d.IsReadyToBeMined(Machine.Prototype) ? "R" : "c") + d.GetTargetHeightAt(d.CenterTileCoord - d.OriginTileCoord).Value.ToFloat().ToString("0")).PadLeft(6);
            }
            Console.WriteLine(l);
        }
    }
}

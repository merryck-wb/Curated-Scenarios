using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using RimWorld.BaseGen;
using Verse;
using Verse.AI;

namespace CS.Common
{
	public static class StructurePlacement
	{
		private const int SearchRadius = 60;
		private const int SearchStep = 3;
		private const int Margin = 2;

		private static WeakReference reservedMap;
		private static CellRect reserved;

		public static CellRect FindRect(Map map, IntVec3 origin, IntVec2 size, int frontSpace = 0)
		{
			var bounds = map.BoundsRect(10);
			var best = CellRect.CenteredOn(bounds.CenterCell, size.x, size.z);
			var fewest = int.MaxValue;
			var offsets = new List<IntVec3>();
			for (var x = -SearchRadius; x <= SearchRadius; x += SearchStep)
			{
				for (var z = -SearchRadius; z <= SearchRadius; z += SearchStep) offsets.Add(new IntVec3(x, 0, z));
			}
			foreach (var offset in offsets.OrderBy(o => o.LengthHorizontalSquared))
			{
				var rect = CellRect.CenteredOn(origin + offset, size.x, size.z);
				var area = WithFront(rect.ExpandedBy(Margin), frontSpace);
				if (!area.FullyContainedWithin(bounds)) continue;
				var bad = 0;
				foreach (var cell in area)
				{
					bad += Badness(map, cell);
					if (bad >= fewest) break;
				}
				if (bad >= fewest) continue;
				best = rect;
				fewest = bad;
				if (bad == 0) break;
			}
			reservedMap = new WeakReference(map);
			reserved = WithFront(best, frontSpace);
			return best;
		}

		public static bool IsReserved(Map map, IntVec3 cell, int margin) => reservedMap?.Target == map && reserved.ExpandedBy(margin).Contains(cell);

		public static CellRect WithFront(CellRect rect, int frontSpace) => CellRect.FromLimits(rect.minX, rect.minZ - frontSpace, rect.maxX, rect.maxZ);

		private static int Badness(Map map, IntVec3 cell)
		{
			var edifice = cell.GetEdifice(map);
			if (edifice != null && !edifice.def.destroyable) return 1000;
			if (MapGenerator.UsedRects.Any(r => r.Contains(cell))) return 10;
			return edifice != null || cell.Roofed(map) || !cell.GetTerrain(map).affordances.Contains(TerrainAffordanceDefOf.Heavy) ? 1 : 0;
		}

		public static void Clear(Map map, CellRect rect)
		{
			foreach (var cell in rect.ExpandedBy(1)) Clear(map, cell);
		}

		public static void Clear(Map map, IntVec3 cell)
		{
			ClearThings(map, cell);
			if (!cell.GetTerrain(map).affordances.Contains(TerrainAffordanceDefOf.Heavy)) map.terrainGrid.SetTerrain(cell, TerrainDefOf.Soil);
		}

		public static void ClearThings(Map map, IntVec3 cell)
		{
			foreach (var thing in cell.GetThingList(map).ToList())
			{
				if (thing.def.destroyable && thing is not Pawn) thing.Destroy();
			}
			map.roofGrid.SetRoof(cell, null);
		}

		public static bool IsJunk(Thing thing) => thing is Building && thing.def.destroyable && thing.Faction == null;

		public static void RestoreRemoved(Map map, IEnumerable<Thing> things)
		{
			foreach (var thing in things.Where(t => !t.Spawned && !t.Destroyed && t.ParentHolder == null).ToList()) GenSpawn.Spawn(thing, thing.Position, map, thing.Rotation);
		}
	}

	public class ScattererValidator_AvoidStartingStructure : ScattererValidator
	{
		public int margin;

		public override bool Allows(IntVec3 c, Map map) => !StructurePlacement.IsReserved(map, c, margin);
	}

	public class ScenPart_StartingPrefab : ScenPart
	{
		public PrefabDef prefab;
		public string structureLabel;
		public IntVec3 startCell;
		public List<CellRect> roofs;
		public bool fueled;
		public bool homeArea;
		public bool clearPlants;
		public int frontSpace;

		private readonly List<Thing> spawned = new List<Thing>();

		public CellRect PlacedRect { get; private set; }

		protected virtual Faction Owner => Faction.OfPlayer;

		public override void ExposeData()
		{
			base.ExposeData();
			Scribe_Defs.Look(ref prefab, "prefab");
			Scribe_Values.Look(ref structureLabel, "structureLabel");
			Scribe_Values.Look(ref startCell, "startCell");
			Scribe_Collections.Look(ref roofs, "roofs", LookMode.Value);
			Scribe_Values.Look(ref fueled, "fueled");
			Scribe_Values.Look(ref homeArea, "homeArea");
			Scribe_Values.Look(ref clearPlants, "clearPlants");
			Scribe_Values.Look(ref frontSpace, "frontSpace");
		}

		public override bool HasNullDefs() => base.HasNullDefs() || prefab == null;

		public override int GetHashCode() => base.GetHashCode() ^ (prefab?.GetHashCode() ?? 0) ^ startCell.GetHashCode();

		public override string Summary(Scenario scen) => ScenSummaryList.SummaryWithList(scen, "PlayerStartsWith", ScenPart_StartingThing_Defined.PlayerStartWithIntro);

		public override IEnumerable<string> GetSummaryListEntries(string tag)
		{
			if (tag != "PlayerStartsWith") yield break;
			yield return structureLabel.CapitalizeFirst();
			foreach (var items in prefab.GetThings().Where(t => t.data.def.category == ThingCategory.Item && !t.data.def.IsWithinCategory(ThingCategoryDefOf.Chunks)).GroupBy(t => t.data.def))
			{
				yield return items.Key.LabelCap + " x" + items.Sum(t => t.data.stackCountRange.min);
			}
		}

		public override void GenerateIntoMap(Map map)
		{
			if (Find.GameInitData == null) return;
			Place(map, prefab, startCell, roofs);
		}

		protected void Place(Map map, PrefabDef prefab, IntVec3 startCell, List<CellRect> roofs)
		{
			spawned.Clear();
			PlacedRect = StructurePlacement.FindRect(map, MapGenerator.PlayerStartSpot, prefab.size, frontSpace);
			ClearGround(map, prefab, StructurePlacement.WithFront(PlacedRect, frontSpace));
			var center = PlacedRect.Min + new IntVec3((prefab.size.x - 1) / 2, 0, (prefab.size.z - 1) / 2);
			PrefabUtility.SpawnPrefab(prefab, map, center, Rot4.North, Owner, spawned, overrideSpawnData: MatchStuff, onSpawned: Prepare);
			map.regionAndRoomUpdater.RebuildAllRegionsAndRooms();
			Roof(map, PlacedRect, roofs);
			MapGenerator.UsedRects.Add(PlacedRect);
			MapGenerator.PlayerStartSpot = PlacedRect.Min + startCell;
			MapGenerator.rootsToUnfog.AddRange(PlacedRect.ExpandedBy(1).Corners.Where(c => c.Standable(map) && !c.Roofed(map)));
		}

		public override void PostMapGenerate(Map map)
		{
			if (Find.GameInitData == null) return;
			StructurePlacement.RestoreRemoved(map, spawned);
			foreach (var cell in PlacedRect)
			{
				map.fogGrid.Unfog(cell);
				foreach (var thing in cell.GetThingList(map).ToList())
				{
					if (spawned.Contains(thing)) continue;
					if (thing is Filth || (clearPlants && thing is Plant) || thing.def.IsWithinCategory(ThingCategoryDefOf.Chunks) || StructurePlacement.IsJunk(thing)) thing.Destroy();
				}
				if (homeArea) map.areaManager.Home[cell] = true;
			}
		}

		private static Tuple<ThingDef, ThingDef> MatchStuff(PrefabThingData data)
		{
			if (data.def.MadeFromStuff == (data.stuff != null)) return null;
			return Tuple.Create(data.def, GenStuff.DefaultStuffFor(data.def));
		}

		protected virtual void ClearGround(Map map, PrefabDef prefab, CellRect rect) => StructurePlacement.Clear(map, rect);

		protected virtual void Prepare(Thing thing)
		{
			if (thing is Plant plant)
			{
				plant.Growth = Rand.Range(0.8f, 1f);
				if (clearPlants && plant.Map.fertilityGrid.FertilityAt(plant.Position) < plant.def.plant.fertilityMin) plant.Destroy();
				return;
			}
			var refuelable = thing.TryGetComp<CompRefuelable>();
			if (refuelable == null) return;
			if (fueled) refuelable.Refuel(refuelable.Props.fuelCapacity - refuelable.Fuel);
			else refuelable.ConsumeFuel(refuelable.Fuel);
		}

		private static void Roof(Map map, CellRect rect, List<CellRect> roofs)
		{
			if (roofs != null)
			{
				foreach (var cell in roofs.SelectMany(r => r.MovedBy(rect.Min).Cells)) map.roofGrid.SetRoof(cell, RoofDefOf.RoofConstructed);
				return;
			}
			foreach (var room in rect.Cells.Select(c => c.GetRoom(map)).Where(r => r != null).Distinct().ToList())
			{
				if (room.IsDoorway || room.TouchesMapEdge || room.Cells.Any(c => !rect.Contains(c))) continue;
				foreach (var cell in room.Cells.Concat(room.BorderCells)) map.roofGrid.SetRoof(cell, RoofDefOf.RoofConstructed);
			}
		}
	}

	public class ScenPart_RoadPastStructure : ScenPart
	{
		private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
		private static readonly FieldInfo Customizer = typeof(GenStep_Roads).GetField("customizer", Hidden);
		private static readonly FieldInfo Tuning = typeof(GenStep_Roads).GetField("tuning", Hidden);
		private static readonly MethodInfo PrepDrawRoad = typeof(GenStep_Roads).GetMethod("PrepDrawRoad", Hidden, null,
			new[] { typeof(Map), typeof(TerrainDef), typeof(IntVec3), typeof(IntVec3), typeof(RoadDef), typeof(RoadPathingDef) }, null);

		public RoadDef road;
		public int roadRow;
		public CellRect? path;
		public TerrainDef pathTerrain;

		public override void ExposeData()
		{
			base.ExposeData();
			Scribe_Defs.Look(ref road, "road");
			Scribe_Values.Look(ref roadRow, "roadRow");
			Scribe_Values.Look(ref path, "path");
			Scribe_Defs.Look(ref pathTerrain, "pathTerrain");
		}

		public override void GenerateIntoMap(Map map)
		{
			if (Find.GameInitData == null) return;
			var rect = Find.Scenario.AllParts.OfType<ScenPart_StartingPrefab>().First().PlacedRect;
			MapGenerator.UsedRects.Remove(rect);
			var reserved = rect.ContractedBy(2);
			MapGenerator.UsedRects.Add(reserved);
			map.regionAndRoomUpdater.RebuildAllRegionsAndRooms();
			var tuning = PathFinderCostTuning.DefaultTuning;
			tuning.costWater = 30;
			var rock = BaseGenUtility.RegionalRockTerrainDef(map.Tile, beautiful: false);
			var row = rect.minZ + roadRow;
			var draws = new List<Action>();
			using (var customizer = new UsedRectPathGridCustomizer(map))
			{
				var roads = new GenStep_Roads();
				Customizer.SetValue(roads, customizer);
				Tuning.SetValue(roads, tuning);
				var west = new IntVec3(rect.minX - 1, 0, row);
				var east = new IntVec3(rect.maxX + 1, 0, row);
				if (!rect.Contains(new IntVec3(rect.minX, 0, row))) Prepare(west, east);
				foreach (var (start, side) in new[] { (west, Rot4.West), (east, Rot4.East) })
				{
					if (TryFindExit(map, start, side, out var exit)) Prepare(start, exit);
				}
				foreach (var draw in draws) draw();

				void Prepare(IntVec3 from, IntVec3 to)
				{
					var draw = (Action)PrepDrawRoad.Invoke(roads, new object[] { map, rock, from, to, road, road.pathingMode });
					if (draw != null) draws.Add(draw);
				}
			}
			if (path != null) DrawPath(map, path.Value.MovedBy(rect.Min));
			MapGenerator.UsedRects.Remove(reserved);
			MapGenerator.UsedRects.Add(rect);
		}

		public override void PostMapGenerate(Map map)
		{
			if (Find.GameInitData == null || path == null) return;
			var rect = Find.Scenario.AllParts.OfType<ScenPart_StartingPrefab>().First().PlacedRect;
			foreach (var cell in path.Value.MovedBy(rect.Min))
			{
				foreach (var thing in cell.GetThingList(map).Where(t => t.def.destroyable && t is not Pawn && t.def.passability != Traversability.Standable).ToList()) thing.Destroy();
			}
		}

		private void DrawPath(Map map, CellRect cells)
		{
			foreach (var cell in cells)
			{
				cell.GetEdifice(map)?.Destroy();
				map.terrainGrid.SetTerrain(cell, Rand.Chance(0.2f) ? TerrainDefOf.Gravel : pathTerrain);
			}
		}

		private static bool TryFindExit(Map map, IntVec3 start, Rot4 side, out IntVec3 exit)
		{
			foreach (var mode in new[] { TraverseMode.NoPassClosedDoors, TraverseMode.PassAllDestroyableThings })
			{
				foreach (var edge in new[] { side, Rot4.South, Rot4.North })
				{
					for (var span = 20; span <= 80; span += 20)
					{
						if (CellFinder.TryFindRandomEdgeCellWith(c => (edge != side || Math.Abs(c.z - start.z) <= span)
							&& (side == Rot4.West ? c.x < start.x : c.x > start.x) && AwayFromWater(map, c)
							&& map.reachability.CanReach(start, c, PathEndMode.OnCell, TraverseParms.For(mode)), map, edge, 0f, out exit)) return true;
					}
				}
			}
			exit = IntVec3.Invalid;
			return false;
		}

		private static bool AwayFromWater(Map map, IntVec3 cell)
		{
			foreach (var c in GenRadial.RadialCellsAround(cell, 8f, useCenter: true))
			{
				if (c.InBounds(map) && c.GetTerrain(map).IsWater) return false;
			}
			return true;
		}
	}
}

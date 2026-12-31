using System.Collections.Generic;
using System.Linq;
using CS.Common;
using RimWorld;
using Verse;

namespace CS.AwakenedCryptowarrior
{
	public class ScenPart_StartingArmor : ScenPart
	{
		public PawnKindDef kindDef;
		public List<ThingDef> apparel;

		public override void ExposeData()
		{
			base.ExposeData();
			Scribe_Defs.Look(ref kindDef, "kindDef");
			Scribe_Collections.Look(ref apparel, "apparel", LookMode.Def);
		}

		public override bool HasNullDefs() => base.HasNullDefs() || kindDef == null || apparel == null || apparel.Contains(null);

		public override void Notify_PawnGenerated(Pawn pawn, PawnGenerationContext context, bool redressed)
		{
			if (pawn.kindDef != kindDef || pawn.apparel == null) return;
			foreach (var def in apparel.Where(d => pawn.apparel.WornApparel.All(a => a.def != d)))
			{
				var piece = (Apparel)ThingMaker.MakeThing(def);
				piece.TryGetComp<CompQuality>()?.SetQuality(QualityCategory.Normal, ArtGenerationContext.Outsider);
				pawn.apparel.GetDirectlyHeldThings().TryAdd(piece, canMergeWithExistingStacks: false);
			}
		}
	}

	public class ScenPart_FrozenCrypt : ScenPart
	{
		private const int FrontSpace = 4;
		private const int OpenSpace = 3;
		private const int EntranceSpace = 5;
		private const float RubbleChance = 0.7f;
		private const float SlimeChance = 0.6f;
		private const float MinGrowth = 0.4f;

		public PrefabDef prefab;
		public string structureLabel;
		public IntVec3 startCell;
		public List<CellRect> roof;
		public List<GroundPatch> ground;
		public List<IntVec3> rocks;
		public TerrainDef creep;
		public List<CellRect> creepCells;
		public List<CellRect> rubble;
		public List<CellRect> overgrown;

		private readonly HashSet<Thing> spawned = new HashSet<Thing>();
		private CellRect placed;

		public override void ExposeData()
		{
			base.ExposeData();
			Scribe_Defs.Look(ref prefab, "prefab");
			Scribe_Values.Look(ref structureLabel, "structureLabel");
			Scribe_Values.Look(ref startCell, "startCell");
			Scribe_Collections.Look(ref roof, "roof", LookMode.Value);
			Scribe_Collections.Look(ref ground, "ground", LookMode.Deep);
			Scribe_Collections.Look(ref rocks, "rocks", LookMode.Value);
			Scribe_Defs.Look(ref creep, "creep");
			Scribe_Collections.Look(ref creepCells, "creepCells", LookMode.Value);
			Scribe_Collections.Look(ref rubble, "rubble", LookMode.Value);
			Scribe_Collections.Look(ref overgrown, "overgrown", LookMode.Value);
		}

		public override bool HasNullDefs() => base.HasNullDefs() || prefab == null;

		public override int GetHashCode() => base.GetHashCode() ^ (prefab?.GetHashCode() ?? 0) ^ startCell.GetHashCode();

		public override string Summary(Scenario scen) => ScenSummaryList.SummaryWithList(scen, "PlayerStartsWith", ScenPart_StartingThing_Defined.PlayerStartWithIntro);

		public override IEnumerable<string> GetSummaryListEntries(string tag)
		{
			if (tag == "PlayerStartsWith") yield return structureLabel.CapitalizeFirst();
		}

		public override void GenerateIntoMap(Map map)
		{
			if (Find.GameInitData == null) return;
			spawned.Clear();
			placed = StructurePlacement.FindRect(map, MapGenerator.PlayerStartSpot, prefab.size, FrontSpace);
			foreach (var cell in placed.ExpandedBy(OpenSpace).ClipInsideMap(map).Where(c => c.GetEdifice(map)?.def.building.isNaturalRock == true || c.Roofed(map)).Concat(InsideCells()).Concat(EntranceCells()).ToHashSet()) StructurePlacement.Clear(map, cell);
			var center = placed.Min + new IntVec3((prefab.size.x - 1) / 2, 0, (prefab.size.z - 1) / 2);
			PrefabUtility.SpawnPrefab(prefab, map, center, Rot4.North, onSpawned: Prepare);
			foreach (var cell in Cells(roof)) map.roofGrid.SetRoof(cell, RoofDefOf.RoofConstructed);
			PrepareGround(map);
			map.regionAndRoomUpdater.RebuildAllRegionsAndRooms();
			MapGenerator.UsedRects.Add(placed);
			MapGenerator.PlayerStartSpot = placed.Min + startCell;
			MapGenerator.rootsToUnfog.AddRange(EntranceCells().Where(c => c.Standable(map) && !c.Roofed(map)));
		}

		public override void PostMapGenerate(Map map)
		{
			if (Find.GameInitData == null) return;
			StructurePlacement.RestoreRemoved(map, spawned);
			var hiveRooms = spawned.OfType<Hive>().Where(h => h.Spawned).Select(h => h.GetRoom()).ToHashSet();
			foreach (var cell in InsideCells())
			{
				if (cell.Roofed(map) && !hiveRooms.Contains(cell.GetRoom(map))) map.areaManager.Home[cell] = true;
				map.fogGrid.Unfog(cell);
				foreach (var thing in cell.GetThingList(map).ToList())
				{
					if (spawned.Contains(thing)) continue;
					if (thing is Filth || thing is Plant || thing.def.IsWithinCategory(ThingCategoryDefOf.Chunks) || StructurePlacement.IsJunk(thing)) thing.Destroy();
				}
			}
			foreach (var cell in Cells(rubble).Where(c => IsOpenGround(map, c) && Rand.Chance(RubbleChance))) FilthMaker.TryMakeFilth(cell, map, ThingDefOf.Filth_RubbleBuilding);
			if (creep == null)
			{
				foreach (var cell in Cells(creepCells).Where(c => IsOpenGround(map, c) && Rand.Chance(SlimeChance))) FilthMaker.TryMakeFilth(cell, map, ThingDefOf.Filth_Slime);
			}
			GrowPlants(map);
			foreach (var pawn in Find.GameInitData.startingAndOptionalPawns.Where(p => p.Spawned && p.Map == map))
			{
				pawn.Position = placed.Min + startCell;
				pawn.Notify_Teleported();
			}
			spawned.Clear();
		}

		private void Prepare(Thing thing)
		{
			if (thing is Hive && Faction.OfInsects == null)
			{
				thing.Destroy();
				return;
			}
			if (thing is SleepingHive hive) hive.asleep = true;
			spawned.Add(thing);
			if (thing is Building_Door || thing is Building_Bed || thing.def.building?.joyKind != null) thing.SetFaction(Faction.OfPlayer);
		}

		private void PrepareGround(Map map)
		{
			foreach (var patch in ground)
			{
				foreach (var cell in Cells(patch.cells).Where(c => IsOpenGround(map, c) && c.GetTerrain(map).natural)) SetTerrain(map, cell, patch.terrain);
			}
			if (creep != null)
			{
				foreach (var cell in Cells(creepCells).Where(c => IsOpenGround(map, c))) SetTerrain(map, cell, creep);
			}
			var stone = Find.World.NaturalRockTypesIn(map.Tile).RandomElement().building.mineableThing;
			foreach (var cell in rocks.Select(c => placed.Min + c).Where(c => IsOpenGround(map, c) && c.Standable(map))) GenSpawn.Spawn(stone, cell, map);
		}

		private void GrowPlants(Map map)
		{
			var plants = map.Biome.AllWildPlants.Where(p => !p.plant.IsTree && !p.plant.cavePlant).ToList();
			foreach (var cell in Cells(overgrown).Where(c => IsOpenGround(map, c) && c.GetPlant(map) == null))
			{
				if (!plants.Where(p => p.CanEverPlantAt(cell, map)).TryRandomElementByWeight(p => map.Biome.CommonalityOfPlant(p), out var def)) continue;
				var plant = (Plant)GenSpawn.Spawn(def, cell, map);
				plant.Growth = Rand.Range(MinGrowth, 1f);
			}
		}

		private static bool IsOpenGround(Map map, IntVec3 cell) => cell.InBounds(map) && !cell.GetTerrain(map).IsWater && cell.GetEdifice(map)?.def.building.isNaturalRock != true;

		private static void SetTerrain(Map map, IntVec3 cell, TerrainDef terrain)
		{
			map.terrainGrid.SetTerrain(cell, terrain);
			foreach (var plant in cell.GetThingList(map).OfType<Plant>().Where(p => p.def.plant.fertilityMin > terrain.fertility).ToList()) plant.Destroy();
		}

		private IEnumerable<IntVec3> InsideCells() => prefab.GetTerrain().Select(t => placed.Min + t.cell).Concat(prefab.GetThings().Select(t => placed.Min + t.cell)).Distinct();

		private IEnumerable<IntVec3> EntranceCells() => StructurePlacement.WithFront(placed, FrontSpace).Cells.Where(c => c.z < placed.minZ && System.Math.Abs(c.x - placed.CenterCell.x) <= EntranceSpace);

		private IEnumerable<IntVec3> Cells(List<CellRect> rects) => rects.SelectMany(r => r.MovedBy(placed.Min).Cells);
	}

	public class GroundPatch : IExposable
	{
		public TerrainDef terrain;
		public List<CellRect> cells;

		public void ExposeData()
		{
			Scribe_Defs.Look(ref terrain, "terrain");
			Scribe_Collections.Look(ref cells, "cells", LookMode.Value);
		}
	}

	public class SleepingHive : Hive
	{
		public bool asleep;

		public override void ExposeData()
		{
			base.ExposeData();
			Scribe_Values.Look(ref asleep, "asleep");
		}

		protected override void TickInterval(int delta)
		{
			if (asleep && !CompDormant.Awake)
			{
				foreach (var comp in AllComps) comp.CompTickInterval(delta);
				return;
			}
			asleep = false;
			base.TickInterval(delta);
		}
	}
}

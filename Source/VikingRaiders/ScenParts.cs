using System.Collections.Generic;
using System.Linq;
using CS.Common;
using KCSG;
using RimWorld;
using Verse;
using Verse.AI;
using Verse.AI.Group;
using StructureLayoutDef = KCSG.StructureLayoutDef;

namespace CS.VikingRaiders
{
	public class ScenPart_EnemyKeep : ScenPart
	{
		private const int CheckInterval = 250;
		private const int RetryInterval = 2500;
		private const int MinLootCells = 20;

		public string keepTag;
		public List<FactionDef> owners;
		public List<PawnKindCount> garrison;
		public List<ThingDefCountClass> loot;
		public IntRange startDistance;
		public FloatRange defendDays;
		public IncidentDef retakeIncident;
		public FloatRange retakeDays;
		public float retakePoints;

		private Faction owner;
		private Map keepMap;
		private List<Pawn> defenders = new List<Pawn>();
		private int retakeTick = -1;
		private bool finished;

		private CellRect placedRect;
		private readonly List<Thing> spawned = new List<Thing>();

		public override void ExposeData()
		{
			base.ExposeData();
			Scribe_Values.Look(ref keepTag, "keepTag");
			Scribe_Collections.Look(ref owners, "owners", LookMode.Def);
			Scribe_Collections.Look(ref garrison, "garrison", LookMode.Deep);
			Scribe_Collections.Look(ref loot, "loot", LookMode.Deep);
			Scribe_Values.Look(ref startDistance, "startDistance");
			Scribe_Values.Look(ref defendDays, "defendDays");
			Scribe_Defs.Look(ref retakeIncident, "retakeIncident");
			Scribe_Values.Look(ref retakeDays, "retakeDays");
			Scribe_Values.Look(ref retakePoints, "retakePoints");
			Scribe_References.Look(ref owner, "owner");
			Scribe_References.Look(ref keepMap, "keepMap");
			Scribe_Collections.Look(ref defenders, "defenders", LookMode.Reference);
			Scribe_Values.Look(ref retakeTick, "retakeTick", -1);
			Scribe_Values.Look(ref finished, "finished");
			if (Scribe.mode == LoadSaveMode.PostLoadInit) defenders ??= new List<Pawn>();
		}

		public override bool HasNullDefs() => base.HasNullDefs() || retakeIncident == null || owners.Contains(null);

		public override void GenerateIntoMap(Map map)
		{
			if (Find.GameInitData == null) return;
			spawned.Clear();
			defenders.Clear();
			retakeTick = -1;
			finished = false;
			keepMap = map;
			owner = FindOwner(map);
			owner.SetRelation(new FactionRelation(Faction.OfPlayer, FactionRelationKind.Hostile) { baseGoodwill = -100 });
			Faction.OfPlayer.RelationWith(owner).baseGoodwill = -100;
			SpawnKeep(map);
			map.regionAndRoomUpdater.RebuildAllRegionsAndRooms();
			SpawnLoot(map);
			SpawnGarrison(map);
			MapGenerator.UsedRects.Add(placedRect);
			MapGenerator.PlayerStartSpot = FindStartSpot(map);
		}

		private Faction FindOwner(Map map)
		{
			var kingdoms = Find.FactionManager.AllFactionsListForReading.Where(f => !f.defeated && !f.temporary && owners.Contains(f.def)).ToList();
			var hostile = kingdoms.Where(f => f.HostileTo(Faction.OfPlayer)).ToList();
			if (hostile.Count > 0) kingdoms = hostile;
			if (kingdoms.Count > 0) return kingdoms.MinBy(Distance);
			FactionGenerator.CreateFactionAndAddToManager(owners[0]);
			return Find.FactionManager.AllFactionsListForReading.Last(f => f.def == owners[0]);

			float Distance(Faction faction)
			{
				var settlements = Find.WorldObjects.Settlements.Where(s => s.Faction == faction && s.Tile.Layer == map.Tile.Layer).ToList();
				return settlements.Count == 0 ? float.MaxValue : settlements.Min(s => Find.WorldGrid.ApproxDistanceInTiles(map.Tile, s.Tile));
			}
		}

		private void SpawnKeep(Map map)
		{
			var keep = DefDatabase<StructureLayoutDef>.AllDefs.Where(l => l.tags.Contains(keepTag) && l.modRequirements.All(m => ModsConfig.IsActive(m))).RandomElement();
			placedRect = StructurePlacement.FindRect(map, map.Center, keep.Sizes);
			StructurePlacement.Clear(map, placedRect);
			GenOption.customGenExt = null;
			GenOption.settlementLayout = null;
			GenOption.GetAllMineableIn(placedRect, map);
			keep.Generate(placedRect, map, spawned, owner);
		}

		private void SpawnLoot(Map map)
		{
			var shelves = spawned.OfType<Building_Storage>().ToList();
			var storerooms = shelves.GroupBy(s => s.GetRoom()).Where(g => g.Key != null && g.Key.OpenRoofCount == 0).OrderByDescending(g => (float)g.Count() / g.Key.CellCount);
			var cells = new List<IntVec3>();
			foreach (var room in storerooms)
			{
				cells.AddRange(room.Key.Cells.Where(c => placedRect.Contains(c) && c.Standable(map)));
				if (cells.Count >= MinLootCells) break;
			}
			if (cells.Count == 0) cells = placedRect.Cells.Where(c => c.Roofed(map) && c.Standable(map)).ToList();
			foreach (var entry in loot)
			{
				var left = entry.count;
				while (left > 0)
				{
					var thing = ThingMaker.MakeThing(entry.thingDef, entry.thingDef.MadeFromStuff ? entry.stuff ?? GenStuff.DefaultStuffFor(entry.thingDef) : null);
					thing.stackCount = System.Math.Min(left, entry.thingDef.stackLimit);
					thing.TryGetComp<CompQuality>()?.SetQuality(entry.quality, ArtGenerationContext.Outsider);
					left -= thing.stackCount;
					var spot = cells.Where(c => c.GetFirstItem(map) == null).RandomElementWithFallback(cells.RandomElement());
					if (GenPlace.TryPlaceThing(thing, spot, map, ThingPlaceMode.Near, out var placed)) spawned.Add(placed);
				}
			}
		}

		private void SpawnGarrison(Map map)
		{
			var cells = placedRect.Cells.Where(c => c.Standable(map) && c.GetRoom(map) is Room room && !room.TouchesMapEdge).ToList();
			if (cells.Count == 0) cells = placedRect.Cells.Where(c => c.Standable(map)).ToList();
			foreach (var entry in garrison)
			{
				for (var i = 0; i < entry.count; i++)
				{
					var pawn = PawnGenerator.GeneratePawn(new PawnGenerationRequest(entry.kindDef, owner, PawnGenerationContext.NonPlayer, map.Tile, mustBeCapableOfViolence: true));
					defenders.Add((Pawn)GenSpawn.Spawn(pawn, cells.RandomElement(), map));
				}
			}
			LordMaker.MakeNewLord(owner, new LordJob_DefendBase(owner, placedRect.CenterCell, (int)(defendDays.RandomInRange * GenDate.TicksPerDay)), map, defenders);
		}

		private IntVec3 FindStartSpot(Map map)
		{
			var gate = CellFinder.StandableCellNear(placedRect.CenterCell, map, placedRect.Width);
			foreach (var minimum in new[] { startDistance.min, startDistance.min / 2 })
			{
				if (CellFinderLoose.TryFindRandomNotEdgeCellWith(12, c => Suitable(c, minimum), map, out var spot)) return spot;
			}
			return MapGenerator.PlayerStartSpot;

			bool Suitable(IntVec3 cell, int minimum)
			{
				var distance = placedRect.ClosestDistSquaredTo(cell);
				return distance >= minimum * minimum && distance <= startDistance.max * startDistance.max
					&& cell.Standable(map) && !cell.Roofed(map) && !cell.GetTerrain(map).IsWater
					&& map.reachability.CanReachMapEdge(cell, TraverseParms.For(TraverseMode.PassDoors))
					&& map.reachability.CanReach(cell, gate, PathEndMode.OnCell, TraverseParms.For(TraverseMode.PassAllDestroyableThings));
			}
		}

		public override void PostMapGenerate(Map map)
		{
			if (Find.GameInitData == null) return;
			StructurePlacement.RestoreRemoved(map, spawned);
			foreach (var cell in placedRect)
			{
				foreach (var thing in cell.GetThingList(map).ToList())
				{
					if (!spawned.Contains(thing) && StructurePlacement.IsJunk(thing)) thing.Destroy();
					else if (thing.def.category == ThingCategory.Item) thing.SetForbidden(true, false);
				}
			}
			spawned.Clear();
		}

		public override void Tick()
		{
			var now = Find.TickManager.TicksGame;
			if (finished || now % CheckInterval != 0) return;
			if (keepMap == null || !Find.Maps.Contains(keepMap) || !keepMap.IsPlayerHome || owner == null || owner.defeated)
			{
				finished = true;
				return;
			}
			if (retakeTick < 0)
			{
				if (!defenders.Any(p => p != null && p.Spawned && p.Map == keepMap && !p.Downed && p.Faction == owner && !p.IsPrisonerOfColony))
				{
					retakeTick = now + (int)(retakeDays.RandomInRange * GenDate.TicksPerDay);
					defenders.Clear();
				}
				return;
			}
			if (now < retakeTick) return;
			if (!owner.HostileTo(Faction.OfPlayer))
			{
				finished = true;
				return;
			}
			var parms = StorytellerUtility.DefaultParmsNow(retakeIncident.category, keepMap);
			parms.faction = owner;
			parms.points = System.Math.Max(parms.points, retakePoints);
			parms.raidStrategy = RaidStrategyDefOf.ImmediateAttack;
			parms.raidArrivalMode = PawnsArrivalModeDefOf.EdgeWalkIn;
			if (retakeIncident.Worker.TryExecute(parms)) finished = true;
			else retakeTick = now + RetryInterval;
		}
	}

	public class IncidentWorker_RetakeKeep : IncidentWorker_RaidEnemy
	{
		protected override bool CanFireNowSub(IncidentParms parms) => parms.faction != null && FactionCanBeGroupSource(parms.faction, parms);

		protected override bool TryResolveRaidFaction(IncidentParms parms) => parms.faction != null;

		protected override string GetLetterLabel(IncidentParms parms) => def.letterLabel;

		protected override string GetLetterText(IncidentParms parms, List<Pawn> pawns)
		{
			return def.letterText.Formatted(parms.faction.NameColored) + " " + parms.raidStrategy.arrivalTextEnemy;
		}
	}
}

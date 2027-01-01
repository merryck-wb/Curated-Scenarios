using System.Collections.Generic;
using System.Linq;
using CS.Common;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace CS.RuinHaunters
{
	public class RuinExtension : DefModExtension
	{
		public StyleCategoryDef style;
		public IntVec3 startCell;
		public List<CellRect> roofs;
	}

	public class ScenPart_StartingRuin : ScenPart_StartingPrefab
	{
		private const float ColdBelow = 5f;
		private const float HotAbove = 22f;
		private const float DryRainfall = 600f;
		private const float HotDryRainfall = 2000f;

		private static readonly FloatRange Condition = new FloatRange(0.4f, 0.9f);

		public PrefabDef dryPrefab;
		public PrefabDef coldPrefab;

		private RuinExtension ruin;

		protected override Faction Owner => null;

		public override void ExposeData()
		{
			base.ExposeData();
			Scribe_Defs.Look(ref dryPrefab, "dryPrefab");
			Scribe_Defs.Look(ref coldPrefab, "coldPrefab");
		}

		public override bool HasNullDefs() => base.HasNullDefs() || dryPrefab == null || coldPrefab == null;

		public override int GetHashCode() => base.GetHashCode() ^ (dryPrefab?.GetHashCode() ?? 0) ^ (coldPrefab?.GetHashCode() ?? 0);

		public override IEnumerable<string> GetSummaryListEntries(string tag)
		{
			if (tag == "PlayerStartsWith") yield return structureLabel.CapitalizeFirst();
		}

		public override void GenerateIntoMap(Map map)
		{
			if (Find.GameInitData == null) return;
			var chosen = PrefabFor(map.TileInfo);
			ruin = chosen.GetModExtension<RuinExtension>();
			Place(map, chosen, ruin.startCell, ruin.roofs);
		}

		public override void PostMapGenerate(Map map)
		{
			if (Find.GameInitData == null) return;
			base.PostMapGenerate(map);
			foreach (var plant in PlacedRect.Where(c => c.Roofed(map)).SelectMany(c => c.GetThingList(map)).OfType<Plant>().ToList()) plant.Destroy();
		}

		protected override void ClearGround(Map map, PrefabDef prefab, CellRect rect)
		{
			var ground = IsSandy(map) ? TerrainDefOf.Sand : TerrainDefOf.Soil;
			var built = prefab.GetThings().SelectMany(t => GenAdj.OccupiedRect(t.cell, Rot4.North.Rotated(t.data.relativeRotation), t.data.def.size).Cells)
				.Concat(prefab.GetTerrain().Select(t => t.cell)).Select(c => rect.Min + c).ToHashSet();
			foreach (var cell in rect.ExpandedBy(1))
			{
				StructurePlacement.ClearThings(map, cell);
				var terrain = cell.GetTerrain(map);
				if (terrain.affordances.Contains(TerrainAffordanceDefOf.Heavy)) continue;
				if (built.Contains(cell) || terrain.passability == Traversability.Impassable) map.terrainGrid.SetTerrain(cell, ground);
			}
		}

		protected override void Prepare(Thing thing)
		{
			base.Prepare(thing);
			if (thing is not Building) return;
			var style = ruin.style.GetStyleForThingDef(thing.def);
			if (style != null) thing.StyleDef = style;
			if (thing.def.MadeFromStuff) thing.HitPoints = (int)(thing.MaxHitPoints * Condition.RandomInRange);
		}

		private PrefabDef PrefabFor(Tile tile)
		{
			if (tile.temperature < ColdBelow) return coldPrefab;
			return tile.rainfall < (tile.temperature < HotAbove ? DryRainfall : HotDryRainfall) ? dryPrefab : prefab;
		}

		private static bool IsSandy(Map map) => map.Biome.terrainsByFertility.Any(t => t.terrain == TerrainDefOf.Sand);
	}
}

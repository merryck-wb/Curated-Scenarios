using System.Linq;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace CS.MoonlitExile
{
	public class ScenPart_ConfigureSurvivor : ScenPart_ConfigPage_ConfigureStartingPawns_KindDefs
	{
		protected override void GenerateStartingPawns()
		{
			base.GenerateStartingPawns();
			var kind = kindCounts[0].kindDef;
			var xenotype = kind.xenotypeSet[0].xenotype;
			for (var i = 0; i < pawnChoiceCount; i++)
			{
				var request = StartingPawnUtility.GetGenerationRequest(i);
				request.KindDef = kind;
				request.ForcedXenotype = xenotype;
				StartingPawnUtility.SetGenerationRequest(i, request);
				if (i >= TotalPawnCount) StartingPawnUtility.AddNewPawn(i);
			}
		}

		protected override ScenPart CopyForEditingInner()
		{
			return new ScenPart_ConfigureSurvivor
			{
				def = def,
				visible = visible,
				summarized = summarized,
				pawnChoiceCount = pawnChoiceCount,
				kindCounts = kindCounts.Select(k => new PawnKindCount { kindDef = k.kindDef, count = k.count, requiredAtStart = k.requiredAtStart }).ToList()
			};
		}
	}

	public class ScenPart_WerewolfHunts : ScenPart
	{
		private const int CheckInterval = 2500;
		private const float MinTreeDensity = 0.02f;

		public IncidentDef incident;
		public string keepName;
		public IntRange keepDistance;
		public FloatRange firstHuntDays;
		public FloatRange huntIntervalDays;
		public float firstHuntPoints;

		private int nextHuntTick = -1;
		private bool hunted;

		public override void ExposeData()
		{
			base.ExposeData();
			Scribe_Defs.Look(ref incident, "incident");
			Scribe_Values.Look(ref keepName, "keepName");
			Scribe_Values.Look(ref keepDistance, "keepDistance");
			Scribe_Values.Look(ref firstHuntDays, "firstHuntDays");
			Scribe_Values.Look(ref huntIntervalDays, "huntIntervalDays");
			Scribe_Values.Look(ref firstHuntPoints, "firstHuntPoints");
			Scribe_Values.Look(ref nextHuntTick, "nextHuntTick", -1);
			Scribe_Values.Look(ref hunted, "hunted");
			if (Scribe.mode == LoadSaveMode.PostLoadInit) RevealHunters();
		}

		public override bool HasNullDefs() => base.HasNullDefs() || incident == null;

		public override void PostGameStart()
		{
			var hunters = FactionGenerator.NewGeneratedFaction(new FactionGeneratorParms(WerewolfHuntExtension.Of(incident).hunters, hidden: false));
			Find.FactionManager.Add(hunters);
			foreach (var other in Find.FactionManager.AllFactionsListForReading)
			{
				if (other == hunters || other.IsPlayer || other.def.PermanentlyHostileTo(hunters.def)) continue;
				hunters.SetRelation(new FactionRelation(other, FactionRelationKind.Neutral) { baseGoodwill = 0 });
				other.RelationWith(hunters).baseGoodwill = 0;
			}
			PlaceKeep(hunters);
			hunted = false;
			nextHuntTick = Find.TickManager.TicksGame + (int)(firstHuntDays.RandomInRange * GenDate.TicksPerDay);
		}

		private void RevealHunters()
		{
			if (incident == null || Find.World == null) return;
			var hunters = Find.FactionManager.FirstFactionOfDef(WerewolfHuntExtension.Of(incident).hunters);
			if (hunters != null) hunters.hidden ??= false;
		}

		private void PlaceKeep(Faction hunters)
		{
			var keep = WerewolfHuntExtension.KeepOf(hunters);
			if (keep == null) return;
			keep.Name = keepName;
			var home = Find.AnyPlayerHomeMap;
			if (home == null) return;
			bool Suitable(PlanetTile tile) => TileFinder.IsValidTileForNewSettlement(tile);
			bool Preferred(PlanetTile tile) => Suitable(tile) && Find.WorldGrid[tile].hilliness <= Hilliness.SmallHills && Find.WorldGrid[tile].PrimaryBiome.TreeDensity > MinTreeDensity;
			if (TileFinder.TryFindPassableTileWithTraversalDistance(home.Tile, keepDistance.min, keepDistance.max, out var tile, Preferred)
				|| TileFinder.TryFindPassableTileWithTraversalDistance(home.Tile, keepDistance.min / 2, keepDistance.max * 3, out tile, Suitable))
			{
				keep.Tile = tile;
			}
		}

		public override void Tick()
		{
			var now = Find.TickManager.TicksGame;
			if (nextHuntTick < 0 || now < nextHuntTick) return;
			nextHuntTick = now + CheckInterval;
			var extension = WerewolfHuntExtension.Of(incident);
			if (extension.ActiveHunters == null)
			{
				nextHuntTick = -1;
				return;
			}
			if (!Find.Maps.Where(m => m.IsPlayerHome && extension.HasHunted(m)).TryRandomElement(out var map)) return;
			var parms = StorytellerUtility.DefaultParmsNow(incident.category, map);
			parms.faction = extension.ActiveHunters;
			if (hunted)
			{
				if (parms.points < firstHuntPoints) parms.points = firstHuntPoints;
			}
			else
			{
				parms.points = firstHuntPoints;
				parms.raidStrategy = RaidStrategyDefOf.ImmediateAttack;
				parms.raidArrivalMode = PawnsArrivalModeDefOf.EdgeWalkIn;
			}
			if (!incident.Worker.CanFireNow(parms) || !incident.Worker.TryExecute(parms)) return;
			hunted = true;
			nextHuntTick = now + (int)(huntIntervalDays.RandomInRange * GenDate.TicksPerDay);
		}
	}
}

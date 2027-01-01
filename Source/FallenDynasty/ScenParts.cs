using System.Collections.Generic;
using System.Linq;
using AlphaMemes;
using RimWorld;
using Verse;

namespace CS.FallenDynasty
{
	public class ScenPart_ConfigureRulerAndSlaves : ScenPart_ConfigPage_ConfigureStartingPawns_KindDefs
	{
		public PawnKindDef slaveKind;

		public override void PostIdeoChosen()
		{
			Find.GameInitData.allowedDevelopmentalStages = DevelopmentalStage.Adult;
			base.PostIdeoChosen();
		}

		protected override void GenerateStartingPawns()
		{
			var kinds = kindCounts.SelectMany(k => Enumerable.Repeat(k.kindDef, k.count)).ToList();
			var tries = 0;
			do
			{
				StartingPawnUtility.ClearAllStartingPawns();
				for (var i = 0; i < kinds.Count; i++)
				{
					var request = StartingPawnUtility.GetGenerationRequest(i);
					request.KindDef = kinds[i];
					request.CanGeneratePawnRelations = false;
					request.ForcedXenotype = ModsConfig.BiotechActive && kinds[i].xenotypeSet == null ? XenotypeDefOf.Baseliner : null;
					StartingPawnUtility.SetGenerationRequest(i, request);
					StartingPawnUtility.AddNewPawn(i);
				}
				tries++;
			}
			while (tries <= 20 && !StartingPawnUtility.WorkTypeRequirementsSatisfied());
		}

		public override void Notify_PawnGenerated(Pawn pawn, PawnGenerationContext context, bool redressed)
		{
			if (context == PawnGenerationContext.PlayerStarter && kindCounts.Any(k => k.kindDef == pawn.kindDef)) pawn.Name = PawnBioAndNameGenerator.GeneratePawnName(pawn);
		}

		public override void PostMapGenerate(Map map)
		{
			if (Find.GameInitData == null) return;
			foreach (var pawn in Find.GameInitData.startingAndOptionalPawns.Where(p => p.kindDef == slaveKind))
			{
				pawn.guest.SetGuestStatus(Faction.OfPlayer, GuestStatus.Slave);
				pawn.needs.AddOrRemoveNeedsAsAppropriate();
			}
		}

		public override bool HasNullDefs() => base.HasNullDefs() || slaveKind == null;

		public override int GetHashCode() => base.GetHashCode() ^ (slaveKind?.GetHashCode() ?? 0);

		public override void ExposeData()
		{
			base.ExposeData();
			Scribe_Defs.Look(ref slaveKind, "slaveKind");
		}

		protected override ScenPart CopyForEditingInner()
		{
			return new ScenPart_ConfigureRulerAndSlaves
			{
				def = def,
				visible = visible,
				summarized = summarized,
				pawnChoiceCount = pawnChoiceCount,
				slaveKind = slaveKind,
				kindCounts = kindCounts.Select(k => new PawnKindCount { kindDef = k.kindDef, count = k.count, requiredAtStart = k.requiredAtStart }).ToList()
			};
		}
	}

	public class ScenPart_StartingMummy : ScenPart
	{
		private const float MinDistance = 2.9f;
		private const float MaxDistance = 20f;

		private static readonly IntRange ParentAgeGap = new IntRange(20, 32);

		public PawnKindDef childKind;
		public ThingDef maleDef;
		public ThingDef femaleDef;
		public ThingDef stuff;
		public QualityCategory quality = QualityCategory.Normal;
		public int daysDead;
		public string summaryLabel;

		public override void ExposeData()
		{
			base.ExposeData();
			Scribe_Defs.Look(ref childKind, "childKind");
			Scribe_Defs.Look(ref maleDef, "maleDef");
			Scribe_Defs.Look(ref femaleDef, "femaleDef");
			Scribe_Defs.Look(ref stuff, "stuff");
			Scribe_Values.Look(ref quality, "quality", QualityCategory.Normal);
			Scribe_Values.Look(ref daysDead, "daysDead");
			Scribe_Values.Look(ref summaryLabel, "summaryLabel");
		}

		public override bool HasNullDefs() => base.HasNullDefs() || childKind == null || maleDef == null || femaleDef == null || stuff == null;

		public override int GetHashCode() => base.GetHashCode() ^ (childKind?.GetHashCode() ?? 0) ^ (maleDef?.GetHashCode() ?? 0) ^ (femaleDef?.GetHashCode() ?? 0) ^ daysDead;

		public override string Summary(Scenario scen) => ScenSummaryList.SummaryWithList(scen, "PlayerStartsWith", ScenPart_StartingThing_Defined.PlayerStartWithIntro);

		public override IEnumerable<string> GetSummaryListEntries(string tag)
		{
			if (tag == "PlayerStartsWith") yield return summaryLabel.CapitalizeFirst();
		}

		public override void PostMapGenerate(Map map)
		{
			if (Find.GameInitData == null) return;
			var child = Find.GameInitData.startingAndOptionalPawns.FirstOrDefault(p => p.kindDef == childKind);
			if (child == null) return;
			var parent = GenerateParent(child);
			var mummy = ThingMaker.MakeThing(parent.gender == Gender.Female ? femaleDef : maleDef, stuff);
			mummy.TryGetComp<CompQuality>()?.SetQuality(quality, ArtGenerationContext.Outsider);
			mummy.SetFaction(Faction.OfPlayer);
			var cell = FindCell(map, child.PositionHeld);
			Entomb(parent, mummy.TryGetComp<Comp_CorpseContainer>(), map, cell);
			GenSpawn.Spawn(mummy, cell, map);
		}

		private Pawn GenerateParent(Pawn child)
		{
			var age = child.ageTracker.AgeBiologicalYears + ParentAgeGap.RandomInRange;
			var parent = PawnGenerator.GeneratePawn(new PawnGenerationRequest(childKind, Faction.OfPlayer, forceGenerateNewPawn: true, allowDowned: true,
				canGeneratePawnRelations: false, fixedBiologicalAge: age, fixedChronologicalAge: age, fixedIdeo: child.Ideo, forcedXenotype: child.genes?.Xenotype, forceNoGear: true));
			if (parent.Name is NameTriple name && child.Name is NameTriple { Last: not "" } family) parent.Name = new NameTriple(name.First, name.First, family.Last);
			parent.relations.everSeenByPlayer = true;
			child.relations.AddDirectRelation(PawnRelationDefOf.Parent, parent);
			return parent;
		}

		private void Entomb(Pawn pawn, Comp_CorpseContainer container, Map map, IntVec3 cell)
		{
			pawn.health.SetDead();
			Find.WorldPawns.PassToWorld(pawn);
			var corpse = pawn.MakeCorpse(null, null);
			corpse.timeOfDeath = Find.TickManager.TicksGame - daysDead * GenDate.TicksPerDay;
			var rottable = corpse.GetComp<CompRottable>();
			rottable.RotProgress = rottable.PropsRot.TicksToDessicated;
			GenSpawn.Spawn(corpse, cell, map);
			container.InitComp_CorpseContainer(corpse);
			corpse.DeSpawn();
		}

		private static IntVec3 FindCell(Map map, IntVec3 near)
		{
			foreach (var cell in GenRadial.RadialCellsAround(near, MinDistance, MaxDistance))
			{
				if (cell.InBounds(map) && cell.Standable(map) && cell.GetFirstItem(map) == null && cell.GetFirstPawn(map) == null && cell.GetEdifice(map) == null
					&& cell.GetTerrain(map).affordances.Contains(TerrainAffordanceDefOf.Light) && map.reachability.CanReachColony(cell)) return cell;
			}
			return CellFinder.RandomClosewalkCellNear(near, map, 5);
		}
	}

	public class ScenPart_StartingStyledThing : ScenPart_StartingThing_Defined
	{
		public ThingStyleDef styleDef;

		public override void ExposeData()
		{
			base.ExposeData();
			Scribe_Defs.Look(ref styleDef, "styleDef");
		}

		public override bool HasNullDefs() => base.HasNullDefs() || styleDef == null;

		public override int GetHashCode() => base.GetHashCode() ^ (styleDef?.GetHashCode() ?? 0);

		public override IEnumerable<Thing> PlayerStartingThings()
		{
			foreach (var thing in base.PlayerStartingThings())
			{
				thing.GetInnerIfMinified().StyleDef = styleDef;
				yield return thing;
			}
		}
	}
}

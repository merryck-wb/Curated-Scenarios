using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace CS.RunawayLovers
{
	public class ScenPart_ConfigureCouple : ScenPart_ConfigPage_ConfigureStartingPawns_KindDefs
	{
		public List<ThingDef> femaleApparel = new List<ThingDef>();

		public ThoughtDef sharedMemory;

		private bool generating;

		private static List<Pawn> Starters => Find.GameInitData.startingAndOptionalPawns;

		public override void PostIdeoChosen()
		{
			Find.GameInitData.allowedDevelopmentalStages = DevelopmentalStage.Adult;
			base.PostIdeoChosen();
		}

		protected override void GenerateStartingPawns()
		{
			var kinds = kindCounts.SelectMany(k => Enumerable.Repeat(k.kindDef, k.count)).ToList();
			var tries = 0;
			bool satisfied;
			generating = true;
			try
			{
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
					var women = Starters.Where(p => p.gender == Gender.Female && IsStarter(p)).ToList();
					var onlyWomen = women.Count == Starters.Count;
					if (!onlyWomen) women.ForEach(Dress);
					satisfied = StartingPawnUtility.WorkTypeRequirementsSatisfied();
					if (onlyWomen) women.ForEach(Dress);
					tries++;
				}
				while (tries <= 20 && !satisfied);
			}
			finally
			{
				generating = false;
			}
		}

		public override bool AllowPlayerStartingPawn(Pawn pawn, bool tryingToRedress, PawnGenerationRequest req)
		{
			if (!base.AllowPlayerStartingPawn(pawn, tryingToRedress, req)) return false;
			if (Find.GameInitData == null || !IsStarter(pawn)) return true;
			if (pawn.story.traits.HasTrait(TraitDefOf.Asexual)) return false;
			var partner = Partner(pawn);
			return partner == null || (RelationsUtility.AttractedToGender(pawn, partner.gender) && RelationsUtility.AttractedToGender(partner, pawn.gender));
		}

		public override void Notify_PawnGenerated(Pawn pawn, PawnGenerationContext context, bool redressed)
		{
			if (context != PawnGenerationContext.PlayerStarter || Find.GameInitData == null || !IsStarter(pawn)) return;
			if (pawn.gender == Gender.Female && !generating) Dress(pawn);
			var partner = Partner(pawn);
			if (partner != null) pawn.relations.AddDirectRelation(PawnRelationDefOf.Fiance, partner);
			var slot = Starters.IndexOf(null);
			if (slot < 0) slot = Starters.Count;
			if (slot > 1) return;
			var request = StartingPawnUtility.GetGenerationRequest(1 - slot);
			MatchTo(pawn, ref request);
			StartingPawnUtility.SetGenerationRequest(1 - slot, request);
		}

		public override void PostGameStart()
		{
			base.PostGameStart();
			if (sharedMemory == null) return;
			foreach (var pawn in PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive_FreeColonists.Where(IsStarter).ToList())
			{
				var partner = pawn.relations.GetFirstDirectRelationPawn(PawnRelationDefOf.Fiance);
				if (partner != null) pawn.needs?.mood?.thoughts.memories.TryGainMemory(sharedMemory, partner);
			}
		}

		private void Dress(Pawn pawn)
		{
			if (femaleApparel.NullOrEmpty()) return;
			pawn.apparel.DestroyAll();
			foreach (var apparelDef in femaleApparel)
			{
				var apparel = PawnApparelGenerator.GenerateApparelOfDefFor(pawn, apparelDef);
				if (apparel == null) continue;
				PawnGenerator.PostProcessGeneratedGear(apparel, pawn);
				PawnApparelGenerator.PostProcessApparel(apparel, pawn);
				pawn.apparel.Wear(apparel, false);
			}
		}

		private static void MatchTo(Pawn pawn, ref PawnGenerationRequest request)
		{
			var likesMen = RelationsUtility.AttractedToGender(pawn, Gender.Male);
			var likesWomen = RelationsUtility.AttractedToGender(pawn, Gender.Female);
			request.FixedGender = likesMen == likesWomen ? null : likesMen ? Gender.Male : Gender.Female;
			var sameGender = request.FixedGender == pawn.gender;
			request.AllowGay = request.FixedGender == null || sameGender;
			request.ForcedTraits = sameGender ? new List<TraitDef> { TraitDefOf.Gay } : null;
		}

		private bool IsStarter(Pawn pawn) => pawn.ageTracker.Adult && kindCounts.Any(k => k.kindDef == pawn.kindDef);

		private Pawn Partner(Pawn pawn) => Starters.FirstOrDefault(p => p != null && p != pawn && IsStarter(p));

		public override bool HasNullDefs() => base.HasNullDefs() || femaleApparel.Contains(null);

		public override void ExposeData()
		{
			base.ExposeData();
			Scribe_Collections.Look(ref femaleApparel, "femaleApparel", LookMode.Def);
			Scribe_Defs.Look(ref sharedMemory, "sharedMemory");
			if (Scribe.mode == LoadSaveMode.PostLoadInit && femaleApparel == null) femaleApparel = new List<ThingDef>();
		}

		protected override ScenPart CopyForEditingInner()
		{
			return new ScenPart_ConfigureCouple
			{
				def = def,
				visible = visible,
				summarized = summarized,
				pawnChoiceCount = pawnChoiceCount,
				femaleApparel = femaleApparel.ToList(),
				sharedMemory = sharedMemory,
				kindCounts = kindCounts.Select(k => new PawnKindCount { kindDef = k.kindDef, count = k.count, requiredAtStart = k.requiredAtStart }).ToList()
			};
		}
	}
}

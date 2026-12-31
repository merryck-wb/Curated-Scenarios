using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace CS.Homestead
{
	public class ScenPart_ConfigureFamily : ScenPart_ConfigPage_ConfigureStartingPawns_KindDefs
	{
		public PawnKindDef childKind;

		protected override void GenerateStartingPawns()
		{
			int tries = 0;
			do
			{
				StartingPawnUtility.ClearAllStartingPawns();
				int index = 0;
				foreach (PawnKindCount kindCount in kindCounts)
				{
					for (int i = 0; i < kindCount.count; i++)
					{
						PawnGenerationRequest request = StartingPawnUtility.GetGenerationRequest(index);
						request.KindDef = kindCount.kindDef;
						request.CanGeneratePawnRelations = false;
						if (kindCount.kindDef == childKind) request.AllowedDevelopmentalStages = DevelopmentalStage.Child;
						else request.AllowGay = false;
						request.ForcedXenotype = kindCount.kindDef.xenotypeSet == null ? XenotypeDefOf.Baseliner : null;
						StartingPawnUtility.SetGenerationRequest(index, request);
						StartingPawnUtility.AddNewPawn(index);
						index++;
					}
				}
				tries++;
			}
			while (tries <= 20 && !StartingPawnUtility.WorkTypeRequirementsSatisfied());
		}

		public override void Notify_PawnGenerated(Pawn pawn, PawnGenerationContext context, bool redressed)
		{
			if (context != PawnGenerationContext.PlayerStarter || Find.GameInitData == null || !IsFamily(pawn)) return;
			List<Pawn> others = Find.GameInitData.startingAndOptionalPawns.Where(p => p != null && p != pawn && IsFamily(p)).ToList();
			if (others.Count > 0) TakeName(pawn, others[0]);

			List<Pawn> family = others.Append(pawn).ToList();
			Pawn mother = family.FirstOrDefault(p => p.kindDef != childKind && p.gender == Gender.Female);
			Pawn father = family.FirstOrDefault(p => p.kindDef != childKind && p.gender == Gender.Male);
			if (mother != null && father != null && !mother.relations.DirectRelationExists(PawnRelationDefOf.Spouse, father))
				mother.relations.AddDirectRelation(PawnRelationDefOf.Spouse, father);
			foreach (Pawn child in family.Where(p => p.kindDef == childKind))
			{
				if (mother != null) child.SetMother(mother);
				if (father != null) child.SetFather(father);
				if (mother == null || father == null) continue;
				Inherit(child, mother, father, EndogeneCategory.Melanin);
				Inherit(child, mother, father, EndogeneCategory.HairColor);
			}
		}

		private bool IsFamily(Pawn pawn) => kindCounts.Any(k => k.kindDef == pawn.kindDef);

		private void TakeName(Pawn pawn, Pawn relative)
		{
			if (!(pawn.Name is NameTriple name) || !(relative.Name is NameTriple family)) return;
			pawn.Name = new NameTriple(name.First, name.Nick == name.Last ? name.First : name.Nick, family.Last);
			if (pawn.kindDef == childKind || pawn.gender == Gender.Male) pawn.story.birthLastName = family.Last;
		}

		private static void Inherit(Pawn child, Pawn mother, Pawn father, EndogeneCategory category)
		{
			GeneDef own = child.genes?.GetFirstEndogeneByCategory(category);
			GeneDef fromMother = mother.genes?.GetFirstEndogeneByCategory(category);
			GeneDef fromFather = father.genes?.GetFirstEndogeneByCategory(category);
			if (fromMother == null || fromFather == null || own == fromMother || own == fromFather) return;
			foreach (Gene gene in child.genes.Endogenes.Where(g => g.def.endogeneCategory == category).ToList()) child.genes.RemoveGene(gene);
			child.genes.AddGene(Rand.Bool ? fromMother : fromFather, false);
			PortraitsCache.SetDirty(child);
		}

		protected override ScenPart CopyForEditingInner()
		{
			ScenPart_ConfigureFamily copy = new ScenPart_ConfigureFamily
			{
				def = def,
				visible = visible,
				summarized = summarized,
				pawnChoiceCount = pawnChoiceCount,
				childKind = childKind
			};
			foreach (PawnKindCount k in kindCounts)
				copy.kindCounts.Add(new PawnKindCount { kindDef = k.kindDef, count = k.count, requiredAtStart = k.requiredAtStart });
			return copy;
		}

		public override void ExposeData()
		{
			base.ExposeData();
			Scribe_Defs.Look(ref childKind, "childKind");
		}

		public override bool HasNullDefs() => base.HasNullDefs() || childKind == null;
	}

	public class ScenPart_StartingLivestock : ScenPart
	{
		public PawnKindDef animalKind;
		public int females;
		public int males;

		public override IEnumerable<Thing> PlayerStartingThings()
		{
			for (int i = 0; i < females + males; i++)
			{
				Gender gender = i < females ? Gender.Female : Gender.Male;
				float adultAge = animalKind.RaceProps.lifeStageAges.Last().minAge;
				float age = Rand.Range(adultAge, animalKind.RaceProps.lifeExpectancy / 2f);
				Pawn animal = PawnGenerator.GeneratePawn(new PawnGenerationRequest(animalKind, Faction.OfPlayer, fixedBiologicalAge: age, fixedChronologicalAge: age, fixedGender: gender));
				if (animal.Name == null || animal.Name.Numerical) animal.Name = PawnBioAndNameGenerator.GeneratePawnName(animal);
				yield return animal;
			}
		}

		public override string Summary(Scenario scen) => ScenSummaryList.SummaryWithList(scen, "PlayerStartsWith", ScenPart_StartingThing_Defined.PlayerStartWithIntro);

		public override IEnumerable<string> GetSummaryListEntries(string tag)
		{
			if (tag == "PlayerStartsWith") yield return animalKind.LabelCap + " x" + (females + males);
		}

		public override bool HasNullDefs() => base.HasNullDefs() || animalKind == null;

		public override void ExposeData()
		{
			base.ExposeData();
			Scribe_Defs.Look(ref animalKind, "animalKind");
			Scribe_Values.Look(ref females, "females");
			Scribe_Values.Look(ref males, "males");
		}

		public override int GetHashCode() => base.GetHashCode() ^ (animalKind?.GetHashCode() ?? 0) ^ females ^ (males << 8);
	}
}

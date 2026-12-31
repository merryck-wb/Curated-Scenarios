using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace CS.MoonlitExile
{
	public class WerewolfHuntExtension : DefModExtension
	{
		public FactionDef hunters;
		public List<GeneDef> huntedGenes = new List<GeneDef>();
		[MustTranslate] public string letterTextLone;
		[MustTranslate] public string letterTextKeep;

		public static WerewolfHuntExtension Of(IncidentDef incident) => incident.GetModExtension<WerewolfHuntExtension>();

		public static Settlement KeepOf(Faction faction) => Find.WorldObjects.Settlements.FirstOrDefault(s => s.Faction == faction);

		public Faction ActiveHunters
		{
			get
			{
				var faction = Find.FactionManager.FirstFactionOfDef(hunters);
				return faction == null || faction.defeated || KeepOf(faction) == null ? null : faction;
			}
		}

		public bool HasHunted(Map map) => map.mapPawns.FreeColonistsSpawned.Any(p => p.genes != null && huntedGenes.Any(p.genes.HasActiveGene));
	}

	public class IncidentWorker_WerewolfHunt : IncidentWorker_RaidEnemy
	{
		private WerewolfHuntExtension Extension => WerewolfHuntExtension.Of(def);

		protected override bool CanFireNowSub(IncidentParms parms)
		{
			var hunters = Extension.ActiveHunters;
			return hunters != null && parms.target is Map map && Extension.HasHunted(map) && FactionCanBeGroupSource(hunters, parms);
		}

		protected override bool TryResolveRaidFaction(IncidentParms parms)
		{
			parms.faction = Extension.ActiveHunters;
			return parms.faction != null;
		}

		public override void ResolveRaidAgeRestriction(IncidentParms parms)
		{
		}

		protected override string GetLetterLabel(IncidentParms parms) => def.letterLabel;

		protected override string GetLetterText(IncidentParms parms, List<Pawn> pawns)
		{
			var text = (pawns.Count == 1 ? Extension.letterTextLone : def.letterText) + " " + parms.raidStrategy.arrivalTextEnemy;
			return text + "\n\n" + Extension.letterTextKeep.Formatted(WerewolfHuntExtension.KeepOf(parms.faction).Label);
		}
	}
}

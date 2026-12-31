using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace CS.RuinHaunters
{
	[StaticConstructorOnStartup]
	public static class MapIcon
	{
		private static readonly Texture2D Icon = ContentFinder<Texture2D>.Get("CS_RuinHaunters_Map");

		private static Scenario checkedScenario;
		private static bool active;

		static MapIcon()
		{
			new Harmony("Mocho.CuratedScenarios.RuinHaunters").Patch(AccessTools.PropertyGetter(typeof(FactionDef), nameof(FactionDef.FactionIcon)),
				postfix: new HarmonyMethod(typeof(MapIcon), nameof(UseOwnIcon)));
		}

		private static void UseOwnIcon(FactionDef __instance, ref Texture2D __result)
		{
			if (__instance.isPlayer && IsActive() && __instance == Faction.OfPlayerSilentFail?.def) __result = Icon;
		}

		private static bool IsActive()
		{
			var scenario = Current.Game?.Scenario;
			if (scenario == checkedScenario) return active;
			checkedScenario = scenario;
			active = scenario != null && scenario.AllParts.Any(p => p is ScenPart_StartingRuin);
			return active;
		}
	}
}

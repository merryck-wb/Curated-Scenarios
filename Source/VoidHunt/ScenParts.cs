using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using Verse;
using Verse.Sound;

namespace CS.VoidHunt
{
	public class ScenPart_StartingMap : ScenPart
	{
		public MapGeneratorDef mapGenerator;

		public override void ExposeData()
		{
			base.ExposeData();
			Scribe_Defs.Look(ref mapGenerator, "mapGenerator");
		}

		public override void PreMapGenerate()
		{
			Find.GameInitData.mapGeneratorDef = mapGenerator;
		}
	}

	public class ScenPart_SkipFlash : ScenPart
	{
		public FleckDef fleck;
		public SoundDef sound;
		public IntRange delayTicks;
		public IntRange intervalTicks;
		private bool done;
		private int nextTick;
		private List<Pawn> arriving = new List<Pawn>();

		public override void ExposeData()
		{
			base.ExposeData();
			Scribe_Defs.Look(ref fleck, "fleck");
			Scribe_Defs.Look(ref sound, "sound");
			Scribe_Values.Look(ref delayTicks, "delayTicks");
			Scribe_Values.Look(ref intervalTicks, "intervalTicks");
			Scribe_Values.Look(ref done, "done");
			Scribe_Values.Look(ref nextTick, "nextTick");
			Scribe_Collections.Look(ref arriving, "arriving", LookMode.Deep);
			if (arriving == null) arriving = new List<Pawn>();
		}

		public override void PostGameStart()
		{
			done = false;
			nextTick = Find.TickManager.TicksGame + delayTicks.RandomInRange;
			arriving.Clear();
			LongEventHandler.ExecuteWhenFinished(HideColonists);
		}

		private static void CountBelievers(List<Pawn> pawns)
		{
			foreach (var ideo in pawns.Select(p => p.Ideo).Distinct().ToList()) ideo?.RecacheColonistBelieverCount();
		}

		private void HideColonists()
		{
			if (done) return;
			foreach (var map in Find.Maps)
			{
				CountBelievers(map.mapPawns.FreeColonistsSpawned);
				foreach (var pawn in map.mapPawns.FreeColonistsSpawned.ToList())
				{
					arriving.Add(pawn);
					pawn.DeSpawn();
				}
			}
		}

		public override void Tick()
		{
			if (done || Find.WindowStack.WindowsForcePause) return;
			var now = Find.TickManager.TicksGame;
			if (now < nextTick) return;
			var map = Find.AnyPlayerHomeMap;
			if (map == null) return;
			if (arriving.TryRandomElement(out var pawn))
			{
				arriving.Remove(pawn);
				Arrive(pawn, map);
				nextTick = now + intervalTicks.RandomInRange;
			}
			done = arriving.Count == 0;
		}

		private void Arrive(Pawn pawn, Map map)
		{
			Current.ProgramState = ProgramState.MapInitializing;
			try
			{
				GenSpawn.Spawn(pawn, pawn.Position, map);
			}
			finally
			{
				Current.ProgramState = ProgramState.Playing;
			}
			CountBelievers(new List<Pawn> { pawn });
			FleckMaker.Static(pawn.TrueCenter(), map, fleck);
			sound.PlayOneShot(pawn);
			Find.ColonistBar.MarkColonistsDirty();
		}
	}

	public class ScenPart_Infestation : ScenPart
	{
		public float roamingPoints;
		public float attackPoints;
		public IntRange attackDelayTicks;
		public IntRange openDelayTicks;
		public IncidentDef attack;
		private int attackTick = -1;
		private int calmTick = -1;

		public override void ExposeData()
		{
			base.ExposeData();
			Scribe_Values.Look(ref roamingPoints, "roamingPoints");
			Scribe_Values.Look(ref attackPoints, "attackPoints");
			Scribe_Values.Look(ref attackDelayTicks, "attackDelayTicks");
			Scribe_Values.Look(ref openDelayTicks, "openDelayTicks");
			Scribe_Defs.Look(ref attack, "attack");
			Scribe_Values.Look(ref attackTick, "attackTick", -1);
			Scribe_Values.Look(ref calmTick, "calmTick", -1);
		}

		public override void PostMapGenerate(Map map)
		{
			if (Find.GameInitData == null || !map.IsPlayerHome) return;
			var beasts = FleshbeastUtility.GetFleshbeastsForPoints(roamingPoints * Find.Storyteller.difficulty.threatScale, map);
			foreach (var beast in beasts)
			{
				if (RCellFinder.TryFindRandomCellNearWith(map.Center,
					c => c.Standable(map) && !c.InHorDistOf(MapGenerator.PlayerStartSpot, 12f), map, out var cell, 20))
				{
					GenSpawn.Spawn(beast, cell, map);
				}
			}
		}

		public override void PostGameStart()
		{
			attackTick = Find.TickManager.TicksGame + attackDelayTicks.RandomInRange;
			calmTick = -1;
		}

		public override void Tick()
		{
			var now = Find.TickManager.TicksGame;
			if (attackTick >= 0 && now >= attackTick)
			{
				var map = Find.AnyPlayerHomeMap;
				if (map == null) return;
				attackTick = -1;
				OpenPitGate(map);
				calmTick = now + 10 * GenDate.TicksPerDay;
			}
			if (calmTick < 0 || (now < calmTick && now % 60 != 0)) return;
			var calm = now >= calmTick;
			if (calm) calmTick = -1;
			foreach (var map in Find.Maps)
			{
				foreach (var gate in map.listerThings.ThingsOfDef(ThingDefOf.PitGate).OfType<PitGate>())
				{
					gate.pointsMultiplier = calm ? 1f : Multiplier(map);
				}
			}
		}

		private float Multiplier(Map map)
		{
			return attackPoints * Find.Storyteller.difficulty.threatScale / StorytellerUtility.DefaultThreatPointsNow(map);
		}

		private void OpenPitGate(Map map)
		{
			var spot = IncidentWorker_PitGate.PitGateSpawnParms.ForThing(ThingDefOf.PitGate);
			if (!LargeBuildingCellFinder.TryFindCellNear(map.Center, map, 45, spot, out var cell)
				&& !LargeBuildingCellFinder.TryFindCell(out cell, map, spot)) return;
			var spawner = (BuildingGroundSpawner)ThingMaker.MakeThing(ThingDefOf.PitGateSpawner);
			spawner.emergeDelay = openDelayTicks;
			var gate = (PitGate)spawner.ThingToSpawn;
			gate.SetFaction(Faction.OfEntities);
			gate.pointsMultiplier = Multiplier(map);
			GenSpawn.Spawn(spawner, cell, map);
			Find.LetterStack.ReceiveLetter(attack.letterLabel, attack.letterText, attack.letterDef, spawner);
		}
	}

	public class GenStep_LostSettlement : GenStep_Settlement
	{
		protected override void ScatterAt(IntVec3 c, Map map, GenStepParams parms, int stackCount = 1)
		{
			overrideFaction = Find.FactionManager.RandomEnemyFaction()
				?? Find.FactionManager.AllFactionsVisible.Where(f => !f.IsPlayer && f.def.humanlikeFaction).RandomElementWithFallback();
			if (overrideFaction == null) return;
			var before = map.listerThings.GetThingsOfType<Building_Turret>().ToHashSet();
			base.ScatterAt(c, map, parms, stackCount);
			foreach (var turret in map.listerThings.GetThingsOfType<Building_Turret>().Where(t => !before.Contains(t)).ToList())
			{
				turret.SetFaction(null);
			}
			overrideFaction = null;
		}
	}
}

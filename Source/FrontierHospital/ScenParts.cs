using System.Linq;
using CS.Common;
using Hospital;
using RimWorld;
using Verse;

namespace CS.FrontierHospital
{
	public class ScenPart_SurgeryBed : ScenPart
	{
		public IntVec3 cell;

		public override void ExposeData()
		{
			base.ExposeData();
			Scribe_Values.Look(ref cell, "cell");
		}

		public override int GetHashCode() => base.GetHashCode() ^ cell.GetHashCode();

		public override void PostMapGenerate(Map map)
		{
			if (Find.GameInitData == null) return;
			var building = Find.Scenario.AllParts.OfType<ScenPart_StartingPrefab>().First();
			var bed = (building.PlacedRect.Min + cell).GetFirstBuilding(map)?.TryGetComp<CompHospitalBed>();
			if (bed != null) bed.Surgery = true;
		}
	}
}

using System.Reflection;
using RimWorld;
using Verse;

namespace CS.RoadsideInn
{
	public class ScenPart_FreeProps : ScenPart
	{
		private static readonly FieldInfo CostMultiplier = GenTypes.GetTypeInAnyAssembly("VFEProps.VFEProps_Settings")?.GetField("costMultiplier");
		private static float? usual;

		public override void GenerateIntoMap(Map map)
		{
			if (Find.GameInitData == null || CostMultiplier == null || usual != null) return;
			usual = (float)CostMultiplier.GetValue(null);
			CostMultiplier.SetValue(null, 0f);
		}

		public override void PostGameStart()
		{
			if (usual == null) return;
			CostMultiplier.SetValue(null, usual.Value);
			usual = null;
		}
	}
}

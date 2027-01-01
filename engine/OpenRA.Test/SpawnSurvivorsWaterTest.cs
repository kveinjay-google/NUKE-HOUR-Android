using System.Linq;
using System.Reflection;
using NUnit.Framework;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	public partial class Ra2CrateRewardTest
	{
		[TestCase(10, true, false)]
		[TestCase(4, false, false)]
		[TestCase(10, false, true)]
		public void SurvivorsDrownAfterThreeSecondsOnlyWhenStrandedInWater(int x, bool drowns, bool reachesLand)
		{
			var source = Create("collector", new CPos(x, 5));
			var info = new SpawnSurvivorsInfo();
			typeof(SpawnSurvivorsInfo).GetField("Actors").SetValue(info, new[] { "collector" });
			var trait = new SpawnSurvivors(info);
			typeof(SpawnSurvivors).GetMethod("Spawn", BindingFlags.Instance | BindingFlags.NonPublic)
				.Invoke(trait, new object[] { source });
			Tick(1);
			var survivor = world.Actors.Single(a => a.Info.Name == "collector" && a != source);
			// Cancel the nudge, as a player movement order would. The drowning timer must remain active.
			survivor.CancelActivity();
			if (reachesLand)
				survivor.Trait<OpenRA.Mods.Common.Traits.Mobile>().SetPosition(survivor, new CPos(4, 6));
			Tick(74);
			Assert.That(survivor.IsDead, Is.False, "Survivor must live until the full three-second delay.");
			Tick(1);
			Assert.That(survivor.IsDead, Is.EqualTo(drowns));
		}
	}
}

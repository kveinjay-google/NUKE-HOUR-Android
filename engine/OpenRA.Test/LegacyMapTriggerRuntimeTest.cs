using System.Linq;
using System.Reflection;
using NUnit.Framework;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Mods.Common.Traits;

namespace OpenRA.Test
{
	[TestFixture, NonParallelizable]
	public class LegacyMapTriggerRuntimeTest
	{
		[Test]
		public void TimedNeutralBuildingExecutesAndRepeatCannotOverlapOccupiedFootprint()
		{
			// Reuse the existing asset-free, real-World harness to exercise placement
			// and frame-end execution without starting a renderer or worker pool.
			var fixture = new Ra2CrateRewardTest();
			fixture.SetUp();
			try
			{
				var world = (World)typeof(Ra2CrateRewardTest).GetField("world", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(fixture);
				world.Map.Rules.Actors["base"].TraitInfo<BuildingInfo>().TerrainTypes.Add("Clear");
				Assert.That(world.CanPlaceBuilding(new CPos(5, 5), world.Map.Rules.Actors["base"], world.Map.Rules.Actors["base"].TraitInfo<BuildingInfo>(), null), Is.True);
				var info = new LegacyMapTimedBuildingInfo();
				FieldLoader.Load(info, new MiniYaml(null, new[] { new MiniYamlNode("Actor", "base"), new MiniYamlNode("Location", "5,5"), new MiniYamlNode("DelayTicks", "3"), new MiniYamlNode("Repeat", "true") }));
				var timer = new LegacyMapTimedBuilding(info);
				for (var i = 0; i < 2; i++) { timer.Tick(world.WorldActor); world.Tick(); }
				Assert.That(world.Actors.Count(a => a.Info.Name == "base"), Is.EqualTo(0));
				timer.Tick(world.WorldActor); world.Tick();
				var building = world.Actors.Single(a => a.Info.Name == "base");
				Assert.That(building.Owner.InternalName, Is.EqualTo("Neutral"));
				Assert.That(building.Location, Is.EqualTo(new CPos(5, 5)));
				for (var i = 0; i < 9; i++) { timer.Tick(world.WorldActor); world.Tick(); }
				Assert.That(world.Actors.Count(a => a.Info.Name == "base"), Is.EqualTo(1));
				building.Dispose(); world.Tick();
				Assert.That(world.Actors.Count(a => a.Info.Name == "base"), Is.EqualTo(0));
				for (var i = 0; i < 3; i++) { timer.Tick(world.WorldActor); world.Tick(); }
				var replacement = world.Actors.Single(a => a.Info.Name == "base");
				Assert.That(replacement.ActorID, Is.Not.EqualTo(building.ActorID));
				Assert.That(replacement.Owner.InternalName, Is.EqualTo("Neutral"));
			}
			finally { fixture.TearDown(); }
		}
	}
}

using NUnit.Framework;
using OpenRA.Mods.Common.Traits;

namespace OpenRA.Test
{
	public partial class Ra2CrateRewardTest
	{
		[TestCase(false)]
		[TestCase(true)]
		public void LandBuildingCannotStraddleACliffOrShoreHeightStep(bool passableEdge)
		{
			var info = new BuildingInfo();
			FieldLoader.Load(info, new MiniYaml(null, new[]
			{
				new MiniYamlNode("Dimensions", "2,2"),
				new MiniYamlNode("Footprint", passableEdge ? "x= x=" : "xx xx"),
				new MiniYamlNode("TerrainTypes", "Clear"),
			}));
			var actor = new ActorInfo("foundation-test", info);
			var cell = new CPos(6, 6);
			Assert.That(world.CanPlaceBuilding(cell, actor, info, null), Is.True);
			world.Map.Height[cell + new CVec(1, 1)] = 4;
			Assert.That(world.CanPlaceBuilding(cell, actor, info, null), Is.False,
				"Every occupied or passable foundation cell must be on the same level.");
		}

		[Test]
		public void LandFoundationStillRejectsWaterAndAllowsFlatHigherGround()
		{
			var info = new BuildingInfo();
			FieldLoader.Load(info, new MiniYaml(null, new[]
			{
				new MiniYamlNode("Dimensions", "2,2"),
				new MiniYamlNode("Footprint", "xx xx"),
				new MiniYamlNode("TerrainTypes", "Clear"),
			}));
			var actor = new ActorInfo("foundation-test", info);
			var cell = new CPos(6, 6);
			foreach (var t in info.Tiles(cell)) world.Map.Height[t] = 4;
			Assert.That(world.CanPlaceBuilding(cell, actor, info, null), Is.True);
			world.Map.Tiles[cell + new CVec(1, 1)] = new TerrainTile(1, 0);
			Assert.That(world.CanPlaceBuilding(cell, actor, info, null), Is.False);
		}
	}
}

using NUnit.Framework;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Test
{
	public partial class Ra2CrateRewardTest
	{
		[Test, Property("economy", "true")]
		public void OilPaysDoubleAndCapturedOilPaysNewOwner()
		{
			var oil = Create("oil", mine);
			Tick(1);
			Assert.That(Wallet.Cash, Is.EqualTo(40));
			oil.ChangeOwner(world.WorldActor.Owner);
			Tick(102);
			Assert.That(Wallet.Cash, Is.EqualTo(40));
		}

		[Test, Property("economy", "true"), Property("oil-income", "300")]
		public void OilHostSelectionChangesActualPayout()
		{
			Create("oil", mine); Tick(1);
			Assert.That(Wallet.Cash, Is.EqualTo(60));
		}

		[Test, Property("economy", "true")]
		public void ExhaustedGemDepositRegrowsWithoutChangingOreOrTerrain()
		{
			var layer = world.WorldActor.Trait<IResourceLayer>();
			var a = new CPos(2, 2);
			var b = new CPos(2, 3);
			layer.ClearResources(a); layer.ClearResources(b);
			var additions = 0;
			layer.CellChanged += (cell, type) => { if (type == "Gems") additions++; };
			Tick(2300);
			Assert.That(layer.GetResource(a).Density + layer.GetResource(b).Density, Is.EqualTo(132));
			Assert.That(additions, Is.EqualTo(130));
			Assert.That(layer.GetResource(a).Type, Is.EqualTo("Gems"));
			Assert.That(layer.GetResource(b).Type, Is.EqualTo("Gems"));
			Assert.That(layer.GetResource(new CPos(3, 2)).Type, Is.Null);
		}

		[Test, Property("economy", "true"), Property("gems-regrowth", "200")]
		public void GemHostSelectionControlsActualRegeneration()
		{
			var layer = world.WorldActor.Trait<IResourceLayer>();
			var a = new CPos(2, 2); var b = new CPos(2, 3);
			layer.ClearResources(a); layer.ClearResources(b);
			var additions = 0;
			layer.CellChanged += (cell, type) => { if (type == "Gems") additions++; };
			Tick(2300);
			Assert.That(layer.GetResource(a).Density + layer.GetResource(b).Density, Is.EqualTo(202));
			Assert.That(additions, Is.EqualTo(200));
		}

		[Test, Property("economy", "true")]
		public void OreDrillUsesThirtyPercentBonus()
		{
			var layer = world.WorldActor.Trait<IResourceLayer>();
			var additions = 0;
			layer.CellChanged += (cell, type) => { if (type == "Ore") additions++; };
			Create("drill", mine); Tick(2301);
			Assert.That(additions, Is.EqualTo(131));
		}
	}
}

using System.Linq;
using NUnit.Framework;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Traits;

namespace OpenRA.Test
{
	public partial class Ra2CrateRewardTest
	{
		Ra2CratePurchase Shop => owner.PlayerActor.Trait<Ra2CratePurchase>();
		PlayerResources Wallet => owner.PlayerActor.Trait<PlayerResources>();
		Actor[] Boxes => world.Actors.Where(a => a.Info.Name == "crate" && a.IsInWorld && !a.Disposed).ToArray();

		[Test]
		public void SidebarActionUsesSamePurchaseOrderAndDefenseCategory()
		{
			IProductionPaletteAction action = Shop;
			Assert.That(action.QueueType, Is.EqualTo("Support"));
			Assert.That(action.Cost, Is.EqualTo(500));
			Assert.That(action.OrderString, Is.EqualTo(Ra2CratePurchase.OrderId));
			Assert.That(action.PaletteActor, Is.EqualTo("equipment-crate-purchase"));
			Create("base", mine); Wallet.GiveCash(1000);
			Assert.That(action.IsVisible(owner.PlayerActor), Is.True);
			((IResolveOrder)Shop).ResolveOrder(owner.PlayerActor, new Order(action.OrderString, owner.PlayerActor, false));
			Tick(1);
			Assert.That(Wallet.Cash, Is.EqualTo(500));
			Assert.That(Boxes.Length, Is.EqualTo(1));
		}

		[Test, Property("crate-purchase", "False")]
		public void DisabledPurchaseRejectsSidebarAndShortcutOrdersWithoutCharging()
		{
			Create("base", mine); Wallet.GiveCash(1000);
			Assert.That(Shop.IsVisible(owner.PlayerActor), Is.False);
			Assert.That(Shop.TryPurchase(owner.PlayerActor), Is.EqualTo(CratePurchaseResult.Unavailable));
			((IResolveOrder)Shop).ResolveOrder(owner.PlayerActor, new Order(Ra2CratePurchase.OrderId, owner.PlayerActor, false));
			Tick(1);
			Assert.That(Wallet.Cash, Is.EqualTo(1000));
			Assert.That(Boxes, Is.Empty);
			Assert.That(world.WorldActor.Trait<Ra2CrateRules>().ModifySpawnInterval(3000), Is.EqualTo(3000));
		}

		[Test]
		public void CratePurchaseCostsExactly500AndCreatesCollectibleNeutralBox()
		{
			Create("base", mine); Wallet.GiveCash(1000);
			Assert.That(Shop.TryPurchase(owner.PlayerActor), Is.EqualTo(CratePurchaseResult.Success));
			Assert.That(Wallet.Cash, Is.EqualTo(500));
			Assert.That(Boxes.Length, Is.EqualTo(1));
			Assert.That(Boxes[0].Owner, Is.EqualTo(world.WorldActor.Owner));
			Assert.That(Boxes[0].Location, Is.Not.EqualTo(mine));
			var collector = Create("collector", new CPos(6, 4));
			Assert.DoesNotThrow(() => Collect(Boxes[0], collector)); Tick(1);
			Assert.That(Boxes, Is.Empty);
		}

		[Test]
		public void PurchasedCratesAlwaysAppearBeyondTheFrontFoundationEdge()
		{
			var building = Create("base", mine); Wallet.GiveCash(4000);
			var front = building.Trait<Building>().OccupiedCells().Max(c => world.Map.CenterOfCell(c.Item1).Y);
			for (var i = 0; i < 8; i++)
				Assert.That(Shop.TryPurchase(owner.PlayerActor), Is.EqualTo(CratePurchaseResult.Success));
			Assert.That(Boxes.All(box => world.Map.CenterOfCell(box.Location).Y > front), Is.True,
				"Every batch crate must be in front of the base, never hidden behind it.");
		}

		[Test]
		public void FrontOfBaseAtMapEdgeDoesNotFallBackBehindOrCharge()
		{
			Create("base", new CPos(5, 10)); Wallet.GiveCash(1000);
			Assert.That(Shop.TryPurchase(owner.PlayerActor), Is.EqualTo(CratePurchaseResult.NoSpace));
			Assert.That(Wallet.Cash, Is.EqualTo(1000)); Assert.That(Boxes, Is.Empty);
		}

		[Test]
		public void CratePurchaseNoBaseOrNoMoneyDoesNotDebit()
		{
			Wallet.GiveCash(1000);
			Assert.That(Shop.TryPurchase(owner.PlayerActor), Is.EqualTo(CratePurchaseResult.NoBase));
			Assert.That(Wallet.Cash, Is.EqualTo(1000));
			Create("base", mine); Wallet.TakeCash(501);
			Assert.That(Shop.TryPurchase(owner.PlayerActor), Is.EqualTo(CratePurchaseResult.InsufficientFunds));
			Assert.That(Wallet.Cash, Is.EqualTo(499)); Assert.That(Boxes, Is.Empty);
		}

		[Test]
		public void CratePurchaseBlockedBaseDoesNotDebitOrSpawnAcrossWalls()
		{
			Create("base", mine); Wallet.GiveCash(1000);
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			foreach (var offset in new[] { new CVec(0, -1), new CVec(1, 0), new CVec(0, 1), new CVec(-1, 0) })
				Create("base", mine + offset, enemy);
			Assert.That(Shop.TryPurchase(owner.PlayerActor), Is.EqualTo(CratePurchaseResult.NoSpace));
			Assert.That(Wallet.Cash, Is.EqualTo(1000)); Assert.That(Boxes, Is.Empty);
		}

		[TestCase(1, 3000, 1, 2500)]
		[TestCase(5, 3000, 5, 500)]
		[TestCase(5, 1200, 2, 200)]
		[TestCase(5, 400, 0, 400)]
		public void BatchPurchaseUsesMultiplierAndOnlyChargesSuccessfulCrates(int multiplier, int cash, int boxes, int remaining)
		{
			Create("base", mine); Wallet.GiveCash(cash);
			for (var i = 0; i < OpenRA.Mods.Common.ProductionBatchPolicy.ResolveActionCount(multiplier); i++)
				((IResolveOrder)Shop).ResolveOrder(owner.PlayerActor, new Order(Ra2CratePurchase.OrderId, owner.PlayerActor, false));
			Tick(1);
			Assert.That(Wallet.Cash, Is.EqualTo(remaining));
			Assert.That(Boxes.Length, Is.EqualTo(boxes));
			Assert.That(Boxes.Select(a => a.Location).Distinct().Count(), Is.EqualTo(boxes));
		}

		[TestCase(-1, 1)]
		[TestCase(0, 1)]
		[TestCase(1, 1)]
		[TestCase(5, 5)]
		[TestCase(int.MaxValue, 5)]
		public void InstantPurchaseBatchCountIsBounded(int multiplier, int expected)
		{
			Assert.That(OpenRA.Mods.Common.ProductionBatchPolicy.ResolveActionCount(multiplier), Is.EqualTo(expected));
		}

		[Test]
		public void CratePurchaseQueuedClicksRecheckMoneyAndOccupancy()
		{
			Create("base", mine); Wallet.GiveCash(4000);
			var resolver = (IResolveOrder)Shop;
			for (var i = 0; i < 10; i++)
				resolver.ResolveOrder(owner.PlayerActor, new Order(Ra2CratePurchase.OrderId, owner.PlayerActor, false));
			Assert.That(Wallet.Cash, Is.EqualTo(4000), "UI/order receipt must not mutate simulation before frame end.");
			Tick(1);
			Assert.That(Wallet.Cash, Is.Zero); Assert.That(Boxes.Length, Is.EqualTo(8));
			Assert.That(Boxes.Select(a => a.Location).Distinct().Count(), Is.EqualTo(8));
		}

		[Test, Property("crates", "False")]
		public void CratePurchaseDisabledMatchDoesNotDebit()
		{
			Create("base", mine); Wallet.GiveCash(1000);
			Assert.That(Shop.TryPurchase(owner.PlayerActor), Is.EqualTo(CratePurchaseResult.Unavailable));
			Assert.That(Wallet.Cash, Is.EqualTo(1000)); Assert.That(Boxes, Is.Empty);
		}

		[Test, Property("crate-rate", "off")]
		public void CratePurchaseStillWorksWhenOnlyAutomaticSpawningIsOff()
		{
			Create("base", mine); Wallet.GiveCash(500);
			Assert.That(world.WorldActor.Trait<Ra2CrateRules>().ModifySpawnInterval(3000), Is.Zero);
			Assert.That(Shop.TryPurchase(owner.PlayerActor), Is.EqualTo(CratePurchaseResult.Success));
		}

		[Test, Property("crate-reward-cash", "False"), Property("crate-reward-unit", "False")]
		public void CrateRewardFilterReachesActualPickupActions()
		{
			var collector = Create("collector", mine); var box = Create("crate", new CPos(6, 4));
			Assert.That(Action(box, "GiveCashCrateAction").GetSelectionSharesOuter(collector), Is.Zero);
			Assert.That(Action(box, "Ra2UnitCrateAction").GetSelectionSharesOuter(collector), Is.Zero);
			Assert.That(Action(box, "LevelUpCrateAction").GetSelectionSharesOuter(collector), Is.GreaterThan(0));
		}

		[Test, Property("crate-reward-cash", "False"), Property("crate-reward-unit", "False"),
		 Property("crate-reward-veteran", "False"), Property("crate-reward-firepower", "False"),
		 Property("crate-reward-armor", "False"), Property("crate-reward-speed", "False"),
		 Property("crate-reward-heal", "False"), Property("crate-reward-reveal", "False"),
		 Property("crate-reward-superweapon", "False")]
		public void EmptyRewardPoolDisablesPurchaseAndSafelyCollectsOldCrate()
		{
			Create("base", mine); Wallet.GiveCash(500);
			Assert.That(Shop.TryPurchase(owner.PlayerActor), Is.EqualTo(CratePurchaseResult.Unavailable));
			Assert.That(world.WorldActor.Trait<Ra2CrateRules>().ModifySpawnInterval(3000), Is.Zero);
			var box = Create("crate", new CPos(6, 4));
			var collector = Create("collector", mine);
			Assert.DoesNotThrow(() => Collect(box, collector)); Tick(1);
			Assert.That(Boxes, Is.Empty); Assert.That(Wallet.Cash, Is.EqualTo(500));
		}

		[TestCase("slow", 16), TestCase("normal", 8), TestCase("fast", 4), TestCase("very-fast", 2), TestCase("off", 0)]
		public void ActualSpawnerAppliesRateToInitialAndRecurringDelay(string rate, int interval)
		{
			// This fixture's world rules snapshot the test case's option before construction.
			var info = new CrateSpawnerInfo();
			FieldLoader.LoadField(info, "SpawnInterval", "8");
			FieldLoader.LoadField(info, "InitialSpawnDelay", "8");
			FieldLoader.LoadField(info, "Minimum", "0");
			FieldLoader.LoadField(info, "WaterChance", "0");
			var spawner = new CrateSpawner(world.WorldActor, info);
			((INotifyCreated)spawner).Created(world.WorldActor);
			for (var i = 1; i <= 32; i++)
			{
				((ITick)spawner).Tick(world.WorldActor); Tick(1);
				Assert.That(Boxes.Length, Is.EqualTo(interval == 0 ? 0 : i / interval), "tick " + i);
			}
		}

		[Test]
		public void CratePurchaseIgnoresForgedSubjectAndImmediateOrders()
		{
			Create("base", mine); Wallet.GiveCash(1000);
			((IResolveOrder)Shop).ResolveOrder(owner.PlayerActor, new Order(Ra2CratePurchase.OrderId, world.WorldActor, false));
			((IResolveOrder)Shop).ResolveOrder(owner.PlayerActor, new Order(Ra2CratePurchase.OrderId, owner.PlayerActor, false) { IsImmediate = true });
			Tick(1); Assert.That(Wallet.Cash, Is.EqualTo(1000)); Assert.That(Boxes, Is.Empty);
		}
	}
}

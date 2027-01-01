using System.Linq;
using NUnit.Framework;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Traits;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	public partial class GuardianGiRuntimeTest
	{
		[TestCase(false)]
		[TestCase(true)]
		public void BattleFortressInitialCargoAndPromotionKeepHullWeaponOff(bool runtimeCargo)
		{
			var info = world.Map.Rules.Actors["bfrt"].TraitInfo<CargoInfo>();
			var init = new TypeDictionary { new OwnerInit(owner), new LocationInit(new CPos(9, 6)) };
			if (runtimeCargo)
			{
				var passengers = Enumerable.Range(0, 5).Select(i => Create("ggi", new CPos(8, 6))).ToArray();
				Tick(1);
				foreach (var passenger in passengers) world.Remove(passenger);
				init.Add(new RuntimeCargoInit(info, passengers));
			}
			else init.Add(new CargoInit(info, Enumerable.Repeat("ggi", 5).ToArray()));
			var carrier = world.CreateActor("bfrt", init);
			Tick(1);
			var own = carrier.TraitsImplementing<Armament>().ToArray();
			var cargo = carrier.Trait<Cargo>();
			carrier.GrantCondition("rank-elite");
			for (var remaining = 5; remaining > 0; remaining--)
			{
				Assert.That(cargo.PassengerCount, Is.EqualTo(remaining));
				Assert.That(own.All(a => a.IsTraitDisabled), Is.True, "Initial cargo must stay armed by passengers until the last unload.");
				var passenger = cargo.Unload(carrier);
				world.Add(passenger);
			}
			Assert.That(own.Single(a => !a.IsTraitDisabled).Info.Weapon, Is.EqualTo("20mmrapidE"));
		}

		[TestCase(false)]
		[TestCase(true)]
		public void BattleFortressOwnWeaponStaysDisabledUntilLastPassengerLeaves(bool elite)
		{
			var carrier = Create("bfrt", new CPos(9, 6));
			var first = Create("ggi", new CPos(8, 6));
			var second = Create("ggi", new CPos(8, 7));
			var enemy = Create("victim", new CPos(9, 4), world.Players.First(p => p.InternalName == "Enemy"));
			Tick(1);
			if (elite) carrier.GrantCondition("rank-elite");
			var own = carrier.TraitsImplementing<Armament>().ToArray();
			var frontal = carrier.Trait<AttackFrontal>();
			var cargo = carrier.Trait<Cargo>();
			Assert.That(own.Count(a => !a.IsTraitDisabled), Is.EqualTo(1));
			Assert.That(frontal.IsTraitDisabled, Is.False);
			// Keep an existing attack order across loading and repeated unload/reload cycles.
			frontal.AttackTarget(Target.FromActor(enemy), AttackSource.Default, false, false, false);
			for (var cycle = 0; cycle < 3; cycle++)
			{
				world.Remove(first);
				Assert.That(cargo.Load(carrier, first), Is.True);
				Assert.That(own.All(a => a.IsTraitDisabled), Is.True, "Boarding must disable both normal and elite hull weapons immediately.");
				Assert.That(frontal.IsTraitDisabled, Is.True);
				world.Remove(second);
				Assert.That(cargo.Load(carrier, second), Is.True);
				Tick(12);
				foreach (var arm in own)
					Assert.That(arm.CheckFire(carrier, carrier.Trait<IFacing>(), Target.FromActor(enemy)), Is.False);
				Assert.That(carrier.Trait<AttackOpenTopped>().Armaments.Any(a => !a.IsTraitDisabled), Is.True);
				cargo.Unload(carrier, first);
				world.Add(first);
				Assert.That(own.All(a => a.IsTraitDisabled), Is.True, "One passenger remains.");
				cargo.Unload(carrier, second);
				world.Add(second);
				Assert.That(own.Count(a => !a.IsTraitDisabled), Is.EqualTo(1));
				Assert.That(frontal.IsTraitDisabled, Is.False);
			}
		}
	}
}

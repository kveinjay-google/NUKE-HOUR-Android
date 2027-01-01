using System.Linq;
using NUnit.Framework;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Traits;

namespace OpenRA.Test
{
	public partial class GuardianGiRuntimeTest
	{
		[TestCase(null, false)]
		[TestCase("e2", false)]
		[TestCase("ggi", false)]
		[TestCase("ggi", true)]
		public void BattleFortressAutomaticallyAttacksNearbyEnemy(string passengerType, bool elite)
		{
			var fortress = Create("bfrt", new CPos(9, 6));
			fortress.GrantCondition("undeployed");
			fortress.Trait<AutoTarget>().SetStance(fortress, fortress.Info.TraitInfo<AutoTargetInfo>().InitialStance);
			if (elite) fortress.GrantCondition("rank-elite");
			if (passengerType != null)
			{
				var passenger = Create(passengerType, new CPos(8, 6));
				if (elite) passenger.GrantCondition("rank-elite");
				world.Remove(passenger);
				Assert.That(fortress.Trait<Cargo>().Load(fortress, passenger), Is.True);
			}
			var enemy = Create("victim", new CPos(10, 6), world.Players.First(p => p.InternalName == "Enemy"));
			Tick(120);
			Assert.That(enemy.Trait<Health>().HP, Is.LessThan(10000));
		}

		[TestCase(false)]
		[TestCase(true)]
		public void BattleFortressAutomaticallyUsesPassengerMissilesAgainstAircraft(bool elite)
		{
			var fortress = Create("bfrt", new CPos(9, 6));
			fortress.Trait<AutoTarget>().SetStance(fortress, fortress.Info.TraitInfo<AutoTargetInfo>().InitialStance);
			var enemy = Create("victimair", new CPos(10, 6), world.Players.First(p => p.InternalName == "Enemy"));
			Tick(40);
			Assert.That(enemy.Trait<Health>().HP, Is.EqualTo(10000), "Own machine gun cannot attack aircraft.");
			var passenger = Create("ggi", new CPos(8, 6));
			if (elite) passenger.GrantCondition("rank-elite");
			world.Remove(passenger);
			Assert.That(fortress.Trait<Cargo>().Load(fortress, passenger), Is.True);
			Tick(120);
			Assert.That(enemy.Trait<Health>().HP, Is.LessThan(10000));
		}

		[TestCase(true)]
		[TestCase(false)]
		public void BattleFortressDoesNotFireAtAlliesOrEnemiesOutsideRange(bool ally)
		{
			var fortress = Create("bfrt", new CPos(9, 6));
			fortress.Trait<AutoTarget>().SetStance(fortress, fortress.Info.TraitInfo<AutoTargetInfo>().InitialStance);
			var enemy = Create("victim", new CPos(ally ? 10 : 18, 6), ally ? owner : world.Players.First(p => p.InternalName == "Enemy"));
			Tick(120);
			Assert.That(enemy.Trait<Health>().HP, Is.EqualTo(10000));
		}

		[TestCase(false)]
		[TestCase(true)]
		public void BattleBunkerConstructionCompletesWithConditionalBodiesAndEarlyPassenger(bool earlyLoad)
		{
			var bunker = Create("bunker", new CPos(9, 6));
			var attack = bunker.Trait<AttackOpenTopped>();
			Assert.That(attack.IsTraitPaused, Is.True, "Construction must pause firing immediately.");
			if (earlyLoad)
			{
				var passenger = Create("e2", new CPos(8, 6));
				world.Remove(passenger);
				Assert.That(bunker.Trait<Cargo>().Load(bunker, passenger), Is.True);
			}
			Tick(30);
			Assert.That(attack.IsTraitPaused, Is.False, "Make animation must revoke build-incomplete.");
			var visible = bunker.TraitsImplementing<WithSpriteBody>().Where(b => !b.IsTraitDisabled).ToArray();
			Assert.That(visible.Length, Is.EqualTo(1));
			Assert.That(visible[0].Info.Name, Is.EqualTo(earlyLoad ? "garrisoned" : "body"));
			var reversed = false;
			bunker.Trait<WithMakeAnimation>().Reverse(bunker, () => reversed = true);
			Tick(30);
			Assert.That(reversed, Is.True, "Selling animation must also complete when occupied.");
		}

		[TestCase("e2", false)]
		[TestCase("e2", true)]
		[TestCase("e1", true)]
		[TestCase("init", true)]
		[TestCase("ggi", true)]
		[TestCase("shk", true)]
		[TestCase("snipe", true)]
		[TestCase("virus", true)]
		public void BattleBunkerForcedAttackFiresRepeatedlyAfterConstruction(string type, bool ground)
		{
			var bunker = Create("bunker", new CPos(9, 6));
			var passenger = Create(type, new CPos(8, 6));
			world.Remove(passenger);
			Assert.That(bunker.Trait<Cargo>().Load(bunker, passenger), Is.True);
			Tick(30);
			var target = ground ? Target.FromPos(world.Map.CenterOfCell(new CPos(10, 6)))
				: Target.FromActor(Create("victim", new CPos(10, 6)));
			Assert.That(bunker.Trait<AttackOpenTopped>().Armaments.Any(a => !a.IsTraitDisabled && a.Weapon.IsValidAgainst(target, world, passenger)),
				Is.True, "Fixture target must have the same Ground classification as production terrain.");
			bunker.Trait<AttackOpenTopped>().AttackTarget(target, AttackSource.Default, false, false, true);
			Tick(60);
			Assert.That(bunker.Trait<GiFacingObserver>().Firings.Count, Is.GreaterThan(2));
		}

		[TestCase("e2", "victim")]
		[TestCase("e2", "victimstructure")]
		[TestCase("ggi", "victim")]
		public void BattleBunkerAutomaticallyAcquiresEnemyAfterArmedPassengerArrives(string passengerType, string targetType)
		{
			var bunker = Create("bunker", new CPos(9, 6));
			var autoTarget = bunker.Trait<AutoTarget>();
			autoTarget.SetStance(bunker, bunker.Info.TraitInfo<AutoTargetInfo>().InitialStance);
			var enemy = Create(targetType, new CPos(10, 6), world.Players.First(p => p.InternalName == "Enemy"));
			Tick(40);
			var health = enemy.Trait<Health>();
			Assert.That(health.HP, Is.EqualTo(10000), "An empty bunker must not fire.");
			var passenger = Create(passengerType, new CPos(8, 6));
			world.Remove(passenger);
			Assert.That(bunker.Trait<Cargo>().Load(bunker, passenger), Is.True);
			Tick(100);
			Assert.That(health.HP, Is.LessThan(10000), "Armed bunker must acquire enemies without an attack order.");
		}

		[TestCase(true)]
		[TestCase(false)]
		public void BattleBunkerDoesNotAutomaticallyAttackAlliesOrOutOfRangeEnemies(bool ally)
		{
			var bunker = Create("bunker", new CPos(9, 6));
			var passenger = Create("e2", new CPos(8, 6));
			world.Remove(passenger);
			Assert.That(bunker.Trait<Cargo>().Load(bunker, passenger), Is.True);
			var target = Create("victim", new CPos(ally ? 10 : 18, 6),
				ally ? owner : world.Players.First(p => p.InternalName == "Enemy"));
			Tick(120);
			Assert.That(target.Trait<Health>().HP, Is.EqualTo(10000));
		}

		[Test]
		public void BattleBunkerDoesNotGiveEngineerAWeapon()
		{
			var passenger = Create("engineer", new CPos(8, 6));
			var bunker = Create("bunker", new CPos(9, 6));
			world.Remove(passenger);
			Assert.That(bunker.Trait<Cargo>().Load(bunker, passenger), Is.True);
			Assert.That(bunker.Trait<AttackOpenTopped>().Armaments, Is.Empty);
		}

		[TestCase("e2", false)]
		[TestCase("e2", true)]
		[TestCase("e1", false)]
		[TestCase("e1", true)]
		[TestCase("init", false)]
		[TestCase("init", true)]
		[TestCase("ggi", false)]
		[TestCase("ggi", true)]
		[TestCase("shk", false)]
		[TestCase("shk", true)]
		[TestCase("snipe", false)]
		[TestCase("virus", false)]
		public void BattleBunkerInfantryKeepFiringAndDetachOnUnload(string type, bool elite)
		{
			var passenger = Create(type, new CPos(8, 6));
			if (elite) passenger.GrantCondition("rank-elite");
			var bunker = Create("bunker", new CPos(9, 6));
			var enemy = Create("victim", new CPos(10, 6), world.Players.First(p => p.InternalName == "Enemy"));
			Tick(1);
			world.Remove(passenger);
			Assert.That(bunker.Trait<Cargo>().Load(bunker, passenger), Is.True);
			var attack = bunker.Trait<AttackOpenTopped>();
			Assert.That(attack.Armaments.Count(a => !a.IsTraitDisabled), Is.EqualTo(type == "shk" ? 2 : 1), "No duplicate primary/garrison weapons; Tesla trooper retains its separate charging armament.");
			var health = enemy.Trait<Health>();
			var initial = health.HP;
			Tick(60); // Real automatic target acquisition, without a manual attack order.
			Assert.That(initial - health.HP, Is.GreaterThan(2), "Passenger weapons must reload while removed from the world.");
			bunker.Trait<Cargo>().Unload(bunker, passenger);
			Assert.That(attack.Armaments, Is.Empty);
			Assert.That(passenger.TraitsImplementing<Armament>().All(a => a.AttackController == null), Is.True);
			world.Add(passenger);
		}
	}
}

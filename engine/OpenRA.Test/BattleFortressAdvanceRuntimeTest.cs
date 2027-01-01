using System.Linq;
using NUnit.Framework;
using OpenRA.Traits;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Traits;

namespace OpenRA.Test
{
	public partial class GuardianGiRuntimeTest
	{
		Actor CreateAdvancingFortress()
		{
			var fortress = Create("bfrt", new CPos(3, 6));
			fortress.GrantCondition("undeployed");
			foreach (var type in new[] { "e2", "ggi" })
			{
				var passenger = Create(type, new CPos(2, 6));
				world.Remove(passenger);
				Assert.That(fortress.Trait<Cargo>().Load(fortress, passenger), Is.True);
			}
			return fortress;
		}

		[Test]
		public void BattleFortressAdvanceBringsBothPassengerRangesIntoCombat()
		{
			var fortress = CreateAdvancingFortress();
			var enemy = Create("victimstructure", new CPos(16, 6), world.Players.First(p => p.InternalName == "Enemy"));
			Tick(1);
			fortress.Trait<AttackOpenTopped>().AttackTarget(Target.FromActor(enemy), AttackSource.Default, false, true, false);
			Tick(400);
			var shots = fortress.Trait<GiFacingObserver>().Firings;
			Assert.That(shots.Any(s => s.Weapon != "missilelauncher"), Is.True, "Long-range passenger must fire during approach.");
			Assert.That(shots.Any(s => s.Weapon == "missilelauncher"), Is.True, "Shorter-range passenger must also fire.");
			Assert.That((fortress.CenterPosition - enemy.CenterPosition).HorizontalLength, Is.LessThan(5 * 1024));
		}

		[TestCase(false)]
		[TestCase(true)]
		public void BattleFortressAdvanceCrushesTargetWhilePassengersFire(bool moves)
		{
			var fortress = CreateAdvancingFortress();
			var enemy = Create("victimcrush", new CPos(16, 6), world.Players.First(p => p.InternalName == "Enemy"));
			Tick(1);
			fortress.Trait<AttackOpenTopped>().AttackTarget(Target.FromActor(enemy), AttackSource.Default, false, true, false);
			Tick(60);
			if (moves) enemy.Trait<Mobile>().SetPosition(enemy, new CPos(16, 8));
			Tick(400);
			Assert.That(enemy.IsDead, Is.True, "10000 HP target must be crushed, not left alive at weapon range.");
			Assert.That(fortress.Trait<GiFacingObserver>().Firings.Any(s => s.Weapon == "missilelauncher"), Is.True);
			Assert.That(fortress.Trait<GiFacingObserver>().Firings.Any(s => s.Weapon != "missilelauncher"), Is.True);
		}
		[Test]
		public void BattleFortressAdvanceRespectsDisabledMovement()
		{
			var fortress = CreateAdvancingFortress();
			var enemy = Create("victimcrush", new CPos(9, 6), world.Players.First(p => p.InternalName == "Enemy"));
			Tick(1);
			fortress.Trait<AutoTarget>().SetStance(fortress, UnitStance.Defend);
			var start = fortress.CenterPosition;
			fortress.Trait<AttackOpenTopped>().AttackTarget(Target.FromActor(enemy), AttackSource.Default, false, false, false);
			Tick(200);
			Assert.That(fortress.CenterPosition, Is.EqualTo(start));
			Assert.That(enemy.IsDead, Is.False);
			Assert.That(fortress.Trait<GiFacingObserver>().Firings.Count, Is.GreaterThan(0));
		}

		[Test]
		public void BattleFortressAdvanceStopCancelsCrushing()
		{
			var fortress = CreateAdvancingFortress();
			var enemy = Create("victimcrush", new CPos(16, 6), world.Players.First(p => p.InternalName == "Enemy"));
			Tick(1);
			var attack = fortress.Trait<AttackOpenTopped>();
			attack.AttackTarget(Target.FromActor(enemy), AttackSource.Default, false, true, false);
			Tick(60);
			fortress.CancelActivity();
			attack.OnStopOrder(fortress);
			Tick(30); // Let the interruptible movement finish its current cell.
			var stopped = fortress.CenterPosition;
			Tick(200);
			Assert.That(fortress.CenterPosition, Is.EqualTo(stopped));
			Assert.That(enemy.IsDead, Is.False);
		}

		[Test]
		public void BattleFortressAdvanceUsesOnlyAirCapablePassengersAgainstAircraft()
		{
			var fortress = CreateAdvancingFortress();
			var enemy = Create("victimair", new CPos(16, 6), world.Players.First(p => p.InternalName == "Enemy"));
			Tick(1);
			fortress.Trait<AttackOpenTopped>().AttackTarget(Target.FromActor(enemy), AttackSource.Default, false, true, false);
			Tick(400);
			Assert.That(enemy.IsDead, Is.False);
			Assert.That(enemy.Trait<Health>().HP, Is.LessThan(10000));
			Assert.That(fortress.Trait<GiFacingObserver>().Firings.All(s => s.Weapon == "missilelauncher"), Is.True);
			Assert.That((fortress.CenterPosition - enemy.CenterPosition).HorizontalLength, Is.GreaterThan(1024));
		}

		[Test]
		public void BattleFortressAdvanceStopsCrushPursuitWhenTargetDies()
		{
			var fortress = CreateAdvancingFortress();
			var enemy = Create("victimcrush", new CPos(16, 6), world.Players.First(p => p.InternalName == "Enemy"));
			Tick(1);
			fortress.Trait<AttackOpenTopped>().AttackTarget(Target.FromActor(enemy), AttackSource.Default, false, true, false);
			Tick(60);
			enemy.Kill(fortress);
			Tick(30);
			var stopped = fortress.CenterPosition;
			Tick(200);
			Assert.That(fortress.CenterPosition, Is.EqualTo(stopped));
		}

	}
}

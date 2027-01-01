using System.Linq;
using NUnit.Framework;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	public class BorisAirstrikeStateTest
	{
		[Test]
		public void GuidanceUpdatesBeforeBomberCanFireRegardlessOfYamlOrder()
		{
			var bomber = new BorisAttackBomberInfo();
			var guidance = new BorisAirstrikeAircraftInfo();
			var actor = new ActorInfo("mig", bomber, guidance, new AircraftInfo());
			var order = actor.TraitsInConstructOrder().ToList();
			Assert.That(order.IndexOf(guidance), Is.LessThan(order.IndexOf(bomber)));
		}
		[TestCase(false, 2, 100)]
		[TestCase(true, 4, 50)]
		public void OneWaveThenCooldownOnlyAfterLastAircraftLeaves(bool elite, int count, int cooldown)
		{
			var state = new BorisAirstrikeState();
			Assert.That(state.TryLaunch(elite), Is.EqualTo(count));
			for (var i = 0; i < 1000; i++) state.Tick();
			Assert.That(state.TryLaunch(elite), Is.Zero);
			for (var i = 1; i < count; i++) state.AircraftLeft();
			Assert.That(state.Cooldown, Is.Zero);
			state.AircraftLeft();
			Assert.That(state.Cooldown, Is.EqualTo(cooldown));
			for (var i = 0; i < cooldown - 1; i++) state.Tick();
			Assert.That(state.TryLaunch(elite), Is.Zero);
			state.Tick();
			Assert.That(state.TryLaunch(elite), Is.EqualTo(count));
		}
		[Test]
		public void RetargetDoesNotCreateMorePlanesAndLateCallbacksCannotResetCooldown()
		{
			var state = new BorisAirstrikeState();
			state.TryLaunch(false);
			Assert.That(state.TryLaunch(true), Is.Zero);
			state.AircraftLeft(); state.AircraftLeft(); state.Tick();
			state.AircraftLeft();
			Assert.That(state.Cooldown, Is.EqualTo(99));
		}
	}
}

using NUnit.Framework;
using OpenRA.Network;

namespace OpenRA.Test
{
	[TestFixture]
	public class GlobalProductionDurationTest
	{
		[TestCase("50", 500)] [TestCase("60", 600)] [TestCase("70", 700)]
		[TestCase("80", 800)] [TestCase("90", 900)] [TestCase("100", 1000)]
		[TestCase("55", 1000)] [TestCase("-1", 1000)] [TestCase("bad", 1000)]
		public void GlobalDurationUsesOnlySupportedSteps(string value, int expected)
		{
			var settings = new Session.Global();
			settings.LobbyOptions["production-duration"] = new Session.LobbyOptionState { Value = value };
			Assert.That(ProductionDurationPolicy.Duration(1000, "Building", settings), Is.EqualTo(expected));
		}

		[TestCase("50")] [TestCase("60")] [TestCase("70")]
		[TestCase("80")] [TestCase("90")] [TestCase("100")]
		public void HostDurationSurvivesMultiplayerSessionSync(string value)
		{
			var host = new Session();
			host.GlobalSettings.Multiplayer = true;
			host.GlobalSettings.LobbyOptions[ProductionDurationPolicy.OptionId] =
				new Session.LobbyOptionState { Value = value, PreferredValue = value };
			var guest = Session.Deserialize(host.Serialize(), "production-duration-sync-test");
			Assert.That(SkirmishHeroUnlockPolicy.IsLocalSkirmishOption(ProductionDurationPolicy.OptionId), Is.False);
			Assert.That(guest.GlobalSettings.OptionOrDefault(ProductionDurationPolicy.OptionId, "100"), Is.EqualTo(value));
			foreach (var queue in new[] { "Building", "Infantry", "Vehicle", "Aircraft", "Ship" })
				Assert.That(ProductionDurationPolicy.Duration(1000, queue, guest.GlobalSettings),
					Is.EqualTo(ProductionDurationPolicy.Duration(1000, queue, host.GlobalSettings)));
		}

		[TestCase("Vehicle", 700)] [TestCase("Infantry", 1000)]
		[TestCase("Aircraft", 1000)] [TestCase("Ship", 1000)] [TestCase("Support", 1000)]
		public void VehicleDefaultIsThirtyPercentShorter(string queue, int expected)
			=> Assert.That(ProductionDurationPolicy.Duration(1000, queue, new Session.Global()), Is.EqualTo(expected));

		[Test]
		public void VehicleAndGlobalAndExistingMultiplayerModifiersCompose()
		{
			var settings = new Session.Global { Multiplayer = true };
			settings.LobbyOptions["production-duration"] = new Session.LobbyOptionState { Value = "50" };
			Assert.That(ProductionDurationPolicy.Duration(MultiplayerProductionSpeedPolicy.Duration(1000, settings), "Vehicle", settings), Is.EqualTo(140));
			Assert.That(ProductionDurationPolicy.Duration(1, "Vehicle", settings), Is.EqualTo(1));
			Assert.That(ProductionDurationPolicy.Duration(0, "Vehicle", settings), Is.Zero);
		}
	}
}

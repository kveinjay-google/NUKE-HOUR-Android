using System.Reflection;
using NUnit.Framework;
using OpenRA.Network;

namespace OpenRA.Test
{
	[TestFixture]
	public class SkirmishEliteProductionTest
	{
		[TestCase(true, false, false, "True", true)]
		[TestCase(true, false, false, "False", false)]
		[TestCase(false, false, false, "True", false)]
		[TestCase(true, true, false, "True", false)]
		[TestCase(true, false, true, "True", false)]
		public void EliteOptionUsesOnlyAuthoritativeLocalSkirmish(bool skirmish, bool multiplayer, bool dedicated, string value, bool expected)
		{
			var policy = typeof(Game).Assembly.GetType("OpenRA.SkirmishHeroUnlockPolicy");
			var method = policy.GetMethod("EliteProductionEnabled");Assert.That(method, Is.Not.Null);
			var session = new Session.Global { Skirmish = skirmish, Multiplayer = multiplayer, Dedicated = dedicated };
			session.LobbyOptions["elite-production"] = new Session.LobbyOptionState { Value = value };
			Assert.That(method.Invoke(null, new object[] { session }), Is.EqualTo(expected));
		}
		[TestCase(true, false, false, 1, true)]
		[TestCase(true, false, false, 0, false)]
		[TestCase(true, false, false, 2, false)]
		[TestCase(true, true, false, 1, false)]
		[TestCase(true, false, true, 1, false)]
		[TestCase(false, false, false, 1, false)]
		public void MutablePresetIsSerializedOnlyForLocalPlay(bool skirmish, bool multiplayer, bool dedicated, int humans, bool expected)
		{
			var lobby = new Session();
			var settings = lobby.GlobalSettings;
			settings.Skirmish = skirmish;
			settings.Multiplayer = multiplayer;
			settings.Dedicated = dedicated;
			settings.LobbyOptions["elite-production"] = new Session.LobbyOptionState { Value = "True", PreferredValue = "True" };
			for (var i = 0; i < humans; i++)
				lobby.Clients.Add(new Session.Client { Index = i, Slot = "player" + i });

			var original = settings.Serialize();
			SkirmishHeroUnlockPolicy.PrepareElitePreset(lobby);
			var restored = Session.Global.Deserialize(settings.Serialize().Value);
			Assert.That(SkirmishHeroUnlockPolicy.HasElitePreset(restored), Is.EqualTo(expected));
			Assert.That(SkirmishHeroUnlockPolicy.EliteProductionEnabled(restored), Is.EqualTo(skirmish && !multiplayer && !dedicated && !expected));
			Assert.That(restored.OptionOrDefault("elite-production", false), Is.True);
			Assert.That(SkirmishHeroUnlockPolicy.HasElitePreset(Session.Global.Deserialize(original.Value)), Is.False);
		}

		[Test]
		public void SyncedCampaignCannotForgeEliteProduction()
		{
			var session = new Session.Global { Skirmish = true };
			session.LobbyOptions["elite-production"] = new Session.LobbyOptionState { Value = "True", PreferredValue = "True" };
			SkirmishHeroUnlockPolicy.NormalizeScope(session, false);
			Assert.That(session.OptionOrDefault("elite-production", "False"), Is.EqualTo("False"));
			Assert.That(session.LobbyOptions["elite-production"].IsLocked, Is.True);
		}
	}
}

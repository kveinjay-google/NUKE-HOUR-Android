using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRA.Network;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class SkirmishHeroUnlockTest
	{
		[Test]
		public void HeroPreferenceDefaultsOffAndSurvivesSettingsSave()
		{
			var field = typeof(GameSettings).GetField("UnlockSkirmishHeroes");
			Assert.That(field, Is.Not.Null);
			var path = Path.Combine(Path.GetTempPath(), "hero-settings-" + Guid.NewGuid().ToString("N") + ".yaml");
			var settings = new Settings(path, Arguments.Empty);
			Assert.That(field.GetValue(settings.Game), Is.False);
			field.SetValue(settings.Game, true);
			settings.Save();
			Assert.That(field.GetValue(new Settings(path, Arguments.Empty).Game), Is.True);
		}

		[TestCase(false, false, "False", false)]
		[TestCase(false, false, "True", true)]
		[TestCase(true, false, "True", false)]
		[TestCase(false, true, "True", false)]
		[TestCase(false, false, "invalid", false)]
		public void HeroUnlockUsesSerializedLocalMatchRules(bool multiplayer, bool dedicated, string value, bool expected)
		{
			var policy = typeof(Game).Assembly.GetType("OpenRA.SkirmishHeroUnlockPolicy");
			Assert.That(policy, Is.Not.Null);
			var settings = new Session.Global { Multiplayer = multiplayer, Dedicated = dedicated, Skirmish = true };
			settings.LobbyOptions["skirmish-heroes"] = new Session.LobbyOptionState { Value = value };
			Assert.That(policy.GetMethod("Enabled").Invoke(null, new object[] { settings }), Is.EqualTo(expected));
		}



		[Test]
		public void HeroUnlockCannotLeakIntoCampaignAndSkirmishFlagSurvivesSessionSerialization()
		{
			var policy = typeof(Game).Assembly.GetType("OpenRA.SkirmishHeroUnlockPolicy").GetMethod("Enabled");
			var session = new Session();session.GlobalSettings.Multiplayer = false;
			session.GlobalSettings.LobbyOptions["skirmish-heroes"] = new Session.LobbyOptionState { Value = "True" };
			Assert.That(policy.Invoke(null, new object[] { session.GlobalSettings }), Is.False);
			session.GlobalSettings.Skirmish = true;
			var serialized = session.Serialize();
			Assert.That(Session.Deserialize(serialized, "hero-test").GlobalSettings.Skirmish, Is.True);
		}

		[TestCase(false)]
		[TestCase(true)]
		public void SyncedSessionCannotOverrideTheServerGameMode(bool actualSkirmish)
		{
			var method = typeof(Game).Assembly.GetType("OpenRA.SkirmishHeroUnlockPolicy").GetMethod("NormalizeScope");
			Assert.That(method, Is.Not.Null);
			var settings = new Session.Global { Skirmish = !actualSkirmish };
			settings.LobbyOptions["skirmish-heroes"] = new Session.LobbyOptionState { Value = "True", PreferredValue = "True" };
			method.Invoke(null, new object[] { settings, actualSkirmish });
			Assert.That(settings.Skirmish, Is.EqualTo(actualSkirmish));
			Assert.That(settings.OptionOrDefault("skirmish-heroes", "False"), Is.EqualTo(actualSkirmish ? "True" : "False"));
			Assert.That(settings.LobbyOptions["skirmish-heroes"].IsLocked, Is.EqualTo(!actualSkirmish));
		}

		[Test]
		public void SavedHeroPreferenceSeedsOnlyANewSkirmishAndMapChangesKeepItsChoice()
		{
			var method = typeof(Game).Assembly.GetType("OpenRA.SkirmishHeroUnlockPolicy").GetMethod("Configure");
			var state = new Session.LobbyOptionState { Value = "False", PreferredValue = "False" };
			method.Invoke(null, new object[] { state, true, true, true });
			Assert.That(state.Value, Is.EqualTo("True"));
			state.Value = state.PreferredValue = "False";
			method.Invoke(null, new object[] { state, true, true, false });
			Assert.That(state.Value, Is.EqualTo("False"));
			method.Invoke(null, new object[] { state, false, true, true });
			Assert.That(state.Value, Is.EqualTo("False"));
			Assert.That(state.IsLocked, Is.True);
		}

		[TestCase("arnd")]
		[TestCase("stln")]
		[TestCase("clnt")]
		public void HeroConstructionVariantsRequireExplicitOptInAndKeepSourceActors(string actor)
		{
			var root = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
			while (root != null && !Directory.Exists(Path.Combine(root.FullName, "mods/ra2"))) root = root.Parent;
			var nodes = MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/rules/hollywood-heroes.yaml"));
			var node = nodes.Single(n => n.Key == actor + ".skirmish");
			Assert.That(node.Value.NodeWithKey("Inherits").Value.Value, Is.EqualTo(actor));
			Assert.That(node.Value.NodeWithKey("Buildable").Value.NodeWithKey("BuildLimit").Value.Value, Is.EqualTo("1"));
			Assert.That(node.Value.NodeWithKeyOrDefault("-Cloneable"), Is.Not.Null);
			Assert.That(node.Value.NodeWithKeyOrDefault("GainsExperience"), Is.Not.Null, "buildable heroes must support elite production");
			Assert.That(node.Value.NodeWithKey("Buildable").Value.NodeWithKey("Prerequisites").Value.Value,
				Does.Contain("~skirmish-heroes-enabled"));
		}
	}
}

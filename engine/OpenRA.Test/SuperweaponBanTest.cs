using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using OpenRA.Mods.Common.Traits;
using OpenRA.Network;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class SuperweaponBanTest
	{
		IReadOnlyDictionary<string, MiniYaml> rules;

		static string Root()
		{
			var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
			while (directory != null)
			{
				var git = Path.Combine(directory.FullName, ".git");
				if ((Directory.Exists(git) || File.Exists(git)) && Directory.Exists(Path.Combine(directory.FullName, "mods/ra2")))
					return directory.FullName;
				directory = directory.Parent;
			}

			throw new InvalidOperationException("Repository root not found.");
		}

		[OneTimeSetUp]
		public void LoadResolvedRules()
		{
			var root = Root();
			var manifest = MiniYaml.FromFile(Path.Combine(root, "mods/ra2/mod.yaml"));
			var sources = manifest.Single(n => n.Key == "Rules").Value.Nodes.Select(n =>
			{
				Assert.That(n.Key, Does.StartWith("ra2|"));
				return MiniYaml.FromFile(Path.Combine(root, "mods/ra2", n.Key[4..]));
			});
			rules = MiniYaml.Merge(sources).ToDictionary(n => n.Key, n => n.Value, StringComparer.OrdinalIgnoreCase);
		}

		MiniYaml Rule(string actor)
		{
			Assert.That(rules.ContainsKey(actor), Is.True, "Missing resolved actor: " + actor);
			return rules[actor];
		}

		static MiniYaml Trait(MiniYaml rule, string trait)
		{
			var node = rule.NodeWithKeyOrDefault(trait);
			Assert.That(node, Is.Not.Null, "Missing trait: " + trait);
			return node.Value;
		}

		[TestCase("namisl", "nuclear")]
		[TestCase("gaweat", "weather")]
		[TestCase("yappet", "psychic")]
		[TestCase("yagntc", "genetic")]
		[TestCase("gacsph", "chrono")]
		[TestCase("nairon", "iron")]
		public void BannedWeaponIsHiddenEvenAtUnrestrictedTechnology(string actor, string category)
		{
			var build = FieldLoader.Load<BuildableInfo>(Trait(Rule(actor), "Buildable"));
			Assert.That(build.Prerequisites, Does.Contain("~!superweapon-ban." + category));
			var owned = build.Prerequisites.Where(p => !p.StartsWith("~!") && !p.StartsWith("!"))
				.ToDictionary(p => p.TrimStart('~'), p => 1);
			var state = new RecipeState();
			var watcherType = typeof(TechTree).GetNestedType("Watcher", BindingFlags.NonPublic);
			var watcher = Activator.CreateInstance(watcherType, actor, build.Prerequisites, build.BuildLimit, state);
			var update = watcherType.GetMethod("Update");
			update.Invoke(watcher, new object[] { owned, false });
			Assert.That(state.Available, Is.True);
			owned["superweapon-ban." + category] = 1;
			update.Invoke(watcher, new object[] { owned, false });
			Assert.That(state.Available, Is.False);
			Assert.That(state.Hidden, Is.True);
		}

		[TestCase(null, new string[0])]
		[TestCase("0", new string[0])]
		[TestCase("9", new[] { "superweapon-ban.nuclear", "superweapon-ban.genetic" })]
		[TestCase("63", new[] { "superweapon-ban.nuclear", "superweapon-ban.weather", "superweapon-ban.psychic", "superweapon-ban.genetic", "superweapon-ban.chrono", "superweapon-ban.iron" })]
		[TestCase("-1", new string[0])]
		[TestCase("64", new string[0])]
		[TestCase("invalid", new string[0])]
		public void SynchronizedSelectionProvidesOnlySelectedBans(string value, string[] expected)
		{
			var session = new Session();
			if (value != null)
				session.GlobalSettings.LobbyOptions["superweapon-bans"] = new Session.LobbyOptionState { Value = value };
			var synchronized = Session.Deserialize(session.Serialize(), "superweapon-ban-test");
			var type = typeof(TechTree).Assembly.GetType("OpenRA.Mods.Common.Traits.SuperweaponBans");
			Assert.That(type, Is.Not.Null, "The runtime lobby ban provider must exist.");
			var provider = (ITechTreePrerequisite)Activator.CreateInstance(type, synchronized.GlobalSettings);
			Assert.That(provider.ProvidesPrerequisites, Is.EquivalentTo(expected));
		}

		sealed class RecipeState : ITechTreeElement
		{
			public bool Available;
			public bool Hidden;
			public void PrerequisitesAvailable(string key) => Available = true;
			public void PrerequisitesUnavailable(string key) => Available = false;
			public void PrerequisitesItemHidden(string key) => Hidden = true;
			public void PrerequisitesItemVisible(string key) => Hidden = false;
		}
	}
}

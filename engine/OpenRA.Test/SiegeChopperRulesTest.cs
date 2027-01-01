using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using OpenRA.Mods.Common.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class SiegeChopperRulesTest
	{
		Dictionary<string, MiniYaml> rules;
		[OneTimeSetUp]
		public void LoadActualRules()
		{
			var root = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
			while (root != null && !File.Exists(Path.Combine(root.FullName, "mods/ra2/mod.yaml"))) root = root.Parent;
			Assert.That(root, Is.Not.Null);
			var manifest = MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/mod.yaml"));
			rules = MiniYaml.Merge(manifest.Single(n => n.Key == "Rules").Value.Nodes.Select(n =>
				MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2", n.Key[4..]))))
				.ToDictionary(n => n.Key, n => n.Value, StringComparer.OrdinalIgnoreCase);
		}
		MiniYaml Trait(string actor, string name) => rules[actor].NodeWithKey(name).Value;

		[Test]
		public void RetailStatsWeaponsAndDeploymentRemainWired()
		{
			Assert.Multiple(() =>
			{
				Assert.That(FieldLoader.Load<ValuedInfo>(Trait("schp", "Valued")).Cost, Is.EqualTo(1400));
				Assert.That(FieldLoader.Load<HealthInfo>(Trait("schp", "Health")).HP, Is.EqualTo(300));
				Assert.That(Trait("schp", "Voiced").NodeWithKey("VoiceSet").Value.Value, Is.EqualTo("SiegeChopperVoice"));
				Assert.That(Trait("schp", "Armament").NodeWithKey("Weapon").Value.Value, Is.EqualTo("RetailMapBlackHawkCannon"));
				Assert.That(Trait("schp", "Armament@ARTILLERY").NodeWithKey("Weapon").Value.Value, Is.EqualTo("RetailMap160mm"));
				Assert.That(Trait("schp", "AircraftGrantConditionOnDeploy").NodeWithKey("UndeployOnMove").Value.Value, Is.EqualTo("true"));
				Assert.That(rules["schd"].NodeWithKeyOrDefault("Buildable"), Is.Null);
			});
		}

		sealed class Recipe : ITechTreeElement
		{
			public bool Available;
			public bool Hidden;
			public void PrerequisitesAvailable(string key) => Available = true;
			public void PrerequisitesUnavailable(string key) => Available = false;
			public void PrerequisitesItemHidden(string key) => Hidden = true;
			public void PrerequisitesItemVisible(string key) => Hidden = false;
		}

		[Test]
		public void RealTechTreeRequiresSovietFactoryAndCompletedBattleLab()
		{
			var build = FieldLoader.Load<BuildableInfo>(Trait("schp", "Buildable"));
			Assert.That(build.Queue, Is.EquivalentTo(new[] { "Vehicle" }));
			Assert.That(build.Prerequisites, Is.EquivalentTo(new[] { "~naweap", "expansion-tech" }));
			Assert.That(build.Description, Is.EqualTo("actor-schp.description"));
			var recipe = new Recipe();
			var watcherType = typeof(TechTree).GetNestedType("Watcher", BindingFlags.NonPublic);
			var watcher = Activator.CreateInstance(watcherType, "schp", build.Prerequisites, build.BuildLimit, recipe);
			var update = watcherType.GetMethod("Update");
			var owned = new Dictionary<string, int>();
			void Check(bool available, bool hidden)
			{
				update.Invoke(watcher, new object[] { owned, false });
				Assert.That(recipe.Available, Is.EqualTo(available));
				Assert.That(recipe.Hidden, Is.EqualTo(hidden));
			}
			Check(false, true);
			owned["naweap"] = 1; Check(false, false);
			owned["expansion-tech"] = 1; Check(true, false);
			owned.Remove("expansion-tech"); Check(false, false);
			owned["expansion-tech"] = 1; owned.Remove("naweap"); Check(false, true);
			foreach (var lab in new[] { "gatech", "natech", "yatech" })
			{
				var info = FieldLoader.Load<ProvidesPrerequisiteInfo>(Trait(lab, "ProvidesPrerequisite@TECH_EXPANSION"));
				Assert.That(info.Prerequisite, Is.EqualTo("expansion-tech"), lab);
				Assert.That(info.RequiresCondition.Evaluate(new Dictionary<string, int> { ["build-incomplete"] = 1 }), Is.False, lab);
			}
		}
	}
}

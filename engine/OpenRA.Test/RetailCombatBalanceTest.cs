using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Warheads;

namespace OpenRA.Test
{
	[TestFixture]
	public class RetailCombatBalanceTest
	{
		Dictionary<string, MiniYaml> rules, weapons;
		string root;
		[OneTimeSetUp]
		public void LoadCanonicalManifest()
		{
			var dir = new DirectoryInfo(Environment.GetEnvironmentVariable("NUKEHOUR_SOURCE_ROOT") ?? TestContext.CurrentContext.TestDirectory);
			while (dir != null && (!Directory.Exists(Path.Combine(dir.FullName, "OpenRA.Mods.RA2")) ||
				!File.Exists(Path.Combine(dir.FullName, "mods/ra2/mod.yaml")))) dir = dir.Parent;
			Assert.That(dir, Is.Not.Null);
			root = dir.FullName;
			var manifest = MiniYaml.FromFile(Path.Combine(root, "mods/ra2/mod.yaml"));
			Dictionary<string, MiniYaml> Load(string section) => MiniYaml.Merge(manifest.Single(n => n.Key == section).Value.Nodes
				.Select(n => MiniYaml.FromFile(Path.Combine(root, "mods/ra2", n.Key.Substring(4)))))
				.ToDictionary(n => n.Key, n => n.Value, StringComparer.OrdinalIgnoreCase);
			rules = Load("Rules"); weapons = Load("Weapons");
		}
		IEnumerable<string[]> Reference(string name) => File.ReadLines(Path.Combine(root, "engine/OpenRA.Test/Fixtures/" + name + ".tsv")).Select(l => l.Split('\t'));
		[Test]
		public void RetailHitPointsAndArmorMatchFrozenReference()
		{
			Assert.Multiple(() => {
				foreach (var row in Reference("RetailCombatActors"))
				{
					Assert.That(FieldLoader.Load<HealthInfo>(rules[row[0]].NodeWithKey("Health").Value).HP, Is.EqualTo(int.Parse(row[1])), row[0]);
					Assert.That(FieldLoader.Load<ArmorInfo>(rules[row[0]].NodeWithKey("Armor").Value).Type, Is.EqualTo(row[2]), row[0]);
				}
			});
		}
		[Test]
		public void ConventionalWeaponsMatchRetailDamageReloadBurstAndAllArmorMultipliers()
		{
			var armor = new[] { "None", "Flak", "Plate", "Light", "Medium", "Heavy", "Wood", "Steel", "Concrete", "Drone", "Rocket" };
			Assert.Multiple(() => {
				foreach (var row in Reference("RetailCombatWeapons"))
				{
					var weapon = weapons[row[0]];
					var warhead = FieldLoader.Load<SpreadDamageWarhead>(weapon.NodeWithKey(row[1]).Value);
					Assert.That(warhead.Damage, Is.EqualTo(int.Parse(row[2])), row[0] + " damage");
					Assert.That(int.Parse(weapon.NodeWithKey("ReloadDelay").Value.Value), Is.EqualTo(int.Parse(row[3])), row[0] + " reload");
					Assert.That(int.Parse(weapon.NodeWithKeyOrDefault("Burst")?.Value.Value ?? "1"), Is.EqualTo(int.Parse(row[4])), row[0] + " burst");
					var verses = row[5].Split(',').Select(int.Parse).ToArray();
					for (var i = 0; i < armor.Length; i++)
						Assert.That(warhead.Versus.TryGetValue(armor[i], out var v) ? v : 100, Is.EqualTo(verses[i]), row[0] + " vs " + armor[i]);
				}
			});
		}
		[Test]
		public void VeteranDoesNotReceiveEliteSelfHealing()
		{
			foreach (var id in new[] { "e1", "e2", "mtnk", "htnk" })
				Assert.That(rules[id].NodeWithKey("ChangesHealth@ELITE").Value.NodeWithKey("RequiresCondition").Value.Value, Is.EqualTo("rank-elite"), id);
		}
		[Test]
		public void HospitalGrantsGlobalInfantryHealingWithRetailAmountAndInterval()
		{
			var heal = FieldLoader.Load<ChangesHealthInfo>(rules["e1"].NodeWithKey("ChangesHealth@HOSPITAL").Value);
			Assert.That(heal.Step, Is.EqualTo(20)); Assert.That(heal.Delay, Is.EqualTo(50));
			Assert.That(heal.StartIfBelow, Is.EqualTo(100));
			foreach (var hospital in new[] { "cahosp", "cathosp" })
				Assert.That(rules[hospital].NodeWithKey("ProvidesPrerequisite@HOSPITAL").Value.NodeWithKey("Prerequisite").Value.Value, Is.EqualTo("tech-hospital"));
		}
	}
}

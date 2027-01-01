using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRA.Mods.Common.Traits;

namespace OpenRA.Test
{
	public partial class GuardianGiRuntimeTest
	{
		// Load production targeting, turret, armament and rank rules. Only graphics/audio
		// and the building's unrelated economy/worker traits are omitted in this headless world.
		static void AddMinerCombatFixture(string path, string root)
		{
			var defaults = MiniYaml.FromFile(Path.Combine(root, "mods/ra2/rules/defaults.yaml"));
			var miner = MiniYaml.FromFile(Path.Combine(root, "mods/ra2/rules/yuri-structures.yaml")).Single(n => n.Key == "yarefn");
			var keys = new[] { "Inherits@AUTOTARGET", "AutoTarget", "Turreted", "Armament", "Armament@elite", "AttackTurreted", "GainsExperience" };
			var traits = miner.Value.Nodes.Where(n => keys.Contains(n.Key)).Select(n =>
				n.Key.StartsWith("Armament") ? new MiniYamlNode(n.Key, new MiniYaml(n.Value.Value,
					n.Value.Nodes.Where(f => f.Key != "MuzzleSequence"))) : n);
			File.AppendAllText(Path.Combine(path, "rules.yaml"), "\n" + new[] {
				defaults.Single(n => n.Key == "^AutoTargetGround"),
				new MiniYamlNode("minertest", new MiniYaml(null, traits))
			}.WriteToString() + @"
	Inherits: ^Unit
	-Mobile:
	Building:
		Dimensions: 2,2
		Footprint: x+ x+
		TerrainTypes: Clear
	Valued:
		Cost: 1500
");
		}

		[Test]
		public void DeployedSlaveMinerAutomaticallyFiresAtEnemyButNotFriendlyOrDistantUnits()
		{
			var miner = Create("minertest", new CPos(8, 6));
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var friendly = Create("victim", new CPos(10, 6));
			var distant = Create("victim", new CPos(17, 6), enemy);
			Tick(120);
			Assert.That(friendly.Trait<Health>().HP, Is.EqualTo(10000));
			Assert.That(distant.Trait<Health>().HP, Is.EqualTo(10000));
			var target = Create("victim", new CPos(11, 6), enemy);
			Tick(120);
			Assert.That(target.Trait<Health>().HP, Is.LessThan(10000), "No player attack order should be needed.");
			Assert.That(miner.Location, Is.EqualTo(new CPos(8, 6)));
			Assert.That(friendly.Trait<Health>().HP, Is.EqualTo(10000));
		}

		[Test]
		public void DeployedSlaveMinerWaitsForConstructionAndSwitchesWeaponsOnlyAtEliteRank()
		{
			var miner = Create("minertest", new CPos(8, 6));
			var token = miner.GrantCondition("build-incomplete");
			var target = Create("victim", new CPos(11, 6), world.Players.First(p => p.InternalName == "Enemy"));
			Tick(120);
			Assert.That(target.Trait<Health>().HP, Is.EqualTo(10000));
			miner.RevokeCondition(token);
			Tick(120);
			Assert.That(target.Trait<Health>().HP, Is.LessThan(10000));
			var guns = miner.TraitsImplementing<Armament>().ToArray();
			Assert.That(guns.Single(a => a.Info.Weapon == "20mmrapid").IsTraitDisabled, Is.False);
			Assert.That(guns.Single(a => a.Info.Weapon == "20mmrapidE").IsTraitDisabled, Is.True);
			miner.Trait<GainsExperience>().GiveLevels(2, true);
			Assert.That(guns.Single(a => a.Info.Weapon == "20mmrapid").IsTraitDisabled, Is.True);
			Assert.That(guns.Single(a => a.Info.Weapon == "20mmrapidE").IsTraitDisabled, Is.False);
		}
	}
}

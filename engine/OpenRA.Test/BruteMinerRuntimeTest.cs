using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRA.Mods.Common.Traits;
namespace OpenRA.Test
{
	public partial class GuardianGiRuntimeTest
	{
		static void AddBruteFixture(string path, string root)
		{
			var weapons = MiniYaml.FromFile(Path.Combine(root, "mods/ra2/weapons/melee.yaml"));
			File.AppendAllText(Path.Combine(path, "weapons.yaml"), weapons.Where(n => new[] { "Punch", "PunchE", "Smash", "SmashE" }.Contains(n.Key)).WriteToString());
			var miner = MiniYaml.FromFile(Path.Combine(root, "mods/ra2/rules/yuri-structures.yaml")).Single(n => n.Key == "yarefn");
			File.AppendAllText(Path.Combine(path, "rules.yaml"), new[] { new MiniYamlNode("deployed-miner-target", new MiniYaml(null,
				miner.Value.Nodes.Where(n => n.Key == "Armor").Prepend(new MiniYamlNode("Inherits", "^Unit")))) }.WriteToString() + @"
	Targetable:
		TargetTypes: Ground, Structure
");
		}
		[TestCase("Smash")]
		[TestCase("SmashE")]
		public void BruteCanDamageDeployedMediumArmorSlaveMiner(string weapon)
		{
			var brute = Create("victim", new CPos(6, 6));
			var miner = Create("deployed-miner-target", new CPos(7, 6), world.Players.First(p => p.InternalName == "Enemy"));
			Assert.That(world.Map.Rules.Weapons[weapon.ToLowerInvariant()].IsValidAgainst(miner, brute), Is.True);
		}
	}
}

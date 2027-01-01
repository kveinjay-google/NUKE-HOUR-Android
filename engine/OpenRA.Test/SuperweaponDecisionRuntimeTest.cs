using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRA.Mods.Common.Traits;

namespace OpenRA.Test
{
	public partial class GuardianGiRuntimeTest
	{
		static void AddSuperweaponFixture(string path)
		{
			File.AppendAllText(Path.Combine(path, "rules.yaml"), @"
superweapon-target:
	Inherits: victimstructure
	Valued:
		Cost: 6000
mutator-target:
	Inherits: victim
	Valued:
		Cost: 1000
");
		}

		[TestCase("NukePowerInfoOrder", "superweapon-target")]
		[TestCase("WeatherControlDevice", "superweapon-target")]
		[TestCase("PsychicDominator", "mutator-target")]
		[TestCase("GeneticMutator", "mutator-target")]
		public void EveryAiProfileCanTargetHumanWithOffensiveSuperweapon(string order, string targetType)
		{
			var root = new DirectoryInfo(System.Environment.GetEnvironmentVariable("NUKEHOUR_SOURCE_ROOT") ?? TestContext.CurrentContext.TestDirectory);
			while (root != null && !Directory.Exists(Path.Combine(root.FullName, "OpenRA.Mods.RA2"))) root = root.Parent;
			var enemy = world.Players.Single(p => p.InternalName == "Enemy");
			Assert.That(enemy.IsBot, Is.False);
			var target = Create(targetType, new CPos(7, 6), enemy);
			var ally = Create(targetType, new CPos(10, 6));
			foreach (var file in new[] { "ai.yaml", "ai-profiles.yaml" })
				foreach (var module in MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/rules", file))
					.Single(n => n.Key == "Player").Value.Nodes.Where(n => n.Key.StartsWith("SupportPowerBotModule@")))
				{
					var info = new SupportPowerBotModuleInfo();
					FieldLoader.Load(info, module.Value);
					var decision = info.Decisions.SingleOrDefault(d => d.OrderName == order);
					Assert.That(decision, Is.Not.Null, $"{file}: {module.Key} has no {order} decision");
					Assert.That(decision.GetAttractiveness(new[] { target }, owner), Is.GreaterThanOrEqualTo(decision.MinimumAttractiveness), module.Key);
					Assert.That(decision.GetAttractiveness(new[] { ally }, owner), Is.LessThanOrEqualTo(0), module.Key);
				}
		}
	}
}

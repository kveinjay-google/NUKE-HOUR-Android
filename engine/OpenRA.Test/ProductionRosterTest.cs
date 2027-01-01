using System;
using System.Linq;
using NUnit.Framework;
using OpenRA.Mods.Common.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class ProductionRosterTest
	{
		[Test]
		public void RestrictsOnlyExactNamesForTheRequestedQueueFaction()
		{
			var player = MiniYaml.FromString(@"Player:
	ProductionRoster@EastAsia:
		Factions: china, japan
		ExcludedActors: gapowr, napowr
	ProductionRoster@Local:
		Factions: china
		ExcludedActors: gapowr, gacnst
	ProductionRoster@NoFaction:
		ExcludedActors: cn-napowr
	ProductionRoster@NoActors:
		Factions: america
", "rosters").Single();
			var rules = player.Value.Nodes.Select(n => FieldLoader.Load<ProductionRosterInfo>(n.Value)).ToArray();

			var china = ProductionRoster.ExclusionsFor(rules, "china");
			Assert.That(china, Is.EquivalentTo(new[] { "gapowr", "napowr", "gacnst" }));
			Assert.That(china, Does.Not.Contain("cn-napowr"));
			Assert.That(ProductionRoster.ExclusionsFor(rules, "japan"), Is.EquivalentTo(new[] { "gapowr", "napowr" }));
			Assert.That(ProductionRoster.ExclusionsFor(rules, "america"), Is.Empty);
			Assert.That(ProductionRoster.ExclusionsFor(rules, "cuba"), Is.Empty);
			Assert.That(ProductionRoster.ExclusionsFor(Array.Empty<ProductionRosterInfo>(), "china"), Is.Empty);
		}
	}
}

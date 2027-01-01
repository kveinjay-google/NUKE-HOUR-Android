using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Text;
using NUnit.Framework;
using OpenRA.GameRules;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Content;

namespace OpenRA.Test
{
	[TestFixture]
	public class ModManagementRepublicTest
	{
		static IniFile Ini(string text) => new(new MemoryStream(Encoding.UTF8.GetBytes(text)));
		static Map BareMap(params ActorInfo[] actors)
		{
			var map = (Map)FormatterServices.GetUninitializedObject(typeof(Map));
			var rules = new Ruleset(actors.ToDictionary(a => a.Name), new Dictionary<string, WeaponInfo>(), null, null, null, null, null);
			typeof(Map).GetProperty(nameof(Map.Rules)).SetValue(map, rules);
			return map;
		}
		[Test] public void RepublicCreatesChinaConstructionVehicleAndStartingFaction()
		{
			var map = BareMap(new ActorInfo("smcv", new HealthInfo(), new HitShapeInfo(), new ValuedInfo()), new ActorInfo("nacnst", new HealthInfo(), new HitShapeInfo()));
			var report = ModManagement.AddRepublicOverlay(map, Ini("[CMCV]\nImage=SMCV\nStrength=1000\nCost=3000\nDeploysInto=CACNST\n[CACNST]\nImage=NACNST\nStrength=1200"));
			var text = string.Join("\n", map.RuleDefinitions.ToLines("Rules"));
			Assert.That(text, Does.Contain("cmcv:").And.Contain("Inherits: smcv").And.Contain("IntoActor: cacnst").And.Contain("HP: 1000"));
			Assert.That(text, Does.Contain("BaseActor: cmcv").And.Contain("Factions: cuba").And.Contain("faction-china-name"));
			Assert.That(report.First(), Does.Contain("not an exact"));
			Assert.That(map.Rules.Actors.ContainsKey("cmcv"), Is.False, "Generating overlay cannot mutate baseline rules or pretend rules validation occurred.");
		}
		[Test] public void CompactRepublicRulesExposeChinaArtworkInTheNewSelector()
		{
			var preview = ModManagement.RepublicPreviewRules(Ini("[CMCV]\nImage=SMCV\n[CACNST]\nImage=NACNST"));
			var china = preview.Nodes.Single(n => n.Key == "World").Value.Nodes.Single(n => n.Key == "Faction@6");
			Assert.That(china.Value.Nodes.Single(n => n.Key == "Icon").Value.Value, Is.EqualTo("china"));
			Assert.That(china.Value.Nodes.Single(n => n.Key == "Name").Value.Value, Is.EqualTo("faction-china-name"));
		}

		[Test] public void SourceRegisteredActorsCloneExistingDonorAndReportMissingDonor()
		{
			var map = BareMap(new ActorInfo("smcv", new HealthInfo(), new HitShapeInfo()), new ActorInfo("nacnst", new HealthInfo(), new HitShapeInfo()), new ActorInfo("cmin", new HealthInfo(), new HitShapeInfo(), new ValuedInfo()));
			var report = ModManagement.AddRepublicOverlay(map, Ini("[CMCV]\nImage=SMCV\n[CACNST]\nImage=NACNST\n[VehicleTypes]\n0=CHAR\n1=UNKNOWN\n[CHAR]\nImage=CMIN\nCost=1800\n[UNKNOWN]\nImage=UNAVAILABLE"));
			var text = string.Join("\n", map.RuleDefinitions.ToLines("Rules"));
			Assert.That(text, Does.Contain("char:").And.Contain("Inherits: cmin").And.Contain("Cost: 1800"));
			Assert.That(report.Any(r => r.Contains("unknown") && r.Contains("unavailable")), Is.True);
		}
		[Test] public void CloneDoesNotRemoveTraitAlreadyRemovedFromSourceDonor()
		{
			var map = BareMap(new ActorInfo("smcv", new HealthInfo(), new HitShapeInfo()), new ActorInfo("nacnst", new HealthInfo(), new HitShapeInfo()), new ActorInfo("nalasr", new CapturableInfo()));
			var source = Ini("[CMCV]\nImage=SMCV\n[CACNST]\nImage=NACNST\n[BuildingTypes]\n0=DMTK\n[NALASR]\nCapturable=no\n[DMTK]\nImage=NALASR\nCapturable=no");
			LegacyMapRuleCompatibility.Apply(map, source, Array.Empty<string>());
			ModManagement.AddRepublicOverlay(map, source);
			Assert.That(map.RuleDefinitions.Nodes.Single(n => n.Key == "dmtk").Value.Nodes.Any(n => n.Key == "-Capturable"), Is.False);
			Assert.That(string.Join("\n", ModManagement.RepublicPreviewRules(source).ToLines("Rules")), Does.Contain("faction-china-name").And.Contain("BaseActor: cmcv"));
		}
		[Test] public void OrdinaryModDoesNotReplaceCubaOrInjectChinaActors()
		{
			var map = BareMap(new ActorInfo("smcv", new HealthInfo(), new HitShapeInfo()));
			Assert.That(ModManagement.AddRepublicOverlay(map, Ini("[SMCV]\nCost=2500")), Is.Empty);
			Assert.That(map.RuleDefinitions, Is.Null);
		}
	}
}

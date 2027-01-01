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
	public class RepublicModeProfileTest
	{
		static IniFile Source(string prerequisite = "CAPOWR") => new(new MemoryStream(Encoding.UTF8.GetBytes(
			"[Countries]\n0=Confederation\n[InfantryTypes]\n0=PLA\n[VehicleTypes]\n0=CMCV\n1=CMIN\n[AircraftTypes]\n[BuildingTypes]\n0=CACNST\n1=CAPOWR\n[CMCV]\nImage=SMCV\nDeploysInto=CACNST\nTechLevel=1\nOwner=Confederation\n[CMIN]\nImage=CMIN\nTechLevel=1\nOwner=Confederation\nChronoMiner=yes\n[ CACNST ]\nImage=NACNST\nUndeploysInto=CMCV\n[CAPOWR]\nImage=NAPOWR\nTechLevel=1\nPrerequisite=CACNST\nOwner=Confederation\nPower=150\n[PLA]\nImage=GI\nTechLevel=1\nOwner=Confederation\nPrerequisite=CAPOWR\nCost=100\n".Replace("[ CACNST ]", "[CACNST]").Replace("Prerequisite=CAPOWR", "Prerequisite=" + prerequisite))));
		[Test] public void ImportedAircraftCanRearmAtEveryEquivalentPrivateParent()
		{
			var map = Map();
			var aircraft = new RearmableInfo();
			FieldLoader.Load(aircraft, new MiniYaml(null, new[] { new MiniYamlNode("RearmActors", "cmin") }));
			var donor = new ActorInfo("aircraft", aircraft);
			var nodes = new Dictionary<string, MiniYamlNode>();
			Action<string, MiniYamlNode[]> set = (name, fields) => nodes[name] = new MiniYamlNode(name, new MiniYaml(null, fields));
			var method = typeof(RepublicModeProfile).GetMethod("ApplyMechanics", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
			var source = Source();
			method.Invoke(null, new object[] { map, source, source.GetSection("PLA"), donor,
				new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["cmin"] = "cmin", ["char"] = "cmin" }, nodes, set });
			Assert.That(nodes["Rearmable"].Value.Nodes.Single(n => n.Key == "RearmActors").Value.Value.Split(", "),
				Is.EquivalentTo(new[] { "republic-cmin", "republic-char" }));
		}

		[Test] public void PromotionBonusesRespectSourceAbilitiesAndGeneralMultipliers()
		{
			var source = new IniFile(new MemoryStream(Encoding.UTF8.GetBytes(
				"[General]\nVeteranCombat=1.3\nVeteranSpeed=1.4\nVeteranSight=1.2\nVeteranArmor=2\nVeteranROF=.5\n[PLA]\nVeteranAbilities=STRONGER,FIREPOWER,FASTER,SIGHT\nEliteAbilities=STRONGER,FIREPOWER,ROF\n")));
			OpenRA.Traits.TraitInfo Named(OpenRA.Traits.TraitInfo info, string name)
			{
				typeof(OpenRA.Traits.TraitInfo).GetField("InstanceName").SetValue(info, name);
				return info;
			}
			var donor = new ActorInfo("e1", new GainsExperienceInfo(), Named(new FirepowerMultiplierInfo(), "VETERAN"),
				Named(new SpeedMultiplierInfo(), "ELITE"), Named(new ReloadDelayMultiplierInfo(), "VETERAN"));
			var nodes = new Dictionary<string, MiniYamlNode>();
			Action<string, MiniYamlNode[]> set = (name, fields) => nodes[name] = new MiniYamlNode(name, new MiniYaml(null, fields));
			var method = typeof(RepublicModeProfile).GetMethod("ApplyMechanics", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
			method.Invoke(null, new object[] { Map(), source, source.GetSection("PLA"), donor,
				new Dictionary<string, string>(), nodes, set });
			string Modifier(string name) => nodes[name].Value.Nodes.Single(n => n.Key == "Modifier").Value.Value;
			Assert.That(Modifier("FirepowerMultiplier@VETERAN"), Is.EqualTo("130"));
			Assert.That(Modifier("SpeedMultiplier@VETERAN"), Is.EqualTo("140"));
			Assert.That(Modifier("DamageMultiplier@ELITE"), Is.EqualTo("50"));
			Assert.That(Modifier("ReloadDelayMultiplier@ELITE"), Is.EqualTo("50"));
			Assert.That(Modifier("RevealsShroudMultiplier@VETERAN"), Is.EqualTo("120"));
			Assert.That(nodes.ContainsKey("SpeedMultiplier@ELITE"), Is.False);
			Assert.That(nodes.ContainsKey("ReloadDelayMultiplier@VETERAN"), Is.False);
			Assert.That(nodes.ContainsKey("-SpeedMultiplier@ELITE"), Is.True);
			Assert.That(nodes.ContainsKey("-ReloadDelayMultiplier@VETERAN"), Is.True);
		}

		[Test] public void CountryPickerAndRandomPoolsRespectSourceCountryInventory()
		{
			var world = RepublicModeProfile.Preview(Source()).Nodes.Single().Value.Nodes;
			Assert.That(world.Any(n => n.Key == "-Faction@1"), Is.True);
			Assert.That(world.Any(n => n.Key == "-Faction@6"), Is.False);
			Assert.That(world.Single(n => n.Key == "Faction@soviets").Value.Nodes.Single(n => n.Key == "RandomFactionMembers").Value.Value, Is.EqualTo("cuba"));
			Assert.That(world.Single(n => n.Key == "Faction@allies").Value.Nodes.Single(n => n.Key == "Selectable").Value.Value, Is.EqualTo("False"));
		}

		static Map Map()
		{
			var map = (Map)FormatterServices.GetUninitializedObject(typeof(Map));
			var actors = new[] {
				new ActorInfo("smcv", new HealthInfo(), new HitShapeInfo(), new BuildableInfo()),
				new ActorInfo("nacnst", new HealthInfo(), new HitShapeInfo(), new BuildingInfo()),
				new ActorInfo("napowr", new HealthInfo(), new HitShapeInfo(), new BuildingInfo(), new BuildableInfo(), new PowerInfo()),
				new ActorInfo("capowr", new HealthInfo(), new HitShapeInfo(), new BuildingInfo()),
				new ActorInfo("e1", new HealthInfo(), new HitShapeInfo(), new BuildableInfo(), new ValuedInfo()),
				new ActorInfo("cmin", new HealthInfo(), new HitShapeInfo(), new BuildableInfo(), new ValuedInfo(),
					new OpenRA.Mods.RA2.Traits.ChronoResourceDeliveryInfo()),
				new ActorInfo("ggi", new BuildableInfo()) };
			typeof(Map).GetProperty(nameof(OpenRA.Map.Rules)).SetValue(map, new Ruleset(actors.ToDictionary(a => a.Name), new Dictionary<string, WeaponInfo>(), null, null, null, null, null));
			return map;
		}
		[Test] public void SerializedRuntimeConditionsPreserveExpressionInsteadOfTypeName()
		{
			var original = new BaseBuilderBotModuleInfo();
			FieldLoader.Load(original, new MiniYaml(null, new[] { new MiniYamlNode("RequiresCondition", "enable-test-ai && !disabled") }));
			var yaml = LegacyMapRuleCompatibility.SerializeFields(original);
			Assert.That(yaml.Nodes.Single(n => n.Key == "RequiresCondition").Value.Value, Is.EqualTo(original.RequiresCondition.Expression));
		}

		[Test] public void RuntimeResourceInventoryIgnoresGeneratedProfilesAndRejectsLinks()
		{
			var root = Path.Combine(Path.GetTempPath(), "republic-resource-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(Path.Combine(root, "profiles"));
			try
			{
				File.WriteAllText(Path.Combine(root, "pla.shp"), "asset");
				File.WriteAllText(Path.Combine(root, "profiles", "generated.png"), "runtime cache");
				Assert.That(RepublicContentResources.SourceFiles(root).Select(Path.GetFileName), Is.EqualTo(new[] { "pla.shp" }));
				File.CreateSymbolicLink(Path.Combine(root, "linked.shp"), Path.Combine(root, "pla.shp"));
				Assert.Throws<InvalidDataException>(() => RepublicContentResources.SourceFiles(root).ToArray());
			}
			finally { Directory.Delete(root, true); }
		}
		[Test] public void PlacedRepublicActorsUsePrivateRulesAndPreserveMapInitializers()
		{
			var map = Map();
			map.ActorDefinitions = new[] { new MiniYamlNode("Actor0", new MiniYaml("pla", new[] { new MiniYamlNode("Owner", "China"), new MiniYamlNode("Location", "4,5") })) };
			ModManagement.ApplyRulesToMap(map, Source());
			Assert.That(map.ActorDefinitions.Single().Value.Value, Is.EqualTo("republic-pla"));
			Assert.That(map.ActorDefinitions.Single().Value.Nodes.Single(n => n.Key == "Location").Value.Value, Is.EqualTo("4,5"));
		}

		[Test] public void RepublicRoomOptionsExcludeYuriSuperweaponsAndBaseRestoresThem()
		{
			Assert.That(Enumerable.Range(0, 6).Where(i => SuperweaponBansInfo.CategoryAvailable(i, "republic"))
				.Select(i => SuperweaponBansInfo.Categories[i]), Is.EqualTo(new[] { "nuclear", "weather", "chrono", "iron" }));
			Assert.That(Enumerable.Range(0, 6).All(i => SuperweaponBansInfo.CategoryAvailable(i, null)), Is.True);
			Assert.That(SuperweaponBansInfo.CategoryAvailable(-1, "republic"), Is.False);
			Assert.That(SuperweaponBansInfo.CategoryAvailable(6, null), Is.False);
		}

		[Test] public void RepublicUsesPrivateActorNamesAndCorrectPowerPlantInsteadOfNeutralNamesake()
		{
			var map = Map();
			ModManagement.ApplyRulesToMap(map, Source());
			var text = string.Join("\n", map.RuleDefinitions.ToLines("Rules"));
			Assert.That(text, Does.Contain("republic-capowr:").And.Contain("Inherits: napowr").And.Contain("republic-cacnst"));
			Assert.That(text, Does.Contain("republic-pla:").And.Contain("~republic-owner-pla"));
			Assert.That(text, Does.Contain("~republic-base-disabled"), "Baseline and YR buildables must not leak into the Republic roster.");
		}
		[Test] public void MissingPrerequisiteIsKeptInsteadOfGrantingTechnologyEarly()
		{
			var map = Map();
			ModManagement.ApplyRulesToMap(map, Source("MISSINGLAB"));
			var text = string.Join("\n", map.RuleDefinitions.ToLines("Rules"));
			Assert.That(text, Does.Contain("republic-missinglab"));
		}

		[Test] public void RepublicChronoMinerKeepsItsReturnTeleportWhenSourceUsesChronoMinerFlag()
		{
			var map = Map();
			ModManagement.ApplyRulesToMap(map, Source());
			var text = string.Join("\n", map.RuleDefinitions.ToLines("Rules"));
			Assert.That(text, Does.Contain("republic-cmin:").And.Not.Contain("-ChronoResourceDelivery"));
		}
		[Test] public void RepublicPreviewRemovesYuriAndProvidesAllStartingUnitSizes()
		{
			var preview = ModManagement.RepublicPreviewRules(Source());
			var text = string.Join("\n", preview.ToLines("Rules"));
			Assert.That(text, Does.Contain("-Faction@yuri").And.Contain("RandomFactionMembers: random-soviets"));
			Assert.That(text, Does.Contain("BaseActor: republic-cmcv").And.Contain("SupportActors: republic-pla"));
		}
	}
}

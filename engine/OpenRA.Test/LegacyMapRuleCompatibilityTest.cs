using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using OpenRA.GameRules;
using OpenRA.Mods.Common.Warheads;
using System.Text;
using NUnit.Framework;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Content;

namespace OpenRA.Test
{
	[TestFixture]
	public class LegacyMapRuleCompatibilityTest
	{
		static IniFile Ini(string text) => new(new MemoryStream(Encoding.UTF8.GetBytes(text)));
		[TestCase("primary", "primary")]
		[TestCase("eliteprimary", "elite")]
		[TestCase("secondary", "antiair")]
		public void SourceWeaponSlotsDoNotOverwritePassengerOrAntiAirWeapons(string field, string expected)
		{
			ArmamentInfo Barrel(string instance)
			{
				var armament = new ArmamentInfo();
				typeof(OpenRA.Traits.TraitInfo).GetField("InstanceName").SetValue(armament, instance);
				return armament;
			}
			var actor = new ActorInfo("test", new[] { "primary", "elite", "antiair", "repair", "mg", "chrono" }.Select(Barrel).ToArray());
			var method = typeof(LegacyMapRuleCompatibility).GetMethod("WeaponArmaments", BindingFlags.Static | BindingFlags.NonPublic);
			var selected = (IEnumerable<ArmamentInfo>)method.Invoke(null, new object[] { actor, field });
			Assert.That(selected.Select(a => a.InstanceName), Is.EqualTo(new[] { expected }));
		}

		[TestCase("Temporal", "primary")]
		[TestCase("TemporalElite", "eliteprimary")]
		[TestCase("asw", "secondary")]
		[TestCase("Support", "secondary")]
		public void SpecializedSourceSlotsRemainSelectable(string instance, string field)
		{
			var armament = new ArmamentInfo();
			typeof(OpenRA.Traits.TraitInfo).GetField("InstanceName").SetValue(armament, instance);
			var method = typeof(LegacyMapRuleCompatibility).GetMethod("WeaponArmaments", BindingFlags.Static | BindingFlags.NonPublic);
			var selected = (IEnumerable<ArmamentInfo>)method.Invoke(null, new object[] { new ActorInfo("test", armament), field });
			Assert.That(selected, Is.EqualTo(new[] { armament }));
		}

		[Test] public void ActorNumbersBecomeMapLocalOverrides()
		{
			var actor = new ActorInfo("amcv", new HealthInfo(), new ValuedInfo(), new MobileInfo());
			var result = LegacyMapRuleCompatibility.ConvertActor(actor, Ini("[AMCV]\nStrength=1200\nCost=2000\nSpeed=7\n").GetSection("AMCV"));
			var text = new MiniYaml(null, result).ToLines("amcv");
			Assert.That(string.Join("\n", text), Does.Contain("HP: 1200"));
			Assert.That(string.Join("\n", text), Does.Contain("Cost: 2000"));
			Assert.That(string.Join("\n", text), Does.Contain("Speed: 84"));
		}
		[Test] public void DecimalSpeedAndCivilianCostAreBoundedAndConverted()
		{
			var actor = new ActorInfo("ttnk", new MobileInfo(), new ValuedInfo());
			var result = LegacyMapRuleCompatibility.ConvertActor(actor, Ini("[TTNK]\nSpeed=6.5\nCost=9999999").GetSection("TTNK"));
			Assert.That(string.Join("\n", new MiniYaml(null, result).ToLines("ttnk")), Does.Contain("Speed: 78").And.Contain("Cost: 9999999"));
		}

		[Test] public void RepeatedTraitFieldsMergeWithoutDuplicateNodes()
		{
			var actor = new ActorInfo("caoild", new CashTricklerInfo());
			var result = LegacyMapRuleCompatibility.ConvertActor(actor, Ini("[CAOILD]\nProduceCashAmount=40\nProduceCashDelay=110").GetSection("CAOILD"));
			Assert.That(result.Count, Is.EqualTo(1));
			Assert.That(string.Join("\n", new MiniYaml(null, result).ToLines("caoild")), Does.Contain("Amount: 40").And.Contain("Interval: 183"));
		}

		[Test] public void IniFieldsAreCaseInsensitive()
		{
			var actor = new ActorInfo("amcv", new HealthInfo());
			var result = LegacyMapRuleCompatibility.ConvertActor(actor, Ini("[AMCV]\nstrength=1200").GetSection("AMCV"));
			Assert.That(string.Join("\n", new MiniYaml(null, result).ToLines("amcv")), Does.Contain("HP: 1200"));
		}

		static Map BareMap(params ActorInfo[] actors)
		{
			var map = (Map)FormatterServices.GetUninitializedObject(typeof(Map));
			var rules = new Ruleset(actors.ToDictionary(a => a.Name), new Dictionary<string, WeaponInfo>(), null, null, null, null, null);
			typeof(Map).GetProperty(nameof(Map.Rules)).SetValue(map, rules);
			return map;
		}

		[Test] public void UnknownActorFieldsHaveIndividualChineseFallbackReports()
		{
			var map = BareMap(new ActorInfo("dog", new HealthInfo(), new HitShapeInfo()));
			var report = LegacyMapRuleCompatibility.Apply(map, Ini("[DOG]\nStrength=150\nLocomotor={legacy}\nImage=UNAVAILABLE"), Array.Empty<string>());
			Assert.That(report, Has.Count.EqualTo(3));
			Assert.That(report.Single(r => r.Contains("Locomotor=")), Does.Contain("兼容回退"));
			Assert.That(report.Single(r => r.Contains("Image=")), Does.Contain("兼容回退"));
			Assert.That(map.Rules.Actors["dog"].TraitInfo<HealthInfo>().HP, Is.Not.EqualTo(150), "Source defaults must stay immutable");
			Assert.That(map.RuleDefinitions.Nodes.Single().Value.Nodes.Single().Value.Nodes.Single().Value.Value, Is.EqualTo("150"));
		}

		[Test] public void UnsupportedCriticalScriptsCannotBecomeDefaults()
		{
			var map = BareMap(new ActorInfo("dog", new HealthInfo(), new HitShapeInfo()));
			Assert.Throws<InvalidDataException>(() => LegacyMapRuleCompatibility.Apply(map, Ini("[DOG]\nStrength=150\n[Actions]\n01000000=1,999,0"), Array.Empty<string>()));
			Assert.That(map.RuleDefinitions, Is.Null, "No partial rule changes before script validation succeeds");
		}

		[Test] public void ExactWeaponChangesRebindAllUsersAndPreserveArmorDictionary()
		{
			var armament = new ArmamentInfo();
			typeof(ArmamentInfo).GetField(nameof(ArmamentInfo.Weapon)).SetValue(armament, "TestGun");
			var weapon = new WeaponInfo();
			var damage = new SpreadDamageWarhead();
			damage.Versus.Add("Heavy", 80);
			weapon.Warheads.Add(damage);
			var map = (Map)FormatterServices.GetUninitializedObject(typeof(Map));
			typeof(Map).GetProperty(nameof(Map.Rules)).SetValue(map, new Ruleset(new Dictionary<string, ActorInfo> { ["tank"] = new ActorInfo("tank", armament) },
				new Dictionary<string, WeaponInfo> { ["testgun"] = weapon }, null, null, null, null, null));
			var report = LegacyMapRuleCompatibility.Apply(map, Ini("[TestGun]\nDamage=55\nROF=15\nRange=12.5"), Array.Empty<string>());
			var yaml = string.Join("\n", map.WeaponDefinitions.ToLines("Weapons"));
			Assert.That(yaml, Does.Contain("Damage: 55").And.Contain("Range: 12800").And.Contain("ReloadDelay: 25").And.Contain("Heavy: 80"));
			Assert.That(string.Join("\n", map.RuleDefinitions.ToLines("Rules")), Does.Contain("Weapon: legacy-custom-testgun"));
			Assert.That(damage.Damage, Is.EqualTo(0));
			Assert.That(report.Any(r => r.Contains("模板")), Is.True);
		}

		[Test] public void ExtremeCrateSpawnCountsAreRejectedWithoutPublishingRules()
		{
			var map = BareMap(new ActorInfo("crate"));
			Assert.Throws<InvalidDataException>(() => LegacyMapRuleCompatibility.Apply(map, Ini("[Powerups]\nMoney=2147483647,MONEY,yes,1000"), Array.Empty<string>()));
			Assert.That(map.RuleDefinitions, Is.Null);
		}

		[Test] public void TechBuildingPowerOverrideCanAddExistingEnginePowerTrait()
		{
			var actor = new ActorInfo("caoutp", new BuildingInfo());
			var result = LegacyMapRuleCompatibility.ConvertActor(actor, Ini("[CAOUTP]\nPower=-60").GetSection("CAOUTP"));
			Assert.That(string.Join("\n", new MiniYaml(null, result).ToLines("caoutp")), Does.Contain("Power:").And.Contain("Amount: -60"));
		}

		[Test] public void UnknownSuperweaponCrateRewardBecomesCashWithExplicitReport()
		{
			var cash = (OpenRA.Traits.TraitInfo)Activator.CreateInstance(typeof(CrateActionInfo).Assembly.GetType("OpenRA.Mods.Common.Traits.GiveCashCrateActionInfo"), true);
			var map = BareMap(new ActorInfo("crate", cash));
			var report = LegacyMapRuleCompatibility.Apply(map, Ini("[Powerups]\nMoney=20,MONEY,yes,2000\nICBM=5,CHEMISLE,yes"), Array.Empty<string>());
			var yaml = string.Join("\n", map.RuleDefinitions.ToLines("Rules"));
			Assert.That(yaml, Does.Contain("SelectionShares: 25").And.Contain("Amount: 2000"));
			Assert.That(report.Single(r => r.Contains("ICBM=")), Does.Contain("金钱奖励").And.Contain("5"));
		}

		[TestCase("yes", "")]
		[TestCase("no", "cash")]
		[TestCase("other", null)]
		public void ImportedPowerupWaterFlagControlsCashFallback(string flag, string expected)
		{
			var napalm = new OpenRA.Mods.RA2.Traits.Ra2ScriptedCrateActionInfo();
			typeof(OpenRA.Traits.TraitInfo).GetField("InstanceName").SetValue(napalm, "napalm");
			var map = BareMap(new ActorInfo("crate", napalm));
			LegacyMapRuleCompatibility.Apply(map, Ini($"[Powerups]\nNapalm=7,<none>,{flag},600"), Array.Empty<string>());

			var action = map.RuleDefinitions.Nodes.Single().Value.Nodes.Single(n => n.Key == "Ra2ScriptedCrateAction@napalm");
			Assert.That(action.Value.Nodes.Single(n => n.Key == "SelectionShares").Value.Value, Is.EqualTo("7"));
			var fallback = action.Value.Nodes.SingleOrDefault(n => n.Key == "WaterFallbackReward");
			if (expected == null)
				Assert.That(fallback, Is.Null);
			else
				Assert.That(fallback.Value.Value, Is.EqualTo(expected));
		}

		[Test]
		public void ImportedOreCrateWeightDoesNotBecomeCash()
		{
			var ore = new OpenRA.Mods.RA2.Traits.Ra2ScriptedCrateActionInfo();
			typeof(OpenRA.Traits.TraitInfo).GetField("InstanceName").SetValue(ore, "ore");
			var cash = (OpenRA.Traits.TraitInfo)Activator.CreateInstance(typeof(CrateActionInfo).Assembly.GetType("OpenRA.Mods.Common.Traits.GiveCashCrateActionInfo"), true);
			var map = BareMap(new ActorInfo("crate", ore, cash));
			LegacyMapRuleCompatibility.Apply(map, Ini("[Powerups]\nMoney=20,MONEY,yes,2000\nTiberium=5,<none>,no"), Array.Empty<string>());

			var yaml = string.Join("\n", map.RuleDefinitions.ToLines("Rules"));
			Assert.That(yaml, Does.Contain("Ra2ScriptedCrateAction@ore:").And.Contain("SelectionShares: 5"));
			Assert.That(yaml, Does.Contain("SelectionShares: 20").And.Not.Contain("SelectionShares: 25"));
		}

		[TestCase("2.5", "2c512")]
		[TestCase("0.1", "0c100")]
		[TestCase("0", "0c0")]
		public void ImportedCrateRadiusOverridesCloakRadius(string radius, string expected)
		{
			var cloak = new OpenRA.Mods.RA2.Traits.Ra2ScriptedCrateActionInfo();
			typeof(OpenRA.Traits.TraitInfo).GetField("InstanceName").SetValue(cloak, "cloak");
			var map = BareMap(new ActorInfo("crate", cloak));
			LegacyMapRuleCompatibility.Apply(map, Ini($"[General]\nCrateRadius={radius}"), Array.Empty<string>());

			var yaml = string.Join("\n", map.RuleDefinitions.ToLines("Rules"));
			Assert.That(yaml, Does.Contain("Ra2ScriptedCrateAction@cloak:").And.Contain($"CloakRadius: {expected}"));
		}

		[Test]
		public void ImportedCratePopulationOverridesStartupBounds()
		{
			var spawner = new CrateSpawnerInfo();
			FieldLoader.Load(spawner, new MiniYaml(null, new[] { new MiniYamlNode("InitialCratesPerHuman", "true") }));
			var map = BareMap(new ActorInfo("world", spawner));
			LegacyMapRuleCompatibility.Apply(map, Ini("[CrateRules]\nCrateMinimum=4\nCrateMaximum=2\nCrateRegen=1.5"), Array.Empty<string>());

			var yaml = string.Join("\n", map.RuleDefinitions.ToLines("Rules"));
			Assert.That(yaml, Does.Contain("CrateSpawner:").And.Contain("Minimum: 4").And.Contain("Maximum: 2").And.Contain("RetailCrateRegen: 1.5"));
		}

		[Test]
		public void ImportedCrateRadiusAppliesToAllRetailAreaBonuses()
		{
			var modifiers = new[] { "armor", "speed", "firepower" }.Select(instance =>
			{
				var trait = new GrantExternalConditionCrateActionInfo();
				typeof(OpenRA.Traits.TraitInfo).GetField("InstanceName").SetValue(trait, instance);
				return (OpenRA.Traits.TraitInfo)trait;
			});
			var veteran = (OpenRA.Traits.TraitInfo)Activator.CreateInstance(
				typeof(CrateActionInfo).Assembly.GetType("OpenRA.Mods.Common.Traits.LevelUpCrateActionInfo"), true);
			var map = BareMap(new ActorInfo("crate", modifiers.Append(veteran).ToArray()));
			LegacyMapRuleCompatibility.Apply(map, Ini("[CrateRules]\nCrateRadius=2.5\n[General]\nCrateRadius=1\n[Powerups]\nVeteran=5,VETERAN,yes,1"), Array.Empty<string>());

			var crate = MiniYaml.Merge(new IReadOnlyCollection<MiniYamlNode>[] { map.RuleDefinitions.Nodes }).Single(n => n.Key == "crate");
			foreach (var action in new[] { "GrantExternalConditionCrateAction@armor", "GrantExternalConditionCrateAction@speed",
				"GrantExternalConditionCrateAction@firepower", "LevelUpCrateAction" })
			{
				var nodes = crate.Value.Nodes.Single(n => n.Key == action).Value.Nodes;
				Assert.That(nodes.Single(n => n.Key == "Range").Value.Value, Is.EqualTo("2c512"));
				if (action == "LevelUpCrateAction")
					Assert.That(nodes.Single(n => n.Key == "SelectionShares").Value.Value, Is.EqualTo("5"));
			}
		}

		[Test] public void FactoryBonusAppliesOnlyWithOwnedFactoryPrerequisiteAndMatchingQueue()
		{
			var buildable = new BuildableInfo(); buildable.Queue.Add("Vehicle");
			var map = BareMap(new ActorInfo("gaorep", new BuildingInfo()), new ActorInfo("tank", buildable), new ActorInfo("civilian"));
			var report = LegacyMapRuleCompatibility.Apply(map, Ini("[GAOREP]\nFactoryPlant=yes\nUnitsCostBonus=0.65"), Array.Empty<string>());
			var yaml = string.Join("\n", map.RuleDefinitions.ToLines("Rules"));
			Assert.That(yaml, Does.Contain("Multiplier: 65").And.Contain("Prerequisites: legacy-factory-gaorep").And.Contain("RequiresCondition: !build-incomplete && !lowpower"));
			Assert.That(map.RuleDefinitions.Nodes.Any(n => n.Key == "civilian"), Is.False);
			Assert.That(report.Single(r => r.Contains("UnitsCostBonus=")), Does.Contain("65%"));
		}

		[TestCase("FactoryPlant=no")]
		[TestCase("FactoryPlant=no\nUnitsCostBonus=0.65")]
		public void DisabledFactoryPlantRevokesNativeDiscount(string fields)
		{
			var provider = new ProvidesPrerequisiteInfo();
			typeof(ProvidesPrerequisiteInfo).GetField(nameof(ProvidesPrerequisiteInfo.Prerequisite)).SetValue(provider, "legacy-factory-naindp");
			var map = BareMap(new ActorInfo("naindp", new BuildingInfo(), provider));
			LegacyMapRuleCompatibility.Apply(map, Ini("[NAINDP]\n" + fields), Array.Empty<string>());
			Assert.That(map.RuleDefinitions, Is.Not.Null);
			Assert.That(string.Join("\n", map.RuleDefinitions.ToLines("Rules")), Does.Contain("-ProvidesPrerequisite@LegacyFactory:"));
		}

		[Test] public void ImportedIndustrialDiscountUsesNativeModifierIdentity()
		{
			var buildable = new BuildableInfo(); buildable.Queue.Add("Vehicle");
			var map = BareMap(new ActorInfo("naindp", new BuildingInfo()), new ActorInfo("tank", buildable));
			LegacyMapRuleCompatibility.Apply(map, Ini("[NAINDP]\nFactoryPlant=yes\nUnitsCostBonus=0.65"), Array.Empty<string>());
			var yaml = string.Join("\n", map.RuleDefinitions.ToLines("Rules"));
			Assert.That(yaml, Does.Contain("ProductionCostMultiplier@LegacyFactorynaindpUnitsCostBonus:").And.Contain("Multiplier: 65").And.Contain("Prerequisites: legacy-factory-naindp"));
		}

		[Test] public void GeneralParachuteDropHasBoundedExactUnitCount()
		{
			var power = new ParatroopersPowerInfo();
			typeof(SupportPowerInfo).GetField(nameof(SupportPowerInfo.OrderName)).SetValue(power, "AmericanParatroopers");
			var map = BareMap(new ActorInfo("gaairc", power), new ActorInfo("e1"));
			var report = LegacyMapRuleCompatibility.Apply(map, Ini("[General]\nAmerParaDropInf=E1\nAmerParaDropNum=10"), Array.Empty<string>());
			var items = map.RuleDefinitions.Nodes.Single().Value.Nodes.Single().Value.Nodes.Single().Value.Value.Split(',');
			Assert.That(items, Has.Length.EqualTo(10));
			Assert.That(items.All(i => i.Trim() == "e1"), Is.True);
			Assert.That(report.Count, Is.EqualTo(2));
		}

		[Test] public void GenericParadroppingUsesKnownAmericanRadarDonorAndSourceFactionUnits()
		{
			var donor = new ParatroopersPowerInfo();
			typeof(SupportPowerInfo).GetField(nameof(SupportPowerInfo.OrderName)).SetValue(donor, "AmericanParatroopers");
			var map = BareMap(new ActorInfo("amradr", donor), new ActorInfo("naradr"), new ActorInfo("e2"));
			var report = LegacyMapRuleCompatibility.Apply(map, Ini("[NARADR]\nSuperWeapon=ParaDropSpecial\n[General]\nSovParaDropInf=E2\nSovParaDropNum=9"), Array.Empty<string>());
			var power = map.RuleDefinitions.Nodes.First(n => n.Key == "naradr").Value.Nodes.Single();
			Assert.That(power.Key, Is.EqualTo("ParatroopersPower"));
			Assert.That(power.Value.Nodes.Single(n => n.Key == "DropItems").Value.Value.Split(','), Has.Length.EqualTo(9));
			Assert.That(report.Single(r => r.Contains("SuperWeapon=")), Does.Contain("对应支援能力"));
		}

		[Test] public void OffMapScenarioMarkersDoNotPermitOffMapUnitsOrPlayerSpawns()
		{
			var marker = new ActorInfo("waypoint"); var cell = new CPos(-4, 100);
			Assert.That(ThirdPartyMapAdmission.AllowsOffMapScenarioWaypoint(marker, cell, true), Is.True);
			Assert.That(ThirdPartyMapAdmission.AllowsOffMapScenarioWaypoint(marker, cell, false), Is.False);
			Assert.That(ThirdPartyMapAdmission.AllowsOffMapScenarioWaypoint(new ActorInfo("waypoint", new MobileInfo()), cell, true), Is.False);
			Assert.That(ThirdPartyMapAdmission.AllowsOffMapScenarioWaypoint(new ActorInfo("mpspawn"), cell, true), Is.False);
			Assert.That(ThirdPartyMapAdmission.AllowsOffMapScenarioWaypoint(new ActorInfo("e1"), cell, true), Is.False);
			Assert.That(ThirdPartyMapAdmission.AllowsOffMapScenarioWaypoint(marker, new CPos(0, 0, 1), true), Is.False);
		}

		[Test] public void SparseTerrainRecordsRetainBoundsAndRejectTruncation()
		{
			var record = Enumerable.Range(0, 11).Select(i => (byte)i).ToArray();
			var lzo = new byte[] { 28 }.Concat(record).Concat(new byte[] { 17, 0, 0 }).ToArray();
			var packed = new byte[] { (byte)lzo.Length, 0, 11, 0 }.Concat(lzo).ToArray();
			Assert.That(ThirdPartyMapCompression.UnpackTileRecords(packed, 2), Is.EqualTo(record));
			Assert.Throws<InvalidDataException>(() => ThirdPartyMapCompression.UnpackTileRecords(packed[..^1], 2));
			Assert.Throws<InvalidDataException>(() => ThirdPartyMapCompression.UnpackTileRecords(packed, 0));
			var malformed = packed.ToArray(); malformed[2] = 10;
			Assert.Throws<InvalidDataException>(() => ThirdPartyMapCompression.UnpackTileRecords(malformed, 2));
		}

		[Test] public void ExpansionOverlayInferenceRequiresAnIdenticalSharedTable()
		{
			var baseline = Ini("[OverlayTypes]\n0=GASAND\n1=WCRATE");
			var expanded = Ini("[OverlayTypes]\n0=GASAND\n1=WCRATE\n2=GAFWLL");
			Assert.That(LegacyMapOverlayCompatibility.UsesExpansionOverlayTail(baseline, expanded, new[] { 0, 2 }), Is.True);
			Assert.That(LegacyMapOverlayCompatibility.UsesExpansionOverlayTail(baseline, expanded, new[] { 0, 1 }), Is.False);
			Assert.That(LegacyMapOverlayCompatibility.UsesExpansionOverlayTail(baseline, expanded, new[] { 3 }), Is.False);
			Assert.That(LegacyMapOverlayCompatibility.UsesExpansionOverlayTail(baseline, Ini("[OverlayTypes]\n0=NAWALL\n1=WCRATE\n2=GAFWLL"), new[] { 2 }), Is.False);
		}

		[Test] public void TransferredIronCurtainUsesRecipientIdleAnimation()
		{
			var map = BareMap(new ActorInfo("nairon", new GrantExternalConditionPowerInfo()), new ActorInfo("cafrmb"));
			LegacyMapRuleCompatibility.Apply(map, Ini("[CAFRMB]\nSuperWeapon=IronCurtainSpecial"), Array.Empty<string>());
			var power = map.RuleDefinitions.Nodes.Single(n => n.Key == "cafrmb").Value.Nodes.Single();
			Assert.That(power.Value.Nodes.Single(n => n.Key == "Sequence").Value.Value, Is.EqualTo("idle"));
		}

		[Test] public void SourceGrowthAndVisceroidFlagsHaveExplicitCompatibleAdaptations()
		{
			var report = LegacyMapRuleCompatibility.ValidateSpecialFlags(Ini("[SpecialFlags]\nTiberiumGrows=yes\nVisceroids=yes").GetSection("SpecialFlags"));
			Assert.That(report, Has.Count.EqualTo(2));
			Assert.That(report.All(r => r.Contains("兼容改写")), Is.True);
			Assert.Throws<InvalidDataException>(() => LegacyMapRuleCompatibility.ValidateSpecialFlags(Ini("[SpecialFlags]\nVisceroids=oops").GetSection("SpecialFlags")));
		}

		[Test] public void TemplateSerializationPreservesAbsentConditionAndRangeDefaults()
		{
			var serialize = typeof(LegacyMapRuleCompatibility).GetMethod("SerializeFields", BindingFlags.Static | BindingFlags.NonPublic);
			var power = (MiniYaml)serialize.Invoke(null, new object[] { Activator.CreateInstance(typeof(OpenRA.Mods.Cnc.Traits.ChronoshiftableInfo).Assembly.GetType("OpenRA.Mods.Cnc.Traits.ChronoshiftPowerInfo", true), true) });
			Assert.That(power.Nodes.Any(n => n.Key == "RequiresCondition"), Is.False);
			var damage = (MiniYaml)serialize.Invoke(null, new object[] { new SpreadDamageWarhead() });
			Assert.That(damage.Nodes.Any(n => n.Key == "Range"), Is.False);
			Assert.That(damage.Nodes.Any(n => n.Key == "InvalidTargets"), Is.False, "Empty target bitsets keep their valid default");
			Assert.That(damage.Nodes.Any(n => n.Key == "Damage"), Is.True, "Non-null zero defaults remain serialized");
		}

		[Test] public void NegativeLegacyRangeSentinelRetainsExistingWeaponRangeWithReport()
		{
			var map = (Map)FormatterServices.GetUninitializedObject(typeof(Map));
			var weapon = new WeaponInfo();
			typeof(WeaponInfo).GetField(nameof(WeaponInfo.Range)).SetValue(weapon, new WDist(4096));
			typeof(Map).GetProperty(nameof(Map.Rules)).SetValue(map, new Ruleset(new Dictionary<string, ActorInfo>(), new Dictionary<string, WeaponInfo> { ["aswlauncher"] = weapon }, null, null, null, null, null));
			var report = LegacyMapRuleCompatibility.Apply(map, Ini("[ASWLauncher]\nRange=-2"), Array.Empty<string>());
			Assert.That(map.WeaponDefinitions.Nodes.Single().Value.Nodes.Single(n => n.Key == "Range").Value.Value, Is.EqualTo("4c0"));
			Assert.That(report.Single(r => r.Contains("Range=")), Does.Contain("兼容回退").And.Contain("4096"));
		}

		[Test] public void FactoryRuleExpansionStopsAtBoundBeforePublishingPartialMapRules()
		{
			var actors = new List<ActorInfo>();
			for (var i = 0; i < 200; i++) { var build = new BuildableInfo(); build.Queue.Add("Building"); actors.Add(new ActorInfo("building" + i, build)); }
			for (var i = 0; i < 50; i++) actors.Add(new ActorInfo("factory" + i, new BuildingInfo()));
			var map = BareMap(actors.ToArray());
			var source = string.Join("\n", Enumerable.Range(0, 50).Select(i => "[factory" + i + "]\nFactoryPlant=yes\nBuildingsCostBonus=0.65"));
			var error = Assert.Throws<InvalidDataException>(() => LegacyMapRuleCompatibility.Apply(map, Ini(source), Array.Empty<string>()));
			Assert.That(error.Message, Does.Contain("8192"));
			Assert.That(map.RuleDefinitions, Is.Null);
		}

		[TestCase("-1")][TestCase("2147483647")][TestCase("oops")]
		public void InvalidHealthIsRejectedBeforeRuleAllocation(string value)
		{
			var actor = new ActorInfo("amcv", new HealthInfo());
			Assert.Throws<InvalidDataException>(() => LegacyMapRuleCompatibility.ConvertActor(actor, Ini("[AMCV]\nStrength=" + value).GetSection("AMCV")));
		}
	}
}

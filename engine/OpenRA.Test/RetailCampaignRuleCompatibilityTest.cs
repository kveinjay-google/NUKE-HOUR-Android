#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is
 * made available under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version.
 */
#endregion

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
	public sealed class RetailCampaignRuleCompatibilityTest
	{
		static IniFile Ini(string text) => new(new MemoryStream(Encoding.UTF8.GetBytes(text)));
		static Map MapWith(params ActorInfo[] actors)
		{
			var map = (Map)FormatterServices.GetUninitializedObject(typeof(Map));
			typeof(Map).GetProperty(nameof(Map.Rules)).SetValue(map,
				new Ruleset(actors.ToDictionary(a => a.Name), new Dictionary<string, WeaponInfo>(), null, null, null, null, null));
			return map;
		}

		[Test]
		public void BrainWashUsesAllocatedFootBoundsWithoutChangingDefaultLocomotor()
		{
			var foot = new LocomotorInfo();
			var mission = RetailCampaignCatalog.Resolve("mapsmd03.mix", "sov03umd.map");
			var other = RetailCampaignCatalog.Resolve("maps02.mix", "sov03u.map");
			var map = MapWith(new ActorInfo("world", foot));
			RetailCampaignRuleCompatibility.Apply(map, Ini(""), null, mission.Id);
			var rules = string.Join("\n", map.RuleDefinitions.ToLines("Rules"));
			Assert.That(rules, Does.Contain("Locomotor@FOOT:").And.Contain("AllowOutsidePlayableBounds: true"));
			Assert.That(foot.AllowOutsidePlayableBounds, Is.False);
			Assert.That(mission.CompatibilityRevision, Is.GreaterThan(13));

			var otherMap = MapWith(new ActorInfo("world", foot));
			RetailCampaignRuleCompatibility.Apply(otherMap, Ini(""), null, other.Id);
			Assert.That(otherMap.RuleDefinitions.ToLines("Rules"), Has.None.Contains("AllowOutsidePlayableBounds"));
		}

		[Test]
		public void CampaignObjectiveOverridesAreLocalAndDoNotChangeDefaultActors()
		{
			var actor = new ActorInfo("napsis", new BuildingInfo(), new HealthInfo(), new HitShapeInfo(), new CaptureManagerInfo());
			var map = MapWith(actor);
			RetailCampaignRuleCompatibility.Apply(map, Ini("[NAPSYB]\nStrength=2345\nCapturable=true\n"), null);
			var text = string.Join("\n", map.RuleDefinitions.ToLines("Rules"));
			Assert.That(text, Does.Contain("napsis:").And.Contain("HP: 2345").And.Contain("Types: building"));
			Assert.That(actor.TraitInfo<HealthInfo>().HP, Is.Not.EqualTo(2345));
			Assert.That(actor.HasTraitInfo<CapturableInfo>(), Is.False);
		}

		[TestCase("", null, 6000)]
		[TestCase("", "[ParaDropSpecial]\nRechargeTime=5\n", 7500)]
		[TestCase("[ParaDropSpecial]\nRechargeTime=4.5 ; mission override\n", "[ParaDropSpecial]\nRechargeTime=5\n", 6750)]
		public void HollywoodAirportConvertsAuthoredParatrooperPower(string missionOverride, string retailRules, int interval)
		{
			var donor = new ParatroopersPowerInfo();
			var airport = new ActorInfo("cala05", new BuildingInfo(), new CaptureManagerInfo());
			var map = MapWith(airport, new ActorInfo("amradr", donor));
			RetailCampaignRuleCompatibility.Apply(map,
				Ini("[CALA05]\nCapturable=yes\nSuperWeapon=ParaDropSpecial\n" + missionOverride), retailRules == null ? null : Ini(retailRules));
			var rules = string.Join("\n", map.RuleDefinitions.ToLines("Rules"));
			Assert.That(rules, Does.Contain("Types: building").And.Contain("ParatroopersPower:")
				.And.Contain("OrderName: AlliedParatroopers").And.Contain($"ChargeInterval: {interval}"));
			Assert.That(airport.HasTraitInfo<ParatroopersPowerInfo>(), Is.False);
		}

		[Test]
		public void CampaignLandingCraftCompatibilityDoesNotChangeDefaultTransportRules()
		{
			var cargo = new CargoInfo();
			var map = MapWith(new ActorInfo("sapc", cargo), new ActorInfo("htk", new CargoInfo()));
			RetailCampaignRuleCompatibility.Apply(map, Ini("[Basic]\nName=Landing"), null);
			var text = string.Join("\n", map.RuleDefinitions.ToLines("Rules"));
			Assert.That(text, Does.Contain("sapc:").And.Contain("AllowEmptyTransports: true").And.Not.Contain("htk:"));
			Assert.That(cargo.AllowEmptyTransports, Is.False);
		}

		[Test]
		public void CampaignKirovBoundaryFixDoesNotChangeSkirmishOrOtherAircraft()
		{
			var aircraft = new AircraftInfo();
			var map = MapWith(new ActorInfo("zep", aircraft), new ActorInfo("disk", new AircraftInfo()));
			RetailCampaignRuleCompatibility.Apply(map, Ini("[Basic]\nName=Bridge"), null);
			var text = string.Join("\n", map.RuleDefinitions.ToLines("Rules"));
			Assert.That(text, Does.Contain("zep:").And.Contain("RepulsionUsesAllocatedMapBounds: true").And.Not.Contain("disk:"));
			Assert.That(aircraft.RepulsionUsesAllocatedMapBounds, Is.False);
		}

		[Test]
		public void CampaignCratesDoNotExpireOrSpawnRandomly()
		{
			var crate = new CrateInfo();
			typeof(CrateInfo).GetField(nameof(CrateInfo.Duration)).SetValue(crate, 6000);
			var map = MapWith(new ActorInfo("crate", crate), new ActorInfo("world", new CrateSpawnerInfo()));
			RetailCampaignRuleCompatibility.Apply(map, Ini("[Basic]\nName=Crates"), null);
			var rules = string.Join("\n", map.RuleDefinitions.ToLines("Rules"));
			Assert.That(rules, Does.Contain("crate:").And.Contain("Duration: 0").And.Contain("-CrateSpawner:"));
			Assert.That(crate.Duration, Is.EqualTo(6000));
		}

		[Test]
		public void CampaignTowerUsesImportedWeaponValuesAndExistingTeslaChargeMechanism()
		{
			var map = MapWith(new ActorInfo("capars01", new BuildingInfo(), new HealthInfo(), new HitShapeInfo(), new PowerInfo()));
			RetailCampaignRuleCompatibility.Apply(map, Ini("[CAPARS01]\nPrimary=EiffelBolt\nStrength=30000\n"),
				Ini("[EiffelBolt]\nDamage=1234\nROF=30\nRange=17\n"));
			var rules = string.Join("\n", map.RuleDefinitions.ToLines("Rules"));
			var weapons = string.Join("\n", map.WeaponDefinitions.ToLines("Weapons"));
			Assert.That(rules, Does.Contain("Weapon: campaign-eiffelbolt").And.Contain("Condition: charged").And.Contain("AttackOmni:"));
			Assert.That(weapons, Does.Contain("AssaultBolt:").And.Contain("HitTargetActor: true"));
			Assert.That(weapons, Does.Contain("Damage: 1234").And.Contain("ReloadDelay: 50").And.Contain("Range: 17c0"));
		}
	}
}

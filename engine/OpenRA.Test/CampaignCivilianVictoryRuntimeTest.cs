// Copyright (c) The OpenRA Developers and Contributors
// This file is part of OpenRA, distributed under the GNU GPL version 3 or later.

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Missions;
using OpenRA.Mods.RA2.Traits;

namespace OpenRA.Test
{
	public partial class ChronoInfantryTemporalRuntimeTest
	{
		[TestCase("soviet-07", true)]
		[TestCase("allied-01", false)]
		[TestCase("yr-soviet-07", false)]
		public void CampaignArmyDestroyedAppliesCivilianCompatibilityOnlyToSoviet07(string mission, bool excluded)
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var civilian = Create("campaigncivilian", new CPos(5, 5), enemy);
			var soldier = Create("campaignunit", new CPos(8, 5), enemy);
			var runtime = CampaignRuntime("1,9,0,1", "1,56,0,7,0,0,0,0,A");
			SetCivilianVictoryMission(runtime, mission);
			((IniFile)typeof(RetailCampaignRuntime).GetField("missionIni", CampaignPrivate).GetValue(runtime))
				.Load(new MemoryStream(Encoding.UTF8.GetBytes("[campaigncivilian]\nCivilian=yes\nInsignificant=no\nNominal=yes\n")));
			var locals = (HashSet<int>)typeof(RetailCampaignRuntime).GetField("locals", CampaignPrivate).GetValue(runtime);
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(locals, Does.Not.Contain(7), "A remaining soldier must block victory.");
			soldier.Kill(soldier);
			Tick(1);
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(locals.Contains(7), Is.EqualTo(excluded),
				"Only Soviet 07 has the compatibility exception for converted civilians.");
			Assert.That(civilian.IsDead, Is.False);
		}

		[TestCase("yes", "no", false)]
		[TestCase("no", "yes", true)]
		[TestCase("true", null, true)]
		[TestCase("1", null, true)]
		public void CampaignArmyDestroyedRespectsCivilianRuleOverrides(string original, string mapOverride, bool excluded)
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			Create("campaigncivilian", new CPos(8, 5), enemy);
			var runtime = CampaignRuntime("1,9,0,1", "1,56,0,7,0,0,0,0,A");
			SetCivilianVictoryMission(runtime, "soviet-07");
			((IniFile)typeof(RetailCampaignRuntime).GetField("retailRulesIni", CampaignPrivate).GetValue(runtime))
				.Load(new MemoryStream(Encoding.UTF8.GetBytes($"[campaigncivilian]\nCivilian={original}\n")));
			if (mapOverride != null)
				((IniFile)typeof(RetailCampaignRuntime).GetField("missionIni", CampaignPrivate).GetValue(runtime))
					.Load(new MemoryStream(Encoding.UTF8.GetBytes($"[campaigncivilian]\nCivilian={mapOverride}\n")));
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(((HashSet<int>)typeof(RetailCampaignRuntime).GetField("locals", CampaignPrivate).GetValue(runtime)).Contains(7), Is.EqualTo(excluded));
		}

		[TestCase(60, true)]
		[TestCase(61, false)]
		public void CampaignExplicitCivilianPresenceStillObservesLivingCivilians(int opcode, bool expected)
		{
			var runtime = CampaignRuntime($"1,{opcode},2,1,campaigncivilian", "1,56,0,7,0,0,0,0,A");
			SetCivilianVictoryMission(runtime, "soviet-07");
			Create("campaigncivilian", new CPos(8, 5));
			((IniFile)typeof(RetailCampaignRuntime).GetField("missionIni", CampaignPrivate).GetValue(runtime))
				.Load(new MemoryStream(Encoding.UTF8.GetBytes("[campaigncivilian]\nCivilian=yes\n")));
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(((HashSet<int>)typeof(RetailCampaignRuntime).GetField("locals", CampaignPrivate).GetValue(runtime)).Contains(7), Is.EqualTo(expected));
		}

		static void SetCivilianVictoryMission(RetailCampaignRuntime runtime, string mission)
		{
			var info = typeof(RetailCampaignRuntime).GetField("info", CampaignPrivate).GetValue(runtime);
			typeof(RetailCampaignRuntimeInfo).GetField("Mission").SetValue(info, mission);
		}

		[Test]
		public void PrivateSoviet07VictoryKeepsConvertedSnowCiviliansAlive()
		{
			var root = Environment.GetEnvironmentVariable("NUKE_HOUR_CAMPAIGN_AUDIT_ROOT");
			if (string.IsNullOrWhiteSpace(root))
				Assert.Ignore("Set NUKE_HOUR_CAMPAIGN_AUDIT_ROOT to read user-imported campaigns.");

			using var archive = ZipFile.OpenRead(Path.Combine(root, "soviet-07.oramap"));
			using var reader = new StreamReader(archive.GetEntry("mission.ini").Open());
			// Keep the authored country references, events, actions and script. Only alias
			// the three house names and civilian actor type into the headless test world.
			var text = reader.ReadToEnd().Replace("Player House", "Owner")
				.Replace("BadGuy1 House", "Enemy").Replace("Civie1 House", "Neutral");
			var bytes = Encoding.UTF8.GetBytes(text);
			var ini = new IniFile(new MemoryStream(bytes));
			var source = Ra2MissionSource.Parse(new MemoryStream(bytes));
			Assert.That(Ra2MissionHouseReference.Resolve(ini, "14"), Is.EqualTo("Enemy"));
			Assert.That(source.Events["0A7F7830"].Operations.Single().Opcode, Is.EqualTo(9));
			Assert.That(source.Events["0A7F7830"].Operations.Single().Parameters[1], Is.EqualTo("14"));
			Assert.That(source.ScriptTypes["0C178DBC"].Steps.Select(s => (s.Opcode, s.Argument)), Is.EqualTo(new[] { (20, 14) }));
			foreach (var type in new[] { "CIVSF", "CIVSFM", "CIVSTM" })
			{
				Assert.That(ini.GetSection(type).GetValue("Civilian", "no"), Is.EqualTo("yes"));
				Assert.That(ini.GetSection(type).GetValue("Insignificant", "yes"), Is.EqualTo("no"));
			}

			ini.Load(new MemoryStream(Encoding.UTF8.GetBytes("[campaigncivilian]\n" +
				string.Join("\n", ini.GetSection("CIVSF").Select(kv => kv.Key + "=" + kv.Value)) + "\n")));
			var runtime = CampaignRuntime("1,8,0,0", "0");
			SetCivilianVictoryMission(runtime, "soviet-07");
			typeof(RetailCampaignRuntime).GetField("missionIni", CampaignPrivate).SetValue(runtime, ini);
			typeof(RetailCampaignRuntime).GetField("source", CampaignPrivate).SetValue(runtime, source);
			var states = (IDictionary)typeof(RetailCampaignRuntime).GetField("triggers", CampaignPrivate).GetValue(runtime);
			states.Clear();
			foreach (var key in new[] { "0A7F7830", "0C11377C", "0C114D1C" })
				states.Add(key, Activator.CreateInstance(typeof(RetailCampaignRuntime).GetNestedType("TriggerState", BindingFlags.NonPublic), source.Triggers[key]));

			var neutral = world.Players.First(p => p.InternalName == "Neutral");
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var civilian = Create("campaigncivilian", new CPos(5, 5), neutral);
			var soldier = Create("campaignunit", new CPos(8, 5), enemy);
			var team = Activator.CreateInstance(typeof(RetailCampaignRuntime).GetNestedType("TeamScriptState", BindingFlags.NonPublic),
				"0C13F1FC", new List<Actor> { civilian }, source.ScriptTypes["0C178DBC"], null);
			typeof(RetailCampaignRuntime).GetMethod("TickTeamScript", CampaignPrivate).Invoke(runtime, new[] { team });
			Tick(1);
			Assert.That(civilian.Owner, Is.EqualTo(enemy), "Run the actual map's propaganda conversion script.");

			var objectives = new MissionObjectives(owner, new MissionObjectivesInfo());
			owner.PlayerActor.AddTrait(objectives);
			var objective = objectives.Add(owner, "Defend the battle lab", "Primary");
			typeof(RetailCampaignRuntime).GetField("objectives", CampaignPrivate).SetValue(runtime, objectives);
			typeof(RetailCampaignRuntime).GetField("objective", CampaignPrivate).SetValue(runtime, objective);
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(owner.WinState, Is.EqualTo(WinState.Undefined), "Victory stays disabled until the final wave.");
			states["0A7F7830"].GetType().GetField("Enabled").SetValue(states["0A7F7830"], true);
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(states["0C11377C"].GetType().GetField("Enabled").GetValue(states["0C11377C"]), Is.False,
				"The last remaining soldier still blocks victory.");
			soldier.Kill(soldier);
			Tick(1);
			typeof(RetailCampaignRuntime).GetField("ticks", CampaignPrivate).SetValue(runtime, 100);
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(states["0C11377C"].GetType().GetField("Enabled").GetValue(states["0C11377C"]), Is.True,
				"The authored victory chain must enable while converted civilians remain alive.");
			typeof(RetailCampaignRuntime).GetField("ticks", CampaignPrivate).SetValue(runtime, 224);
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(owner.WinState, Is.EqualTo(WinState.Undefined), "Preserve the authored five-second delay.");
			typeof(RetailCampaignRuntime).GetField("ticks", CampaignPrivate).SetValue(runtime, 225);
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(civilian.IsDead, Is.False);
			Assert.That(civilian.Owner, Is.EqualTo(enemy));
			Assert.That(objectives.Objectives[objective].State, Is.EqualTo(ObjectiveState.Completed));
			Assert.That(owner.WinState, Is.EqualTo(WinState.Won));
		}
	}
}

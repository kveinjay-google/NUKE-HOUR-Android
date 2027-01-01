#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is
 * made available under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version.
 */
#endregion

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using OpenRA.Traits;
using OpenRA.Primitives;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.RA2.Content;
using OpenRA.Mods.RA2.Missions;
using OpenRA.Mods.RA2.Traits;

namespace OpenRA.Test
{
	public partial class ChronoInfantryTemporalRuntimeTest
	{
		static readonly BindingFlags CampaignPrivate = BindingFlags.Instance | BindingFlags.NonPublic;

		[Test]
		public void MapOverlayRegistryMayRepeatRetailOrderWithoutChangingIndices()
		{
			static IniFile Registry(string rows) => new(new MemoryStream(Encoding.UTF8.GetBytes("[OverlayTypes]\n" + rows)));

			var retail = Registry("1=GASAND\n3=GAWALL\n");
			var duplicate = Registry("10=gasand\n30=GAWALL\n");
			var reordered = Registry("1=GAWALL\n3=GASAND\n");
			Assert.That(LegacyMapOverlayCompatibility.ResolveIndex(retail, retail, duplicate, 1),
				Is.EqualTo(LegacyMapOverlayCompatibility.ResolveIndex(retail, retail, Registry(""), 1)));
			Assert.Throws<InvalidDataException>(() => LegacyMapOverlayCompatibility.ResolveIndex(retail, retail, reordered, 1));
		}

		[TestCase(0, false)]
		[TestCase(1, true)]
		[TestCase(2, true)]
		[TestCase(3, true)]
		[TestCase(4, false)]
		public void MapWithOnlyAnActiveSpotlightNeedsScenarioRuntime(int mode, bool expected)
		{
			var ini = $"[Structures]\n0=Neutral,CAFARM06,256,142,127,64,None,1,0,1,0,{mode}\n";
			using var stream = new MemoryStream(Encoding.UTF8.GetBytes(ini));
			Assert.That(LegacyMapScenarioCompatibility.NeedsRuntime(new IniFile(stream)), Is.EqualTo(expected));
		}

		[TestCase(0, 1, true, false)]
		[TestCase(1, 1, true, true)]
		[TestCase(1, 2, true, false)]
		[TestCase(2, 1, true, false)]
		[TestCase(2, 2, true, true)]
		[TestCase(3, 1, false, false)]
		[TestCase(3, 1, true, true)]
		public void CampaignSpotlightActionAndEventRespectModeAndDiplomacy(int mode, int distance, bool hostile, bool detected)
		{
			var light = Create("building", new CPos(8, 5));
			var enemy = world.Players.Single(p => p.InternalName == "Enemy");
			var targetCell = new CPos(8, 5 - distance);
			var target = Create("campaignunit", targetCell, hostile ? enemy : owner);
			Tick(1);

			var runtime = CampaignRuntime("1,35,0,0", $"2,52,0,{mode},0,0,0,0,A,56,0,7,0,0,0,0,A", "Owner");
			var fields = typeof(RetailCampaignRuntime);
			var ini = "[General]\nSpotlightSpeed=0\nSpotlightMovementRadius=1024\nSpotlightLocationRadius=2048\n" +
				"[Structures]\n0=Owner,building,256,8,5,0,None,0,0,0,0,1\n";
			fields.GetField("missionIni", CampaignPrivate).SetValue(runtime, new IniFile(new MemoryStream(Encoding.UTF8.GetBytes(ini))));
			fields.GetMethod("InitializeSpotlights", CampaignPrivate).Invoke(runtime,
				new object[] { new Dictionary<string, Actor> { { "Structures@0", light } } });
			AttachCampaignActor(runtime, light);

			var state = ((IDictionary)fields.GetField("triggers", CampaignPrivate).GetValue(runtime))["T"];
			state.GetType().GetField("Repeat").SetValue(state, true);
			var source = (Ra2MissionSource)fields.GetField("source", CampaignPrivate).GetValue(runtime);
			fields.GetMethod("ExecuteAction", CampaignPrivate).Invoke(runtime, new object[] { state, source.Actions["T"].Operations.First() });
			CampaignCall(runtime, "TickSpotlights");
			CampaignCall(runtime, "EvaluateTriggers");

			var locals = (HashSet<int>)fields.GetField("locals", CampaignPrivate).GetValue(runtime);
			Assert.That(locals.Remove(7), Is.EqualTo(detected));
			if (!detected)
				return;

			var runtimeTicks = fields.GetField("ticks", CampaignPrivate);
			runtimeTicks.SetValue(runtime, 5);
			CampaignCall(runtime, "TickSpotlights");
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(locals.Contains(7), Is.False, "Continuous illumination must not trigger another entry.");

			var mobile = target.Trait<Mobile>();
			mobile.SetPosition(target, new CPos(14, 5));
			Tick(1);
			runtimeTicks.SetValue(runtime, 6);
			CampaignCall(runtime, "TickSpotlights");
			mobile.SetPosition(target, targetCell);
			Tick(1);
			runtimeTicks.SetValue(runtime, 7);
			CampaignCall(runtime, "TickSpotlights");
			runtimeTicks.SetValue(runtime, 10);
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(locals.Contains(7), Is.True, "A second entry between trigger evaluations must be observed.");
		}

		[Test]
		public void RetailCameoRetriggerReplacesDeadlineAndRestartsFlash()
		{
			var widgetType = typeof(OpenRA.Mods.Common.Widgets.ProductionPaletteWidget);
			var widget = (OpenRA.Mods.Common.Widgets.ProductionPaletteWidget)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(widgetType);
			var world = (World)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(World));
			var tick = typeof(World).GetProperty(nameof(World.WorldTick));
			widgetType.GetField(nameof(OpenRA.Mods.Common.Widgets.ProductionPaletteWidget.World)).SetValue(widget, world);
			widgetType.GetField("scriptedCameoFlashes", CampaignPrivate).SetValue(widget, new Dictionary<string, (long, long)>());
			var shouldFlash = widgetType.GetMethod("ShouldFlashCameo", CampaignPrivate);

			bool FlashingAt(int frame, string actor)
			{
				tick.SetValue(world, frame);
				return (bool)shouldFlash.Invoke(widget, new object[] { actor });
			}

			tick.SetValue(world, 100);
			widget.FlashCameo("e1", 40);
			widget.FlashCameo("e2", 40);
			Assert.That(FlashingAt(105, "e1"), Is.False);
			widget.FlashCameo("e1", 3);
			widget.FlashCameo("e1", 0);
			Assert.That(FlashingAt(105, "e1"), Is.True);
			Assert.That(FlashingAt(107, "e1"), Is.True);
			Assert.That(FlashingAt(108, "e1"), Is.False);
			Assert.That(FlashingAt(108, "e2"), Is.True);
		}

		[TestCase(135, false, false)]
		[TestCase(135, true, false)]
		[TestCase(137, false, false)]
		[TestCase(137, true, false)]
		[TestCase(135, false, true)]
		[TestCase(137, false, true)]
		public void CampaignPreferredCellsUseSeventhParameterAndCanBeCleared(int opcode, bool clear, bool mapScenario)
		{
			var set = $"{opcode},0,0,0,0,0,0,B";
			var actions = clear ? $"2,{set},{opcode + 1},0,0,0,0,0,0,A" : $"1,{set}";
			var runtime = CampaignRuntime("1,8,0,0", actions, mapScenario: mapScenario);
			var enemy = world.Players.Single(p => p.InternalName == "Enemy");
			var target = new CPos(9, 5);
			var waypoints = world.WorldActor.Trait<SpawnMapActors>().Actors;
			waypoints["Waypoint@0"] = Create("campaignunit", new CPos(7, 5));
			waypoints["Waypoint@1"] = Create("campaignunit", target);

			CampaignCall(runtime, "EvaluateTriggers");

			var actual = opcode == 135
				? ((IBotSupportPowerTarget)runtime).PreferredTarget(enemy, new NukePowerInfo())
				: ((IBotBaseCenter)runtime).ScriptedBaseCenter(enemy);
			Assert.That(actual, Is.EqualTo(clear ? (CPos?)null : target));
		}

		[TestCase(1, false)]
		[TestCase(4, true)]
		public void CampaignTalkBubbleTriggerRequiresStyleParameterCode(int parameterCode, bool visible)
		{
			var runtime = CampaignRuntime("1,8,0,0", $"1,105,{parameterCode},Speech,0,0,0,0,2");
			var speaker = Create("campaignunit", new CPos(7, 5), owner);
			var teams = (Dictionary<string, List<Actor>>)typeof(RetailCampaignRuntime).GetField("teams", CampaignPrivate).GetValue(runtime);
			teams["Speech"] = new List<Actor> { Create("campaignunit", new CPos(6, 5), owner), speaker };

			CampaignCall(runtime, "EvaluateTriggers");

			Assert.That(typeof(RetailCampaignRuntime).GetField("talkBubbleSpeaker", CampaignPrivate).GetValue(runtime),
				Is.EqualTo(visible ? speaker : null));
		}

		[Test]
		public void CampaignTalkBubbleTeamScriptSelectsLatestMemberAndWaitsOneTick()
		{
			var runtime = CampaignRuntime("1,8,0,0", "0");
			var speaker = Create("campaignunit", new CPos(7, 5), owner);
			var actors = new List<Actor> { Create("campaignunit", new CPos(6, 5), owner), speaker };
			var steps = new[] { new Ra2MissionScriptStep(52, 3), new Ra2MissionScriptStep(52, 0) };
			var script = new Ra2MissionScript("Speech", steps, "");
			var runtimeType = typeof(RetailCampaignRuntime);
			var state = Activator.CreateInstance(runtimeType.GetNestedType("TeamScriptState", BindingFlags.NonPublic), script.Key, actors, script, null);
			var tick = runtimeType.GetMethod("TickTeamScript", CampaignPrivate);
			var currentSpeaker = runtimeType.GetField("talkBubbleSpeaker", CampaignPrivate);

			tick.Invoke(runtime, new[] { state });
			Assert.That(currentSpeaker.GetValue(runtime), Is.SameAs(speaker));

			tick.Invoke(runtime, new[] { state });
			Assert.That(currentSpeaker.GetValue(runtime), Is.Null);
		}

		[Test]
		public void CampaignTeamVictoryRequestLeavesFollowingStepScheduled()
		{
			var runtime = CampaignRuntime("1,8,0,0", "0");
			var actor = Create("campaignunit", new CPos(7, 5), owner);
			var type = typeof(RetailCampaignRuntime);
			var trigger = ((IDictionary)type.GetField("triggers", CampaignPrivate).GetValue(runtime))["T"];
			((IDictionary)type.GetField("victoryBlockers", CampaignPrivate).GetValue(runtime)).Add(trigger, owner);
			var script = new Ra2MissionScript("Victory", new[] { new Ra2MissionScriptStep(7, 0), new Ra2MissionScriptStep(52, 3) }, "");
			var state = Activator.CreateInstance(type.GetNestedType("TeamScriptState", BindingFlags.NonPublic),
				script.Key, new List<Actor> { actor }, script, null);
			((IList)type.GetField("teamScripts", CampaignPrivate).GetValue(runtime)).Add(state);

			CampaignCall(runtime, "TickTeamScripts");
			Assert.That(type.GetField("pendingCampaignVictory", CampaignPrivate).GetValue(runtime), Is.True);
			var speaker = type.GetField("talkBubbleSpeaker", CampaignPrivate);
			Assert.That(speaker.GetValue(runtime), Is.Null);

			CampaignCall(runtime, "TickTeamScripts");
			Assert.That(speaker.GetValue(runtime), Is.SameAs(actor));
		}

		[Test]
		public void CampaignWakeGroupOnlyWakesDormantMembersOfThatGroup()
		{
			var runtime = CampaignRuntime("1,8,0,0", "1,84,0,7,0,0,0,0,A");
			var target = Create("chronohunt", new CPos(5, 5), owner);
			var otherGroup = Create("chronohunt", new CPos(6, 5), owner);
			var activeMember = Create("chronohunt", new CPos(7, 5), owner);
			var runtimeType = typeof(RetailCampaignRuntime);
			var startTeam = runtimeType.GetMethod("StartTeamScript", CampaignPrivate);
			var group = new Ra2MissionTeamType("group", "Owner", "", "", -1, false, "") { Group = 7 };
			startTeam.Invoke(runtime, new object[] { group.Key, group, new List<Actor> { target, activeMember } });
			startTeam.Invoke(runtime, new object[] { "other", group with { Group = 8 }, new List<Actor> { otherGroup } });

			var sleep = runtimeType.GetMethod("PutActorToSleep", CampaignPrivate);
			var mission = Enum.Parse(runtimeType.GetNestedType("DormantMission", BindingFlags.NonPublic), "Sleep");
			sleep.Invoke(runtime, new[] { target, mission });
			sleep.Invoke(runtime, new[] { otherGroup, mission });
			activeMember.Trait<AutoTarget>().SetStance(activeMember, UnitStance.AttackAnything);

			CampaignCall(runtime, "EvaluateTriggers");

			Assert.That(target.Trait<AutoTarget>().Stance, Is.EqualTo(UnitStance.Defend));
			Assert.That(otherGroup.Trait<AutoTarget>().Stance, Is.EqualTo(UnitStance.HoldFire));
			Assert.That(activeMember.Trait<AutoTarget>().Stance, Is.EqualTo(UnitStance.AttackAnything));
		}

		[Test]
		public void CampaignReduceOreClearsOnlyTeamMembersCells()
		{
			var runtime = CampaignRuntime("1,8,0,0", "0");
			var first = Create("campaignunit", new CPos(5, 5), owner);
			var second = Create("campaignunit", new CPos(6, 5), owner);
			var neighbor = new CPos(5, 6);
			var resources = world.WorldActor.Trait<IResourceLayer>();
			Assert.That(resources.AddResource("Ore", first.Location, 11), Is.EqualTo(11));
			Assert.That(resources.AddResource("Ore", second.Location, 2), Is.EqualTo(2));
			Assert.That(resources.AddResource("Ore", neighbor, 1), Is.EqualTo(1));
			var neighborDensity = resources.GetResource(neighbor).Density;

			var script = new Ra2MissionScript("reduce-ore", new[] { new Ra2MissionScriptStep(28, 0) }, "");
			var state = Activator.CreateInstance(typeof(RetailCampaignRuntime).GetNestedType("TeamScriptState", BindingFlags.NonPublic),
				script.Key, new List<Actor> { first, second }, script, null);
			typeof(RetailCampaignRuntime).GetMethod("TickTeamScript", CampaignPrivate).Invoke(runtime, new[] { state });

			Assert.That(resources.GetResource(first.Location).Type, Is.Null);
			Assert.That(resources.GetResource(second.Location).Type, Is.Null);
			Assert.That(resources.GetResource(neighbor).Density, Is.EqualTo(neighborDensity));
		}

		[Test]
		public void CampaignReduceOreClearsOnlyNumericWaypoint()
		{
			var runtime = CampaignRuntime("1,8,0,0", "1,59,0,14,0,0,0,0,P");
			var target = new CPos(5, 5);
			var neighbor = new CPos(6, 5);
			var otherWaypoint = new CPos(15, 5);
			var waypoints = world.WorldActor.Trait<SpawnMapActors>().Actors;
			waypoints["Waypoint@14"] = Create("campaignunit", target);
			waypoints["Waypoint@15"] = Create("campaignunit", otherWaypoint);
			var resources = world.WorldActor.Trait<IResourceLayer>();
			Assert.That(resources.AddResource("Gems", target, 6), Is.EqualTo(6));
			Assert.That(resources.AddResource("Ore", neighbor, 2), Is.EqualTo(2));
			Assert.That(resources.AddResource("Ore", otherWaypoint, 2), Is.EqualTo(2));
			var neighborDensity = resources.GetResource(neighbor).Density;
			var otherDensity = resources.GetResource(otherWaypoint).Density;

			CampaignCall(runtime, "EvaluateTriggers");

			Assert.That(resources.GetResource(target).Type, Is.Null);
			Assert.That(resources.GetResource(neighbor).Density, Is.EqualTo(neighborDensity));
			Assert.That(resources.GetResource(otherWaypoint).Density, Is.EqualTo(otherDensity));
		}

		[Test]
		public void CampaignTeamFacingTurnsInEighthsAndWaits()
		{
			var first = Create("campaignunit", new CPos(5, 5));
			var second = Create("campaignunit", new CPos(6, 5));
			first.Trait<IFacing>().Facing = WAngle.Zero;
			second.Trait<IFacing>().Facing = WAngle.FromFacing(64);
			var runtime = CampaignRuntime("1,8,0,0", "0");
			var script = new Ra2MissionScript("face", new[] { new Ra2MissionScriptStep(42, 6), new Ra2MissionScriptStep(39, 12) }, "");
			var state = Activator.CreateInstance(typeof(RetailCampaignRuntime).GetNestedType("TeamScriptState", BindingFlags.NonPublic),
				script.Key, new List<Actor> { first, second }, script, null);
			var locals = (HashSet<int>)typeof(RetailCampaignRuntime).GetField("locals", CampaignPrivate).GetValue(runtime);
			var tickScript = typeof(RetailCampaignRuntime).GetMethod("TickTeamScript", CampaignPrivate);

			tickScript.Invoke(runtime, new[] { state });

			Assert.That(first.Trait<IFacing>().Facing, Is.EqualTo(WAngle.Zero));
			Assert.That(locals, Does.Not.Contain(12));
			typeof(RetailCampaignRuntime).GetField("ticks", CampaignPrivate).SetValue(runtime, 1);
			tickScript.Invoke(runtime, new[] { state });
			Assert.That(locals, Does.Not.Contain(12));

			Tick(100);
			tickScript.Invoke(runtime, new[] { state });
			Assert.That(first.Trait<IFacing>().Facing, Is.EqualTo(WAngle.FromFacing(192)));
			Assert.That(second.Trait<IFacing>().Facing, Is.EqualTo(WAngle.FromFacing(192)));
			Assert.That(locals, Does.Contain(12));
		}

		[Test]
		public void CampaignBattleBunkerScriptChoosesOwnedGarrison()
		{
			var runtime = CampaignRuntime("1,8,0,0", "0");
			var first = Create("campaigngarrisoninfantry", new CPos(5, 5));
			var second = Create("campaigngarrisoninfantry", new CPos(5, 6));
			var overflow = Create("campaigngarrisoninfantry", new CPos(5, 8));
			var vehicle = Create("campaignunit", new CPos(5, 7));
			var neutral = world.Players.First(p => p.InternalName == "Neutral");
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var civilian = Create("campaigncivilianbuilding", new CPos(6, 5), neutral);
			var hostile = Create("campaigncivilianbuilding", new CPos(6, 6), enemy);
			var owned = Create("nabnkr", new CPos(9, 5), owner);
			var farther = Create("campaigncivilianbuilding", new CPos(14, 5), owner);
			var script = new Ra2MissionScript("bunker", new[] { new Ra2MissionScriptStep(63, 0) }, "");
			var state = Activator.CreateInstance(typeof(RetailCampaignRuntime).GetNestedType("TeamScriptState", BindingFlags.NonPublic),
				script.Key, new List<Actor> { first, second, overflow, vehicle }, script, null);

			typeof(RetailCampaignRuntime).GetMethod("TickTeamScript", CampaignPrivate).Invoke(runtime, new[] { state });
			Tick(200);

			Assert.That(owned.Trait<Cargo>().Passengers, Is.EquivalentTo(new[] { first, second }));
			Assert.That(farther.Trait<Garrisonable>().Garrisoners, Does.Contain(overflow));
			Assert.That(civilian.Trait<Garrisonable>().Garrisoners, Is.Empty);
			Assert.That(hostile.Trait<Garrisonable>().Garrisoners, Is.Empty);
			Assert.That(vehicle.IsInWorld, Is.True);
			Assert.That(Ra2MissionRuntimeSemantics.CampaignScriptOpcodes, Does.Contain(63));
		}

		[TestCase(59)]
		[TestCase(64)]
		public void CampaignBuildingScriptsUseActualGarrisonActivity(int opcode)
		{
			var actor = Create("campaigngarrisoninfantry", new CPos(5, 5), owner);
			var neutral = world.Players.First(p => p.InternalName == "Neutral");
			var building = Create("campaigncivilianbuilding", new CPos(7, 5), neutral);
			var runtime = CampaignRuntime("1,8,0,0", "0");
			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@78"] = Create("campaignunit", new CPos(7, 5));
			var script = new Ra2MissionScript("test", new[] { new Ra2MissionScriptStep(opcode, 78) }, "");
			var state = Activator.CreateInstance(typeof(RetailCampaignRuntime).GetNestedType("TeamScriptState", BindingFlags.NonPublic),
				"test", new List<Actor> { actor }, script, null);
			typeof(RetailCampaignRuntime).GetMethod("TickTeamScript", CampaignPrivate).Invoke(runtime, new[] { state });
			Tick(200);
			Assert.That(building.Trait<Garrisonable>().Garrisoners, Does.Contain(actor));
			Assert.That(actor.IsDead, Is.False);
			Assert.That(actor.IsInWorld, Is.False, "Actual garrison activity, not a teleported or destroyed substitute.");
		}

		[Test]
		public void CampaignScript64ChoosesNearestLegalNeutralBuilding()
		{
			var actor = Create("campaigngarrisoninfantry", new CPos(5, 5), owner);
			var neutral = world.Players.First(p => p.InternalName == "Neutral");
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var hostile = Create("campaigncivilianbuilding", new CPos(6, 5), enemy);
			var near = Create("campaigncivilianbuilding", new CPos(8, 5), neutral);
			var far = Create("campaigncivilianbuilding", new CPos(12, 5), neutral);
			var runtime = CampaignRuntime("1,8,0,0", "0");
			var script = new Ra2MissionScript("test", new[] { new Ra2MissionScriptStep(64, 0) }, "");
			var state = Activator.CreateInstance(typeof(RetailCampaignRuntime).GetNestedType("TeamScriptState", BindingFlags.NonPublic),
				"test", new List<Actor> { actor }, script, null);
			typeof(RetailCampaignRuntime).GetMethod("TickTeamScript", CampaignPrivate).Invoke(runtime, new[] { state });
			Tick(200);
			Assert.That(near.Trait<Garrisonable>().Garrisoners, Does.Contain(actor));
			Assert.That(far.Trait<Garrisonable>().Garrisoners, Is.Empty);
			Assert.That(hostile.Trait<Garrisonable>().Garrisoners, Is.Empty);
		}

		[Test]
		public void CampaignScript64DistributesInfantryWithinBuildingCapacity()
		{
			var actors = Enumerable.Range(0, 3).Select(i => Create("campaigngarrisoninfantry", new CPos(5, 4 + i), owner)).ToList();
			var neutral = world.Players.First(p => p.InternalName == "Neutral");
			var near = Create("campaigncivilianbuilding", new CPos(8, 5), neutral);
			var far = Create("campaigncivilianbuilding", new CPos(12, 5), neutral);
			var runtime = CampaignRuntime("1,8,0,0", "0");
			var script = new Ra2MissionScript("test", new[] { new Ra2MissionScriptStep(64, 0) }, "");
			var state = Activator.CreateInstance(typeof(RetailCampaignRuntime).GetNestedType("TeamScriptState", BindingFlags.NonPublic),
				"test", actors, script, null);
			typeof(RetailCampaignRuntime).GetMethod("TickTeamScript", CampaignPrivate).Invoke(runtime, new[] { state });
			Tick(300);
			Assert.That(near.Trait<Garrisonable>().GarrisonerCount, Is.EqualTo(2));
			Assert.That(far.Trait<Garrisonable>().GarrisonerCount, Is.EqualTo(1));
			Assert.That(actors.All(a => !a.IsDead && !a.IsInWorld), Is.True);
		}

		[Test]
		public void CampaignScript59DoesNotAcceptBlockedGarrisonInsteadOfAttack()
		{
			var neutral = world.Players.First(p => p.InternalName == "Neutral");
			var building = Create("campaigncivilianbuilding", new CPos(8, 5), neutral);
			var runtime = CampaignRuntime("1,8,0,0", "0");
			var occupants = Enumerable.Range(0, 2).Select(i => Create("campaigngarrisoninfantry", new CPos(5, 4 + i), owner)).ToList();
			var stateType = typeof(RetailCampaignRuntime).GetNestedType("TeamScriptState", BindingFlags.NonPublic);
			var step = typeof(RetailCampaignRuntime).GetMethod("TickTeamScript", CampaignPrivate);
			var fill = Activator.CreateInstance(stateType, "fill", occupants,
				new Ra2MissionScript("fill", new[] { new Ra2MissionScriptStep(64, 0) }, ""), null);
			step.Invoke(runtime, new[] { fill });
			Tick(200);
			Assert.That(building.Trait<Garrisonable>().GarrisonerCount, Is.EqualTo(2));
			var attacker = Create("campaigngarrisoninfantry", new CPos(5, 5), owner);
			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@78"] = Create("campaignunit", new CPos(8, 5));
			var attack = Activator.CreateInstance(stateType, "attack", new List<Actor> { attacker },
				new Ra2MissionScript("attack", new[] { new Ra2MissionScriptStep(59, 78) }, ""), null);
			step.Invoke(runtime, new[] { attack });
			Assert.That(attacker.IsIdle, Is.False, "A blocked enter cursor must not swallow the scripted attack.");
		}

		[TestCase(true)]
		[TestCase(false)]
		public void CampaignScript59AttacksOnlyBuildingAtAuthoredWaypoint(bool atWaypoint)
		{
			var actor = Create("campaignunit", new CPos(5, 5), owner);
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var building = Create("building", new CPos(atWaypoint ? 12 : 14, 5), enemy);
			var runtime = CampaignRuntime("1,8,0,0", "0");
			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@78"] = Create("campaignunit", new CPos(12, 5));
			var script = new Ra2MissionScript("test", new[] { new Ra2MissionScriptStep(59, 78) }, "");
			var state = Activator.CreateInstance(typeof(RetailCampaignRuntime).GetNestedType("TeamScriptState", BindingFlags.NonPublic),
				"test", new List<Actor> { actor }, script, null);
			typeof(RetailCampaignRuntime).GetMethod("TickTeamScript", CampaignPrivate).Invoke(runtime, new[] { state });
			Assert.That(actor.IsIdle, Is.EqualTo(!atWaypoint), "Script59 must target the authored building, not skip it or hunt an unrelated neighbor.");
		}

		[TestCase("Enemy", "campaignunit")]
		[TestCase("Neutral", "campaignunit")]
		[TestCase("Enemy", "campaignturret")]
		[TestCase("Neutral", "campaignturret")]
		public void CampaignScript59ActuallyDamagesAuthoredBuilding(string targetOwner, string actorType)
		{
			var actor = Create(actorType, new CPos(5, 5), owner);
			var building = Create("building", new CPos(12, 5), world.Players.First(p => p.InternalName == targetOwner));
			var health = building.Trait<Health>();
			var initial = health.HP;
			var runtime = CampaignRuntime("1,8,0,0", "0");
			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@78"] = Create("campaignunit", new CPos(12, 5));
			var script = new Ra2MissionScript("test", new[] { new Ra2MissionScriptStep(59, 78) }, "");
			var state = Activator.CreateInstance(typeof(RetailCampaignRuntime).GetNestedType("TeamScriptState", BindingFlags.NonPublic),
				"test", new List<Actor> { actor }, script, null);
			typeof(RetailCampaignRuntime).GetMethod("TickTeamScript", CampaignPrivate).Invoke(runtime, new[] { state });
			Tick(200);
			Assert.That(health.HP, Is.LessThan(initial), "An accepted attack activity alone is not evidence of actual scripted damage.");
		}

		[TestCase(false)]
		[TestCase(true)]
		public void CampaignCompatibilityWarningDoesNotHideOpeningControlLock(bool warning)
		{
			var field = typeof(FluentProvider).GetField("modFluentBundle", BindingFlags.Static | BindingFlags.NonPublic);
			var previous = field.GetValue(null);
			try
			{
				field.SetValue(null, new FluentBundle("en", "campaign-guidance-scripted-progress = Locked { $seconds }: { $task }\ncampaign-guidance-incomplete = Unsupported: { $task }", error => Assert.Fail(error.Message)));
				var runtime = CampaignRuntime("1,8,0,0", "1,0,0,0,0,0,0,A");
				foreach (var item in new Dictionary<string, object> { { "campaignCompatibilityWarning", warning },
					{ "campaignCurrentTask", "Capture power plants" }, { "inputLocked", true }, { "ticks", 250 }, { "guidanceLockStart", 0 } })
					typeof(RetailCampaignRuntime).GetField(item.Key, CampaignPrivate).SetValue(runtime, item.Value);
				StringAssert.Contains("Locked 10: Capture power plants", runtime.CampaignCurrentTask);
				Assert.That(runtime.CampaignCurrentTask.Contains("Unsupported:"), Is.EqualTo(warning));
			}
			finally { field.SetValue(null, previous); }
		}

		[TestCase("1", true)]
		[TestCase("Enemy", true)]
		[TestCase("MissingHouse", false)]
		public void CampaignFireSaleUsesSpecifiedHouse(string target, bool sells)
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var primary = Create("campaignsellable", new CPos(5, 5), owner);
			var secondary = Create("campaignsellable", new CPos(8, 8), enemy);
			var unit = Create("campaignunit", new CPos(9, 8), enemy);
			var runtime = CampaignRuntime("1,8,0,0", $"1,9,0,{target},0,0,0,0,A", "Owner");

			CampaignCall(runtime, "EvaluateTriggers");
			Tick(3);

			Assert.That(primary.IsInWorld, Is.True, "The trigger owner's buildings must remain.");
			Assert.That(secondary.IsInWorld, Is.EqualTo(!sells));
			Assert.That(unit.IsInWorld, Is.True);
		}

		[TestCase("1")]
		[TestCase("Enemy")]
		public void CampaignSecondaryControlHouseCleanupDoesNotDestroyPrimaryArmy(string target)
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var primary = Create("campaignpowered", new CPos(5, 5), owner);
			var secondary = Create("campaignpowered", new CPos(8, 8), enemy);
			var runtime = CampaignRuntime("1,8,0,0", $"1,119,0,{target},0,0,0,0,A");
			((HashSet<string>)typeof(RetailCampaignRuntime).GetField("playerControlledHouses", CampaignPrivate)
				.GetValue(runtime)).Add("Enemy");
			CampaignCall(runtime, "ApplyRetailPlayerControlDomain");
			Tick(1);
			Assert.That(secondary.Owner, Is.EqualTo(owner));
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(primary.IsDead, Is.False, "Cinematic cleanup must preserve the primary army.");
			Assert.That(secondary.IsDead, Is.True, "The requested secondary house must still be destroyed.");
		}

		[Test]
		public void CampaignControlHouseOriginExpiresAfterActualOwnershipChanges()
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var unit = Create("campaignpowered", new CPos(5, 5), enemy);
			var runtime = CampaignRuntime("1,8,0,0", "1,119,0,1,0,0,0,0,A");
			((HashSet<string>)typeof(RetailCampaignRuntime).GetField("playerControlledHouses", CampaignPrivate)
				.GetValue(runtime)).Add("Enemy");
			CampaignCall(runtime, "ApplyRetailPlayerControlDomain");
			Tick(1);
			unit.ChangeOwner(enemy);
			Tick(1);
			unit.ChangeOwner(owner);
			Tick(1);
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(unit.IsDead, Is.False, "A recaptured unit must not retain its old cinematic house.");
		}

		[TestCase(false)]
		[TestCase(true)]
		public void CampaignBuildingPowerActionsAffectOnlyAttachedPowerPlants(bool mapScenario)
		{
			var attached = Create("campaignpowerplant", new CPos(5, 5), owner);
			var unattached = Create("campaignpowerplant", new CPos(8, 8), owner);
			var power = owner.PlayerActor.Trait<PowerManager>();
			Assert.That(power.PowerProvided, Is.EqualTo(200));

			var powerOff = CampaignRuntime("1,8,0,0", "1,61,0,0,0,0,0,0,A", mapScenario: mapScenario);
			AttachCampaignActor(powerOff, attached);
			CampaignCall(powerOff, "EvaluateTriggers");
			Assert.That(power.PowerProvided, Is.EqualTo(100));
			Assert.That(attached.Trait<DamageMultiplier>().IsTraitDisabled, Is.False);
			Assert.That(unattached.Trait<DamageMultiplier>().IsTraitDisabled, Is.True);
			var otherLowPower = attached.GrantCondition("lowpower");


			var powerOn = CampaignRuntime("1,8,0,0", "1,62,0,0,0,0,0,0,A", mapScenario: mapScenario);
			AttachCampaignActor(powerOn, attached);
			CampaignCall(powerOn, "EvaluateTriggers");
			Assert.That(power.PowerProvided, Is.EqualTo(200));
			Assert.That(attached.Trait<DamageMultiplier>().IsTraitDisabled, Is.False);
			attached.RevokeCondition(otherLowPower);
			Assert.That(attached.Trait<DamageMultiplier>().IsTraitDisabled, Is.True);
		}

		[TestCase(10, "ForceShield_script", 100)]
		[TestCase(0, "NukePowerInfoOrder_script", 10)]
		[TestCase(1, "GrantExternalConditionPowerInfoOrder_script", 10)]
		public void ScenarioSuperweaponGrantFiresWithoutLauncherAndUsesRequestedLifetime(int type, string key, int rechargeTicks)
		{
			var manager = owner.PlayerActor.Trait<SupportPowerManager>();
			void Grant(int opcode)
			{
				var runtime = CampaignRuntime("1,8,0,0", $"1,{opcode},0,{type},0,0,0,0,A", "Owner", mapScenario: true);
				CampaignCall(runtime, "EvaluateTriggers");
				Tick(1);
			}

			Grant(33);
			var power = manager.Powers[key];
			Assert.That(power.Ready, Is.True);
			Assert.That(power.Instances.Single().Self, Is.SameAs(owner.PlayerActor));
			var targetCell = new CPos(5, 5);
			var recipient = type == 1 ? Create("campaignironrecipient", targetCell, owner).Trait<DamageMultiplier>() : null;
			var order = new Order(key, manager.Self, Target.FromCell(world, targetCell), false);
			if (recipient != null)
				Assert.That(recipient.IsTraitDisabled, Is.True);
			manager.ResolveOrder(manager.Self, order);
			Assert.That(manager.Powers.ContainsKey(key), Is.False);
			if (recipient != null)
				Assert.That(recipient.IsTraitDisabled, Is.False);
			Tick(4);

			Grant(34);
			power = manager.Powers[key];
			Assert.That(power.Ready, Is.True);
			manager.ResolveOrder(manager.Self, order);
			Assert.That(manager.Powers[key], Is.SameAs(power));
			Assert.That(power.RemainingTicks, Is.EqualTo(rechargeTicks));
			Tick(rechargeTicks - 1);
			Assert.That(power.Ready, Is.False);
			Tick(1);
			Assert.That(power.Ready, Is.True);
		}

		[TestCase(5, "AlliedParatroopers_script", 1)]
		[TestCase(6, "AmericanParatroopers_script", 2)]
		public void ScenarioParatrooperGrantDispatchesLoadedAircraftWithoutLauncher(int type, string key, int count)
		{
			var manager = owner.PlayerActor.Trait<SupportPowerManager>();
			var runtime = CampaignRuntime("1,8,0,0", $"1,33,11,{type},0,0,0,0,A", "Owner", mapScenario: true);
			CampaignCall(runtime, "EvaluateTriggers");
			Tick(1);

			Assert.That(manager.Powers[key].Ready, Is.True);
			manager.ResolveOrder(manager.Self, new Order(key, manager.Self, Target.FromCell(world, new CPos(5, 5)), false));
			Tick(1);

			var aircraft = world.Actors.Single(a => a.Info.Name == "campaignparaplane");
			Assert.That(aircraft.Owner, Is.SameAs(owner));
			Assert.That(aircraft.Trait<Cargo>().Passengers.Count(), Is.EqualTo(count));
			Assert.That(manager.Powers.ContainsKey(key), Is.False);
		}

		[TestCase(7, "PsychicDominator_script")]
		[TestCase(9, "GeneticMutator_script")]
		public void ScenarioIonDerivedGrantImpactsTargetWithoutLauncher(int type, string key)
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var target = Create("victim", new CPos(5, 5), enemy);
			var health = target.Trait<Health>();
			var startingHealth = health.HP;
			var manager = owner.PlayerActor.Trait<SupportPowerManager>();
			var runtime = CampaignRuntime("1,8,0,0", $"1,33,11,{type},0,0,0,0,A", "Owner", mapScenario: true);
			CampaignCall(runtime, "EvaluateTriggers");
			Tick(1);

			Assert.That(manager.Powers[key].Ready, Is.True);
			manager.ResolveOrder(manager.Self, new Order(key, manager.Self, Target.FromCell(world, target.Location), false));
			Tick(3);

			Assert.That(health.HP, Is.EqualTo(startingHealth - 1));
			Assert.That(manager.Powers.ContainsKey(key), Is.False);
		}

		[Test]
		public void ScenarioWeatherGrantKeepsStrikingAfterOneShotIsConsumed()
		{
			var target = Create("victim", new CPos(5, 5), world.Players.First(p => p.InternalName == "Enemy"));
			var health = target.Trait<Health>();
			var startingHealth = health.HP;
			var manager = owner.PlayerActor.Trait<SupportPowerManager>();
			var runtime = CampaignRuntime("1,8,0,0", "1,33,11,2,0,0,0,0,A", "Owner", mapScenario: true);
			CampaignCall(runtime, "EvaluateTriggers");
			Tick(1);

			const string PowerKey = "WeatherControlDevice_script";
			Assert.That(manager.Powers[PowerKey].Ready, Is.True);
			manager.ResolveOrder(manager.Self, new Order(PowerKey, manager.Self, Target.FromCell(world, target.Location), false));
			Assert.That(manager.Powers.ContainsKey(PowerKey), Is.False);
			Tick(3);
			Assert.That(health.HP, Is.EqualTo(startingHealth - 1));
			Tick(6);
			Assert.That(health.HP, Is.EqualTo(startingHealth - 3));
			Tick(8);
			Assert.That(health.HP, Is.EqualTo(startingHealth - 3));
		}

		[TestCase(60, false)]
		[TestCase(70, true)]
		[TestCase(80, true)]
		[TestCase(100, false)]
		public void CampaignTeamIronCurtainUsesRetailChargeThreshold(int charge, bool waits)
		{
			var member = Create("campaignironrecipient", new CPos(5, 5), owner);
			var runtime = CampaignRuntime("1,8,0,0", "1,33,0,1,0,0,0,0,A", "Owner");
			CampaignCall(runtime, "EvaluateTriggers");
			Tick(1);

			var manager = owner.PlayerActor.Trait<SupportPowerManager>();
			const string PowerKey = "GrantExternalConditionPowerInfoOrder_script";
			var power = manager.Powers[PowerKey];
			power.SetRechargeTime(1000);
			power.SetChargePercentage(charge);

			var script = new Ra2MissionScript("iron-team", new[] { new Ra2MissionScriptStep(55, 0) }, "");
			var state = Activator.CreateInstance(typeof(RetailCampaignRuntime).GetNestedType("TeamScriptState", BindingFlags.NonPublic),
				script.Key, new List<Actor> { member }, script, null);
			var method = typeof(RetailCampaignRuntime).GetMethod("WaitForTeamIronCurtain", CampaignPrivate);
			Assert.That((bool)method.Invoke(runtime, new[] { state }), Is.EqualTo(waits));
			Assert.That(manager.Powers.ContainsKey(PowerKey), Is.EqualTo(charge != 100));
			Assert.That(member.Trait<DamageMultiplier>().IsTraitDisabled, Is.EqualTo(charge != 100));
		}

		[Test]
		public void YuriTeamIronCurtainWaitsForPowerToReturn()
		{
			var member = Create("campaignironrecipient", new CPos(5, 5), owner);
			var runtime = CampaignRuntime("1,8,0,0", "1,33,0,1,0,0,0,0,A", "Owner", retailExpansion: true);
			CampaignCall(runtime, "EvaluateTriggers");
			Tick(1);
			var manager = owner.PlayerActor.Trait<SupportPowerManager>();
			var grid = owner.PlayerActor.Trait<PowerManager>();
			const string PowerKey = "GrantExternalConditionPowerInfoOrder_script";
			Assert.That(manager.Powers[PowerKey].Ready, Is.True);

			var script = new Ra2MissionScript("iron-team", new[] { new Ra2MissionScriptStep(55, 0) }, "");
			var state = Activator.CreateInstance(typeof(RetailCampaignRuntime).GetNestedType("TeamScriptState", BindingFlags.NonPublic),
				script.Key, new List<Actor> { member }, script, null);
			var method = typeof(RetailCampaignRuntime).GetMethod("WaitForTeamIronCurtain", CampaignPrivate);

			Create("campaignironconsumer", new CPos(8, 8), owner);
			Tick(1);
			Assert.That(grid.ExcessPower, Is.EqualTo(-100));
			Assert.That((bool)method.Invoke(runtime, new[] { state }), Is.True);
			Assert.That(manager.Powers.ContainsKey(PowerKey), Is.True);
			Assert.That(member.Trait<DamageMultiplier>().IsTraitDisabled, Is.True);

			Create("campaignpowerplant", new CPos(10, 10), owner);
			Tick(1);
			Assert.That(grid.ExcessPower, Is.Zero);
			Assert.That((bool)method.Invoke(runtime, new[] { state }), Is.False);
			Assert.That(manager.Powers.ContainsKey(PowerKey), Is.False);
			Assert.That(member.Trait<DamageMultiplier>().IsTraitDisabled, Is.False);
		}

		[TestCase(false, false)]
		[TestCase(false, true)]
		[TestCase(true, false)]
		[TestCase(true, true)]
		public void CampaignTeamIronCurtainTargetsTeamRally(bool retailExpansion, bool blockedCenter)
		{
			var runtime = CampaignRuntime("1,8,0,0", "1,33,0,1,0,0,0,0,A", "Owner", retailExpansion: retailExpansion);
			CampaignCall(runtime, "EvaluateTriggers");
			Tick(1);
			var first = Create("campaignironrecipient", new CPos(5, 5), owner);
			var second = Create("campaignironrecipient", new CPos(11, 5), owner);
			var atWaypoint = Create("campaignironrecipient", new CPos(15, 5), owner);
			var center = new CPos(8, 5);
			if (blockedCenter)
				Create("building", center, owner);

			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@0"] = atWaypoint;
			const string TeamIni = "[TeamTypes]\n0=Team\n[Team]\nHouse=Owner\nWaypoint=A\n";
			typeof(RetailCampaignRuntime).GetField("source", CampaignPrivate).SetValue(runtime,
				Ra2MissionSource.Parse(new MemoryStream(Encoding.UTF8.GetBytes(TeamIni))));

			var script = new Ra2MissionScript("iron-team", new[] { new Ra2MissionScriptStep(55, 0) }, "");
			var stateType = typeof(RetailCampaignRuntime).GetNestedType("TeamScriptState", BindingFlags.NonPublic);
			var state = Activator.CreateInstance(stateType, "Team", new List<Actor> { first, second }, script, null);
			typeof(RetailCampaignRuntime).GetMethod("TickTeamScript", CampaignPrivate).Invoke(runtime, new[] { state });

			Assert.That(stateType.GetField("IronCurtainRallyCell").GetValue(state), Is.EqualTo(center));
			Assert.That(stateType.GetField("IronCurtainRallyMember").GetValue(state), Is.EqualTo(blockedCenter ? first : null));
			Assert.That(atWaypoint.Trait<DamageMultiplier>().IsTraitDisabled, Is.True);
			Assert.That(first.Trait<DamageMultiplier>().IsTraitDisabled, Is.EqualTo(!blockedCenter));
		}

		[TestCase(false, false)]
		[TestCase(false, true)]
		[TestCase(true, false)]
		[TestCase(true, true)]
		public void CampaignTeamIronCurtainExcludesNavalTransportsFromRallyCandidate(bool retailExpansion, bool allNavalTransports)
		{
			var runtime = CampaignRuntime("1,8,0,0", "1,33,0,1,0,0,0,0,A", "Owner", retailExpansion: retailExpansion);
			var first = Create("campaignironrecipient", new CPos(5, 5), owner);
			var second = Create(allNavalTransports ? "campaignironrecipient" : "campaignunit", new CPos(11, 5), owner);
			var center = new CPos(8, 5);
			Create("building", center, owner);
			const string Rules = "[campaignironrecipient]\nNaval=yes\nPassengers=5\n";
			typeof(RetailCampaignRuntime).GetField("missionIni", CampaignPrivate).SetValue(runtime,
				new IniFile(new MemoryStream(Encoding.UTF8.GetBytes(Rules))));

			var script = new Ra2MissionScript("iron-team", new[] { new Ra2MissionScriptStep(55, 0) }, "");
			var stateType = typeof(RetailCampaignRuntime).GetNestedType("TeamScriptState", BindingFlags.NonPublic);
			var state = Activator.CreateInstance(stateType, "Team", new List<Actor> { first, second }, script, null);
			typeof(RetailCampaignRuntime).GetMethod("RefreshIronCurtainRally", CampaignPrivate).Invoke(runtime, new[] { state });

			Assert.That(stateType.GetField("IronCurtainRallyCell").GetValue(state), Is.EqualTo(center));
			Assert.That(stateType.GetField("IronCurtainRallyMember").GetValue(state), Is.SameAs(second));
		}

		[TestCase(false, 8)]
		[TestCase(true, 10)]
		public void CampaignAssignedMissionRefreshesExpansionRally(bool retailExpansion, int targetX)
		{
			var runtime = CampaignRuntime("1,8,0,0", "1,33,0,1,0,0,0,0,A", "Owner", retailExpansion: retailExpansion);
			var first = Create("campaignironrecipient", new CPos(5, 5), owner);
			var second = Create("campaignironrecipient", new CPos(11, 5), owner);
			var script = new Ra2MissionScript("iron-team", new[]
			{
				new Ra2MissionScriptStep(5, 0),
				new Ra2MissionScriptStep(11, 0),
				new Ra2MissionScriptStep(55, 0),
			}, "");
			var stateType = typeof(RetailCampaignRuntime).GetNestedType("TeamScriptState", BindingFlags.NonPublic);
			var state = Activator.CreateInstance(stateType, script.Key, new List<Actor> { first, second }, script, null);
			var tickTeam = typeof(RetailCampaignRuntime).GetMethod("TickTeamScript", CampaignPrivate);
			var rally = stateType.GetField("IronCurtainRallyCell");
			tickTeam.Invoke(runtime, new[] { state });
			Assert.That(rally.GetValue(state), Is.EqualTo(new CPos(8, 5)));

			first.Trait<Mobile>().SetPosition(first, new CPos(9, 5));
			stateType.GetField("ResumeAt").SetValue(state, 0);
			tickTeam.Invoke(runtime, new[] { state });

			Assert.That(stateType.GetField("Step").GetValue(state), Is.EqualTo(2));
			Assert.That(rally.GetValue(state), Is.EqualTo(new CPos(targetX, 5)));
		}

		[TestCase(false)]
		[TestCase(true)]
		public void CampaignTeamIronCurtainRefreshesRallyWhileWaiting(bool retailExpansion)
		{
			var runtime = CampaignRuntime("1,8,0,0", "1,33,0,1,0,0,0,0,A", "Owner", retailExpansion: retailExpansion);
			CampaignCall(runtime, "EvaluateTriggers");
			Tick(1);
			var departing = Create("campaignironrecipient", new CPos(5, 5), owner);
			var survivor = Create("campaignironrecipient", new CPos(11, 5), owner);
			var manager = owner.PlayerActor.Trait<SupportPowerManager>();
			var power = manager.Powers["GrantExternalConditionPowerInfoOrder_script"];
			power.SetRechargeTime(1000);
			power.SetChargePercentage(80);

			var script = new Ra2MissionScript("iron-team",
				new[] { new Ra2MissionScriptStep(5, 0), new Ra2MissionScriptStep(55, 0) }, "");
			var stateType = typeof(RetailCampaignRuntime).GetNestedType("TeamScriptState", BindingFlags.NonPublic);
			var state = Activator.CreateInstance(stateType, script.Key, new List<Actor> { departing, survivor }, script, null);
			var tickTeam = typeof(RetailCampaignRuntime).GetMethod("TickTeamScript", CampaignPrivate);
			var rally = stateType.GetField("IronCurtainRallyCell");
			tickTeam.Invoke(runtime, new[] { state });
			Assert.That(rally.GetValue(state), Is.EqualTo(new CPos(8, 5)));

			departing.Dispose();
			Tick(1);
			tickTeam.Invoke(runtime, new[] { state });
			Assert.That(power.Ready, Is.False);
			Assert.That(rally.GetValue(state), Is.EqualTo(survivor.Location));

			stateType.GetField("ResumeAt").SetValue(state, 0);
			power.SetChargePercentage(100);
			tickTeam.Invoke(runtime, new[] { state });
			Assert.That(survivor.Trait<DamageMultiplier>().IsTraitDisabled, Is.False);
		}

		[TestCase(false)]
		[TestCase(true)]
		public void CampaignTeamIronCurtainRefreshesRallyAfterTransportDetaches(bool retailExpansion)
		{
			var runtime = CampaignRuntime("1,8,0,0", "1,33,0,1,0,0,0,0,A", "Owner", retailExpansion: retailExpansion);
			CampaignCall(runtime, "EvaluateTriggers");
			Tick(1);
			var transport = Create("chronotransport", new CPos(5, 5), owner);
			var survivor = Create("campaignironrecipient", new CPos(11, 5), owner);
			var script = new Ra2MissionScript("iron-team",
				new[] { new Ra2MissionScriptStep(8, 2), new Ra2MissionScriptStep(55, 0) }, "");
			var stateType = typeof(RetailCampaignRuntime).GetNestedType("TeamScriptState", BindingFlags.NonPublic);
			var members = new List<Actor> { transport, survivor };
			var state = Activator.CreateInstance(stateType, script.Key, members, script, null);
			var tickTeam = typeof(RetailCampaignRuntime).GetMethod("TickTeamScript", CampaignPrivate);
			tickTeam.Invoke(runtime, new[] { state });
			Assert.That(members, Is.EqualTo(new[] { survivor }));
			Assert.That(transport.IsInWorld, Is.True);

			stateType.GetField("ResumeAt").SetValue(state, 0);
			tickTeam.Invoke(runtime, new[] { state });
			Assert.That(survivor.Trait<DamageMultiplier>().IsTraitDisabled, Is.False);
		}

		[TestCase(false, false, 5, 8, "")]
		[TestCase(false, true, 5, 7, "")]
		[TestCase(true, true, 6, 8, "")]
		[TestCase(true, true, 5, 7, "")]
		[TestCase(false, true, 10, 7, "TechLevel=-1")]
		[TestCase(true, true, 10, 7, "DeploysInto=building")]
		[TestCase(true, true, 10, 8, "DeploysInto=missing")]
		public void CampaignTeamIronCurtainWeightsSlowMembers(bool retailExpansion, bool guardSlower, int speed, int targetX, string extraRule = "")
		{
			var runtime = CampaignRuntime("1,8,0,0", "1,33,0,1,0,0,0,0,A", "Owner", retailExpansion: retailExpansion);
			var slow = Create("campaignironrecipient", new CPos(5, 5), owner);
			var fast = Create("campaignunit", new CPos(11, 5), owner);
			var map = $"[TeamTypes]\n0=Team\n[Team]\nGuardSlower={guardSlower}\n" +
				$"[campaignironrecipient]\nSpeed={speed}\n{extraRule}\n[campaignunit]\nSpeed=10";
			using var stream = new MemoryStream(Encoding.UTF8.GetBytes(map));
			var ini = new IniFile(stream);
			typeof(RetailCampaignRuntime).GetField("source", CampaignPrivate).SetValue(runtime, Ra2MissionSource.Parse(ini));
			typeof(RetailCampaignRuntime).GetField("missionIni", CampaignPrivate).SetValue(runtime, ini);

			var script = new Ra2MissionScript("iron-team", new[] { new Ra2MissionScriptStep(5, 0), new Ra2MissionScriptStep(55, 0) }, "");
			var stateType = typeof(RetailCampaignRuntime).GetNestedType("TeamScriptState", BindingFlags.NonPublic);
			var state = Activator.CreateInstance(stateType, "Team", new List<Actor> { slow, fast }, script, null);
			typeof(RetailCampaignRuntime).GetMethod("TickTeamScript", CampaignPrivate).Invoke(runtime, new[] { state });

			Assert.That(stateType.GetField("IronCurtainRallyCell").GetValue(state), Is.EqualTo(new CPos(targetX, 5)));
		}

		[TestCase(false, 3, null, true)]
		[TestCase(false, 7, null, false)]
		[TestCase(true, 3, 5, false)]
		[TestCase(true, 7, 4, true)]
		[TestCase(false, -2, null, false, -1)]
		[TestCase(true, -2, null, false, -1)]
		[TestCase(false, -2, null, true, 0)]
		[TestCase(true, -2, null, true, 0)]
		public void CampaignTeamIronCurtainUsesRetailLeadership(bool retailExpansion, int stockRating, int? mapRating, bool ownerFires,
			int firstRating = 5)
		{
			var runtime = CampaignRuntime("1,8,0,0", "1,33,0,1,0,0,0,0,A", "Owner", retailExpansion: retailExpansion);
			CampaignCall(runtime, "EvaluateTriggers");
			Tick(1);
			var first = Create("campaignironrecipient", new CPos(5, 5), owner);
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var last = Create("campaignunit", new CPos(11, 5), enemy);
			var stockRules = new IniFile(new MemoryStream(Encoding.UTF8.GetBytes($"[campaignunit]\nLeadershipRating={stockRating}\n[campaignironrecipient]\nLeadershipRating={firstRating}")));
			typeof(RetailCampaignRuntime).GetField("retailRulesIni", CampaignPrivate).SetValue(runtime, stockRules);
			if (mapRating.HasValue)
			{
				var mapRules = new IniFile(new MemoryStream(Encoding.UTF8.GetBytes($"[campaignunit]\nLeadershipRating={mapRating.Value}")));
				typeof(RetailCampaignRuntime).GetField("missionIni", CampaignPrivate).SetValue(runtime, mapRules);
			}

			var script = new Ra2MissionScript("iron-team", new[] { new Ra2MissionScriptStep(55, 0) }, "");
			var state = Activator.CreateInstance(typeof(RetailCampaignRuntime).GetNestedType("TeamScriptState", BindingFlags.NonPublic),
				script.Key, new List<Actor> { first, last }, script, null);
			typeof(RetailCampaignRuntime).GetMethod("TickTeamScript", CampaignPrivate).Invoke(runtime, new[] { state });

			var manager = owner.PlayerActor.Trait<SupportPowerManager>();
			Assert.That(manager.Powers.ContainsKey("GrantExternalConditionPowerInfoOrder_script"), Is.EqualTo(!ownerFires));
		}

		[TestCase(56, 46, 0, true)]
		[TestCase(57, 0, 2, true)]
		[TestCase(56, 46, 0, false)]
		[TestCase(57, 0, 2, false)]
		public void CampaignTeamChronoshiftUsesOwnersChargedPower(int opcode, int nextOpcode, int argument, bool ready)
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var start = new CPos(4, 4);
			var tank = Create("chronotank", start, owner);
			var target = Create("building", new CPos(15, 8), enemy);
			var manager = owner.PlayerActor.Trait<SupportPowerManager>();
			var runtime = CampaignRuntime("1,8,0,0", "1,33,11,3,0,0,0,0,A", "Owner", mapScenario: true);
			CampaignCall(runtime, "EvaluateTriggers");
			Tick(1);
			owner.Shroud.ExploreAll();

			const string PowerKey = "Chronoshift_script";
			var power = manager.Powers[PowerKey];
			if (!ready)
				power.SetChargePercentage(0);
			Assert.That(power.Ready, Is.EqualTo(ready));

			var script = new Ra2MissionScript("chrono-team",
				new[] { new Ra2MissionScriptStep(opcode, argument), new Ra2MissionScriptStep(nextOpcode, argument) }, "");
			var state = Activator.CreateInstance(typeof(RetailCampaignRuntime).GetNestedType("TeamScriptState", BindingFlags.NonPublic),
				script.Key, new List<Actor> { tank }, script, null);
			typeof(RetailCampaignRuntime).GetMethod("TickTeamScript", CampaignPrivate).Invoke(runtime, new[] { state });
			Tick(3);

			Assert.That(manager.Powers.ContainsKey(PowerKey), Is.EqualTo(!ready));
			if (ready)
				Assert.That((tank.Location - target.Location).LengthSquared, Is.LessThan((start - target.Location).LengthSquared));
			else
				Assert.That(tank.Location, Is.EqualTo(start));
		}

		[Test]
		public void ScenarioChronosphereGrantTeleportsWithoutLauncher()
		{
			var source = new CPos(4, 4);
			var destination = new CPos(12, 4);
			var tank = Create("chronotank", source, owner);
			var manager = owner.PlayerActor.Trait<SupportPowerManager>();
			var runtime = CampaignRuntime("1,8,0,0", "1,33,11,3,0,0,0,0,A", "Owner", mapScenario: true);
			CampaignCall(runtime, "EvaluateTriggers");
			Tick(1);

			const string PowerKey = "Chronoshift_script";
			Assert.That(manager.Powers[PowerKey].Ready, Is.True);
			var order = new Order(PowerKey, manager.Self, Target.FromCell(world, destination), false) { ExtraLocation = source };
			manager.ResolveOrder(manager.Self, order);
			Tick(3);

			Assert.That(tank.Location, Is.EqualTo(destination));
			Assert.That(manager.Powers.ContainsKey(PowerKey), Is.False);
		}

		const string ProductionScenarioBuildingRules = @"test-buildable:
	AlwaysVisible:
	Building:
		Dimensions: 1,1
		Footprint: x
		TerrainTypes: Clear
	Valued:
		Cost: 90
	Buildable:
		Queue: Building
		BuildDuration: 200
		BuildDurationModifier: 100
";

		static string ProductionScenarioSource(bool baseGame)
		{
			var infantry = baseGame ? "2" : "victim";
			var building = baseGame ? "1" : "test-buildable";
			return "[Houses]\n0=Owner\n[Owner]\nCountry=Americans\nTechLevel=4\n" +
				"[victim]\nTechLevel=-1\n[test-buildable]\nTechLevel=-1\n[Triggers]\nT=Owner,<none>,Unlock,0,1,1,1,0\nL=Owner,<none>,Lock,0,1,1,1,0\n" +
				$"[Events]\nT=1,36,0,1\nL=1,36,0,2\n[Actions]\nT=2,106,9,{infantry},0,0,0,0,4,106,9,{building},0,0,0,0,4\n" +
				$"L=2,106,9,{infantry},0,0,0,0,-1,106,9,{building},0,0,0,0,-1\n";
		}

		[Test]
		[Property("CampaignProduction", "yr")]
		public void ScenarioTechLevelChangeUnlocksRealProductionOrder() => VerifyScenarioTechLevelProduction();

		[Test]
		[Property("CampaignProduction", "ra2")]
		public void BaseGameTechLevelChangeResolvesNumericOperandInProduction() => VerifyScenarioTechLevelProduction();

		void VerifyScenarioTechLevelProduction()
		{
			Create("test-barracks", new CPos(5, 5), owner);
			Tick(2);
			var queues = owner.PlayerActor.TraitsImplementing<ClassicProductionQueue>();
			var queue = queues.Single(q => q.Info.Type == "Infantry");
			var buildingQueue = queues.Single(q => q.Info.Type == "Building");
			var order = Order.StartProduction(owner.PlayerActor, "victim", 1);
			var buildOrder = Order.StartProduction(owner.PlayerActor, "test-buildable", 1);
			var placement = (IResolveOrder)owner.PlayerActor.Trait<PlaceBuilding>();
			Order PlaceAt(CPos cell) => new("PlaceBuilding", owner.PlayerActor, Target.FromCell(world, cell), false)
			{
				TargetString = "test-buildable",
				ExtraData = owner.PlayerActor.ActorID
			};
			var resources = owner.PlayerActor.Trait<PlayerResources>();
			resources.GiveCash(500);
			Assert.That(queue.Enabled, Is.True);
			queue.ResolveOrder(owner.PlayerActor, order);
			Assert.That(queue.CurrentItem(), Is.Null);

			var runtime = world.WorldActor.Trait<RetailCampaignRuntime>();
			var locals = (HashSet<int>)typeof(RetailCampaignRuntime).GetField("locals", CampaignPrivate).GetValue(runtime);
			locals.Add(1);
			Tick(2);

			Assert.That(queue.BuildableItems().Select(item => item.Name), Does.Contain("victim"));
			queue.ResolveOrder(owner.PlayerActor, order);
			Assert.That(queue.CurrentItem()?.Item, Is.EqualTo("victim"));
			Tick(220);
			Assert.That(world.Actors.Count(a => a.Info.Name == "victim" && a.Owner == owner), Is.EqualTo(1));
			Assert.That(queue.CurrentItem(), Is.Null);

			buildingQueue.ResolveOrder(owner.PlayerActor, buildOrder);
			Tick(220);
			Assert.That(buildingQueue.CurrentItem()?.Done, Is.True);
			placement.ResolveOrder(owner.PlayerActor, PlaceAt(new CPos(10, 5)));
			Tick(1);
			Assert.That(buildingQueue.CurrentItem(), Is.Null);
			Assert.That(world.Actors.Count(a => a.Info.Name == "test-buildable" && a.Owner == owner), Is.EqualTo(1));

			var balance = resources.GetCashAndResources();
			buildingQueue.ResolveOrder(owner.PlayerActor, buildOrder);
			Tick(220);
			Assert.That(buildingQueue.CurrentItem()?.Done, Is.True);

			queue.ResolveOrder(owner.PlayerActor, order);
			Tick(2);
			Assert.That(queue.CurrentItem()?.Done, Is.False);
			Assert.That(resources.GetCashAndResources(), Is.LessThan(balance));

			locals.Add(2);
			Tick(6);
			Assert.That(queue.CurrentItem(), Is.Null);
			Assert.That(buildingQueue.CurrentItem(), Is.Null);
			placement.ResolveOrder(owner.PlayerActor, PlaceAt(new CPos(12, 5)));
			Tick(1);
			Assert.That(world.Actors.Count(a => a.Info.Name == "test-buildable" && a.Owner == owner), Is.EqualTo(1));
			Assert.That(resources.GetCashAndResources(), Is.EqualTo(balance));
			Assert.That(queue.BuildableItems().Select(item => item.Name), Does.Not.Contain("victim"));
			queue.ResolveOrder(owner.PlayerActor, order);
			Assert.That(queue.CurrentItem(), Is.Null);
			Assert.That(world.Actors.Count(a => a.Info.Name == "victim" && a.Owner == owner), Is.EqualTo(1));
		}

		sealed class WaypointAudioTestSound : ISound
		{
			public float Volume { get; set; }
			public float SeekPosition => 0;
			public bool Complete { get; set; }
			public void SetPosition(WPos pos) { }
		}

		[Test]
		public void WaypointAudioRepeatsAllSamplesAfterConfiguredDelay()
		{
			var played = new List<string>();
			var sound = new WaypointAudioTestSound();
			var playback = new Ra2WaypointAudioPlayback(new[] { "a", "b" }, playAll: true, random: false, 80, 80);

			ISound Play(string name)
			{
				played.Add(name);
				sound = new WaypointAudioTestSound();
				return sound;
			}

			Assert.That(playback.Advance(0, Play), Is.True);
			sound.Complete = true;
			playback.Advance(40, Play);
			playback.Advance(80, Play);
			Assert.That(played, Is.EqualTo(new[] { "a" }));
			playback.Advance(120, Play);
			sound.Complete = true;
			playback.Advance(160, Play);
			playback.Advance(240, Play);
			Assert.That(played, Is.EqualTo(new[] { "a", "b", "a" }));
		}

		[Test]
		public void WaypointAudioLimitCountsActiveCueAcrossWaypoints()
		{
			var first = new CPos(5, 5);
			var second = new CPos(9, 5);
			var waypoints = world.WorldActor.Trait<SpawnMapActors>().Actors;
			waypoints["Waypoint@16"] = Create("campaignunit", first);
			waypoints["Waypoint@17"] = Create("campaignunit", second);
			var runtime = CampaignRuntime("1,8,0,0", "1,116,0,17,0,0,0,0,Q", mapScenario: true);
			var loops = (Dictionary<CPos, List<Ra2WaypointAudioPlayback>>)typeof(RetailCampaignRuntime)
				.GetField("scriptedWaypointAudioLoops", CampaignPrivate).GetValue(runtime);
			loops.Add(first, new List<Ra2WaypointAudioPlayback> { new(new[] { "a" }, true, false, 80, 80, cue: "BuildingFireMed") });
			var sounds = (Dictionary<CPos, List<(string Cue, ISound Sound)>>)typeof(RetailCampaignRuntime)
				.GetField("scriptedWaypointSounds", CampaignPrivate).GetValue(runtime);
			sounds.Add(second, new List<(string, ISound)>
			{
				("buildingfiremed", new WaypointAudioTestSound()),
				("BuildingFireMed", new WaypointAudioTestSound { Complete = true }),
				("Other", new WaypointAudioTestSound()),
			});

			var checkLimit = typeof(RetailCampaignRuntime).GetMethod("WaypointAudioLimitReached", CampaignPrivate);
			bool Reached(int limit) => (bool)checkLimit.Invoke(runtime, new object[] { "BuildingFireMed", limit });

			Assert.That(Reached(2), Is.True);
			Assert.That(Reached(3), Is.False);
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(Reached(2), Is.False);
		}

		[Test]
		public void ScriptedDarknessCrateReshroudsOnlyTheCollector()
		{
			var pickup = new CPos(9, 5);
			var distant = new CPos(15, 5);
			var other = world.Players.First(p => p != owner && !p.NonCombatant);
			owner.Shroud.ExploreAll();
			other.Shroud.ExploreAll();
			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@16"] = Create("campaignwaypoint", pickup);
			var runtime = CampaignRuntime("1,8,0,0", "1,108,0,7,0,0,0,0,Q", triggerHouse: "Owner", mapScenario: true);
			CampaignCall(runtime, "EvaluateTriggers");

			var crate = world.Actors.Single(a => a.Info.Name == "crate");
			var collector = Create("campaignunit", pickup);
			var ordinary = Create("crate", distant);
			Assert.That(ordinary.TraitsImplementing<Ra2ScriptedCrateAction>().Select(a => a.GetSelectionSharesOuter(collector)), Is.All.Zero);
			Assert.That(crate.Location, Is.EqualTo(pickup));
			crate.Trait<INotifyCrushed>().OnCrush(crate, collector, new BitSet<CrushClass>("crate"));
			((ITick)owner.Shroud).Tick(owner.PlayerActor);
			((ITick)other.Shroud).Tick(other.PlayerActor);

			Assert.That(owner.Shroud.IsExplored(distant), Is.False);
			Assert.That(other.Shroud.IsExplored(distant), Is.True);
		}

		[Test]
		public void ScriptedIcbmCrateGrantsOneLaunchToCollector()
		{
			const string key = "NukePowerInfoOrder_script";
			var pickup = new CPos(9, 5);
			var collector = Create("campaignunit", pickup);
			var manager = owner.PlayerActor.Trait<SupportPowerManager>();
			var opposingManager = world.Players.First(p => p.InternalName == "Enemy").PlayerActor.Trait<SupportPowerManager>();

			void Collect()
			{
				world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@16"] = collector;
				var runtime = CampaignRuntime("1,8,0,0", "1,108,0,12,0,0,0,0,Q", triggerHouse: "Enemy", mapScenario: true);
				CampaignCall(runtime, "EvaluateTriggers");
				var crate = world.Actors.Single(a => a.Info.Name == "crate");
				crate.Trait<INotifyCrushed>().OnCrush(crate, collector, new BitSet<CrushClass>("crate"));
				Tick(1);
				Assert.That(crate.Disposed, Is.True);
			}

			Collect();
			Assert.That(manager.Powers.ContainsKey(key), Is.True);
			var power = manager.Powers[key];
			Assert.That(power.Ready, Is.True);
			Assert.That(opposingManager.Powers.ContainsKey(key), Is.False);
			Collect();
			Assert.That(manager.Powers[key], Is.SameAs(power));

			var order = new Order(key, manager.Self, Target.FromCell(world, new CPos(5, 5)), false);
			manager.ResolveOrder(manager.Self, order);
			Assert.That(manager.Powers.ContainsKey(key), Is.False);
			Tick(4);

			Collect();
			Assert.That(manager.Powers[key].Ready, Is.True);
		}

		[Test]
		public void RandomOreCratePlantsOreWhenConfigured()
		{
			var pickup = new CPos(9, 5);
			var collector = Create("campaignunit", pickup);
			var crate = Create("weightedorecrate", pickup);
			var action = crate.TraitsImplementing<Ra2ScriptedCrateAction>().Single(a => a.Info.RewardType == "ore");
			Assert.That(action.GetSelectionSharesOuter(collector), Is.EqualTo(5));
			crate.Trait<INotifyCrushed>().OnCrush(crate, collector, new BitSet<CrushClass>("crate"));
			world.Tick();

			Assert.That(crate.Disposed, Is.True);
			Assert.That(world.WorldActor.Trait<IResourceLayer>().GetResource(pickup).Type, Is.EqualTo("Ore"));
		}

		[TestCase(false)]
		[TestCase(true)]
		public void ScriptedOreCrateSeedsNearbyTerrainWithoutReplacingGems(bool gemsAtPickup)
		{
			var pickup = new CPos(9, 5);
			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@16"] = Create("campaignwaypoint", pickup);
			var runtime = CampaignRuntime("1,8,0,0", "1,108,0,17,0,0,0,0,Q", triggerHouse: "Owner", mapScenario: true);
			CampaignCall(runtime, "EvaluateTriggers");
			var collector = Create("campaignunit", pickup);
			var resources = world.WorldActor.Trait<IResourceLayer>();
			if (gemsAtPickup)
				Assert.That(resources.AddResource("Gems", pickup, 4), Is.EqualTo(4));

			var originalDensity = resources.GetResource(pickup).Density;
			var emptyCells = world.Map.AllCells.Where(c => resources.GetResource(c).Type == null).ToArray();

			var crate = world.Actors.Single(a => a.Info.Name == "crate");
			crate.Trait<INotifyCrushed>().OnCrush(crate, collector, new BitSet<CrushClass>("crate"));
			world.Tick();

			Assert.That(crate.Disposed, Is.True);
			var pickupResource = resources.GetResource(pickup);
			Assert.That(pickupResource.Type, Is.EqualTo(gemsAtPickup ? "Gems" : "Ore"));
			if (gemsAtPickup)
				Assert.That(pickupResource.Density, Is.EqualTo(originalDensity));
			var seeded = emptyCells.Where(c => resources.GetResource(c).Type == "Ore").ToArray();
			Assert.That(seeded.Length, Is.InRange(2, 21));
			var center = world.Map.CenterOfCell(pickup);
			Assert.That(seeded.All(c => (world.Map.CenterOfCell(c) - center).HorizontalLength <= 3800), Is.True);
		}

		[Test]
		public void ScriptedCloakCrateAffectsNearbyOwnersAndExcludesBoundary()
		{
			var pickup = new CPos(9, 5);
			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@16"] = Create("campaignwaypoint", pickup);
			var runtime = CampaignRuntime("1,8,0,0", "1,108,0,3,0,0,0,0,Q", triggerHouse: "Owner", mapScenario: true);
			CampaignCall(runtime, "EvaluateTriggers");
			var collector = Create("cloakcollector", pickup);
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var nearby = Create("cloakcollector", pickup + new CVec(2, 0), enemy);
			var boundary = Create("cloakcollector", pickup + new CVec(3, 0), enemy);
			Assert.That((boundary.CenterPosition - collector.CenterPosition).Length, Is.EqualTo(3072));

			var crate = world.Actors.Single(a => a.Info.Name == "crate");
			crate.Trait<INotifyCrushed>().OnCrush(crate, collector, new BitSet<CrushClass>("crate"));
			world.Tick();

			Assert.That(collector.Trait<Cloak>().Cloaked, Is.True);
			Assert.That(nearby.Trait<Cloak>().Cloaked, Is.True);
			Assert.That(boundary.Trait<Cloak>().Cloaked, Is.False);
		}

		[Test]
		public void ScriptedExplosionDamagesCollectorAndHitsFiveCells()
		{
			var pickup = new CPos(9, 5);
			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@16"] = Create("campaignwaypoint", pickup);
			var runtime = CampaignRuntime("1,8,0,0", "1,108,0,4,0,0,0,0,Q", triggerHouse: "Owner", mapScenario: true);
			CampaignCall(runtime, "EvaluateTriggers");
			var occupants = new Dictionary<CPos, Actor>();
			for (var y = -2; y <= 2; y++)
				for (var x = -2; x <= 2; x++)
				{
					var cell = pickup + new CVec(x, y);
					occupants.Add(cell, Create("explosioncollector", cell));
				}

			var collector = occupants[pickup];
			world.Tick();
			var crate = world.Actors.Single(a => a.Info.Name == "crate");

			crate.Trait<INotifyCrushed>().OnCrush(crate, collector, new BitSet<CrushClass>("crate"));

			Assert.That(collector.Trait<IHealth>().HP, Is.LessThanOrEqualTo(3500));
			Assert.That(occupants.Values.Sum(a => 4000 - a.Trait<IHealth>().HP), Is.EqualTo(3000));
		}

		[Test]
		public void ScriptedGasDamagesOverlappingCells()
		{
			var pickup = new CPos(9, 5);
			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@16"] = Create("campaignwaypoint", pickup);
			var runtime = CampaignRuntime("1,8,0,0", "1,108,0,16,0,0,0,0,Q", triggerHouse: "Owner", mapScenario: true);
			CampaignCall(runtime, "EvaluateTriggers");
			var collector = Create("explosioncollector", pickup);
			var corner = Create("gaspronecollector", pickup + new CVec(1, 1));
			var outside = Create("explosioncollector", pickup + new CVec(3, 0));
			world.Tick();
			var crate = world.Actors.Single(a => a.Info.Name == "crate");

			crate.Trait<INotifyCrushed>().OnCrush(crate, collector, new BitSet<CrushClass>("crate"));

			Assert.That(collector.Trait<IHealth>().HP, Is.EqualTo(3500));
			Assert.That(corner.Trait<IHealth>().HP, Is.EqualTo(3100));
			Assert.That(outside.Trait<IHealth>().HP, Is.EqualTo(4000));
			world.Tick(); // Publish the clouds at frame end.
			Assert.That(world.SyncedEffects.Count(), Is.EqualTo(9));
			_ = world.SyncHash();
			for (var tick = 0; tick < 59; tick++)
				world.Tick();

			Assert.That(collector.Trait<IHealth>().HP, Is.EqualTo(3500));
			world.Tick();
			Assert.That(collector.Trait<IHealth>().HP, Is.EqualTo(3495));
			Assert.That(outside.Trait<IHealth>().HP, Is.EqualTo(4000));

			for (var tick = 0; tick < 2048; tick++)
				world.Tick();

			Assert.That(world.SyncedEffects, Is.Empty);
		}

		[Test]
		public void ScriptedNapalmDamagesCollectorDirectlyAndAtTheImpact()
		{
			var pickup = new CPos(9, 5);
			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@16"] = Create("campaignwaypoint", pickup);
			var runtime = CampaignRuntime("1,8,0,0", "1,108,0,5,0,0,0,0,Q", triggerHouse: "Owner", mapScenario: true);
			CampaignCall(runtime, "EvaluateTriggers");
			var collector = Create("napalmcollector", pickup);
			var bystander = Create("napalmcollector", new CPos(10, 5));
			world.Tick();

			var crate = world.Actors.Single(a => a.Info.Name == "crate");
			var impact = WPos.Lerp(world.Map.CenterOfCell(crate.Location), collector.CenterPosition, 1, 2);
			var inImpactQuery = world.FindActorsInCircle(impact, new WDist(512) + world.ActorMap.LargestActorRadius).Contains(collector);
			crate.Trait<INotifyCrushed>().OnCrush(crate, collector, new BitSet<CrushClass>("crate"));

			Assert.That(collector.Trait<IHealth>().HP, Is.EqualTo(800),
				$"Impact {impact}, collector {collector.CenterPosition}, spatial query includes collector: {inImpactQuery}");
			Assert.That(bystander.Trait<IHealth>().HP, Is.EqualTo(2000));
		}

		[TestCase(0)]
		[TestCase(1)]
		public void ScriptedCrateUsesFrameToChooseBetweenWaterCells(int ticks)
		{
			var waypoint = new CPos(9, 5);
			var above = waypoint + new CVec(0, -1);
			var below = waypoint + new CVec(0, 1);
			var water = world.Map.Rules.TerrainInfo.GetTerrainIndex("Water");
			foreach (var cell in new[] { waypoint, above, below })
				world.Map.CustomTerrain[cell] = water;

			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@16"] = Create("campaignunit", waypoint);
			for (var i = 0; i < ticks; i++)
				world.Tick();

			var runtime = CampaignRuntime("1,8,0,0", "1,108,0,6,0,0,0,0,Q", triggerHouse: "Owner", mapScenario: true);
			CampaignCall(runtime, "EvaluateTriggers");

			var crate = world.Actors.Single(actor => actor.Info.Name == "crate");
			Assert.That(crate.Location, Is.EqualTo(world.WorldTick % 2 == 0 ? above : below));
		}

		[Test]
		public void ScriptedCrateCountsBothOriginEdgeVisits()
		{
			var origin = new CPos(9, 5);
			var adjacent = origin + new CVec(0, -1);
			var water = world.Map.Rules.TerrainInfo.GetTerrainIndex("Water");
			foreach (var cell in new[] { origin, adjacent })
			{
				world.Map.CustomTerrain[cell] = water;
				world.Map.Height[cell + new CVec(1, 1)] = 2;
			}

			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@16"] = Create("campaignwaypoint", origin);
			var runtime = CampaignRuntime("1,8,0,0", "1,108,0,6,0,0,0,0,Q", triggerHouse: "Owner", mapScenario: true);
			Assert.That(world.WorldTick, Is.EqualTo(1));
			CampaignCall(runtime, "EvaluateTriggers");

			Assert.That(world.Actors.Single(actor => actor.Info.Name == "crate").Location, Is.EqualTo(origin));
		}

		[TestCase(true)]
		[TestCase(false)]
		public void ScriptedCratePrefersProjectedCellOverEarlierFallback(bool hasPreferredCell)
		{
			var waypoint = new CPos(9, 5);
			var fallback = waypoint + new CVec(0, -1);
			var preferred = waypoint + new CVec(0, 2);
			var water = world.Map.Rules.TerrainInfo.GetTerrainIndex("Water");
			world.Map.CustomTerrain[waypoint] = water;
			world.Map.CustomTerrain[fallback] = water;
			world.Map.Height[fallback + new CVec(1, 1)] = 2;
			if (hasPreferredCell)
				world.Map.CustomTerrain[preferred] = water;

			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@16"] = Create("campaignunit", waypoint);
			var runtime = CampaignRuntime("1,8,0,0", "1,108,0,6,0,0,0,0,Q", triggerHouse: "Owner", mapScenario: true);
			CampaignCall(runtime, "EvaluateTriggers");

			var crate = world.Actors.Single(actor => actor.Info.Name == "crate");
			Assert.That(crate.Location, Is.EqualTo(hasPreferredCell ? preferred : fallback));
		}

		[TestCase(true, false)]
		[TestCase(true, true)]
		[TestCase(false, false)]
		public void RetailPreplacedCratesKeepOnlyImplicitLifetimes(bool preplaced, bool explicitDuration)
		{
			var inits = new OpenRA.Primitives.TypeDictionary { new LocationInit(new CPos(9, 5)), new OwnerInit(owner) };
			if (preplaced)
				inits.Add(new SpawnedByMapInit());
			if (explicitDuration)
				inits.Add(new CrateDurationInit(1));
			var actor = world.CreateActor("crate", inits);
			for (var i = 0; i < 6000; i++)
				((ITick)actor.Trait<Crate>()).Tick(actor);
			world.Tick();
			Assert.That(actor.IsInWorld, Is.EqualTo(preplaced && !explicitDuration));
		}

		[TestCase(false, true, false)]
		[TestCase(true, false, false)]
		[TestCase(true, true, true)]
		public void ScriptedCrateOnlyExpiresWithRandomCratesInNoncampaignGames(bool mapScenario, bool randomCrates, bool expires)
		{
			world.LobbyInfo.GlobalSettings.LobbyOptions["crates"] = new OpenRA.Network.Session.LobbyOptionState
			{
				Value = randomCrates.ToString(),
			};
			var origin = new CPos(9, 5);
			var runtime = CampaignRuntime("1,8,0,0", "0", mapScenario: mapScenario);
			runtime.PlaceScriptedCrate("20", origin);
			var crate = world.Actors.Single(actor => actor.Info.Name == "crate");
			var lifetime = (ITick)crate.Trait<Crate>();
			for (var tick = 0; tick < 6000; tick++)
				lifetime.Tick(crate);

			world.Tick();
			Assert.That(crate.IsInWorld, Is.EqualTo(!expires));
		}

		[TestCase(1, 255, 0, 1, false)]
		[TestCase(1, 255, 3, 3, false)]
		[TestCase(1, 2, 3, 2, false)]
		[TestCase(4, 2, 3, 2, false)]
		[TestCase(1, 0, 3, 0, false)]
		[TestCase(1, 255, 3, 3, true)]
		public void InitialCratesUseHumanSlotsAndRetailClamp(int minimum, int maximum, int humans, int expected, bool floodMap = false)
		{
			if (floodMap)
			{
				var water = world.Map.Rules.TerrainInfo.GetTerrainIndex("Water");
				foreach (var cell in world.Map.AllCells)
					world.Map.CustomTerrain[cell] = water;
			}

			var settings = world.LobbyInfo;
			settings.GlobalSettings.LobbyOptions["crates"] = new OpenRA.Network.Session.LobbyOptionState { Value = "True" };
			for (var i = 0; i < humans; i++)
				settings.Clients.Add(new OpenRA.Network.Session.Client { Slot = $"Human{i}" });

			settings.Clients.Add(new OpenRA.Network.Session.Client { Slot = "AI", Bot = "test" });
			settings.Clients.Add(new OpenRA.Network.Session.Client());
			var spawner = world.WorldActor.Trait<CrateSpawner>();
			FieldLoader.Load(world.WorldActor.Info.TraitInfo<CrateSpawnerInfo>(), new MiniYaml(null, new[]
			{
				new MiniYamlNode("InitialCratesPerHuman", "true"),
				new MiniYamlNode("Minimum", minimum.ToString(System.Globalization.CultureInfo.InvariantCulture)),
				new MiniYamlNode("Maximum", maximum.ToString(System.Globalization.CultureInfo.InvariantCulture)),
				new MiniYamlNode("SpawnInterval", "1"),
				new MiniYamlNode("WaterChance", "0"),
			}));
			((INotifyCreated)spawner).Created(world.WorldActor);
			var preplaced = Create("crate", new CPos(9, 5));
			world.Tick();
			Assert.That(spawner.UsedPlacementSlots, Is.EqualTo(expected));
			Assert.That(world.Actors.Count(actor => actor.Info.Name == "crate"), Is.EqualTo(expected + 1));
			Assert.That(world.Actors.Where(actor => actor.Info.Name == "crate").Select(actor => actor.Location).Distinct().Count(),
				Is.EqualTo(expected + 1));

			world.Tick();
			Assert.That(spawner.UsedPlacementSlots, Is.EqualTo(expected));
			Assert.That(preplaced.IsInWorld, Is.True);
		}

		[TestCase(true, true, true, false, true)]
		[TestCase(true, false, true, false, true)]
		[TestCase(false, true, true, false, true)]
		[TestCase(false, false, true, false, false)]
		[TestCase(false, true, true, true, false)]
		[TestCase(true, true, false, false, false)]
		public void NoncampaignCrateReplacementMatchesRemovalCause(bool registered, bool collected, bool randomCrates, bool purchased, bool replaced)
		{
			world.LobbyInfo.GlobalSettings.LobbyOptions["crates"] = new OpenRA.Network.Session.LobbyOptionState
			{
				Value = randomCrates.ToString(),
			};
			var spawner = world.WorldActor.Trait<CrateSpawner>();
			((INotifyCreated)spawner).Created(world.WorldActor);
			var origin = new CPos(9, 5);
			var crate = world.CreateActor("crate", new TypeDictionary
			{
				new OwnerInit(world.WorldActor.Owner),
				new LocationInit(origin),
				new CrateDurationInit(1),
				new CratePlacementSlotInit(registered),
				new CrateSkipPickupReplacementInit(purchased),
			});
			if (collected)
			{
				var collector = Create("campaignunit", origin + new CVec(1, 0));
				crate.Trait<INotifyCrushed>().OnCrush(crate, collector, new BitSet<CrushClass>("crate"));
			}
			else
				((ITick)crate.Trait<Crate>()).Tick(crate);

			world.Tick();
			Assert.That(crate.IsInWorld, Is.False);
			Assert.That(world.Actors.Count(actor => actor.Info.Name == "crate"), Is.EqualTo(replaced ? 1 : 0));
			Assert.That(spawner.UsedPlacementSlots, Is.EqualTo(replaced ? 1 : 0));
		}

		[Test]
		public void NoncampaignCratePlacementSharesSlotsWithRandomSpawner()
		{
			var runtime = CampaignRuntime("1,8,0,0", "0", mapScenario: true);
			var origin = new CPos(9, 5);
			var spawner = world.WorldActor.Trait<CrateSpawner>();
			var randomSpawn = typeof(CrateSpawner).GetMethod("SpawnCrate", CampaignPrivate);
			var preplaced = Create("crate", origin + new CVec(0, 2));
			Assert.That(spawner.UsedPlacementSlots, Is.Zero);

			var registered = Enumerable.Range(0, 255).Select(_ => world.CreateActor("crate", new TypeDictionary
			{
				new OwnerInit(world.WorldActor.Owner),
				new LocationInit(preplaced.Location),
				new CratePlacementSlotInit(true),
			})).ToArray();

			var crateCount = world.Actors.Count(actor => actor.Info.Name == "crate");
			runtime.PlaceScriptedCrate("20", origin);
			Assert.That(spawner.UsedPlacementSlots, Is.EqualTo(256));

			randomSpawn.Invoke(spawner, new object[] { world.WorldActor });
			runtime.PlaceScriptedCrate("20", origin + new CVec(1, 0));
			world.Tick();
			Assert.That(world.Actors.Count(actor => actor.Info.Name == "crate"), Is.EqualTo(crateCount + 1));

			registered[0].Dispose();
			world.Tick();
			Assert.That(spawner.UsedPlacementSlots, Is.EqualTo(255));

			randomSpawn.Invoke(spawner, new object[] { world.WorldActor });
			world.Tick();
			Assert.That(spawner.UsedPlacementSlots, Is.EqualTo(256));
		}

		[Test]
		public void CampaignScriptedCrateSlotsRemainUsedAfterPickup()
		{
			var origin = new CPos(9, 5);
			var collector = Create("campaignunit", origin + new CVec(1, 0));
			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@16"] = Create("campaignwaypoint", origin);
			var runtime = CampaignRuntime("1,8,0,0", "0");
			var create = typeof(RetailCampaignRuntime).GetMethod("CreateCrate", CampaignPrivate);
			var crushClasses = new BitSet<CrushClass>("crate");

			for (var slot = 0; slot < 256; slot++)
			{
				if (slot == 0)
					runtime.PlaceScriptedCrate("20", origin, collector);
				else
					create.Invoke(runtime, new object[] { "0", 16 });
				var crate = world.Actors.Single(actor => actor.Info.Name == "crate");
				if (slot == 0)
				{
					create.Invoke(runtime, new object[] { "0", 16 });
					Assert.That(world.Actors.Count(actor => actor.Info.Name == "crate"), Is.EqualTo(1));
				}

				crate.Trait<INotifyCrushed>().OnCrush(crate, collector, crushClasses);
				world.Tick();
			}

			create.Invoke(runtime, new object[] { "0", 16 });
			Assert.That(world.Actors.Any(actor => actor.Info.Name == "crate"), Is.False);
		}

		[Test]
		public void ScriptedCrateDoesNotRelocateForExistingCrateOverlay()
		{
			var origin = new CPos(9, 5);
			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@16"] = Create("campaignwaypoint", origin);
			var runtime = CampaignRuntime("1,8,0,0", "1,108,0,6,0,0,0,0,Q", triggerHouse: "Owner", mapScenario: true);
			CampaignCall(runtime, "EvaluateTriggers");
			var original = world.Actors.Single(actor => actor.Info.Name == "crate");
			Assert.That(original.Location, Is.EqualTo(origin));

			var secondTrigger = CampaignRuntime("1,8,0,0", "1,108,0,2,0,0,0,0,Q", triggerHouse: "Owner", mapScenario: true);
			CampaignCall(secondTrigger, "EvaluateTriggers");

			Assert.That(world.Actors.Where(actor => actor.Info.Name == "crate"), Is.EqualTo(new[] { original }));
		}

		[TestCase((byte)1)]
		[TestCase((byte)2)]
		[TestCase((byte)3)]
		public void ScriptedCrateDoesNotReplaceLiveVeinOverlay(byte kind)
		{
			var origin = new CPos(9, 5);
			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@16"] = Create("campaignwaypoint", origin);
			var runtime = CampaignRuntime("1,8,0,0", "1,108,0,6,0,0,0,0,Q", triggerHouse: "Owner", mapScenario: true);
			var overlays = new Dictionary<CPos, (byte Kind, byte Stage)> { [origin] = (kind, 0) };
			typeof(RetailCampaignRuntime).GetField("mutableVeinOverlays", BindingFlags.Instance | BindingFlags.NonPublic)
				.SetValue(runtime, overlays);

			CampaignCall(runtime, "EvaluateTriggers");

			Assert.That(world.Actors.Any(actor => actor.Info.Name == "crate"), Is.False);
			Assert.That(overlays[origin].Kind, Is.EqualTo(kind));
		}

		[Test]
		public void RandomCrateRespectsLiveVeinOverlays()
		{
			var runtime = CampaignRuntime("1,8,0,0", "0", mapScenario: true);
			var overlays = world.Map.AllCells.ToDictionary(cell => cell, _ => ((byte)2, (byte)0));
			typeof(RetailCampaignRuntime).GetField("mutableVeinOverlays", CampaignPrivate).SetValue(runtime, overlays);
			world.WorldActor.AddTrait(runtime);

			var spawner = world.WorldActor.Trait<CrateSpawner>();
			FieldLoader.LoadField(world.WorldActor.Info.TraitInfo<CrateSpawnerInfo>(), "InitialCratesPerHuman", "true");
			var spawn = typeof(CrateSpawner).GetMethod("SpawnCrateCore", CampaignPrivate);
			spawn.Invoke(spawner, new object[] { world.WorldActor, true });
			Assert.That(world.Actors.Any(actor => actor.Info.Name == "crate"), Is.False);

			overlays.Clear();
			spawn.Invoke(spawner, new object[] { world.WorldActor, true });
			Assert.That(world.Actors.Count(actor => actor.Info.Name == "crate"), Is.EqualTo(1));
		}

		[TestCase("Ore")]
		[TestCase("Gems")]
		public void ScriptedCrateDoesNotReplaceResourceOverlay(string resource)
		{
			var waypoint = new CPos(9, 5);
			var resources = world.WorldActor.Trait<IResourceLayer>();
			Assert.That(resources.AddResource(resource, waypoint, 4), Is.EqualTo(4));
			var originalDensity = resources.GetResource(waypoint).Density;
			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@16"] = Create("campaignwaypoint", waypoint);
			var runtime = CampaignRuntime("1,8,0,0", "1,108,0,6,0,0,0,0,Q", triggerHouse: "Owner", mapScenario: true);

			CampaignCall(runtime, "EvaluateTriggers");

			Assert.That(world.Actors.Any(actor => actor.Info.Name == "crate"), Is.False);
			Assert.That(resources.GetResource(waypoint).Type, Is.EqualTo(resource));
			Assert.That(resources.GetResource(waypoint).Density, Is.EqualTo(originalDensity));
		}

		[TestCase(false, true)]
		[TestCase(true, true)]
		[TestCase(true, false)]
		public void ScriptedCrateSearchesNearbyCellsWithMatchingTerrain(bool water, bool hasFreeCell)
		{
			var waypoint = new CPos(9, 5);
			var adjacent = waypoint + new CVec(1, 0);
			if (water)
			{
				var waterIndex = world.Map.Rules.TerrainInfo.GetTerrainIndex("Water");
				world.Map.CustomTerrain[waypoint] = waterIndex;
				if (hasFreeCell)
					world.Map.CustomTerrain[adjacent] = waterIndex;
			}

			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@16"] = Create("campaignunit", waypoint);
			var runtime = CampaignRuntime("1,8,0,0", "1,108,0,6,0,0,0,0,Q", triggerHouse: "Owner", mapScenario: true);
			CampaignCall(runtime, "EvaluateTriggers");

			var crate = world.Actors.SingleOrDefault(a => a.Info.Name == "crate");
			if (!hasFreeCell)
				Assert.That(crate, Is.Null);
			else if (water)
				Assert.That(crate.Location, Is.EqualTo(adjacent));
			else
				Assert.That((crate.Location - waypoint).LengthSquared, Is.InRange(1, 2));
		}

		[TestCase("13", "invulnerability")]
		[TestCase("269", "invulnerability")]
		[TestCase("+013", "invulnerability")]
		[TestCase("-243", "invulnerability")]
		[TestCase("15", "ion-storm")]
		[TestCase("18", "pod")]
		public void InactiveScriptedCrateIsConsumedWithoutRandomReward(string powerup, string reward)
		{
			var pickup = new CPos(9, 5);
			var collector = Create("campaignunit", pickup);
			var resources = owner.PlayerActor.Trait<PlayerResources>();
			var cash = resources.Cash;
			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@16"] = collector;
			var runtime = CampaignRuntime("1,8,0,0", $"1,108,0,{powerup},0,0,0,0,Q", triggerHouse: "Owner", mapScenario: true);
			CampaignCall(runtime, "EvaluateTriggers");

			var crate = world.Actors.Single(a => a.Info.Name == "crate");
			var selected = crate.TraitsImplementing<Ra2ScriptedCrateAction>()
				.Single(a => a.GetSelectionSharesOuter(collector) > 0);
			Assert.That(selected.Info.RewardType, Is.EqualTo(reward));
			crate.Trait<INotifyCrushed>().OnCrush(crate, collector, new BitSet<CrushClass>("crate"));
			world.Tick();

			Assert.That(crate.Disposed, Is.True);
			Assert.That(resources.Cash, Is.EqualTo(cash));
		}

		[TestCase(true, false)]
		[TestCase(true, true)]
		[TestCase(false, false)]
		public void ScriptedNapalmCrateUsesWaterFallbackOnlyInMultiplayerRules(bool water, bool campaign)
		{
			var pickup = new CPos(9, 5);
			if (water)
				world.Map.CustomTerrain[pickup] = world.Map.Rules.TerrainInfo.GetTerrainIndex("Water");
			world.Map.Visibility = campaign ? MapVisibility.MissionSelector : MapVisibility.Lobby;
			var resources = owner.PlayerActor.Trait<PlayerResources>();
			var cash = resources.Cash;
			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@16"] = Create("campaignwaypoint", pickup);
			var runtime = CampaignRuntime("1,8,0,0", "1,108,0,5,0,0,0,0,Q", triggerHouse: "Owner", mapScenario: !campaign);
			CampaignCall(runtime, "EvaluateTriggers");

			var crate = world.Actors.Single(a => a.Info.Name == "crate");
			Assert.That(crate.Location, Is.EqualTo(pickup));
			var collector = Create("napalmcollector", pickup);
			crate.Trait<INotifyCrushed>().OnCrush(crate, collector, new BitSet<CrushClass>("crate"));
			world.Tick();

			if (water && !campaign)
			{
				Assert.That(resources.Cash - cash, Is.InRange(2000, 2900));
				Assert.That(collector.Trait<IHealth>().HP, Is.EqualTo(2000));
			}
			else
			{
				Assert.That(resources.Cash, Is.EqualTo(cash));
				Assert.That(collector.Trait<IHealth>().HP, Is.LessThan(2000));
			}
		}

		[TestCase("0", null, 5000, 5000)]
		[TestCase("256", "6100 ; custom", 6100, 6100)]
		[TestCase("0", "0", 2001, 2900)]
		[TestCase("6", "6100", 2001, 2900)]
		public void CampaignCrateCashUsesOriginalPayout(string operand, string soloAmount, int minimum, int maximum)
		{
			var collector = Create("campaignunit", new CPos(9, 5));
			var resources = owner.PlayerActor.Trait<PlayerResources>();
			var cash = resources.Cash;
			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@16"] = collector;
			var runtime = CampaignRuntime("1,8,0,0", $"1,108,0,{operand},0,0,0,0,Q", triggerHouse: "Owner");
			if (soloAmount != null)
				((IniFile)typeof(RetailCampaignRuntime).GetField("missionIni", CampaignPrivate).GetValue(runtime))
					.Load(new MemoryStream(Encoding.UTF8.GetBytes($"[CrateRules]\nSoloCrateMoney={soloAmount}\n")));
			CampaignCall(runtime, "EvaluateTriggers");

			var crate = world.Actors.Single(a => a.Info.Name == "crate");
			crate.Trait<INotifyCrushed>().OnCrush(crate, collector, new BitSet<CrushClass>("crate"));
			world.Tick();
			Assert.That(resources.Cash - cash, Is.InRange(minimum, maximum));
		}

		[Test]
		public void ScriptedCratePaysCashWhenUnitMovesOntoWaypoint()
		{
			var cell = new CPos(9, 5);
			var collector = Create("chronoshared", cell - new CVec(2, 0));
			var resources = owner.PlayerActor.Trait<PlayerResources>();
			var cash = resources.Cash;
			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@16"] = Create("campaignwaypoint", cell);
			var runtime = CampaignRuntime("1,8,0,0", "1,108,0,0,0,0,0,0,Q", triggerHouse: "Owner");
			CampaignCall(runtime, "EvaluateTriggers");

			var crate = world.Actors.Single(a => a.Info.Name == "crate");
			Assert.That(crate.Location, Is.EqualTo(cell));
			Assert.That(resources.Cash, Is.EqualTo(cash));
			collector.QueueActivity(collector.Trait<Mobile>().MoveTo(cell, 0));
			Tick(150);

			Assert.That(collector.Location, Is.EqualTo(cell));
			Assert.That(crate.Disposed, Is.True);
			Assert.That(resources.Cash - cash, Is.EqualTo(5000));
		}

		[Test]
		public void ScriptedSquadCrateAwardsCash()
		{
			var pickup = new CPos(9, 5);
			var collector = Create("campaignunit", pickup);
			var resources = owner.PlayerActor.Trait<PlayerResources>();
			var cash = resources.Cash;
			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@16"] = collector;
			var runtime = CampaignRuntime("1,8,0,0", "1,108,0,6,0,0,0,0,Q", triggerHouse: "Owner", mapScenario: true);
			CampaignCall(runtime, "EvaluateTriggers");

			var crate = world.Actors.Single(a => a.Info.Name == "crate");
			crate.Trait<INotifyCrushed>().OnCrush(crate, collector, new BitSet<CrushClass>("crate"));
			world.Tick();
			Assert.That(resources.Cash - cash, Is.InRange(2000, 2900));
		}

		[Test]
		public void RevealWaypointTriggerIncludesRetailDiagonal()
		{
			var center = new CPos(9, 5);
			var diagonal = center + new CVec(2, 2);
			var outside = center + new CVec(3, 0);
			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@16"] = Create("campaignunit", center);
			var runtime = CampaignRuntime("1,8,0,0", "1,17,0,16,0,0,0,0,A", triggerHouse: "Owner", mapScenario: true);
			typeof(RetailCampaignRuntime).GetField("retailRulesIni", CampaignPrivate)
				.SetValue(runtime, new IniFile(new MemoryStream(Encoding.UTF8.GetBytes("[General]\nRevealTriggerRadius=2\n"))));
			owner.Shroud.ResetExploration();
			((ITick)owner.Shroud).Tick(owner.PlayerActor);
			Assert.That(owner.Shroud.IsExplored(diagonal), Is.False);

			CampaignCall(runtime, "EvaluateTriggers");
			((ITick)owner.Shroud).Tick(owner.PlayerActor);

			Assert.That(owner.Shroud.IsExplored(diagonal), Is.True);
			Assert.That(owner.Shroud.IsExplored(outside), Is.False);
		}

		[Test]
		public void RevealWaypointZoneExploresConnectedLandAndCoast()
		{
			var map = world.Map;
			var center = new CPos(2, 2);
			var farLand = new CPos(16, 2);
			var withinCoast = new CPos(9, 5);
			var beyondCoast = new CPos(9, 6);
			var oppositeShore = new CPos(9, 8);
			var water = map.Rules.TerrainInfo.GetTerrainIndex("Water");
			foreach (var cell in map.AllCells)
				if (cell.Y >= 4 && cell.Y <= 7)
					map.CustomTerrain[cell] = water;
			var locomotor = world.WorldActor.TraitsImplementing<Locomotor>().Single(l => l.Info.Name == "tracked");
			var pathFinder = world.WorldActor.Trait<PathFinder>();
			Assert.That(map.GetTerrainInfo(beyondCoast).Type, Is.EqualTo("Water"));
			Assert.That(pathFinder.PathExistsForLocomotor(locomotor, center, oppositeShore), Is.False, "Water must split the fixture into separate zones.");

			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@16"] = Create("campaignunit", center);
			var runtime = CampaignRuntime("1,8,0,0", "1,18,0,16,0,0,0,0,A", triggerHouse: "Owner", mapScenario: true);
			owner.Shroud.ResetExploration();
			((ITick)owner.Shroud).Tick(owner.PlayerActor);
			Assert.That(owner.Shroud.IsExplored(farLand), Is.False);

			CampaignCall(runtime, "EvaluateTriggers");
			((ITick)owner.Shroud).Tick(owner.PlayerActor);

			Assert.That(owner.Shroud.IsExplored(farLand), Is.True);
			Assert.That(owner.Shroud.IsExplored(withinCoast), Is.True);
			Assert.That(owner.Shroud.IsExplored(beyondCoast), Is.False);
			Assert.That(owner.Shroud.IsExplored(oppositeShore), Is.False);
		}

		[Test]
		public void ReshroudWaypointTriggerIncludesRetailBoundaryCells()
		{
			var center = new CPos(9, 5);
			var inside = center + new CVec(2, 2);
			var outside = center + new CVec(3, 0);
			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@16"] = Create("campaignunit", center);
			var runtime = CampaignRuntime("1,8,0,0", "1,101,0,16,0,0,0,0,R", triggerHouse: "Owner", mapScenario: true);
			typeof(RetailCampaignRuntime).GetField("retailRulesIni", CampaignPrivate)
				.SetValue(runtime, new IniFile(new MemoryStream(Encoding.UTF8.GetBytes("[General]\nRevealTriggerRadius=2\n"))));
			owner.Shroud.ExploreAll();
			((ITick)owner.Shroud).Tick(owner.PlayerActor);
			Assert.That(owner.Shroud.IsExplored(inside), Is.True);

			CampaignCall(runtime, "EvaluateTriggers");
			((ITick)owner.Shroud).Tick(owner.PlayerActor);

			Assert.That(owner.Shroud.IsExplored(inside), Is.False);
			Assert.That(owner.Shroud.IsExplored(outside), Is.True);
		}

		[TestCase(false)]
		[TestCase(true)]
		public void FullMapRevealProtectsWaypointUntilExplicitReset(bool reset)
		{
			var center = new CPos(9, 5);
			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@16"] = Create("campaignunit", center);
			var actions = reset
				? "4,16,0,0,0,0,0,0,A,51,0,0,0,0,0,0,A,17,0,16,0,0,0,0,A,101,0,16,0,0,0,0,A"
				: "2,16,0,0,0,0,0,0,A,101,0,16,0,0,0,0,A";
			var runtime = CampaignRuntime("1,8,0,0", actions);
			owner.Shroud.ResetExploration();
			((ITick)owner.Shroud).Tick(owner.PlayerActor);
			Assert.That(owner.Shroud.IsExplored(center), Is.False);

			CampaignCall(runtime, "EvaluateTriggers");
			((ITick)owner.Shroud).Tick(owner.PlayerActor);

			Assert.That(owner.Shroud.IsExplored(center), Is.EqualTo(!reset));
		}

		[Test]
		public void StopWaypointAudioTriggerCancelsOnlyItsOwnLoop()
		{
			var first = new CPos(5, 5);
			var second = new CPos(9, 5);
			var waypoints = world.WorldActor.Trait<SpawnMapActors>().Actors;
			waypoints["Waypoint@16"] = Create("campaignunit", first);
			waypoints["Waypoint@18"] = waypoints["Waypoint@16"];
			waypoints["Waypoint@17"] = Create("campaignunit", second);
			var runtime = CampaignRuntime("1,8,0,0", "1,116,0,17,0,0,0,0,S", mapScenario: true);
			var loops = (Dictionary<CPos, List<Ra2WaypointAudioPlayback>>)typeof(RetailCampaignRuntime)
				.GetField("scriptedWaypointAudioLoops", CampaignPrivate).GetValue(runtime);
			loops.Add(first, new List<Ra2WaypointAudioPlayback> { new(new[] { "a" }, true, false, 80, 80) });
			loops.Add(second, new List<Ra2WaypointAudioPlayback> { new(new[] { "b" }, true, false, 80, 80) });

			CampaignCall(runtime, "EvaluateTriggers");

			Assert.That(loops.Keys, Is.EqualTo(new[] { second }));
		}

		[Test]
		public void MapScenarioAnimationTriggerLoopsAtRetailRate()
		{
			var cell = new CPos(9, 5);
			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@16"] = Create("campaignunit", cell);
			var runtime = CampaignRuntime("1,8,0,0", "1,41,0,186,0,0,0,0,Q", mapScenario: true);
			var registrations = string.Join("\n", Enumerable.Range(0, 186).Select(i => $"{i}=Unused{i}"));
			var rules = $"[Animations]\n{registrations}\n303=FIRE03\n";
			typeof(RetailCampaignRuntime).GetField("retailRulesIni", CampaignPrivate)
				.SetValue(runtime, new IniFile(new MemoryStream(Encoding.UTF8.GetBytes(rules))));
			typeof(RetailCampaignRuntime).GetField("retailArtIni", CampaignPrivate)
				.SetValue(runtime, new IniFile(new MemoryStream(Encoding.UTF8.GetBytes("[FIRE03]\nRate=450\nLoopCount=-1\n"))));
			var before = world.Effects.ToArray();

			CampaignCall(runtime, "EvaluateTriggers");
			var effect = world.Effects.Except(before).Single();
			var position = effect.GetType().GetField("position", CampaignPrivate).GetValue(effect);
			Assert.That(position, Is.EqualTo(world.Map.CenterOfCell(cell)));
			var animation = (OpenRA.Graphics.Animation)effect.GetType().GetField("animation", CampaignPrivate).GetValue(effect);
			Assert.That(animation.CurrentSequence.Length, Is.EqualTo(3));
			for (var tick = 1; tick <= 14; tick++)
			{
				effect.Tick(world);
				Assert.That(animation.CurrentFrame, Is.EqualTo(tick / 2 % 3), $"tick {tick}");
			}
		}

		[Test]
		public void MapScenarioSmokeTriggerUsesAlphabeticWaypoint()
		{
			var cell = new CPos(9, 5);
			var waypoints = world.WorldActor.Trait<SpawnMapActors>().Actors;
			waypoints["Waypoint@16"] = Create("campaignunit", cell);
			// The ambient fire trigger in the imported MadHQ map uses this action.
			var runtime = CampaignRuntime("1,8,0,0", "1,88,0,2,0,0,0,0,Q", mapScenario: true);
			var before = world.Effects.ToArray();

			CampaignCall(runtime, "EvaluateTriggers");
			var emitter = world.Effects.Except(before).Single();
			var origin = emitter.GetType().GetField("origin", CampaignPrivate).GetValue(emitter);
			Assert.That(origin, Is.EqualTo(world.Map.CenterOfCell(cell)));

			emitter.Tick(world);
			var particles = (IList)emitter.GetType().GetField("particles", CampaignPrivate).GetValue(emitter);
			Assert.That(particles.Count, Is.EqualTo(1));
		}

		[TestCase(5, 1)]
		[TestCase(6, 1)]
		[TestCase(10, 20)]
		[TestCase(11, 5)]
		public void WaypointSparkEmitsOnFinalTickAndDrains(int system, int duration)
		{
			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@0"] = Create("campaignunit", new CPos(9, 5));
			var runtime = CampaignRuntime("1,8,0,0", $"1,88,0,{system},0,0,0,0,A", mapScenario: true);
			var before = world.Effects.ToArray();
			CampaignCall(runtime, "EvaluateTriggers");

			var effect = world.Effects.Except(before).Single();
			Tick(duration - 1);
			var particles = (IList)effect.GetType().GetField("particles", CampaignPrivate).GetValue(effect);
			var origin = world.Map.CenterOfCell(new CPos(9, 5));
			Tick(1);
			Assert.That(particles.Cast<object>().Any(p => Equals(p.GetType().GetProperty("Position").GetValue(p), origin)), Is.True);
			Tick(1);
			Assert.That(particles.Cast<object>().Any(p => Equals(p.GetType().GetProperty("Position").GetValue(p), origin)), Is.False);
			Tick(80);
			Assert.That(world.Effects, Does.Not.Contain(effect));

			typeof(RetailCampaignRuntime).GetMethod("StartWaypointParticleSystem", CampaignPrivate).Invoke(runtime, new object[] { system.ToString(), 0 });
			var stopped = world.Effects.Except(before).Single();
			typeof(RetailCampaignRuntime).GetMethod("StopWaypointParticleSystems", CampaignPrivate).Invoke(runtime, new object[] { 0 });
			Tick(1);
			Assert.That(world.Effects, Does.Not.Contain(stopped));
		}

		[TestCase(5)]
		[TestCase(6)]
		[TestCase(10)]
		[TestCase(11)]
		public void WaypointSparkUsesRetailBurstRangeAndColorRamp(int system)
		{
			var origin = world.Map.CenterOfCell(new CPos(9, 5));
			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@0"] = Create("campaignunit", new CPos(9, 5));
			var runtime = CampaignRuntime("1,8,0,0", $"1,88,0,{system},0,0,0,0,A", mapScenario: true);
			var before = world.Effects.ToArray();
			CampaignCall(runtime, "EvaluateTriggers");
			var effect = world.Effects.Except(before).Single();
			var remaining = effect.GetType().GetField("remaining", CampaignPrivate);
			var particles = (IList)effect.GetType().GetField("particles", CampaignPrivate).GetValue(effect);
			var halfCap = system == 6 ? 10 : system == 10 ? 7 : 3;
			for (var trial = 0; trial < 80; trial++)
			{
				remaining.SetValue(effect, 1);
				particles.Clear();
				effect.Tick(world);
				Assert.That(particles.Count, Is.InRange(halfCap, 2 * halfCap - 1));
			}

			var spark = particles[0];
			var sparkType = spark.GetType();
			Assert.That(sparkType.GetProperty("StartColor"), Is.Not.Null);
			Assert.That(sparkType.GetProperty("Position").GetValue(spark), Is.EqualTo(origin));
			var start = (Color)sparkType.GetProperty("StartColor").GetValue(spark);
			if (system == 10)
			{
				Assert.That(start.G, Is.EqualTo(255));
				Assert.That(start.R, Is.InRange(80, 255));
				Assert.That(start.B, Is.InRange(100, 255));
			}
			else
				Assert.That(start, Is.EqualTo(system == 6 ? Color.FromArgb(0, 0, 255) : Color.White));

			var rules = effect.GetType().GetField("system", CampaignPrivate).GetValue(effect);
			var light = rules.GetType().GetMethod("LightLevel");
			if (system is 5 or 6)
			{
				var size = system == 5 ? 15 : 21;
				Assert.That(light.Invoke(rules, new object[] { 2, 0 }), Is.EqualTo(size * 63 / 64));
				Assert.That(light.Invoke(rules, new object[] { 8, 0 }), Is.EqualTo(size * 15 / 64));
				Assert.That(light.Invoke(rules, new object[] { 10, 0 }), Is.Zero);
			}
			else
			{
				Assert.That(light.Invoke(rules, new object[] { 20, 1 }), Is.EqualTo(10));
				Assert.That(light.Invoke(rules, new object[] { 20, 40 }), Is.EqualTo(25));
				Assert.That(light.Invoke(rules, new object[] { 20, 0 }), Is.Zero);
			}

			var colorAt = rules.GetType().GetMethod("ColorAt");
			Assert.That(colorAt.Invoke(rules, new object[] { start, 0d }), Is.EqualTo(start));
			Assert.That(colorAt.Invoke(rules, new object[] { start, .5 }), Is.Not.EqualTo(start));
			Assert.That(colorAt.Invoke(rules, new object[] { start, 5d }), Is.EqualTo(Color.FromArgb(0, 0, 0)));

			var advance = rules.GetType().GetMethod("AdvanceColor");
			Assert.That(advance.Invoke(null, new object[] { 0d, 0d }), Is.EqualTo(.13).Within(.000001));
			Assert.That(advance.Invoke(null, new object[] { 0d, 1d }), Is.EqualTo(.18).Within(.000001));
			Assert.That(advance.Invoke(null, new object[] { .9, .5 }), Is.EqualTo(1d));
			var velocity = (WVec)sparkType.GetProperty("Velocity").GetValue(spark);
			effect.Tick(world);
			var progress = sparkType.GetProperty("ColorProgress").GetValue(particles[0]);
			Assert.That(progress, Is.InRange(.13, .18));
			Assert.That(sparkType.GetProperty("Velocity").GetValue(particles[0]), Is.EqualTo(velocity - new WVec(0, 0, 24)));
			Assert.That(sparkType.GetProperty("Position").GetValue(particles[0]), Is.EqualTo(origin + velocity - new WVec(0, 0, 48)));

			particles.Clear();
			particles.Add(Activator.CreateInstance(sparkType, origin + new WVec(0, 0, 48), new WVec(0, 0, -1), start, 0, 0d));
			effect.Tick(world);
			Assert.That(particles, Is.Empty);
		}

		[Test]
		public void WaypointSparkHitsBuildingsOnlyWithinRetailHeightBand()
		{
			var cell = new CPos(9, 5);
			var origin = world.Map.CenterOfCell(cell);
			Create("campaignunit", cell, owner);
			var hits = typeof(RetailCampaignRuntime).GetMethod("SparkHitsBuilding", BindingFlags.Static | BindingFlags.NonPublic);
			bool HitsAtHeight(int height) =>
				(bool)hits.Invoke(null, new object[] { world, origin + new WVec(0, 0, height), height });

			Assert.That(HitsAtHeight(0), Is.False);
			var building = Create("building", cell, owner);
			Assert.That(HitsAtHeight(599), Is.True);
			Assert.That(HitsAtHeight(600), Is.False);
			world.Remove(building);
			Assert.That(HitsAtHeight(0), Is.False);
		}

		[Test]
		public void WaypointSparkStopsAtLiveWallOnlyWithinRetailHeightBand()
		{
			var cell = new CPos(9, 5);
			var origin = world.Map.CenterOfCell(cell);
			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@0"] = Create("campaignunit", cell);
			var runtime = CampaignRuntime("1,8,0,0", "1,88,0,5,0,0,0,0,A", mapScenario: true);
			var before = world.Effects.ToArray();
			CampaignCall(runtime, "EvaluateTriggers");
			var effect = world.Effects.Except(before).Single();
			effect.Tick(world);
			var particles = (IList)effect.GetType().GetField("particles", CampaignPrivate).GetValue(effect);
			var sparkType = particles[0].GetType();
			var color = sparkType.GetProperty("StartColor").GetValue(particles[0]);
			var wall = Create("campaignwall", cell, owner);

			void AdvanceAtHeight(int height)
			{
				particles.Clear();
				particles.Add(Activator.CreateInstance(sparkType,
					origin + new WVec(0, 0, height + 48), WVec.Zero, color, 0, 0d));
				effect.Tick(world);
			}

			AdvanceAtHeight(599);
			Assert.That(particles, Is.Empty);
			AdvanceAtHeight(600);
			Assert.That(particles, Has.Count.EqualTo(1));
			world.Remove(wall);
			AdvanceAtHeight(599);
			Assert.That(particles, Has.Count.EqualTo(1));
		}

		[Test]
		public void WaypointSparkPassesThroughFullyOpenGate()
		{
			var cell = new CPos(9, 5);
			var gateActor = Create("campaigngate", cell, owner);
			var gate = gateActor.Trait<Gate>();
			var origin = world.Map.CenterOfCell(cell);
			var hits = typeof(RetailCampaignRuntime).GetMethod("SparkHitsBuilding", BindingFlags.Static | BindingFlags.NonPublic);
			bool HitsGate() => (bool)hits.Invoke(null, new object[] { world, origin, 0 });

			Tick(3);
			Assert.That(gate.Position, Is.Zero);
			Assert.That(HitsGate(), Is.True);
			var friendly = Create("campaignunit", new CPos(8, 5), owner);
			((INotifyBlockingMove)gate).OnNotifyBlockingMove(gateActor, friendly);
			Tick(1);
			Assert.That(gate.Position, Is.EqualTo(1));
			Assert.That(HitsGate(), Is.True);
			Tick(1);
			Assert.That(gate.Position, Is.EqualTo(gate.OpenPosition));
			Assert.That(HitsGate(), Is.False);
		}

		[TestCase(8)]
		[TestCase(9)]
		public void WaypointRailgunBeamUsesRetailEndpointsAndExpires(int system)
		{
			var cell = new CPos(9, 5);
			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@0"] = Create("campaignunit", cell);
			var runtime = CampaignRuntime("1,8,0,0", $"1,88,0,{system},0,0,0,0,A", mapScenario: true);
			typeof(RetailCampaignRuntime).GetField("retailMapSize", CampaignPrivate).SetValue(runtime, new int2(50, 64));
			var before = world.Effects.ToArray();
			CampaignCall(runtime, "EvaluateTriggers");

			var effects = world.Effects.Except(before).ToArray();
			Assert.That(effects.Length, Is.EqualTo(2));
			var beam = effects.Single(e => e.GetType().Name == "WaypointRailgunBeam");
			var spiral = effects.Single(e => e.GetType().Name == "WaypointRailgunSpiral");
			var particles = (IList)spiral.GetType().GetField("particles", CampaignPrivate).GetValue(spiral);
			var distance = (new WPos(36200, -36924, 0) - world.Map.CenterOfCell(cell)).Length;
			Assert.That(particles.Count, Is.EqualTo((int)(distance / 4d * (system == 8 ? .1 : .15))));
			Assert.That(beam.GetType().GetField("origin", CampaignPrivate).GetValue(beam), Is.EqualTo(world.Map.CenterOfCell(cell)));
			Assert.That(beam.GetType().GetField("target", CampaignPrivate).GetValue(beam), Is.EqualTo(new WPos(36200, -36924, 0)));
			Tick(9);
			Assert.That(world.Effects, Does.Contain(beam));
			Tick(1);
			Assert.That(world.Effects, Does.Not.Contain(beam));
			Tick(59);
			Assert.That(world.Effects, Does.Contain(spiral));
			Tick(1);
			Assert.That(world.Effects, Does.Not.Contain(spiral));
		}

		[TestCase(0)]
		[TestCase(1)]
		[TestCase(12)]
		public void WaypointEmptyParticleSystemDoesNotEmit(int system)
		{
			var waypoints = world.WorldActor.Trait<SpawnMapActors>().Actors;
			waypoints["Waypoint@0"] = Create("campaignunit", new CPos(5, 5));
			waypoints["Waypoint@1"] = Create("campaignunit", new CPos(9, 5));
			var runtime = CampaignRuntime("1,8,0,0", $"2,88,0,{system},0,0,0,0,A,88,0,2,0,0,0,0,B", mapScenario: true);
			var before = world.Effects.ToArray();

			CampaignCall(runtime, "EvaluateTriggers");
			Tick(1);
			var emitter = world.Effects.Except(before).Single();
			var origin = emitter.GetType().GetField("origin", CampaignPrivate).GetValue(emitter);
			Assert.That(origin, Is.EqualTo(world.Map.CenterOfCell(new CPos(9, 5))));
		}

		[Test]
		public void RemoveParticleActionOnlyRemovesEffectsAtItsWaypoint()
		{
			var waypoints = world.WorldActor.Trait<SpawnMapActors>().Actors;
			waypoints["Waypoint@0"] = Create("campaignunit", new CPos(5, 5));
			waypoints["Waypoint@1"] = Create("campaignunit", new CPos(9, 5));
			var runtime = CampaignRuntime("1,8,0,0", "3,88,0,2,0,0,0,0,A,88,0,2,0,0,0,0,B,89,0,0,0,0,0,0,B");
			var states = (IDictionary)typeof(RetailCampaignRuntime).GetField("triggers", CampaignPrivate).GetValue(runtime);
			var source = (Ra2MissionSource)typeof(RetailCampaignRuntime).GetField("source", CampaignPrivate).GetValue(runtime);
			var actions = source.Actions["T"].Operations;
			var execute = typeof(RetailCampaignRuntime).GetMethod("ExecuteAction", CampaignPrivate);
			var before = world.Effects.ToArray();
			execute.Invoke(runtime, new[] { states["T"], actions[0] });
			var first = world.Effects.Except(before).Single();
			execute.Invoke(runtime, new[] { states["T"], actions[1] });
			execute.Invoke(runtime, new[] { states["T"], actions[1] });
			var stopped = world.Effects.Except(before).Where(effect => effect != first).ToArray();
			Assert.That(stopped.Length, Is.EqualTo(2));
			Tick(1);
			execute.Invoke(runtime, new[] { states["T"], actions[2] });
			Assert.That(world.Effects.Except(before), Does.Contain(stopped[0]).And.Contain(stopped[1]));
			Tick(11);
			foreach (var emitter in stopped)
			{
				var particles = (IList)emitter.GetType().GetField("particles", CampaignPrivate).GetValue(emitter);
				Assert.That(particles.Count, Is.EqualTo(1));
			}
			Tick(80);
			Assert.That(world.Effects.Except(before), Is.EqualTo(new[] { first }));
		}

		[TestCase(33)]
		[TestCase(34)]
		public void ScenarioChronoWarpUsesTheOwnersSelectedSource(int action)
		{
			var source = new CPos(4, 4);
			var destination = new CPos(12, 4);
			var tank = Create("chronotank", source, owner);
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var manager = owner.PlayerActor.Trait<SupportPowerManager>();
			var enemyManager = enemy.PlayerActor.Trait<SupportPowerManager>();
			owner.Shroud.ExploreAll();
			enemy.Shroud.ExploreAll();

			void Grant(string house, int opcode, int type)
			{
				var runtime = CampaignRuntime("1,8,0,0", $"1,{opcode},11,{type},0,0,0,0,A", house, mapScenario: true);
				CampaignCall(runtime, "EvaluateTriggers");
				Tick(1);
			}

			const string SourceKey = "Chronoshift_script";
			const string WarpKey = "ChronoWarp_script";
			Grant("Enemy", 34, 3);
			enemyManager.ResolveOrder(enemyManager.Self,
				new Order(SourceKey, enemyManager.Self, Target.FromCell(world, source), false) { ExtraData = 1 });
			Grant("Owner", action, 4);

			var warp = manager.Powers[WarpKey];
			Assert.That(warp.Ready, Is.True);
			var destinationOrder = new Order(WarpKey, manager.Self, Target.FromCell(world, destination), false);
			manager.ResolveOrder(manager.Self, destinationOrder);
			Tick(3);
			Assert.That(tank.Location, Is.EqualTo(source));

			if (action == 34)
			{
				Assert.That(manager.Powers[WarpKey], Is.SameAs(warp));
				Tick(10);
				Assert.That(warp.Ready, Is.True);
			}
			else
			{
				Assert.That(manager.Powers.ContainsKey(WarpKey), Is.False);
				Grant("Owner", action, 4);
			}

			Grant("Owner", 34, 3);
			var sourcePower = manager.Powers[SourceKey];
			manager.ResolveOrder(manager.Self,
				new Order(SourceKey, manager.Self, Target.FromCell(world, source), false) { ExtraData = 1 });
			Assert.That(sourcePower.Ready, Is.True);
			manager.ResolveOrder(manager.Self, destinationOrder);
			Tick(3);

			Assert.That(tank.Location, Is.EqualTo(destination));
			Assert.That(sourcePower.Ready, Is.False);
			Assert.That(manager.Powers.ContainsKey(WarpKey), Is.EqualTo(action == 34));
		}

		[TestCase(1, "GrantExternalConditionPowerInfoOrder", "ForceShield")]
		[TestCase(10, "ForceShield", "GrantExternalConditionPowerInfoOrder")]
		public void ScenarioSuperweaponRechargeOverrideAppliesOnlyToSelectedPower(int type, string key, string otherKey)
		{
			Create("campaignsuperweapon", new CPos(5, 5), owner);
			Create("gatech", new CPos(6, 5), owner);
			Tick(1);
			var powers = owner.PlayerActor.Trait<SupportPowerManager>().Powers;
			var power = powers[key];
			var otherPower = powers[otherKey];
			power.SetChargePercentage(100);
			otherPower.SetChargePercentage(100);
			var defaultTicks = power.TotalTicks;
			var otherDefaultTicks = otherPower.TotalTicks;

			void Execute(int opcode, string value)
				=> CampaignCall(CampaignRuntime("1,8,0,0", $"1,{opcode},11,{type},0,0,0,0,{value}", "Owner", mapScenario: true), "EvaluateTriggers");

			Execute(132, "AM");
			Assert.That(power.Ready, Is.True);
			Assert.That(power.TotalTicks, Is.EqualTo(defaultTicks));
			Execute(134, "A");
			Assert.That(power.RemainingTicks, Is.EqualTo(38));
			Execute(133, "A");
			Assert.That(power.RemainingTicks, Is.EqualTo(38));
			Execute(129, "50");
			Assert.That(power.TotalTicks, Is.EqualTo(defaultTicks));
			Assert.That(power.RemainingTicks, Is.EqualTo((defaultTicks + 1) / 2));
			Assert.That(otherPower.TotalTicks, Is.EqualTo(otherDefaultTicks));
			Assert.That(otherPower.RemainingTicks, Is.Zero);
		}

		[TestCase(5, "nairon")]
		[TestCase(6, "gacsph")]
		public void MapAiSuperweaponConditionTracksOwnersChargeThreshold(int condition, string launcher)
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var trigger = new LegacyMapAiTrigger("test", "team", "<none>", "<all>", condition,
				"<none>", 0, 0, 1, 0, 1, 0, true, true, true, true);
			var runtime = CampaignRuntime("1,8,0,0", "0", mapScenario: true);
			CampaignCall(runtime, "LoadMapAi");
			var method = typeof(RetailCampaignRuntime).GetMethod("MapAiCondition", CampaignPrivate);
			bool Eligible(Player player) => (bool)method.Invoke(runtime, new object[] { trigger, player });

			Assert.That(Eligible(owner), Is.False);
			Create(launcher, new CPos(5, 5), owner);
			Tick(1);
			var power = owner.PlayerActor.Trait<SupportPowerManager>().Powers.Values.Single();
			Assert.That(Eligible(owner), Is.False);
			power.SetChargePercentage(60);
			Assert.That(Eligible(owner), Is.False, "60% charge");
			power.SetChargePercentage(70);
			Assert.That(power.Ready, Is.False);
			Assert.That(Eligible(owner), Is.True, "70% charge");
			power.SetChargePercentage(80);
			Assert.That(Eligible(owner), Is.True, "80% charge");
			Tick(10);
			Assert.That(Eligible(owner), Is.True);
			Assert.That(Eligible(enemy), Is.False);

			power.SetChargePercentage(0);
			Assert.That(Eligible(owner), Is.False);
			Tick(10);
			Assert.That(Eligible(owner), Is.True);

			var rules = new IniFile(new MemoryStream(Encoding.UTF8.GetBytes("[General]\nAIMinorSuperReadyPercent=.8\n")));
			typeof(RetailCampaignRuntime).GetField("missionIni", CampaignPrivate).SetValue(runtime, rules);
			CampaignCall(runtime, "LoadMapAi");
			power.SetChargePercentage(70);
			Assert.That(Eligible(owner), Is.False, "70% below the map override");
			power.SetChargePercentage(80);
			Assert.That(Eligible(owner), Is.True, "80% meets the map override");
		}

		[Test]
		public void ScenarioSuperweaponChargeDecodesWaypointAndNumericPercentages()
		{
			Create("campaignsuperweapon", new CPos(5, 5), owner);
			Tick(1);
			var powers = owner.PlayerActor.Trait<SupportPowerManager>().Powers;
			var iron = powers["GrantExternalConditionPowerInfoOrder"];
			var halfCharge = CampaignRuntime("1,8,0,0", "1,129,11,1,0,0,0,0,AY", "Owner", mapScenario: true);
			CampaignCall(halfCharge, "EvaluateTriggers");
			Assert.That(iron.RemainingTicks, Is.EqualTo(5));
			Assert.That(iron.Ready, Is.False);
			Assert.That(powers["OtherCampaignPower"].Ready, Is.True);

			var fullCharge = CampaignRuntime("1,8,0,0", "1,129,11,1,0,0,0,0,100", "Owner", mapScenario: true);
			CampaignCall(fullCharge, "EvaluateTriggers");
			Assert.That(iron.Ready, Is.True);
		}

		[Test]
		public void ScenarioSuperweaponResetRestartsOnlySelectedPowerForTriggerOwner()
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			Create("campaignsuperweapon", new CPos(5, 5), owner);
			Create("campaignsuperweapon", new CPos(8, 8), enemy);
			Tick(1);
			var powers = owner.PlayerActor.Trait<SupportPowerManager>().Powers;
			var iron = powers["GrantExternalConditionPowerInfoOrder"];
			Assert.That(iron.Ready, Is.True);

			var runtime = CampaignRuntime("1,8,0,0", "1,134,0,1,0,0,0,0,A", "Owner", mapScenario: true);
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(iron.RemainingTicks, Is.EqualTo(10));
			Assert.That(powers["OtherCampaignPower"].Ready, Is.True);
			Assert.That(enemy.PlayerActor.Trait<SupportPowerManager>().Powers[iron.Key].Ready, Is.True);
		}

		[Test]
		public void ScenarioRadarBlackoutAffectsOnlyTriggerOwnerUntilDeadline()
		{
			var runtime = CampaignRuntime("1,8,0,0", "1,139,0,3,0,0,0,0,A", "Owner", mapScenario: true);
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			Assert.That(runtime.IsRadarBlackedOut(owner), Is.False);
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(runtime.IsRadarBlackedOut(owner), Is.True);
			Assert.That(runtime.IsRadarBlackedOut(enemy), Is.False);
			var worldTick = typeof(World).GetProperty(nameof(World.WorldTick));
			var startedAt = world.WorldTick;
			worldTick.SetValue(world, startedAt + 2);
			Assert.That(runtime.IsRadarBlackedOut(owner), Is.True);
			worldTick.SetValue(world, startedAt + 3);
			Assert.That(runtime.IsRadarBlackedOut(owner), Is.False);
		}

		[Test]
		public void ScenarioRestoreStartingBuildingsUsesAssignedHouseAndRestoresOnce()
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var damaged = Create("building", new CPos(7, 5), owner);
			var destroyed = Create("building", new CPos(10, 5), owner);
			var runtime = CampaignRuntime("1,8,0,0", "2,130,0,Enemy,0,0,0,0,A,130,0,Enemy,0,0,0,0,A", mapScenario: true);
			var ini = new IniFile(new MemoryStream(Encoding.UTF8.GetBytes("[Structures]\n0=Enemy,building\n1=Enemy,building\n")));
			typeof(RetailCampaignRuntime).GetField("missionIni", CampaignPrivate).SetValue(runtime, ini);
			var spawned = world.WorldActor.Trait<SpawnMapActors>().Actors;
			spawned["Structures@0"] = damaged;
			spawned["Structures@1"] = destroyed;
			AttachCampaignActor(runtime, destroyed);
			world.Map.ActorDefinitions = new[] { damaged, destroyed }.Select((actor, index) =>
				new MiniYamlNode($"Structures@{index}", new MiniYaml("building", new[] {
					new MiniYamlNode("Owner", "Owner"),
					new MiniYamlNode("Location", actor.Location.ToString()),
				}))).ToArray();

			var assigned = typeof(RetailCampaignRuntime).GetMethod("ApplyScenarioActorOwners", CampaignPrivate).Invoke(runtime, new object[] { spawned });
			var remember = typeof(RetailCampaignRuntime).GetMethod("RememberStartingTechnos", CampaignPrivate);
			remember.Invoke(runtime, new[] { spawned, assigned });
			Tick(1);
			Assert.That(damaged.Owner, Is.EqualTo(enemy));
			var health = damaged.Trait<IHealth>();
			damaged.InflictDamage(world.WorldActor, new Damage(50));
			Assert.That(health.HP, Is.LessThan(health.MaxHP));
			var location = destroyed.Location;
			destroyed.Dispose();
			Tick(1);
			var resources = world.WorldActor.Trait<IResourceLayer>();
			Assert.That(resources.AddResource("Ore", location, 2), Is.EqualTo(2));
			var blocker = Create("campaignunit", location, owner);

			CampaignCall(runtime, "EvaluateTriggers");
			Tick(1);

			Assert.That(health.HP, Is.EqualTo(health.MaxHP));
			Assert.That(world.Actors.Count(a => a.Info.Name == "building" && a.Location == location && a.Owner == enemy), Is.EqualTo(1));
			Assert.That(spawned["Structures@1"], Is.Not.SameAs(destroyed));
			Assert.That(blocker.Location, Is.Not.EqualTo(location));
			Assert.That(blocker.IsInWorld, Is.True);
			Assert.That(resources.GetResource(location).Type, Is.Null);
		}

		[TestCase(61, false, true)]
		[TestCase(61, true, true)]
		[TestCase(62, false, false)]
		[TestCase(62, true, false)]
		public void CampaignBuildingPowerActionsSetAnExplicitIdempotentState(int opcode, bool initiallyOff, bool expectedOff)
		{
			var building = Create("campaignpowered", new CPos(5, 5), owner);
			if (initiallyOff)
				((IResolveOrder)building.Trait<ToggleConditionOnOrder>()).ResolveOrder(building, new Order("PowerDown", building, false));
			var runtime = CampaignRuntime("1,8,0,0", $"2,{opcode},0,0,0,0,0,0,A,{opcode},0,0,0,0,0,0,A");
			AttachCampaignActor(runtime, building);
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(building.Trait<DamageMultiplier>().IsTraitDisabled, Is.EqualTo(!expectedOff),
				"Repeated turn-off/on actions must not toggle back to the opposite state.");
		}

		[TestCase("Tag", true)]
		[TestCase("Unknown", false)]
		public void CampaignDestroyTagRemovesOnlyItsLinkedTriggerChain(string target, bool destroyed)
		{
			var runtime = CampaignRuntime("1,8,0,0", "0");
			var text = "[Triggers]\nT=Enemy,<none>,DestroyTag,0,1,1,1,0\nA=Enemy,B,Attached,0,1,1,1,0\nB=Enemy,A,LinkedCycle,0,1,1,1,0\nOther=Enemy,<none>,Unrelated,0,1,1,1,0\n[Tags]\nTag=2,Targets,A\n[Events]\nT=1,8,0,0\n[Actions]\nT=1,70,2," + target + ",0,0,0,0,A\n";
			var source = Ra2MissionSource.Parse(new MemoryStream(Encoding.UTF8.GetBytes(text)));
			typeof(RetailCampaignRuntime).GetField("source", CampaignPrivate).SetValue(runtime, source);
			var states = (IDictionary)typeof(RetailCampaignRuntime).GetField("triggers", CampaignPrivate).GetValue(runtime);
			states.Clear();
			foreach (var trigger in source.Triggers.Values)
				states.Add(trigger.Key, Activator.CreateInstance(typeof(RetailCampaignRuntime).GetNestedType("TriggerState", BindingFlags.NonPublic), trigger));
			CampaignCall(runtime, "EvaluateTriggers");
			foreach (var key in new[] { "A", "B", "Other" })
				Assert.That(states[key].GetType().GetField("Destroyed").GetValue(states[key]),
					Is.EqualTo(key != "Other" && destroyed), key);
		}

		[TestCase(1, false)]
		[TestCase(32, false)]
		[TestCase(1, true)]
		public void CapturingChapelDisablesItsAbsenceTriggerBeforeDefeatEvaluation(int captureEvent, bool destroyed)
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var chapel = Create("building", new CPos(5, 5), enemy);
			var runtime = CampaignRuntime("1,57,0,0", "1,56,0,99,0,0,0,0,A", "Enemy");
			var text = "[Houses]\n0=Owner\n1=Enemy\n[BuildingTypes]\n0=building\n[Triggers]\nT=Enemy,<none>,Chapel absent,0,1,1,1,0\nC=Owner,<none>,Chapel captured,0,1,1,1,0\n[Events]\nT=1,57,0,0\nC=1," + captureEvent + ",0,0\n[Actions]\nT=1,56,0,99,0,0,0,0,A\nC=2,12,2,T,0,0,0,0,A,56,0,7,0,0,0,0,A\n";
			var combined = Ra2MissionSource.Parse(new MemoryStream(Encoding.UTF8.GetBytes(text)));
			typeof(RetailCampaignRuntime).GetField("source", CampaignPrivate).SetValue(runtime, combined);
			var states = (IDictionary)typeof(RetailCampaignRuntime).GetField("triggers", CampaignPrivate).GetValue(runtime);
			states.Add("C", Activator.CreateInstance(typeof(RetailCampaignRuntime).GetNestedType("TriggerState", BindingFlags.NonPublic), combined.Triggers["C"]));
			var captureState = states["C"];
			((List<Actor>)captureState.GetType().GetField("Actors").GetValue(captureState)).Add(chapel);
			if (destroyed)
				chapel.Kill(chapel);
			else
			{
				chapel.ChangeOwner(owner);
				Tick(1);
				((OpenRA.Traits.INotifyOwnerChanged)runtime).OnOwnerChanged(chapel, enemy, owner);
			}
			Tick(1);
			CampaignCall(runtime, "EvaluateTriggers");
			var flags = (HashSet<int>)typeof(RetailCampaignRuntime).GetField("locals", CampaignPrivate).GetValue(runtime);
			Assert.That(flags.Contains(7), Is.EqualTo(!destroyed));
			Assert.That(flags.Contains(99), Is.EqualTo(destroyed), "Capture cancels defeat, while actual chapel destruction still fails.");
		}

		[Test]
		public void RemovingUnregisteredSupportPowerDoesNotAbortWorldCleanup()
		{
			var silo = Create("namisl", new CPos(5, 5));
			var manager = owner.PlayerActor.Trait<SupportPowerManager>();
			manager.Powers.Clear();
			silo.Dispose();
			Assert.DoesNotThrow(() => Tick(1));
			Assert.That(silo.Disposed, Is.True);
		}

		RetailCampaignRuntime CampaignRuntime(string events, string actions, string triggerHouse = "Enemy", string difficultyFlags = "1,1,1",
			bool mapScenario = false, bool retailExpansion = false)
		{
			var text = "[Houses]\n0=Owner\n1=Enemy\n[Owner]\nCountry=Americans\nPlayerControl=yes\n[Enemy]\nCountry=Alliance\n[BuildingTypes]\n0=building\n[Triggers]\nT=" + triggerHouse + ",<none>,Handover,0," + difficultyFlags + ",0\n[Events]\nT=" + events + "\n[Actions]\nT=" + actions + "\n";
			var bytes = Encoding.UTF8.GetBytes(text);
			var runtimeInfo = new RetailCampaignRuntimeInfo();
			if (mapScenario)
				FieldLoader.LoadField(runtimeInfo, nameof(RetailCampaignRuntimeInfo.MapScenario), "true");
			if (retailExpansion)
				FieldLoader.LoadField(runtimeInfo, nameof(RetailCampaignRuntimeInfo.RetailExpansion), "true");
			var runtime = new RetailCampaignRuntime(runtimeInfo);
			var fields = new Dictionary<string, object> { { "world", world }, { "player", owner },
				{ "missionIni", new IniFile(new MemoryStream(bytes)) }, { "retailRulesIni", new IniFile(new MemoryStream(bytes)) }, { "source", Ra2MissionSource.Parse(new MemoryStream(bytes)) } };
			foreach (var item in fields) typeof(RetailCampaignRuntime).GetField(item.Key, CampaignPrivate).SetValue(runtime, item.Value);
			((HashSet<string>)typeof(RetailCampaignRuntime).GetField("playerControlledHouses", CampaignPrivate).GetValue(runtime)).Add("Owner");
			var source = (Ra2MissionSource)fields["source"];
			var state = Activator.CreateInstance(typeof(RetailCampaignRuntime).GetNestedType("TriggerState", BindingFlags.NonPublic), source.Triggers["T"]);
			((IDictionary)typeof(RetailCampaignRuntime).GetField("triggers", CampaignPrivate).GetValue(runtime)).Add("T", state);
			return runtime;
		}

		[TestCase(9, "campaignunit")]
		[TestCase(10, "building")]
		[TestCase(11, "building")]
		public void CampaignDestroyedHouseIgnoresInsignificantActors(int opcode, string actorType)
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			Create(actorType, new CPos(8, 5), enemy);
			var runtime = CampaignRuntime($"1,{opcode},0,1", "1,56,0,7,0,0,0,0,A");
			var rules = $"[{actorType}]\nInsignificant=yes\n";
			typeof(RetailCampaignRuntime).GetField("retailRulesIni", CampaignPrivate)
				.SetValue(runtime, new IniFile(new MemoryStream(Encoding.UTF8.GetBytes(rules))));
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(((HashSet<int>)typeof(RetailCampaignRuntime).GetField("locals", CampaignPrivate).GetValue(runtime)).Contains(7), Is.True);
		}

		[TestCase(9, false)]
		[TestCase(11, false)]
		[TestCase(56, false)]
		[TestCase(60, false)]
		[TestCase(61, false)]
		[TestCase(9, true)]
		[TestCase(11, true)]
		[TestCase(56, true)]
		[TestCase(60, true)]
		[TestCase(61, true)]
		public void CampaignContainedSurvivorStillCountsAsAlive(int opcode, bool garrison)
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var transport = Create(garrison ? "campaigncivilianbuilding" : "campaignbioreactor", new CPos(8, 5), owner);
			var type = garrison ? "campaigngarrisoninfantry" : "chronopassenger";
			var passenger = Create(type, new CPos(7, 5), enemy);
			if (garrison)
				transport.Trait<Garrisonable>().Load(transport, passenger);
			else
				Assert.That(transport.Trait<Cargo>().Load(transport, passenger), Is.True);
			world.Remove(passenger);
			var events = opcode >= 60 ? $"1,{opcode},0,0,{type}" : $"1,{opcode},0,1";
			var runtime = CampaignRuntime(events, "1,56,0,7,0,0,0,0,A");
			CampaignCall(runtime, "EvaluateTriggers");
			var locals = (HashSet<int>)typeof(RetailCampaignRuntime).GetField("locals", CampaignPrivate).GetValue(runtime);
			Assert.That(locals.Contains(7), Is.EqualTo(opcode == 60),
				"A living passenger or garrisoner must satisfy presence and prevent destroyed/absent conditions.");
			if (opcode != 60)
			{
				passenger.Kill(passenger);
				Tick(2);
				CampaignCall(runtime, "EvaluateTriggers");
				Assert.That(locals.Contains(7), Is.True, "Actual passenger death must still satisfy destruction.");
			}
		}

		[Test]
		public void CampaignTechTypeExistsWaitsForTheRequestedCountAcrossHouses()
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var runtime = CampaignRuntime("1,60,2,2,campaignunit", "1,56,0,7,0,0,0,0,A");
			var flags = (HashSet<int>)typeof(RetailCampaignRuntime).GetField("locals", CampaignPrivate).GetValue(runtime);

			Create("campaignunit", new CPos(6, 5), owner);
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(flags, Does.Not.Contain(7));

			Create("campaignunit", new CPos(7, 5), enemy);
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(flags, Does.Contain(7));
		}

		[TestCase("yes", "no", false)]
		[TestCase("no", "yes", true)]
		[TestCase("no", "no", false)]
		public void CampaignDestroyedHouseRespectsMapInsignificantOverride(string original, string mapOverride, bool expected)
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			Create("building", new CPos(8, 5), enemy);
			var runtime = CampaignRuntime("1,10,0,1", "1,56,0,7,0,0,0,0,A");
			((IniFile)typeof(RetailCampaignRuntime).GetField("retailRulesIni", CampaignPrivate).GetValue(runtime))
				.Load(new MemoryStream(Encoding.UTF8.GetBytes($"[building]\nInsignificant={original}\n")));
			((IniFile)typeof(RetailCampaignRuntime).GetField("missionIni", CampaignPrivate).GetValue(runtime))
				.Load(new MemoryStream(Encoding.UTF8.GetBytes($"[building]\nInsignificant={mapOverride}\n")));
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(((HashSet<int>)typeof(RetailCampaignRuntime).GetField("locals", CampaignPrivate).GetValue(runtime)).Contains(7), Is.EqualTo(expected));
		}

		[Test]
		public void CampaignBuildingObjectiveWinsAfterItsScriptedDelayWithDecorationsRemaining()
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var target = Create("building", new CPos(8, 5), enemy);
			var decoration = Create("campaigncivilianbuilding", new CPos(10, 5), enemy);
			var runtime = CampaignRuntime("1,10,0,1", "1,53,2,V,0,0,0,0,A");
			var text = "[Houses]\n0=Owner\n1=Enemy\n[Owner]\nCountry=Americans\n[Enemy]\nCountry=Alliance\n[Triggers]\nT=Enemy,<none>,Enable Victory,0,1,1,1,0\nV=Owner,<none>,Victory,1,1,1,1,0\n[Events]\nT=1,10,0,1\nV=1,13,0,10\n[Actions]\nT=1,53,2,V,0,0,0,0,A\nV=1,1,0,0,0,0,0,0,A\n[campaigncivilianbuilding]\nInsignificant=yes\n";
			var bytes = Encoding.UTF8.GetBytes(text);
			var source = Ra2MissionSource.Parse(new MemoryStream(bytes));
			typeof(RetailCampaignRuntime).GetField("source", CampaignPrivate).SetValue(runtime, source);
			typeof(RetailCampaignRuntime).GetField("missionIni", CampaignPrivate).SetValue(runtime, new IniFile(new MemoryStream(bytes)));
			var states = (IDictionary)typeof(RetailCampaignRuntime).GetField("triggers", CampaignPrivate).GetValue(runtime);
			states.Clear();
			foreach (var trigger in source.Triggers.Values)
				states.Add(trigger.Key, Activator.CreateInstance(typeof(RetailCampaignRuntime).GetNestedType("TriggerState", BindingFlags.NonPublic), trigger));

			var objectives = new MissionObjectives(owner, new MissionObjectivesInfo());
			owner.PlayerActor.AddTrait(objectives);
			var objective = objectives.Add(owner, "Destroy the enemy base", "Primary");
			typeof(RetailCampaignRuntime).GetField("objectives", CampaignPrivate).SetValue(runtime, objectives);
			typeof(RetailCampaignRuntime).GetField("objective", CampaignPrivate).SetValue(runtime, objective);
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(owner.WinState, Is.EqualTo(WinState.Undefined));
			target.Kill(target);
			Tick(1);
			typeof(RetailCampaignRuntime).GetField("ticks", CampaignPrivate).SetValue(runtime, 100);
			CampaignCall(runtime, "EvaluateTriggers");
			typeof(RetailCampaignRuntime).GetField("ticks", CampaignPrivate).SetValue(runtime, 349);
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(owner.WinState, Is.EqualTo(WinState.Undefined));
			typeof(RetailCampaignRuntime).GetField("ticks", CampaignPrivate).SetValue(runtime, 350);
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(decoration.IsDead, Is.False);
			Assert.That(objectives.Objectives[objective].State, Is.EqualTo(ObjectiveState.Completed));
			Assert.That(owner.WinState, Is.EqualTo(WinState.Won));
		}

		static void CampaignCall(RetailCampaignRuntime runtime, string method)
			=> typeof(RetailCampaignRuntime).GetMethod(method, CampaignPrivate).Invoke(runtime, null);

		[TestCase(7)]
		[TestCase(48)]
		public void RepeatingCampaignDeathTriggerDoesNotReplayOldDeath(int opcode)
		{
			var runtime = CampaignRuntime($"1,{opcode},0,0", "1,56,0,16,0,0,0,0,A");
			var state = ((IDictionary)typeof(RetailCampaignRuntime).GetField("triggers", CampaignPrivate).GetValue(runtime))["T"];
			state.GetType().GetField("Repeat").SetValue(state, true);
			var locals = (HashSet<int>)typeof(RetailCampaignRuntime).GetField("locals", CampaignPrivate).GetValue(runtime);
			var original = Create("campaignunit", new CPos(8, 5));
			AttachCampaignActor(runtime, original);
			original.Dispose();
			Tick(1);
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(locals.Remove(16), Is.True, "The original loss must fire the trigger.");

			var replacement = Create("campaignunit", new CPos(8, 5));
			AttachCampaignActor(runtime, replacement);
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(locals.Contains(16), Is.False, "A living replacement must not replay the original loss.");

			replacement.Dispose();
			Tick(1);
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(locals.Contains(16), Is.True, "A later replacement loss must still fire.");
		}

		static void AttachCampaignActor(RetailCampaignRuntime runtime, Actor actor)
		{
			var state = ((IDictionary)typeof(RetailCampaignRuntime).GetField("triggers", CampaignPrivate).GetValue(runtime))["T"];
			((List<Actor>)state.GetType().GetField("Actors").GetValue(state)).Add(actor);
		}

		[TestCase(Shroud.SourceType.Visibility, false)]
		[TestCase(Shroud.SourceType.Visibility, true)]
		[TestCase(Shroud.SourceType.PassiveVisibility, false)]
		[TestCase(Shroud.SourceType.PassiveVisibility, true)]
		public void CampaignMapExpansionRefreshesShroudSources(Shroud.SourceType type, bool moveSource)
		{
			Tick(1);
			typeof(Shroud).GetField("fogEnabled", CampaignPrivate).SetValue(owner.Shroud, true);
			world.Map.SetBounds(new PPos(5, 4), new PPos(8, 7));
			var cell = new PPos(15, 5);
			var key = new object();
			owner.Shroud.AddSource(key, type, new[] { cell });
			world.Map.SetBounds(new PPos(2, 2), new PPos(16, 9));
			if (moveSource)
			{
				owner.Shroud.RemoveSource(key);
				owner.Shroud.AddSource(key, type, new[] { cell });
			}

			Tick(1);
			Assert.That(owner.Shroud.GetVisibility(cell).HasFlag(Shroud.CellVisibility.Visible), Is.True);
		}

		[Test]
		public void CampaignMapExpansionMakesNewObjectiveAreaPlayable()
		{
			world.Map.SetBounds(new PPos(5, 4), new PPos(8, 7));
			var pathfinder = new OpenRA.Mods.Common.Pathfinder.HierarchicalPathFinder(world,
				world.WorldActor.TraitsImplementing<Locomotor>().First(), world.ActorMap, BlockedByActor.None);
			Assert.That(pathfinder.PathExists(new CPos(6, 5), new CPos(15, 5)), Is.False);
			var runtime = CampaignRuntime("1,8,0,0", "1,40,0,0,2,1,15,4,A");
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(world.Map.Bounds, Is.EqualTo(new OpenRA.Primitives.Rectangle(2, 2, 15, 8)));
			Assert.That(world.Map.Contains(new PPos(3, 7)), Is.True);
			Assert.That(pathfinder.PathExists(new CPos(6, 5), new CPos(15, 5)), Is.True,
				"Expansion must refresh navigation, not just visible bounds.");
		}

		[Test]
		public void CampaignWeatherRepeatsAndStopsAfterItsDuration()
		{
			var victim = Create("campaignunit", new CPos(8, 5));
			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@0"] = victim;
			Tick(1);
			var runtime = CampaignRuntime("1,8,0,0", "1,102,0,0,0,0,0,0,A");
			CampaignCall(runtime, "EvaluateTriggers");
			var initialHp = victim.Trait<IHealth>().HP;
			for (var i = 0; i < 181; i++) { CampaignCall(runtime, "TickCampaignWeather"); Tick(1); }
			Assert.That(victim.Trait<IHealth>().HP, Is.LessThan(initialHp));
			var storms = (IList)typeof(RetailCampaignRuntime).GetField("campaignStorms", CampaignPrivate).GetValue(runtime);
			Assert.That(storms.Count, Is.Zero);
			var finalHp = victim.Trait<IHealth>().HP;
			for (var i = 0; i < 20; i++) { CampaignCall(runtime, "TickCampaignWeather"); Tick(1); }
			Assert.That(victim.Trait<IHealth>().HP, Is.EqualTo(finalHp));
		}

		[Test]
		public void CampaignTeamStormUpdatesPendingDurationWithoutResettingCountdown()
		{
			var runtime = CampaignRuntime("1,8,0,0", "0");
			var type = typeof(RetailCampaignRuntime);
			var rules = new IniFile(new MemoryStream(Encoding.UTF8.GetBytes("[General]\nLightningDeferment=4\n")));
			type.GetField("missionIni", CampaignPrivate).SetValue(runtime, rules);
			var member = Create("campaignunit", new CPos(5, 5), owner);
			var script = new Ra2MissionScript("test", new[] {
				new Ra2MissionScriptStep(32, 20), new Ra2MissionScriptStep(33, 0),
				new Ra2MissionScriptStep(32, 2), new Ra2MissionScriptStep(39, 99) }, "");
			var state = Activator.CreateInstance(type.GetNestedType("TeamScriptState", BindingFlags.NonPublic),
				"test", new List<Actor> { member }, script, null);
			var tick = type.GetField("ticks", CampaignPrivate);
			var storms = (IList)type.GetField("campaignStorms", CampaignPrivate).GetValue(runtime);
			void Step(int time)
			{
				tick.SetValue(runtime, time);
				type.GetMethod("TickTeamScript", CampaignPrivate).Invoke(runtime, new[] { state });
			}

			Step(0);
			CampaignCall(runtime, "TickCampaignWeather");
			Step(1);
			Assert.That(storms.Count, Is.EqualTo(1), "Stop only affects an active storm.");
			CampaignCall(runtime, "TickCampaignWeather");
			Step(2);
			Assert.That(storms.Count, Is.EqualTo(1));
			var storm = storms[0];
			Assert.That(storm.GetType().GetField("Duration").GetValue(storm), Is.EqualTo(2));
			Assert.That(storm.GetType().GetField("Deferment").GetValue(storm), Is.EqualTo(2));
			Step(3);
			Assert.That((HashSet<int>)type.GetField("locals", CampaignPrivate).GetValue(runtime), Does.Contain(99));
			for (var i = 0; i < 5; i++)
				CampaignCall(runtime, "TickCampaignWeather");
			Assert.That(storms.Count, Is.Zero);
		}

		[Test]
		public void CampaignStopStormAlsoStopsWeatherControlPower()
		{
			var runtime = CampaignRuntime("1,8,0,0", "0");
			var target = Create("victim", new CPos(7, 5), world.Players.First(p => p.InternalName == "Enemy"));
			Tick(1);
			var health = target.Trait<Health>();
			var startingHealth = health.HP;
			var type = typeof(RetailCampaignRuntime);
			var settings = world.Map.Rules.Actors["gaweat"]
				.TraitInfo<OpenRA.Mods.RA2.Traits.SupportPowers.WeatherControlSupportPowerInfo>();
			type.GetMethod("LaunchCampaignWeatherPower", CampaignPrivate)
				.Invoke(runtime, new object[] { owner.PlayerActor, target.CenterPosition, settings });
			Tick(1);
			Assert.That(health.HP, Is.LessThan(startingHealth));
			var storms = (IList)type.GetField("campaignStorms", CampaignPrivate).GetValue(runtime);
			var storm = storms[0];
			var script = new Ra2MissionScript("test", new[] {
				new Ra2MissionScriptStep(32, 20), new Ra2MissionScriptStep(33, 0) }, "");
			var member = Create("campaignunit", new CPos(5, 5), owner);
			var state = Activator.CreateInstance(type.GetNestedType("TeamScriptState", BindingFlags.NonPublic),
				"test", new List<Actor> { member }, script, null);
			var step = type.GetMethod("TickTeamScript", CampaignPrivate);
			step.Invoke(runtime, new[] { state });
			Assert.That(storms.Count, Is.EqualTo(1));
			Assert.That(storms[0], Is.SameAs(storm));
			type.GetField("ticks", CampaignPrivate).SetValue(runtime, 1);
			step.Invoke(runtime, new[] { state });
			Assert.That(storms.Count, Is.Zero);
			var stoppedHealth = health.HP;
			for (var i = 0; i < 8; i++)
			{
				CampaignCall(runtime, "TickCampaignWeather");
				Tick(1);
			}

			Assert.That(health.HP, Is.EqualTo(stoppedHealth));
		}

		[Test]
		public void CampaignDamageDuringMapConstructionDoesNotAccessAnUnloadedWorld()
		{
			var target = Create("campaignunit", new CPos(8, 5));
			var runtime = new RetailCampaignRuntime(new RetailCampaignRuntimeInfo());
			Assert.DoesNotThrow(() => runtime.RecordCampaignAttack(target, target, damaged: true));
		}

		[TestCase(90, "Enemy")]
		[TestCase(102, "Enemy")]
		[TestCase(90, "Americans")]
		[TestCase(102, "Americans")]
		public void CampaignScriptedLightningDamagesTheWaypointTarget(int opcode, string triggerHouse)
		{
			var victim = Create("campaignunit", new CPos(8, 5));
			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@0"] = victim;
			Tick(1);
			var hp = victim.Trait<IHealth>().HP;
			var runtime = CampaignRuntime("1,8,0,0", $"1,{opcode},0,0,0,0,0,0,A", triggerHouse);
			CampaignCall(runtime, "EvaluateTriggers");
			Tick(2);
			Assert.That(victim.Trait<IHealth>().HP, Is.LessThan(hp), "Scripted weather must do real weapon damage.");
		}

		[Test]
		public void CampaignEnabledLossTriggerWaitsForPendingOwnershipTransfer()
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var building = Create("building", new CPos(8, 5), enemy);
			var runtime = CampaignRuntime("1,8,0,0", "0");
			var text = "[Houses]\n0=Owner\n1=Enemy\n[Owner]\nPlayerControl=yes\n[Triggers]\nT=Enemy,<none>,Transfer,0,1,1,1,0\nL=Owner,<none>,Loss,1,1,1,1,0\n[Events]\nT=1,8,0,0\nL=1,57,0,0\n[Actions]\nT=2,36,0,0,0,0,0,0,A,53,2,L,0,0,0,0,A\nL=1,56,0,8,0,0,0,0,A\n";
			var source = Ra2MissionSource.Parse(new MemoryStream(Encoding.UTF8.GetBytes(text)));
			typeof(RetailCampaignRuntime).GetField("source", CampaignPrivate).SetValue(runtime, source);
			var states = (IDictionary)typeof(RetailCampaignRuntime).GetField("triggers", CampaignPrivate).GetValue(runtime);
			states.Clear();
			foreach (var trigger in source.Triggers.Values)
				states.Add(trigger.Key, Activator.CreateInstance(typeof(RetailCampaignRuntime).GetNestedType("TriggerState", BindingFlags.NonPublic), trigger));
			CampaignCall(runtime, "EvaluateTriggers");
			Tick(1);
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(building.Owner, Is.EqualTo(owner));
			Assert.That(((HashSet<int>)typeof(RetailCampaignRuntime).GetField("locals", CampaignPrivate).GetValue(runtime)).Contains(8), Is.False);
		}

		[TestCase(32, "Enemy", "0", true, true)]
		[TestCase(32, "Enemy", "0", false, false)]
		[TestCase(57, "Enemy", "0", true, false)]
		[TestCase(57, "Enemy", "0", false, true)]
		[TestCase(57, "UnknownHouse", "0", false, false)]
		[TestCase(57, "Enemy", "999", false, false)]
		public void CampaignBuildingPresenceDoesNotAdvanceUnresolvedConditions(int opcode, string house,
			string typeIndex, bool createBuilding, bool expected)
		{
			if (createBuilding)
				Create("building", new CPos(8, 5), world.Players.First(p => p.InternalName == "Enemy"));
			var runtime = CampaignRuntime($"1,{opcode},0,{typeIndex}", "1,56,0,8,0,0,0,0,A", house);
			CampaignCall(runtime, "EvaluateTriggers");
			var flags = (HashSet<int>)typeof(RetailCampaignRuntime).GetField("locals", CampaignPrivate).GetValue(runtime);
			Assert.That(flags.Contains(8), Is.EqualTo(expected));
		}

		[TestCase("BUILDING", "Owner", 1)]
		[TestCase("BUILDING", "Enemy", 1)]
		[TestCase("BUILDING", "UnknownHouse", 0)]
		[TestCase("campaignunit", "Owner", 0)]
		[TestCase("missing-type", "Owner", 0)]
		public void CampaignBuildingTypeFlashUsesRealTargetsWithoutChangingOwnership(string type, string triggerHouse, int expected)
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var own = Create("building", new CPos(8, 5), owner);
			var other = Create("building", new CPos(10, 5), enemy);
			Create("campaignunit", new CPos(12, 5), owner);
			var runtime = CampaignRuntime("1,8,0,0", $"1,131,9,{type},0,0,0,0,40", triggerHouse);
			var hash = world.SyncHash();
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(world.Effects.OfType<OpenRA.Mods.Common.Effects.FlashTarget>().Count(), Is.EqualTo(expected));
			Assert.That(world.SyncHash(), Is.EqualTo(hash), "Objective highlighting must not alter simulation state.");
			Assert.That(own.Owner, Is.SameAs(owner));
			Assert.That(other.Owner, Is.SameAs(enemy));
			Tick(24);
			Assert.That(world.Effects.OfType<OpenRA.Mods.Common.Effects.FlashTarget>(), Is.Empty,
				"Finite objective flashes must release their target references after playback.");
		}

		[TestCase(9)]
		[TestCase(11)]
		[TestCase(56)]
		public void CampaignEliminationIgnoresPlayerSystemActor(int opcode)
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var unit = Create("campaignunit", new CPos(8, 5), enemy);
			var runtime = CampaignRuntime($"1,{opcode},0,1", "1,56,0,7,0,0,0,0,A");
			CampaignCall(runtime, "EvaluateTriggers");
			var flags = (HashSet<int>)typeof(RetailCampaignRuntime).GetField("locals", CampaignPrivate).GetValue(runtime);
			Assert.That(flags.Contains(7), Is.False);
			unit.Kill(unit);
			Tick(1);
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(flags.Contains(7), Is.True, "The surviving player system actor is not a battlefield unit.");
		}

		[TestCase(false)]
		[TestCase(true)]
		public void CampaignTimerSetCountsDownUnlessExplicitlyStopped(bool stopped)
		{
			var actions = stopped ? "2,24,0,0,0,0,0,0,A,27,0,10,0,0,0,0,A" : "1,27,0,10,0,0,0,0,A";
			var runtime = CampaignRuntime("1,8,0,0", actions);
			CampaignCall(runtime, "EvaluateTriggers");
			typeof(RetailCampaignRuntime).GetField("ticks", CampaignPrivate).SetValue(runtime, 10);
			((ITick)runtime).Tick(world.WorldActor);
			Assert.That(typeof(RetailCampaignRuntime).GetField("globalTimerTicks", CampaignPrivate).GetValue(runtime),
				Is.EqualTo(stopped ? 250 : 249));
		}

		[Test]
		public void CampaignTimerShowsRemainingTimeAndPreservesPausedValue()
		{
			var runtime = CampaignRuntime("1,8,0,0", "3,103,4,Defense,0,0,0,0,A,27,0,61,0,0,0,0,A,23,0,0,0,0,0,0,A");
			CampaignCall(runtime, "EvaluateTriggers");
			var text = typeof(RetailCampaignRuntime).GetProperty("CampaignTimerText", CampaignPrivate);
			Assert.That(text, Is.Not.Null, "Campaign countdown must be available to the in-game HUD.");
			Assert.That(text.GetValue(runtime), Is.EqualTo("Defense  01:01"));
			typeof(RetailCampaignRuntime).GetField("globalTimerTicks", CampaignPrivate).SetValue(runtime, 1);
			Assert.That(text.GetValue(runtime), Is.EqualTo("Defense  00:01"));
			typeof(RetailCampaignRuntime).GetField("globalTimerRunning", CampaignPrivate).SetValue(runtime, false);
			Assert.That(text.GetValue(runtime), Is.EqualTo("Defense  00:01"));
			typeof(RetailCampaignRuntime).GetField("resolved", CampaignPrivate).SetValue(runtime, true);
			Assert.That(text.GetValue(runtime), Is.Empty);
		}

		[Test]
		public void CampaignReinforcementInheritsTeamObjectiveTag()
		{
			var runtime = CampaignRuntime("1,8,0,0", "0");
			var text = "[Triggers]\nT=Enemy,L,Death,0,1,1,1,0\nL=Enemy,<none>,Capture,0,1,1,1,0\n[Tags]\nTag=0,Objective,T\n[TeamTypes]\n0=Team\n[Team]\nHouse=Enemy\nTaskForce=F\nTag=Tag\n[TaskForces]\n0=F\n[F]\n0=1,campaignunit\n";
			var bytes = Encoding.UTF8.GetBytes(text);
			var source = Ra2MissionSource.Parse(new MemoryStream(bytes));
			typeof(RetailCampaignRuntime).GetField("source", CampaignPrivate).SetValue(runtime, source);
			typeof(RetailCampaignRuntime).GetField("missionIni", CampaignPrivate).SetValue(runtime, new IniFile(new MemoryStream(bytes)));
			var states = (IDictionary)typeof(RetailCampaignRuntime).GetField("triggers", CampaignPrivate).GetValue(runtime);
			states.Clear();
			foreach (var trigger in source.Triggers.Values)
				states.Add(trigger.Key, Activator.CreateInstance(typeof(RetailCampaignRuntime).GetNestedType("TriggerState", BindingFlags.NonPublic), trigger));
			typeof(RetailCampaignRuntime).GetMethod("CreateTeam", CampaignPrivate).Invoke(runtime, new object[] { "Team", null, true, null });
			var unit = world.Actors.Single(a => a.Info.Name == "campaignunit");
			foreach (var key in new[] { "T", "L" })
				Assert.That((List<Actor>)states[key].GetType().GetField("Actors").GetValue(states[key]), Does.Contain(unit));
		}

		[Test]
		public void CampaignBuildEventRequiresProductionAndIsConsumedOnce()
		{
			var runtime = CampaignRuntime("1,19,0,0", "1,56,0,7,0,0,0,0,A", triggerHouse: "Owner");
			var state = ((IDictionary)typeof(RetailCampaignRuntime).GetField("triggers", CampaignPrivate).GetValue(runtime))["T"];
			state.GetType().GetField("Repeat").SetValue(state, true);
			var building = Create("building", new CPos(8, 5));
			var flags = (HashSet<int>)typeof(RetailCampaignRuntime).GetField("locals", CampaignPrivate).GetValue(runtime);
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(flags.Contains(7), Is.False, "Reinforcements and captured actors are not production.");
			((OpenRA.Mods.Common.Traits.INotifyOtherProduction)(object)runtime).UnitProducedByOther(world.WorldActor, owner.PlayerActor, building, "Building", new OpenRA.Primitives.TypeDictionary());
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(flags.Contains(7), Is.True);
			flags.Clear();
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(flags.Contains(7), Is.False, "A repeatable trigger must wait for another produced unit.");
		}

		[Test]
		public void CampaignBuildEventRemembersProductionUntilOtherConditionsAreMet()
		{
			var runtime = CampaignRuntime("2,13,0,20,19,0,0", "1,56,0,7,0,0,0,0,A", triggerHouse: "Owner");
			var building = Create("building", new CPos(8, 5));
			((INotifyOtherProduction)(object)runtime).UnitProducedByOther(world.WorldActor, owner.PlayerActor, building, "Building", new OpenRA.Primitives.TypeDictionary());
			CampaignCall(runtime, "EvaluateTriggers");
			var flags = (HashSet<int>)typeof(RetailCampaignRuntime).GetField("locals", CampaignPrivate).GetValue(runtime);
			Assert.That(flags.Contains(7), Is.False);
			typeof(RetailCampaignRuntime).GetField("ticks", CampaignPrivate).SetValue(runtime, 500);
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(flags.Contains(7), Is.True);
		}

		[Test]
		public void CampaignBuildingAdditionCountsConstructionButNotOwnerChanges()
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var captured = Create("building", new CPos(8, 5), enemy);
			var runtime = CampaignRuntime("1,19,0,0", "1,56,0,7,0,0,0,0,A", triggerHouse: "Owner");
			var added = typeof(RetailCampaignRuntime).GetMethod("RecordCampaignBuildingAddition", CampaignPrivate);
			added.Invoke(runtime, new object[] { captured });
			captured.ChangeOwner(owner);
			Tick(1);
			added.Invoke(runtime, new object[] { captured });
			CampaignCall(runtime, "EvaluateTriggers");
			var flags = (HashSet<int>)typeof(RetailCampaignRuntime).GetField("locals", CampaignPrivate).GetValue(runtime);
			Assert.That(flags.Contains(7), Is.False);
			var built = Create("building", new CPos(12, 5));
			added.Invoke(runtime, new object[] { built });
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(flags.Contains(7), Is.True);
		}

		[Test]
		public void CampaignTeslaChargeReachesLargeBuildingAwayFromItsCenter()
		{
			var charger = Create("campaignunit", new CPos(4, 5));
			var tower = Create("campaignchargeable", new CPos(8, 5));
			var weapon = world.Map.Rules.Weapons["testcharge"];
			var projectile = weapon.Projectile.Create(new OpenRA.GameRules.ProjectileArgs {
				Weapon = weapon, SourceActor = charger, Source = charger.CenterPosition,
				PassiveTarget = tower.CenterPosition + new WVec(-1024, 0, 0), GuidedTarget = Target.FromActor(tower),
				DamageModifiers = Array.Empty<int>(), RangeModifiers = Array.Empty<int>(), InaccuracyModifiers = Array.Empty<int>() });
			Assert.That(tower.Trait<DamageMultiplier>().IsTraitDisabled, Is.True);
			projectile.Tick(world);
			Assert.That(tower.Trait<DamageMultiplier>().IsTraitDisabled, Is.False,
				"A bolt touching the building's edge must charge that building, even when its center is outside the warhead radius.");
		}

		[TestCase("building")]
		[TestCase("campaignunit")]
		[TestCase("campaigncapturable")]
		public void CampaignTeamAttackWaypointWaitsForAnObjectAndAdvancesAfterItsDeath(string targetType)
		{
			var runtime = CampaignRuntime("1,8,0,0", "0");
			var capture = targetType == "campaigncapturable";
			var member = Create(capture ? "campaignengineer" : "campaignunit", new CPos(5, 5), owner);
			var cell = new CPos(7, 5);
			var marker = world.CreateActor("campaignwaypoint", new OpenRA.Primitives.TypeDictionary
			{
				new LocationInit(cell), new OwnerInit(owner),
			});
			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@3"] = marker;
			var script = new Ra2MissionScript("test", new[] {
				new Ra2MissionScriptStep(15, 3), new Ra2MissionScriptStep(39, 99) }, "");
			var type = typeof(RetailCampaignRuntime);
			var state = Activator.CreateInstance(type.GetNestedType("TeamScriptState", BindingFlags.NonPublic),
				"test", new List<Actor> { member }, script, null);
			var tick = type.GetMethod("TickTeamScript", CampaignPrivate);
			var locals = (HashSet<int>)type.GetField("locals", CampaignPrivate).GetValue(runtime);
			tick.Invoke(runtime, new[] { state });
			Assert.That(locals, Does.Not.Contain(99));

			var enemy = world.Players.Single(p => p.InternalName == "Enemy");
			var target = Create(targetType, cell, enemy);
			tick.Invoke(runtime, new[] { state });
			Assert.That(member.IsIdle, Is.False);
			Assert.That(locals, Does.Not.Contain(99));

			if (targetType == "campaignunit")
			{
				target.Trait<Mobile>().SetPosition(target, new CPos(9, 5));
				Create("building", cell, enemy);
				tick.Invoke(runtime, new[] { state });
				Assert.That(locals, Does.Not.Contain(99), "Moving away does not clear the bound target.");
			}

			if (capture)
			{
				Tick(150);
				Assert.That(target.Owner, Is.SameAs(owner));
			}
			else
				target.Kill(member);
			tick.Invoke(runtime, new[] { state });
			Assert.That(locals, Does.Contain(99));
		}

		[TestCase(false)]
		[TestCase(true)]
		public void CampaignTeamAttackWaypointUsesTerrainOnlyAsFallback(bool hasUnit)
		{
			var runtime = CampaignRuntime("1,8,0,0", "0");
			var member = Create("campaignunit", new CPos(5, 5), owner);
			var enemy = world.Players.Single(p => p.InternalName == "Enemy");
			var cell = new CPos(7, 5);
			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@3"] = Create("campaignwaypoint", cell);
			var center = world.Map.CenterOfCell(cell);
			var terrain = Create("campaignterrain", cell, enemy);
			terrain.Trait<Mobile>().SetCenterPosition(terrain, center - new WVec(200, 200, 0));
			var unit = hasUnit ? Create("campaignunit", cell, enemy) : null;
			unit?.Trait<Mobile>().SetCenterPosition(unit, center + new WVec(200, 200, 0));
			var script = new Ra2MissionScript("test", new[] { new Ra2MissionScriptStep(15, 3) }, "");
			var type = typeof(RetailCampaignRuntime);
			var state = Activator.CreateInstance(type.GetNestedType("TeamScriptState", BindingFlags.NonPublic),
				"test", new List<Actor> { member }, script, null);
			type.GetMethod("TickTeamScript", CampaignPrivate).Invoke(runtime, new[] { state });
			Assert.That(state.GetType().GetField("WaypointAttackTarget").GetValue(state), Is.SameAs(unit ?? terrain));
		}

		[TestCase(false)]
		[TestCase(true)]
		public void CampaignTeamAttackWaypointReadsOnlyGroundOccupancy(bool hasGroundUnit)
		{
			var runtime = CampaignRuntime("1,8,0,0", "0");
			var member = Create("campaignunit", new CPos(5, 5), owner);
			var enemy = world.Players.Single(p => p.InternalName == "Enemy");
			var cell = new CPos(7, 5);
			var deck = new CPos(cell.X, cell.Y, CustomMovementLayerType.ElevatedBridge);
			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@3"] = Create("campaignwaypoint", cell);
			var plane = Create("campaignaircraft", cell, enemy);
			var aircraft = plane.Trait<Aircraft>();
			aircraft.RemoveInfluence();
			aircraft.AddInfluence(deck);
			var unit = hasGroundUnit ? Create("campaignunit", cell, enemy) : null;
			Assert.That(world.ActorMap.GetActorsAt(deck), Does.Contain(plane));
			Assert.That(world.ActorMap.GetActorsAt(cell), Does.Not.Contain(plane));

			var script = new Ra2MissionScript("test", new[] { new Ra2MissionScriptStep(15, 3) }, "");
			var type = typeof(RetailCampaignRuntime);
			var state = Activator.CreateInstance(type.GetNestedType("TeamScriptState", BindingFlags.NonPublic),
				"test", new List<Actor> { member }, script, null);
			type.GetMethod("TickTeamScript", CampaignPrivate).Invoke(runtime, new[] { state });
			Assert.That(state.GetType().GetField("WaypointAttackTarget").GetValue(state), Is.SameAs(unit));
		}

		[TestCase(false)]
		[TestCase(true)]
		public void CampaignTeamAttackWaypointOnlyPrioritizesLandedAircraft(bool airborne)
		{
			var runtime = CampaignRuntime("1,8,0,0", "0");
			var member = Create("campaignunit", new CPos(5, 5), owner);
			var enemy = world.Players.Single(p => p.InternalName == "Enemy");
			var cell = new CPos(7, 5);
			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@3"] = Create("campaignwaypoint", cell);
			var plane = Create("campaignaircraft", cell, enemy);
			var aircraft = plane.Trait<Aircraft>();
			aircraft.RemoveInfluence();
			aircraft.AddInfluence(cell);
			if (airborne)
				aircraft.SetPosition(plane, plane.CenterPosition + new WVec(0, 0, 1024));

			var unit = Create("campaignunit", cell, enemy);
			Assert.That(world.ActorMap.GetActorsAt(cell).First(), Is.SameAs(unit));
			Assert.That(world.ActorMap.GetActorsAt(cell), Does.Contain(plane));
			Assert.That(aircraft.AtLandAltitude, Is.EqualTo(!airborne));

			var script = new Ra2MissionScript("test", new[] { new Ra2MissionScriptStep(15, 3) }, "");
			var type = typeof(RetailCampaignRuntime);
			var state = Activator.CreateInstance(type.GetNestedType("TeamScriptState", BindingFlags.NonPublic),
				"test", new List<Actor> { member }, script, null);
			type.GetMethod("TickTeamScript", CampaignPrivate).Invoke(runtime, new[] { state });
			Assert.That(state.GetType().GetField("WaypointAttackTarget").GetValue(state), Is.SameAs(airborne ? unit : plane));
		}

		[TestCase(false)]
		[TestCase(true)]
		public void CampaignTeamAttackWaypointUsesGroundChainOrderForDistanceTies(bool tied)
		{
			var runtime = CampaignRuntime("1,8,0,0", "0");
			var member = Create("campaignunit", new CPos(5, 5), owner);
			var enemy = world.Players.Single(p => p.InternalName == "Enemy");
			var cell = new CPos(7, 5);
			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@3"] = Create("campaignwaypoint", cell);
			var center = world.Map.CenterOfCell(cell);
			var first = Create("campaignunit", cell, enemy);
			first.Trait<Mobile>().SetCenterPosition(first, center - new WVec(200, 200, 0));
			var second = Create("campaignunit", cell, enemy);
			second.Trait<Mobile>().SetCenterPosition(second, tied ? first.CenterPosition : center + new WVec(200, 200, 0));
			var script = new Ra2MissionScript("test", new[] { new Ra2MissionScriptStep(15, 3) }, "");
			var type = typeof(RetailCampaignRuntime);
			var state = Activator.CreateInstance(type.GetNestedType("TeamScriptState", BindingFlags.NonPublic),
				"test", new List<Actor> { member }, script, null);
			type.GetMethod("TickTeamScript", CampaignPrivate).Invoke(runtime, new[] { state });
			Assert.That(state.GetType().GetField("WaypointAttackTarget").GetValue(state), Is.SameAs(tied ? second : first));
		}

		[TestCase(17, "Original", 4)]
		[TestCase(18, "Replacement", 8)]
		public void CampaignTeamSwitchReusesMembersAndRunsReplacementScript(int opcode, string expectedTeam, int expectedGroup)
		{
			var runtime = CampaignRuntime("1,8,0,0", "0");
			var map = $"[TeamTypes]\n0=Original\n1=Replacement\n[Original]\nTaskForce=Force\nScript=First\nGroup=4\n" +
				"[Replacement]\nTaskForce=Force\nScript=Second\nGroup=8\n[TaskForces]\n0=Force\n[Force]\n0=3,campaignunit\n" +
				$"[ScriptTypes]\n0=First\n1=Second\n[First]\n0={opcode},1\n1=39,98\n[Second]\n0=39,99\n";
			var ini = LegacyMapAiSource.IncludeReferencedTeams(new IniFile(new MemoryStream(Encoding.UTF8.GetBytes(map))),
				new IniFile(new MemoryStream()));
			var source = Ra2MissionSource.Parse(new MemoryStream(Encoding.UTF8.GetBytes(LegacyMapScenarioCompatibility.Serialize(ini))));
			Assert.That(Ra2MissionRuntimeSemantics.HasUnsupportedOperations(source), Is.False);
			var type = typeof(RetailCampaignRuntime);
			type.GetField("source", CampaignPrivate).SetValue(runtime, source);
			type.GetField("missionIni", CampaignPrivate).SetValue(runtime, ini);
			var groups = (Dictionary<Actor, int>)type.GetField("retailActorGroups", CampaignPrivate).GetValue(runtime);
			var watched = (HashSet<string>)type.GetField("watchedDepartureTeams", CampaignPrivate).GetValue(runtime);
			watched.Add("Original");
			watched.Add("Replacement");
			var members = new List<Actor> { Create("campaignunit", new CPos(5, 5), owner), Create("campaignunit", new CPos(6, 5), owner) };
			type.GetMethod("StartTeamScript", CampaignPrivate).Invoke(runtime, new object[] { "Original", source.TeamTypes["Original"], members });
			CampaignCall(runtime, "TickTeamScripts");

			var active = ((IEnumerable)type.GetField("teamScripts", CampaignPrivate).GetValue(runtime)).Cast<object>().Single();
			Assert.That(active.GetType().GetField("TeamId").GetValue(active), Is.EqualTo(expectedTeam));
			Assert.That(active.GetType().GetField("Actors").GetValue(active), Is.EqualTo(members));
			Assert.That(active.GetType().GetField("DepartureMembers").GetValue(active), Is.EquivalentTo(members));
			Assert.That(members.Select(actor => groups[actor]), Is.All.EqualTo(expectedGroup));
			type.GetField("ticks", CampaignPrivate).SetValue(runtime, 1);
			CampaignCall(runtime, "TickTeamScripts");
			var locals = (HashSet<int>)type.GetField("locals", CampaignPrivate).GetValue(runtime);
			Assert.That(locals, Does.Contain(99));
			Assert.That(locals, Does.Not.Contain(98));
			Assert.That(world.Actors.Where(actor => actor.Info.Name == "campaignunit"), Is.EquivalentTo(members));
		}

		[Test]
		public void CampaignTankBunkerScriptBoardsThroughCargoAndRespectsCapacityAndOwnership()
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var hostile = Create("natbnk", new CPos(6, 5), enemy);
			var first = Create("natbnk", new CPos(8, 5));
			var second = Create("natbnk", new CPos(11, 5));
			var tanks = new List<Actor> {
				Create("campaignbunkerpassenger", new CPos(5, 5)),
				Create("campaignbunkerpassenger", new CPos(5, 6)),
			};
			var runtime = CampaignRuntime("1,8,0,0", "0");
			var script = new Ra2MissionScript("bunkers", new[] { new Ra2MissionScriptStep(61, 0) }, "");
			var state = Activator.CreateInstance(typeof(RetailCampaignRuntime).GetNestedType("TeamScriptState", BindingFlags.NonPublic),
				"bunkers", tanks, script, null);
			typeof(RetailCampaignRuntime).GetMethod("TickTeamScript", CampaignPrivate).Invoke(runtime, new[] { state });
			Tick(180);
			Assert.That(tanks[0].Trait<Passenger>().Transport, Is.SameAs(first));
			Assert.That(tanks[1].Trait<Passenger>().Transport, Is.SameAs(second));
			Assert.That(hostile.Trait<Cargo>().IsEmpty(), Is.True);
		}

		[Test]
		public void CampaignFocusTeamIsPresentationOnlyAndDoesNotBlockFollowingOrders()
		{
			var actor = Create("campaignunit", new CPos(5, 5), owner);
			var runtime = CampaignRuntime("1,8,0,0", "0");
			var script = new Ra2MissionScript("test", new[] {
				new Ra2MissionScriptStep(34, 4), new Ra2MissionScriptStep(39, 99) }, "");
			var state = Activator.CreateInstance(typeof(RetailCampaignRuntime).GetNestedType("TeamScriptState", BindingFlags.NonPublic),
				"test", new List<Actor> { actor }, script, null);
			typeof(RetailCampaignRuntime).GetMethod("TickTeamScript", CampaignPrivate).Invoke(runtime, new[] { state });
			var locals = (HashSet<int>)typeof(RetailCampaignRuntime).GetField("locals", CampaignPrivate).GetValue(runtime);
			Assert.That(locals.Contains(99), Is.True, "Center camera is not a movement task or an extra script delay.");
			Assert.That(actor.IsIdle, Is.True);
		}

		[Test]
		public void CampaignPanicAndUnpanicAreDistinctFromScatterAndResumeTheScript()
		{
			Tick(1);
			var actor = Create("campaigncivilian", new CPos(5, 5), owner);
			var panic = actor.TraitsImplementing<ISpeedModifier>().Single();
			var runtime = CampaignRuntime("1,8,0,0", "0");
			var script = new Ra2MissionScript("test", new[] {
				new Ra2MissionScriptStep(19, 0), new Ra2MissionScriptStep(39, 98),
				new Ra2MissionScriptStep(5, 1), new Ra2MissionScriptStep(41, 0),
				new Ra2MissionScriptStep(39, 99) }, "");
			var state = Activator.CreateInstance(typeof(RetailCampaignRuntime).GetNestedType("TeamScriptState", BindingFlags.NonPublic),
				"test", new List<Actor> { actor }, script, null);
			var tickScript = typeof(RetailCampaignRuntime).GetMethod("TickTeamScript", CampaignPrivate);
			var locals = (HashSet<int>)typeof(RetailCampaignRuntime).GetField("locals", CampaignPrivate).GetValue(runtime);
			tickScript.Invoke(runtime, new[] { state });
			Assert.That(panic.GetSpeedModifier(), Is.EqualTo(200), "Panic must enter the real trait, not issue Scatter.");
			Assert.That(locals.Contains(98), Is.True, "Panic is immediate; it must not wait for random movement to finish.");
			typeof(RetailCampaignRuntime).GetField("ticks", CampaignPrivate).SetValue(runtime, Ra2MissionRuntimeSemantics.GuardDurationTicks(1, 25));
			tickScript.Invoke(runtime, new[] { state });
			Assert.That(panic.GetSpeedModifier(), Is.EqualTo(100));
			Assert.That(locals.Contains(99), Is.True);
			Assert.That(Ra2MissionRuntimeSemantics.CampaignScriptOpcodes, Does.Contain(41));
		}

		[Test]
		public void CampaignBioReactorScriptBoardsRealOwnedReactorsAndWaitsForEveryPassenger()
		{
			var runtime = CampaignRuntime("1,8,0,0", "0");
			var rules = "[campaignbioreactor]\nInfantryAbsorb=yes\nExtraPower=100\n";
			typeof(RetailCampaignRuntime).GetField("retailRulesIni", CampaignPrivate).SetValue(runtime,
				new IniFile(new MemoryStream(Encoding.UTF8.GetBytes(rules))));
			var first = Create("chronopassenger", new CPos(4, 5), owner);
			var second = Create("chronopassenger", new CPos(4, 6), owner);
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var enemyReactor = Create("campaignbioreactor", new CPos(5, 5), enemy);
			var near = Create("campaignbioreactor", new CPos(7, 5), owner);
			var far = Create("campaignbioreactor", new CPos(10, 5), owner);
			var script = new Ra2MissionScript("test", new[] {
				new Ra2MissionScriptStep(62, 0), new Ra2MissionScriptStep(39, 99) }, "");
			var state = Activator.CreateInstance(typeof(RetailCampaignRuntime).GetNestedType("TeamScriptState", BindingFlags.NonPublic),
				"test", new List<Actor> { first, second }, script, null);
			var tickScript = typeof(RetailCampaignRuntime).GetMethod("TickTeamScript", CampaignPrivate);
			var locals = (HashSet<int>)typeof(RetailCampaignRuntime).GetField("locals", CampaignPrivate).GetValue(runtime);
			tickScript.Invoke(runtime, new[] { state });
			Assert.That(locals.Contains(99), Is.False, "The next line must wait for actual boarding, not just an issued order.");
			for (var i = 1; i <= 300 && !locals.Contains(99); i++)
			{
				Tick(1);
				typeof(RetailCampaignRuntime).GetField("ticks", CampaignPrivate).SetValue(runtime, i);
				tickScript.Invoke(runtime, new[] { state });
			}
			Assert.That(enemyReactor.Trait<Cargo>().Passengers, Is.Empty);
			Assert.That(near.Trait<Cargo>().Passengers.Count(), Is.EqualTo(1));
			Assert.That(far.Trait<Cargo>().Passengers.Count(), Is.EqualTo(1), "A full nearer reactor must not starve the remaining infantry.");
			Assert.That(first.IsInWorld || second.IsInWorld, Is.False);
			Assert.That(locals.Contains(99), Is.True);
		}

		[Test]
		public void CampaignPhysicalMovementCandidateKeepsPlayableBoundsAndDefaultMovementRestricted()
		{
			VerifyCampaignPhysicalMovement();
		}

		[Test, Property("CampaignIsometric", "true")]
		public void CampaignPhysicalMovementCandidateSupportsIsometricAllocationWithoutMirroredCells()
		{
			Assert.That(world.Map.Grid.Type, Is.EqualTo(MapGridType.RectangularIsometric));
			VerifyCampaignPhysicalMovement();
			var locomotor = world.WorldActor.TraitsImplementing<Locomotor>().Single(l => l.Info.Name == "campaignphysical");
			Assert.That(locomotor.ContainsCell(new CPos(0, 1)), Is.False, "Mirrored isometric coordinates must not alias allocated cells.");
		}

		void VerifyCampaignPhysicalMovement()
		{
			var baseline = world.WorldActor.TraitsImplementing<Locomotor>().Single(l => l.Info.Name == "foot");
			var locomotor = world.WorldActor.TraitsImplementing<Locomotor>().Single(l => l.Info.Name == "campaignphysical");
			Assert.That(baseline.Info.AllowOutsidePlayableBounds, Is.False);
			Assert.That(locomotor.Info.AllowOutsidePlayableBounds, Is.True);
			var outside = new MPos(2, 5).ToCPos(world.Map);
			var inside = new MPos(10, 5).ToCPos(world.Map);
			var baselineActor = Create("campaignunit", new MPos(2, 6).ToCPos(world.Map));
			var actor = Create("campaignphysicalunit", outside);
			world.Map.SetBounds(new PPos(4, 1), new PPos(18, 10));
			var bounds = world.Map.Bounds;
			var pathfinder = world.WorldActor.Trait<PathFinder>();
			Assert.That(world.Map.Contains(outside), Is.False);
			Assert.That(baseline.CanStayInCell(outside), Is.False);
			Assert.That(pathfinder.FindPathToTargetCell(baselineActor, new[] { baselineActor.Location }, inside, BlockedByActor.None), Is.Empty);
			Assert.That(locomotor.CanStayInCell(outside), Is.True);
			Assert.That(pathfinder.FindPathToTargetCell(actor, new[] { outside }, inside, BlockedByActor.None), Is.Not.Empty);
			Assert.That(pathfinder.FindPathToTargetCell(actor, new[] { inside }, outside, BlockedByActor.None), Is.Not.Empty);
			Assert.That(pathfinder.PathExistsForLocomotor(locomotor, outside, inside), Is.True);
			Assert.That(locomotor.CanStayInCell(new MPos(-1, 5).ToCPos(world.Map)), Is.False);
			Assert.That(locomotor.CanStayInCell(new MPos(20, 5).ToCPos(world.Map)), Is.False);
			actor.QueueActivity(actor.Trait<Mobile>().MoveTo(inside, 0));
			Tick(500);
			Assert.That(actor.Location, Is.EqualTo(inside), "Real Mobile movement must cross the campaign boundary.");
			Assert.That(world.Map.Bounds, Is.EqualTo(bounds));
			Assert.That(world.Map.Contains(outside), Is.False, "Movement permission must not enlarge playable/camera bounds.");
		}

		[Test, Property("CampaignIsometric", "true")]
		public void CampaignPhysicalReinforcementCandidateRetainsAllocatedEntryInsteadOfClampingToPlayableArea()
		{
			world.Map.SetBounds(new PPos(4, 1), new PPos(18, 10));
			var runtime = CampaignRuntime("1,8,0,0", "0");
			var waypoint = new MPos(2, 5).ToCPos(world.Map);
			var result = (CPos)typeof(RetailCampaignRuntime).GetMethod("CampaignSpawnCell", CampaignPrivate)
				.Invoke(runtime, new object[] { "campaignphysicalunit", waypoint, false });
			Assert.That(result, Is.EqualTo(waypoint), "A valid physical entry must not be relocated to the camera edge.");
			Assert.That(world.Map.Contains(result), Is.False);
		}

		[Test, Property("CampaignIsometric", "true")]
		public void CampaignScriptedMovementDomainMoveScript() => VerifyCampaignScriptedMovementDomain("Move", true);

		[Test, Property("CampaignIsometric", "true")]
		public void CampaignScriptedMovementDomainAttackMoveScript() => VerifyCampaignScriptedMovementDomain("AttackMove", true);

		[Test, Property("CampaignIsometric", "true")]
		public void CampaignScriptedMovementDomainMovePlayer() => VerifyCampaignScriptedMovementDomain("Move", false);

		[Test, Property("CampaignIsometric", "true")]
		public void CampaignScriptedMovementDomainAttackMovePlayer() => VerifyCampaignScriptedMovementDomain("AttackMove", false);

		[Test, Property("CampaignIsometric", "true")]
		public void CampaignScriptedMovementDomainDefaultMoveRemainsRestricted() => VerifyCampaignScriptedMovementDomain("Move", true, false);

		[Test, Property("CampaignIsometric", "true")]
		public void CampaignScriptedMovementDomainDefaultAttackMoveRemainsRestricted() => VerifyCampaignScriptedMovementDomain("AttackMove", true, false);

		[Test, Property("CampaignIsometric", "true")]
		public void CampaignScriptedMovementDomainMoveRejectsUnallocatedTarget() => VerifyCampaignScriptedMovementDomain("Move", true, true, false);

		[Test, Property("CampaignIsometric", "true")]
		public void CampaignScriptedMovementDomainAttackMoveRejectsUnallocatedTarget() => VerifyCampaignScriptedMovementDomain("AttackMove", true, true, false);

		[Test, Property("CampaignIsometric", "true")]
		public void CampaignScriptedMovementDomainProvenanceNeverEntersWireOrders()
		{
			var destination = new MPos(2, 5).ToCPos(world.Map);
			var actor = Create("campaignphysicalunit", new MPos(15, 5).ToCPos(world.Map));
			world.Map.SetBounds(new PPos(4, 1), new PPos(18, 10));
			var order = new Order("Move", actor, Target.FromCell(world, destination), false);
			var originalBytes = order.Serialize();
			var provenance = typeof(Order).GetField("IsWorldScript");
			Assert.That(provenance, Is.Not.Null);
			provenance.SetValue(order, true);
			Assert.That(order.Serialize(), Is.EqualTo(originalBytes), "World-script provenance must not change the network protocol.");
			using var input = new BinaryReader(new MemoryStream(order.Serialize()));
			var decoded = Order.Deserialize(world, input);
			Assert.That(decoded, Is.Not.Null);
			Assert.That(provenance.GetValue(decoded), Is.False);
			actor.ResolveOrder(decoded);
			Tick(700);
			Assert.That(actor.Location, Is.EqualTo(world.Map.Clamp(destination)), "A wire order must not gain the scripted movement domain.");
		}

		[TestCase("Move", 2, 5)]
		[TestCase("Move", 19, 5)]
		[TestCase("Move", 10, 0)]
		[TestCase("Move", 10, 11)]
		[TestCase("AttackMove", 2, 5)]
		[TestCase("AttackMove", 19, 5)]
		[TestCase("AttackMove", 10, 0)]
		[TestCase("AttackMove", 10, 11)]
		[Property("CampaignIsometric", "true")]
		public void PlayerMovementCanReachAllocatedMapTerrainBeyondPresentationBounds(string command, int u, int v)
		{
			var actor = Create("campaignphysicalunit", new MPos(15, 5).ToCPos(world.Map));
			var mobile = actor.Trait<Mobile>();
			var terrainPolicy = typeof(LocomotorInfo).GetField("UseMapTerrainBounds");
			Assert.That(terrainPolicy, Is.Not.Null, "Player terrain policy must be independent of scripted campaign access.");
			terrainPolicy.SetValue(mobile.Info.LocomotorInfo, true);
			world.Map.SetBounds(new PPos(4, 1), new PPos(18, 10));
			var bounds = world.Map.Bounds;
			var destination = new MPos(u, v).ToCPos(world.Map);
			actor.ResolveOrder(new Order(command, actor, Target.FromCell(world, destination), false));
			Tick(700);
			Assert.That(actor.Location, Is.EqualTo(destination));
			Assert.That(world.Map.Bounds, Is.EqualTo(bounds), "Movement must not alter camera, fog or presentation bounds.");
			Assert.That(mobile.Locomotor.ContainsCell(new MPos(-1, 5).ToCPos(world.Map)), Is.False);
		}

		void VerifyCampaignScriptedMovementDomain(string command, bool scripted, bool physical = true, bool allocated = true)
		{
			Assert.That(world.Map.Grid.Type, Is.EqualTo(MapGridType.RectangularIsometric));
			var destination = new MPos(allocated ? 2 : -1, 5).ToCPos(world.Map);
			var actor = Create(physical ? "campaignphysicalunit" : "campaignunit", new MPos(15, 5).ToCPos(world.Map));
			world.Map.SetBounds(new PPos(4, 1), new PPos(18, 10));
			var bounds = world.Map.Bounds;
			var order = new Order(command, actor, Target.FromCell(world, destination), false);
			if (scripted)
			{
				var runtime = CampaignRuntime("1,8,0,0", "0");
				typeof(RetailCampaignRuntime).GetMethod("ResolveCampaignOrder", CampaignPrivate).Invoke(runtime, new[] { order });
			}
			else
				actor.ResolveOrder(order);

			Tick(700);
			Assert.That(actor.Location, Is.EqualTo(scripted && physical && allocated ? destination : world.Map.Clamp(destination)));
			Assert.That(world.Map.Bounds, Is.EqualTo(bounds));
		}

		[Test, Property("CampaignIsometric", "true"), Property("CampaignFog", "true")]
		public void CampaignPhysicalScoutDoesNotRevealOutsidePlayableBounds()
		{
			Assert.That(world.Map.Grid.Type, Is.EqualTo(MapGridType.RectangularIsometric));
			Assert.That(owner.Shroud.FogEnabled, Is.True);
			world.Map.SetBounds(new PPos(4, 1), new PPos(18, 10));
			var bounds = world.Map.Bounds;
			var outside = new MPos(2, 5).ToCPos(world.Map);
			var edge = new MPos(4, 5).ToCPos(world.Map);
			var destination = new MPos(10, 5).ToCPos(world.Map);
			var scout = Create("campaignphysicalscout", outside, owner);
			Tick(3);
			Assert.That(owner.Shroud.IsVisible(outside), Is.False);
			Assert.That(owner.Shroud.IsExplored(outside), Is.False);
			Assert.That(owner.Shroud.IsVisible(edge), Is.True);
			Assert.That(owner.Shroud.IsExplored(destination), Is.False);
			var runtime = CampaignRuntime("1,8,0,0", "0");
			typeof(RetailCampaignRuntime).GetMethod("ResolveCampaignOrder", CampaignPrivate).Invoke(runtime,
				new[] { new Order("Move", scout, Target.FromCell(world, destination), false) });
			Tick(500);
			Assert.That(scout.Location, Is.EqualTo(destination));
			Assert.That(owner.Shroud.IsVisible(destination), Is.True);
			Assert.That(owner.Shroud.IsVisible(edge), Is.False);
			Assert.That(owner.Shroud.IsExplored(edge), Is.True);
			Assert.That(owner.Shroud.IsExplored(outside), Is.False);
			scout.Dispose();
			Tick(2);
			Assert.That(owner.Shroud.IsVisible(destination), Is.False);
			Assert.That(owner.Shroud.IsExplored(destination), Is.True);
			Assert.That(world.Map.Bounds, Is.EqualTo(bounds));
		}

		[Test, Property("CampaignIsometric", "true"), Property("CampaignFog", "true")]
		public void CampaignPhysicalScoutRefreshesSightOnlyWhenMapActuallyExpands()
		{
			Assert.That(world.Map.Grid.Type, Is.EqualTo(MapGridType.RectangularIsometric));
			Assert.That(owner.Shroud.FogEnabled, Is.True);
			world.Map.SetBounds(new PPos(4, 1), new PPos(18, 10));
			var outside = new MPos(2, 5).ToCPos(world.Map);
			var scout = Create("campaignphysicalscout", outside, owner);
			Tick(3);
			Assert.That(owner.Shroud.IsExplored(outside), Is.False);
			world.Map.SetBounds(new PPos(1, 1), new PPos(18, 10));
			Tick(3);
			Assert.That(owner.Shroud.IsVisible(outside), Is.True);
			scout.Dispose();
			Tick(2);
			Assert.That(owner.Shroud.IsVisible(outside), Is.False);
			Assert.That(owner.Shroud.IsExplored(outside), Is.True);
		}

		[Test]
		public void CampaignMovementStartsBeforeScriptChecksForCompletion()
		{
			var actor = Create("campaignunit", new CPos(5, 5));
			var runtime = CampaignRuntime("1,8,0,0", "0");
			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@0"] = Create("campaignunit", new CPos(12, 5));
			var script = new Ra2MissionScript("test", new[] { new Ra2MissionScriptStep(3, 0) }, "");
			var state = Activator.CreateInstance(typeof(RetailCampaignRuntime).GetNestedType("TeamScriptState", BindingFlags.NonPublic),
				"test", new List<Actor> { actor }, script, null);
			typeof(RetailCampaignRuntime).GetMethod("OrderTeamToWaypoint", CampaignPrivate).Invoke(runtime, new[] { state, (object)0, "Move" });
			Assert.That(actor.IsIdle, Is.False, "Synchronized campaign commands must start immediately, before the next script tick.");
		}

		[TestCase(7, 1)]
		[TestCase(80, 0)]
		public void CampaignReinforcementUsesTeamWaypointUnlessActionExplicitlyOverridesIt(int opcode, int expected)
		{
			var runtime = CampaignRuntime("1,8,0,0", "0");
			var text = "[TeamTypes]\n0=Team\n[Team]\nHouse=Owner\nTaskForce=F\nWaypoint=1\n[TaskForces]\n0=F\n[F]\n0=1,campaignunit\n[Triggers]\nT=Owner,<none>,Reinforce,0,1,1,1,0\n[Events]\nT=1,8,0,0\n[Actions]\nT=1," + opcode + ",1,Team,0,0,0,0,A\n";
			typeof(RetailCampaignRuntime).GetField("source", CampaignPrivate).SetValue(runtime, Ra2MissionSource.Parse(new MemoryStream(Encoding.UTF8.GetBytes(text))));
			var mapActors = world.WorldActor.Trait<SpawnMapActors>().Actors;
			mapActors["Waypoint@0"] = Create("campaignaircraft", new CPos(5, 5));
			mapActors["Waypoint@1"] = Create("campaignaircraft", new CPos(15, 5));
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(world.Actors.Single(a => a.Info.Name == "campaignunit").Location,
				Is.EqualTo(mapActors["Waypoint@" + expected].Location));
		}

		[Test]
		public void CampaignCreatedNavalTeamFindsWaterBeyondTheLandBase()
		{
			world.Map.Tiles[new CPos(17, 5)] = new TerrainTile(1, 0);
			world.Map.Tiles[new CPos(18, 5)] = new TerrainTile(1, 0);
			Tick(1);
			var runtime = CampaignRuntime("1,8,0,0", "0");
			var text = "[TeamTypes]\n0=T\n[T]\nHouse=Owner\nTaskForce=F\nWaypoint=A\n[TaskForces]\n0=F\n[F]\n0=2,chronoship\n";
			typeof(RetailCampaignRuntime).GetField("source", CampaignPrivate).SetValue(runtime, Ra2MissionSource.Parse(new MemoryStream(Encoding.UTF8.GetBytes(text))));
			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@0"] = Create("campaignaircraft", new CPos(1, 5));
			typeof(RetailCampaignRuntime).GetMethod("CreateTeam", CampaignPrivate).Invoke(runtime, new object[] { "T", 0, false, null });
			var ships = world.Actors.Where(a => a.Info.Name == "chronoship").ToArray();
			Assert.That(ships.Length, Is.EqualTo(2));
			Assert.That(ships.Select(a => a.Location), Is.EquivalentTo(new[] { new CPos(17, 5), new CPos(18, 5) }));
		}

		[TestCase("campaignunit")]
		[TestCase("chronoshared")]
		public void CampaignOffMapReinforcementsSpawnOnUsableSeparateCells(string type)
		{
			var runtime = CampaignRuntime("1,8,0,0", "0");
			var text = "[TeamTypes]\n0=T\n[T]\nHouse=Owner\nTaskForce=F\nWaypoint=A\n[TaskForces]\n0=F\n[F]\n0=3," + type + "\n";
			typeof(RetailCampaignRuntime).GetField("source", CampaignPrivate).SetValue(runtime, Ra2MissionSource.Parse(new MemoryStream(Encoding.UTF8.GetBytes(text))));
			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@0"] = Create("campaignaircraft", new CPos(-10, 5));
			typeof(RetailCampaignRuntime).GetMethod("CreateTeam", CampaignPrivate).Invoke(runtime, new object[] { "T", 0, true, null });
			var actors = world.Actors.Where(a => a.Info.Name == type).ToArray();
			Assert.That(actors.Length, Is.EqualTo(3));
			Assert.That(actors.All(a => world.Map.Contains(a.Location)), Is.True);
			Assert.That(actors.Select(a => a.Location).Distinct().Count(), Is.EqualTo(3));
		}

		[TestCase(false)]
		[TestCase(true)]
		public void CampaignFullNavalTeamCarriesEachEmptyTruckExactlyOnce(bool reverseEntries)
		{
			world.Map.Tiles[new CPos(17, 5)] = new TerrainTile(1, 0);
			Tick(1);
			var runtime = CampaignRuntime("1,8,0,0", "0");
			var entries = reverseEntries ? "0=3,campaigntruck\n1=1,campaignboat" : "0=1,campaignboat\n1=3,campaigntruck";
			var text = "[TeamTypes]\n0=T\n[T]\nHouse=Owner\nFull=yes\nTaskForce=F\nWaypoint=A\n[TaskForces]\n0=F\n[F]\n" + entries + "\n";
			typeof(RetailCampaignRuntime).GetField("source", CampaignPrivate).SetValue(runtime, Ra2MissionSource.Parse(new MemoryStream(Encoding.UTF8.GetBytes(text))));
			world.WorldActor.Trait<SpawnMapActors>().Actors["Waypoint@0"] = Create("campaignaircraft", new CPos(17, 5));
			typeof(RetailCampaignRuntime).GetMethod("CreateTeam", CampaignPrivate).Invoke(runtime, new object[] { "T", 0, true, null });
			Tick(1);
			var boat = world.Actors.Single(a => a.Info.Name == "campaignboat");
			var passengers = boat.Trait<Cargo>().Passengers.ToArray();
			Assert.That(passengers.Length, Is.EqualTo(3));
			Assert.That(passengers.All(a => a.Info.Name == "campaigntruck" && !a.IsInWorld && a.Trait<Cargo>().IsEmpty()), Is.True);
			Assert.That(passengers.All(a => a.Trait<Passenger>().Transport == boat), Is.True);
			Assert.That(world.Actors.Any(a => a.Info.Name == "campaigntruck"), Is.False, "No duplicate trucks may spawn on land or water.");
		}

		[TestCase(false)]
		[TestCase(true)]
		public void CampaignAircraftCanReachAllocatedTerrainBeyondCameraBounds(bool campaign)
			=> VerifyCampaignAircraftBoundary(campaign);

		[TestCase(false)]
		[TestCase(true)]
		[Property("CampaignIsometric", "true")]
		public void CampaignAircraftCanReachAllocatedIsometricTerrainBeyondCameraBounds(bool campaign)
			=> VerifyCampaignAircraftBoundary(campaign);

		void VerifyCampaignAircraftBoundary(bool campaign)
		{
			world.Map.SetBounds(new PPos(4, 1), new PPos(18, 10));
			var bounds = world.Map.Bounds;
			var actor = Create(campaign ? "campaignphysicalaircraft" : "campaignboundaryaircraft", new MPos(10, 5).ToCPos(world.Map));
			var aircraft = actor.Trait<Aircraft>();
			aircraft.SetPosition(actor, actor.CenterPosition + new WVec(0, 0, aircraft.Info.CruiseAltitude.Length));
			var target = world.Map.CenterOfCell(new MPos(2, 5).ToCPos(world.Map));
			actor.QueueActivity(new Fly(actor, Target.FromPos(target)));
			Tick(200);
			Assert.That((actor.CenterPosition - target).HorizontalLength < 256, Is.EqualTo(campaign),
				"Campaign aircraft must reach authored off-camera targets; default aircraft keep boundary repulsion.");
			Assert.That(world.Map.Bounds, Is.EqualTo(bounds));
			Assert.That(world.Map.Contains(new MPos(2, 5).ToCPos(world.Map)), Is.False);
		}

		[Test]
		public void CampaignAircraftBoundaryOptInPreservesSeparationAndPhysicalEdge()
		{
			world.Map.SetBounds(new PPos(4, 1), new PPos(18, 10));
			var actor = Create("campaignphysicalaircraft", new CPos(2, 5));
			var aircraft = actor.Trait<Aircraft>();
			aircraft.SetPosition(actor, actor.CenterPosition + new WVec(0, 0, aircraft.Info.CruiseAltitude.Length));
			Assert.That(aircraft.GetRepulsionForce(), Is.EqualTo(WVec.Zero));
			var other = Create("campaignphysicalaircraft", new CPos(3, 5));
			other.Trait<Aircraft>().SetPosition(other, actor.CenterPosition + new WVec(100, 0, 0));
			// ActorMap applies spatial index additions on its tick.
			Tick(1);
			Assert.That(aircraft.GetRepulsionForce(), Is.Not.EqualTo(WVec.Zero), "Aircraft separation must remain active.");
			other.Dispose();
			Tick(1);
			aircraft.SetPosition(actor, world.Map.CenterOfCell(new CPos(-2, 5)) + new WVec(0, 0, aircraft.Info.CruiseAltitude.Length));
			Assert.That(aircraft.GetRepulsionForce(), Is.Not.EqualTo(WVec.Zero), "Leaving allocated terrain still nudges aircraft back.");
		}

		[Test]
		public void CampaignAircraftHoverCompletesThePreviousScriptMovement()
		{
			var actor = Create("campaignaircraft", new CPos(5, 5));
			actor.QueueActivity(new FlyIdle(actor));
			var runtime = CampaignRuntime("1,8,0,0", "0");
			var script = new Ra2MissionScript("test", new[] { new Ra2MissionScriptStep(5, 1) }, "");
			var state = Activator.CreateInstance(typeof(RetailCampaignRuntime).GetNestedType("TeamScriptState", BindingFlags.NonPublic),
				"test", new List<Actor> { actor }, script, null);
			state.GetType().GetField("WaitForIdle").SetValue(state, true);
			typeof(RetailCampaignRuntime).GetMethod("TickTeamScript", CampaignPrivate).Invoke(runtime, new[] { state });
			Assert.That(state.GetType().GetField("Step").GetValue(state), Is.EqualTo(1));
		}

		[TestCase(false)]
		[TestCase(true)]
		public void CampaignScoutMovesToUnexploredEnemyBaseWithoutHunting(bool alreadyExplored)
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var scout = Create("campaignphysicalscout", new CPos(5, 5), owner);
			var decoy = Create("campaignunit", new CPos(5, 10), enemy);
			var baseBuilding = Create("building", new CPos(14, 5), enemy);
			if (!alreadyExplored)
				owner.Shroud.ResetExploration();
			Tick(2);
			Assert.That(owner.Shroud.IsExplored(baseBuilding.Location), Is.EqualTo(alreadyExplored));

			var runtime = CampaignRuntime("1,8,0,0", "0");
			var script = new Ra2MissionScript("test", new[] { new Ra2MissionScriptStep(48, 0), new Ra2MissionScriptStep(39, 7) }, "");
			var state = Activator.CreateInstance(typeof(RetailCampaignRuntime).GetNestedType("TeamScriptState", BindingFlags.NonPublic),
				"test", new List<Actor> { scout }, script, null);
			var decoyHealth = decoy.Trait<IHealth>().HP;
			var startingLocation = scout.Location;
			var locals = (HashSet<int>)typeof(RetailCampaignRuntime).GetField("locals", CampaignPrivate).GetValue(runtime);
			typeof(RetailCampaignRuntime).GetMethod("TickTeamScript", CampaignPrivate).Invoke(runtime, new[] { state });
			Assert.That(locals.Contains(7), Is.EqualTo(alreadyExplored));
			Tick(160);
			typeof(RetailCampaignRuntime).GetField("ticks", CampaignPrivate).SetValue(runtime, 160);
			typeof(RetailCampaignRuntime).GetMethod("TickTeamScript", CampaignPrivate).Invoke(runtime, new[] { state });

			Assert.That(owner.Shroud.IsExplored(baseBuilding.Location), Is.True);
			Assert.That(decoy.Trait<IHealth>().HP, Is.EqualTo(decoyHealth));
			Assert.That(scout.Location == startingLocation, Is.EqualTo(alreadyExplored));
			Assert.That(locals, Does.Contain(7));
		}

		[Test]
		public void CampaignHuntSupportsArmedUnitsWithoutAttackMoveOrders()
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var hunter = Create("victim", new CPos(8, 5), enemy);
			var target = Create("victim", new CPos(5, 5));
			Assert.That(hunter.Info.HasTraitInfo<AttackMoveInfo>(), Is.False);
			var before = target.Trait<IHealth>().HP;
			var runtime = CampaignRuntime("1,8,0,0", "0");
			typeof(RetailCampaignRuntime).GetMethod("OrderActorsToHunt", CampaignPrivate).Invoke(runtime, new object[] { new[] { hunter }, false });
			Tick(30);
			Assert.That(target.Trait<IHealth>().HP, Is.LessThan(before), "Scripted hunts must attack with dog/drone-style units that do not expose AttackMove.");
		}

		[Test]
		public void CampaignHuntDoesNotChooseUntargetableObjectsInsteadOfEnemies()
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var hunter = Create("campaignunit", new CPos(8, 5), enemy);
			Create("campaignuntargetable", new CPos(9, 5));
			Create("victim", new CPos(8, 15));
			var runtime = CampaignRuntime("1,8,0,0", "0");
			typeof(RetailCampaignRuntime).GetMethod("OrderActorsToHunt", CampaignPrivate).Invoke(runtime, new object[] { new[] { hunter }, false });
			Tick(100);
			Assert.That(hunter.Location.Y, Is.GreaterThan(5), "The hunter must advance toward the valid enemy, rather than stop at the untargetable object on its starting row.");
		}

		[Test]
		public void TeamGrinderScriptUsesNormalRecyclingOrder()
		{
			Create("campaigngrinder", new CPos(7, 6), world.Players.First(p => p.InternalName == "Enemy"));
			Create("campaigngrinder", new CPos(12, 6));
			var unit = Create("campaignrecyclable", new CPos(6, 6));
			var funds = owner.PlayerActor.Trait<PlayerResources>();
			var before = funds.GetCashAndResources();
			var runtime = CampaignRuntime("1,8,0,0", "0");
			using var ini = new MemoryStream(Encoding.UTF8.GetBytes("[ScriptTypes]\n0=GRIND\n[GRIND]\n0=60,0\n1=39,1\n"));
			var script = LegacyMapScenarioCompatibility.Validate(new IniFile(ini)).ScriptTypes["GRIND"];
			var state = Activator.CreateInstance(typeof(RetailCampaignRuntime).GetNestedType("TeamScriptState", BindingFlags.NonPublic),
				"test", new List<Actor> { unit }, script, null);
			typeof(RetailCampaignRuntime).GetMethod("TickTeamScript", CampaignPrivate).Invoke(runtime, new[] { state });
			Assert.That(unit.Disposed, Is.False);
			Tick(180);
			Assert.That(unit.Disposed, Is.True);
			Assert.That(funds.GetCashAndResources(), Is.EqualTo(before + 275));
			Assert.That((HashSet<int>)typeof(RetailCampaignRuntime).GetField("locals", CampaignPrivate).GetValue(runtime), Does.Contain(1));
		}

		[Test]
		public void CampaignTeamShroudScriptsRevealAndResetTheTeamHouse()
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var scout = Create("campaignphysicalscout", new CPos(3, 5), enemy);
			var distant = new CPos(15, 5);
			enemy.Shroud.ResetExploration();
			Tick(3);
			Assert.That(world.Map.Contains(distant), Is.True);
			Assert.That(enemy.Shroud.IsExplored(distant), Is.False);
			owner.Shroud.ExploreAll();
			var runtime = CampaignRuntime("1,8,0,0", "0");
			foreach (var opcode in new[] { 36, 35 })
			{
				using var ini = new MemoryStream(Encoding.UTF8.GetBytes($"[ScriptTypes]\n0=SIGHT\n[SIGHT]\n0={opcode},0\n"));
				var script = LegacyMapScenarioCompatibility.Validate(new IniFile(ini)).ScriptTypes["SIGHT"];
				var state = Activator.CreateInstance(typeof(RetailCampaignRuntime).GetNestedType("TeamScriptState", BindingFlags.NonPublic),
					"test", new List<Actor> { scout }, script, null);
				typeof(RetailCampaignRuntime).GetMethod("TickTeamScript", CampaignPrivate).Invoke(runtime, new[] { state });
				Tick(2);
				Assert.That(enemy.Shroud.IsExplored(distant), Is.EqualTo(opcode == 36));
				Assert.That(enemy.Shroud.IsExplored(scout.Location), Is.True);
				Assert.That(owner.Shroud.IsExplored(distant), Is.True);
			}
		}

		[Test]
		public void CampaignFireSaleSellsOnlyTheTeamHouseAndOrdersItsArmyToAttack()
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var hunter = Create("campaignunit", new CPos(8, 5), enemy);
			var reserve = Create("campaignunit", new CPos(10, 5), enemy);
			var baseBuilding = Create("campaignsellable", new CPos(4, 4), enemy);
			var otherBuilding = Create("campaignsellable", new CPos(4, 14));
			Create("victim", new CPos(9, 15));
			var runtime = CampaignRuntime("1,8,0,0", "0");
			using var ini = new MemoryStream(Encoding.UTF8.GetBytes("[ScriptTypes]\n0=FIRE\n[FIRE]\n0=30,0\n"));
			var script = LegacyMapScenarioCompatibility.Validate(new IniFile(ini)).ScriptTypes["FIRE"];
			var state = Activator.CreateInstance(typeof(RetailCampaignRuntime).GetNestedType("TeamScriptState", BindingFlags.NonPublic),
				"test", new List<Actor> { hunter }, script, null);
			typeof(RetailCampaignRuntime).GetMethod("TickTeamScript", CampaignPrivate).Invoke(runtime, new[] { state });
			Tick(120);
			Assert.That(baseBuilding.Disposed, Is.True);
			Assert.That(otherBuilding.Disposed, Is.False);
			Assert.That(hunter.Location.Y, Is.GreaterThan(5));
			Assert.That(reserve.Location.Y, Is.GreaterThan(5));
		}

		[Test]
		public void CampaignAttackScriptActuallyEngagesSelectedDistantTarget()
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var hunter = Create("campaignunit", new CPos(8, 5), enemy);
			var target = Create("victim", new CPos(8, 15));
			var before = target.Trait<IHealth>().HP;
			var runtime = CampaignRuntime("1,8,0,0", "0");
			var state = Activator.CreateInstance(typeof(RetailCampaignRuntime).GetNestedType("TeamScriptState", BindingFlags.NonPublic),
				"test", new List<Actor> { hunter }, new Ra2MissionScript("test", new[] { new Ra2MissionScriptStep(0, 1) }, ""), null);
			typeof(RetailCampaignRuntime).GetMethod("TickTeamScript", CampaignPrivate).Invoke(runtime, new[] { state });
			Tick(300);
			Assert.That(target.IsDead || target.Trait<IHealth>().HP < before, Is.True,
				"An authored Attack must engage its selected actor, not finish a cell AttackMove outside weapon range.");
		}

		[Test, Property("CampaignFog", "true")]
		public void CampaignAttackScriptApproachesInitiallyHiddenSelectedTarget()
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var hunter = Create("campaignphysicalscout", new CPos(3, 5), enemy);
			var target = Create("hiddenvictim", new CPos(15, 5));
			Assert.That(world.Map.Contains(hunter.Location) && world.Map.Contains(target.Location), Is.True);
			Tick(2);
			Assert.That(target.CanBeViewedByPlayer(enemy), Is.False, "Regression requires a genuinely hidden target.");
			var before = target.Trait<IHealth>().HP;
			var runtime = CampaignRuntime("1,8,0,0", "0");
			var state = Activator.CreateInstance(typeof(RetailCampaignRuntime).GetNestedType("TeamScriptState", BindingFlags.NonPublic),
				"test", new List<Actor> { hunter }, new Ra2MissionScript("test", new[] { new Ra2MissionScriptStep(0, 1) }, ""), null);
			typeof(RetailCampaignRuntime).GetMethod("TickTeamScript", CampaignPrivate).Invoke(runtime, new[] { state });
			Tick(300);
			Assert.That(target.IsDead || target.Trait<IHealth>().HP < before, Is.True,
				$"Authored attack must travel to its quarry and engage after revealing it: location={hunter.Location}, activity={hunter.CurrentActivity?.GetType().Name}, visible={target.CanBeViewedByPlayer(enemy)}, dead={target.IsDead}.");
		}

		[TestCase(4)]
		[TestCase(5)]
		public void CampaignAttackQuarryUsesRetailInfantryAndVehicleRegistries(int quarry)
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var hunter = Create("campaignunit", new CPos(8, 5), enemy);
			var excluded = Create(quarry == 4 ? "vehicle" : "victim", new CPos(9, 5));
			var selected = Create(quarry == 4 ? "victim" : "vehicle", new CPos(8, 15));
			var excludedHp = excluded.Trait<IHealth>().HP;
			var selectedHp = selected.Trait<IHealth>().HP;
			var runtime = CampaignRuntime("1,8,0,0", "0");
			typeof(RetailCampaignRuntime).GetField("retailRulesIni", CampaignPrivate).SetValue(runtime,
				new IniFile(new MemoryStream(Encoding.UTF8.GetBytes("[InfantryTypes]\n0=victim\n[VehicleTypes]\n0=vehicle\n"))));
			var state = Activator.CreateInstance(typeof(RetailCampaignRuntime).GetNestedType("TeamScriptState", BindingFlags.NonPublic),
				"test", new List<Actor> { hunter }, new Ra2MissionScript("test", new[] { new Ra2MissionScriptStep(0, quarry) }, ""), null);
			typeof(RetailCampaignRuntime).GetMethod("TickTeamScript", CampaignPrivate).Invoke(runtime, new[] { state });
			Tick(100);
			Assert.That(selected.Trait<IHealth>().HP, Is.LessThan(selectedHp));
			Assert.That(excluded.Trait<IHealth>().HP, Is.EqualTo(excludedHp), "Authored target category must win over distance to another category.");
		}

		[Test]
		public void CampaignAttackBuildingQuarryDoesNotStopAtNearerUnit()
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var hunter = Create("campaignunit", new CPos(8, 5), enemy);
			var excluded = Create("victim", new CPos(9, 5));
			var selected = Create("building", new CPos(8, 15));
			var excludedHp = excluded.Trait<IHealth>().HP;
			var selectedHp = selected.Trait<IHealth>().HP;
			var runtime = CampaignRuntime("1,8,0,0", "0");
			var state = Activator.CreateInstance(typeof(RetailCampaignRuntime).GetNestedType("TeamScriptState", BindingFlags.NonPublic),
				"test", new List<Actor> { hunter }, new Ra2MissionScript("test", new[] { new Ra2MissionScriptStep(0, 2) }, ""), null);
			typeof(RetailCampaignRuntime).GetMethod("TickTeamScript", CampaignPrivate).Invoke(runtime, new[] { state });
			Tick(100);
			Assert.That(selected.Trait<IHealth>().HP, Is.LessThan(selectedHp));
			Assert.That(excluded.Trait<IHealth>().HP, Is.EqualTo(excludedHp), "Building quarry must not be replaced by the nearer infantry/vehicle target.");
		}

		[TestCase(3)]
		[TestCase(13)]
		[TestCase(74)]
		public void CampaignProductionActivationDoesNotOrderEveryDefenderToHunt(int opcode)
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var defender = Create("campaignunit", new CPos(8, 5), enemy);
			Create("campaignunit", new CPos(3, 5));
			var runtime = CampaignRuntime("1,8,0,0", $"1,{opcode},0,1,0,0,0,0,A");
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(defender.IsIdle, Is.True, "Production/AI activation must preserve the defender's assigned mission; hunt is action 6.");
		}

		[TestCase("easy", "1,0,0", true)]
		[TestCase("easy", "0,1,1", false)]
		[TestCase("normal", "1,0,1", false)]
		[TestCase("normal", "0,1,0", true)]
		[TestCase("hard", "1,1,0", false)]
		[TestCase("hard", "0,0,1", true)]
		public void CampaignDifficultyDoesNotRunOtherDifficultyBranches(string difficulty, string flags, bool expected)
		{
			world.LobbyInfo.GlobalSettings.LobbyOptions["difficulty"] = new OpenRA.Network.Session.LobbyOptionState { Value = difficulty };
			var runtime = CampaignRuntime("1,8,0,0", "1,56,0,7,0,0,0,0,A", difficultyFlags: flags);
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(((HashSet<int>)typeof(RetailCampaignRuntime).GetField("locals", CampaignPrivate).GetValue(runtime)).Contains(7), Is.EqualTo(expected));
		}

		[Test]
		public void CampaignEnteredByAttachedBuildingRecognizesCapture()
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var building = Create("building", new CPos(8, 5), enemy);
			var runtime = CampaignRuntime("1,1,0,0", "1,56,0,7,0,0,0,0,A");
			AttachCampaignActor(runtime, building);
			CampaignCall(runtime, "EvaluateTriggers");
			var flags = (HashSet<int>)typeof(RetailCampaignRuntime).GetField("locals", CampaignPrivate).GetValue(runtime);
			Assert.That(flags.Contains(7), Is.False);
			building.ChangeOwner(owner);
			Tick(1);
			((OpenRA.Traits.INotifyOwnerChanged)runtime).OnOwnerChanged(building, enemy, owner);
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(flags.Contains(7), Is.True);
		}

		[TestCase(true)]
		[TestCase(false)]
		public void CampaignAttackedByHouseRecognizesOnlyTheSpecifiedMindController(bool matching)
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var target = Create("campaigncontrolled", new CPos(8, 5), matching ? enemy : owner);
			var master = Create("campaigncontroller", new CPos(4, 5), matching ? owner : enemy);
			var runtime = CampaignRuntime("1,44,0,0", "1,56,0,7,0,0,0,0,A");
			AttachCampaignActor(runtime, target);
			target.Trait<MindControllable>().LinkMaster(target, master);
			Tick(1);
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(((HashSet<int>)typeof(RetailCampaignRuntime).GetField("locals", CampaignPrivate).GetValue(runtime)).Contains(7), Is.EqualTo(matching));
		}

		[Test]
		public void CampaignRandomDelaySamplesOncePerRepeatAndUsesTheRetailRange()
		{
			var runtime = CampaignRuntime("1,51,0,10", "1,56,0,7,0,0,0,0,A");
			var states = (IDictionary)typeof(RetailCampaignRuntime).GetField("triggers", CampaignPrivate).GetValue(runtime);
			var state = states["T"];
			state.GetType().GetField("Repeat").SetValue(state, true);
			var flags = (HashSet<int>)typeof(RetailCampaignRuntime).GetField("locals", CampaignPrivate).GetValue(runtime);
			var ticks = typeof(RetailCampaignRuntime).GetField("ticks", CampaignPrivate);
			var initialDraws = world.SharedRandom.TotalCount;
			var cycleStart = 0;
			for (var cycle = 1; cycle <= 2; cycle++)
			{
				for (var elapsed = 0; elapsed <= 375; elapsed++)
				{
					ticks.SetValue(runtime, cycleStart + elapsed);
					CampaignCall(runtime, "EvaluateTriggers");
					Assert.That(world.SharedRandom.TotalCount, Is.EqualTo(initialDraws + cycle));
					if (!flags.Remove(7))
					{
						Assert.That(elapsed, Is.LessThan(375));
						continue;
					}

					Assert.That(elapsed, Is.InRange(125, 375));
					cycleStart += elapsed;
					break;
				}
			}
		}

		[TestCase(13, false)]
		[TestCase(47, true)]
		public void CampaignScenarioTimeDoesNotRestartWhenTriggerIsEnabled(int opcode, bool expected)
		{
			var runtime = CampaignRuntime($"1,{opcode},0,10", "1,56,0,7,0,0,0,0,A");
			typeof(RetailCampaignRuntime).GetField("ticks", CampaignPrivate).SetValue(runtime, 300);
			var state = ((IDictionary)typeof(RetailCampaignRuntime).GetField("triggers", CampaignPrivate).GetValue(runtime))["T"];
			state.GetType().GetField("EnabledAt").SetValue(state, 275);
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(((HashSet<int>)typeof(RetailCampaignRuntime).GetField("locals", CampaignPrivate).GetValue(runtime)).Contains(7), Is.EqualTo(expected));
		}

		[TestCase(true)]
		[TestCase(false)]
		public void CampaignCombatEventUsesTheActualAttackingHouse(bool matching)
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var target = Create("campaignunit", new CPos(8, 5), enemy);
			var attacker = Create("campaignunit", new CPos(4, 5), matching ? owner : enemy);
			var runtime = CampaignRuntime("1,44,0,0", "1,56,0,7,0,0,0,0,A");
			AttachCampaignActor(runtime, target);
			var traits = typeof(World).GetField("TraitDict", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(world);
			traits.GetType().GetMethod("AddTrait").Invoke(traits, new object[] { world.WorldActor, runtime });
			target.InflictDamage(attacker, new OpenRA.Traits.Damage(1));
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(((HashSet<int>)typeof(RetailCampaignRuntime).GetField("locals", CampaignPrivate).GetValue(runtime)).Contains(7), Is.EqualTo(matching));
		}

		[Test]
		public void CampaignHealingDoesNotCountAsAnEnemyAttack()
		{
			var target = Create("campaignunit", new CPos(8, 5));
			target.InflictDamage(target, new Damage(5));
			var healer = Create("campaignunit", new CPos(6, 5), world.Players.First(p => p.InternalName == "Enemy"));
			var runtime = CampaignRuntime("1,44,0,1", "1,56,0,7,0,0,0,0,A");
			AttachCampaignActor(runtime, target);
			var traits = typeof(World).GetField("TraitDict", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(world);
			traits.GetType().GetMethod("AddTrait").Invoke(traits, new object[] { world.WorldActor, runtime });
			target.InflictDamage(healer, new Damage(-1));
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(((HashSet<int>)typeof(RetailCampaignRuntime).GetField("locals", CampaignPrivate).GetValue(runtime)).Contains(7), Is.False);
		}

		[Test]
		public void CampaignFirstDamageEventIncludesFatalHitsBetweenTriggerChecks()
		{
			var target = Create("campaignunit", new CPos(8, 5));
			var runtime = CampaignRuntime("1,41,0,0", "1,56,0,7,0,0,0,0,A");
			AttachCampaignActor(runtime, target);
			var traits = typeof(World).GetField("TraitDict", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(world);
			traits.GetType().GetMethod("AddTrait").Invoke(traits, new object[] { world.WorldActor, runtime });
			target.InflictDamage(target, new OpenRA.Traits.Damage(100000));
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(((HashSet<int>)typeof(RetailCampaignRuntime).GetField("locals", CampaignPrivate).GetValue(runtime)).Contains(7), Is.True);
		}

		[Test]
		public void CampaignMindControlEventSurvivesLossOfTheUnitBeforeNextTriggerCheck()
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var target = Create("campaigncontrolled", new CPos(8, 5), enemy);
			var controller = Create("campaigncontroller", new CPos(4, 5));
			var runtime = CampaignRuntime("1,44,0,0", "1,56,0,7,0,0,0,0,A");
			AttachCampaignActor(runtime, target);
			target.Trait<MindControllable>().LinkMaster(target, controller);
			Tick(1);
			((OpenRA.Traits.INotifyOwnerChanged)runtime).OnOwnerChanged(target, enemy, owner);
			target.Kill(target);
			Tick(1);
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(((HashSet<int>)typeof(RetailCampaignRuntime).GetField("locals", CampaignPrivate).GetValue(runtime)).Contains(7), Is.True);
		}

		[Test]
		public void CampaignOpeningPausesSkirmishBotOrdersUntilPlayerHasControl()
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var bot = enemy.PlayerActor.Trait<ModularBot>();
			bot.Activate(enemy);
			var runtime = CampaignRuntime("1,8,0,0", "0");
			CampaignCall(runtime, "LockPlayerInput");
			Assert.That(bot.IsEnabled, Is.False);
			CampaignCall(runtime, "UnlockPlayerInput");
			Assert.That(bot.IsEnabled, Is.True);
		}

		[TestCase(49, true, true, true)]
		[TestCase(49, true, false, false)]
		[TestCase(49, false, true, false)]
		[TestCase(50, true, false, true)]
		[TestCase(50, false, false, false)]
		public void CampaignCratePickupEventsRequireCollection(int opcode, bool pickup, bool taggedCollector, bool fires)
		{
			Assert.That(Ra2MissionEventSemantics.SupportedOpcodes, Does.Contain(opcode));
			var collector = Create("campaignunit", new CPos(5, 5));
			var other = Create("campaignunit", new CPos(6, 6));
			var crate = Create("campaignpickupcrate", new CPos(7, 7));
			var runtime = CampaignRuntime($"1,{opcode},0,0", "1,56,0,7,0,0,0,0,A", mapScenario: true);
			world.WorldActor.AddTrait(runtime);
			if (opcode == 49)
				AttachCampaignActor(runtime, taggedCollector ? collector : other);

			if (pickup)
				((INotifyCrushed)crate.Trait<Crate>()).OnCrush(crate, collector, new OpenRA.Primitives.BitSet<CrushClass>("crate"));
			else
				crate.Dispose();
			CampaignCall(runtime, "EvaluateTriggers");

			var flags = (HashSet<int>)typeof(RetailCampaignRuntime).GetField("locals", CampaignPrivate).GetValue(runtime);
			Assert.That(flags.Contains(7), Is.EqualTo(fires));
		}

		[TestCase(53, 1, true, true)]
		[TestCase(53, 0, true, false)]
		[TestCase(54, 0, true, true)]
		[TestCase(54, 1, true, false)]
		[TestCase(53, 1, false, false)]
		[TestCase(54, 0, false, false)]
		public void CampaignDisguisedInfiltrationUsesDisguiseAtEntry(int opcode, int parameter, bool disguised, bool fires)
		{
			Assert.That(Ra2MissionEventSemantics.SupportedOpcodes, Does.Contain(opcode));
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var victim = Create("building", new CPos(8, 5), enemy);
			var spy = Create("campaignspy", new CPos(5, 5), owner);
			var disguise = Create("campaigndisguisetarget", new CPos(6, 7), enemy);
			var runtime = CampaignRuntime($"1,{opcode},0,{parameter}", "1,56,0,7,0,0,0,0,A", mapScenario: true);
			world.WorldActor.AddTrait(runtime);
			typeof(RetailCampaignRuntime).GetField("retailRulesIni", CampaignPrivate).SetValue(runtime,
				new IniFile(new MemoryStream(Encoding.UTF8.GetBytes("[InfantryTypes]\n0=campaigndisguisetarget\n1=campaignspy\n"))));
			AttachCampaignActor(runtime, victim);

			var resolver = spy.TraitsImplementing<IResolveOrder>().Single(t => t.GetType().Name == "Disguise");
			if (disguised)
				resolver.ResolveOrder(spy, new Order("Disguise", spy, Target.FromActor(disguise), false));

			spy.Trait<OpenRA.Mods.Cnc.Traits.Infiltrates>().ResolveOrder(spy,
				new Order("Infiltrate", spy, Target.FromActor(victim), false));
			Tick(150);
			Assert.That(spy.Disposed, Is.True, "The spy must actually enter the building.");

			var flags = (HashSet<int>)typeof(RetailCampaignRuntime).GetField("locals", CampaignPrivate).GetValue(runtime);
			Assert.That(flags.Contains(7), Is.EqualTo(fires));
		}

		[TestCase(38, false)]
		[TestCase(39, false)]
		[TestCase(40, false)]
		[TestCase(41, true)]
		[TestCase(42, true)]
		[TestCase(43, true)]
		public void CampaignDamageEventDistinguishesScriptedDamage(int opcode, bool fires)
		{
			Assert.That(Ra2MissionEventSemantics.SupportedOpcodes, Does.Contain(opcode));
			var victim = Create("building", new CPos(8, 5));
			var runtime = CampaignRuntime($"1,{opcode},0,0", "1,56,0,7,0,0,0,0,A", mapScenario: true);
			world.WorldActor.AddTrait(runtime);
			AttachCampaignActor(runtime, victim);
			CampaignCall(runtime, "EvaluateTriggers");

			victim.InflictDamage(world.WorldActor, new Damage(800));
			CampaignCall(runtime, "EvaluateTriggers");

			var flags = (HashSet<int>)typeof(RetailCampaignRuntime).GetField("locals", CampaignPrivate).GetValue(runtime);
			Assert.That(flags.Contains(7), Is.EqualTo(fires));
		}

		[TestCase(38, 1, true)]
		[TestCase(39, 501, true)]
		[TestCase(39, 502, false)]
		[TestCase(40, 251, true)]
		[TestCase(40, 252, false)]
		public void CampaignCombatDamageEventUsesWeaponImpactHealth(int opcode, int startingHealth, bool fires)
		{
			var victim = Create("building", new CPos(8, 5));
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var attacker = Create("campaignunit", new CPos(5, 5), enemy);
			var runtime = CampaignRuntime($"1,{opcode},0,0", "1,56,0,7,0,0,0,0,A", mapScenario: true);
			world.WorldActor.AddTrait(runtime);
			AttachCampaignActor(runtime, victim);
			victim.InflictDamage(world.WorldActor, new Damage(1000 - startingHealth));
			CampaignCall(runtime, "EvaluateTriggers");

			world.Map.Rules.Weapons["testgun"].Impact(Target.FromActor(victim), attacker);
			Assert.That(victim.Trait<IHealth>().HP, Is.EqualTo(startingHealth - 1));
			CampaignCall(runtime, "EvaluateTriggers");

			var flags = (HashSet<int>)typeof(RetailCampaignRuntime).GetField("locals", CampaignPrivate).GetValue(runtime);
			Assert.That(flags.Contains(7), Is.EqualTo(fires));
		}

		[Test]
		public void CampaignDestroyedEventDoesNotTreatCapturedBuildingAsDead()
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var building = Create("building", new CPos(8, 5), enemy);
			var runtime = CampaignRuntime("1,48,0,0", "1,56,0,7,0,0,0,0,A");
			AttachCampaignActor(runtime, building);
			building.ChangeOwner(owner);
			Tick(1);
			((OpenRA.Traits.INotifyOwnerChanged)runtime).OnOwnerChanged(building, enemy, owner);
			CampaignCall(runtime, "EvaluateTriggers");
			var flags = (HashSet<int>)typeof(RetailCampaignRuntime).GetField("locals", CampaignPrivate).GetValue(runtime);
			Assert.That(flags.Contains(7), Is.False);
			building.Kill(building);
			Tick(1);
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(flags.Contains(7), Is.True);
		}

		[TestCase(true)]
		[TestCase(false)]
		public void CampaignLinkedTriggersShareAttachmentsButKeepIndependentEnabledState(bool checkAttachment)
		{
			var actor = Create("building", new CPos(8, 5));
			var runtime = CampaignRuntime("1,8,0,0", "1,56,0,7,0,0,0,0,A");
			var ini = "[Houses]\n0=Owner\n1=Enemy\n[Triggers]\nT=Owner,L,First,0,1,1,1,0\nL=Owner,<none>,Second,1,1,1,1,0\n[Tags]\nTag=0,Building,T\n[Structures]\n0=Owner,building,256,5,5,0,Tag\n[Events]\nT=1,8,0,0\nL=1,8,0,0\n[Actions]\nT=1,56,0,7,0,0,0,0,A\nL=1,56,0,8,0,0,0,0,A\n";
			var bytes = Encoding.UTF8.GetBytes(ini);
			var source = Ra2MissionSource.Parse(new MemoryStream(bytes));
			typeof(RetailCampaignRuntime).GetField("source", CampaignPrivate).SetValue(runtime, source);
			typeof(RetailCampaignRuntime).GetField("missionIni", CampaignPrivate).SetValue(runtime, new IniFile(new MemoryStream(bytes)));
			var states = (IDictionary)typeof(RetailCampaignRuntime).GetField("triggers", CampaignPrivate).GetValue(runtime);
			states.Clear();
			foreach (var trigger in source.Triggers.Values)
				states.Add(trigger.Key, Activator.CreateInstance(typeof(RetailCampaignRuntime).GetNestedType("TriggerState", BindingFlags.NonPublic), trigger));
			typeof(RetailCampaignRuntime).GetMethod("AttachObjectTags", CampaignPrivate).Invoke(runtime,
				new object[] { new Dictionary<string, Actor> { { "Structures@0", actor } }, "Structures", 6 });
			if (checkAttachment)
				Assert.That((List<Actor>)states["L"].GetType().GetField("Actors").GetValue(states["L"]), Does.Contain(actor));
			else
			{
				CampaignCall(runtime, "EvaluateTriggers");
				Assert.That(((HashSet<int>)typeof(RetailCampaignRuntime).GetField("locals", CampaignPrivate).GetValue(runtime)).Contains(8), Is.False);
			}
		}

		[Test]
		public void CampaignDestroyedEventWaitsForAllSemiPersistentAttachments()
		{
			var first = Create("campaignunit", new CPos(5, 5));
			var second = Create("campaignunit", new CPos(8, 5));
			var runtime = CampaignRuntime("1,7,0,0", "1,56,0,7,0,0,0,0,A");
			AttachCampaignActor(runtime, first);
			AttachCampaignActor(runtime, second);
			var state = ((IDictionary)typeof(RetailCampaignRuntime).GetField("triggers", CampaignPrivate).GetValue(runtime))["T"];
			state.GetType().GetField("AllAttachments").SetValue(state, true);
			first.Kill(first);
			Tick(1);
			CampaignCall(runtime, "EvaluateTriggers");
			var flags = (HashSet<int>)typeof(RetailCampaignRuntime).GetField("locals", CampaignPrivate).GetValue(runtime);
			Assert.That(flags.Contains(7), Is.False);
			second.Kill(second);
			Tick(1);
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(flags.Contains(7), Is.True);
		}

		[Test]
		public void CampaignEmbarkedUnitIsNotDestroyed()
		{
			var unit = Create("campaignunit", new CPos(5, 5));
			var runtime = CampaignRuntime("1,48,0,0", "1,56,0,7,0,0,0,0,A");
			AttachCampaignActor(runtime, unit);
			world.Remove(unit);
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(((HashSet<int>)typeof(RetailCampaignRuntime).GetField("locals", CampaignPrivate).GetValue(runtime)).Contains(7), Is.False);
		}

		[TestCase(false)]
		[TestCase(true)]
		public void CampaignProductionBuildsTheScriptedBaseNodeBeforeOwnershipHandover(bool blocked)
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			enemy.PlayerActor.Trait<PlayerResources>().Cash = 100;
			var survivor = blocked ? Create("campaignunit", new CPos(4, 5), enemy) : null;
			world.Map.Ramp[new CPos(5, 3)] = 1;
			world.Map.Tiles[new CPos(6, 1)] = new TerrainTile(1, 0);
			var runtime = CampaignRuntime("1,8,0,0", "1,3,0,1,0,0,0,0,A");
			var ini = "[Houses]\n0=Owner\n1=Enemy\n[Map]\nSize=0,0,20,12\n[Enemy]\nNodeCount=5\n000=obsolete-building,1,1\n001=building,0,0\n002=building,8,16\n003=building,8,14\n004=building,8,18\n[building]\nCost=50\n[General]\nBuildSpeed=.7\n";
			typeof(RetailCampaignRuntime).GetField("missionIni", CampaignPrivate).SetValue(runtime, new IniFile(new MemoryStream(Encoding.UTF8.GetBytes(ini))));
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(world.Actors.Count(a => a.Info.Name == "building"), Is.Zero);
			if (blocked)
			{
				Assert.That(survivor.IsIdle, Is.False, "Friendly survivors must move clear of a scripted construction site.");
				Tick(30);
				CampaignCall(runtime, "EvaluateTriggers");
			}
			typeof(RetailCampaignRuntime).GetField("ticks", CampaignPrivate).SetValue(runtime, 60);
			CampaignCall(runtime, "EvaluateTriggers");
			var building = world.Actors.SingleOrDefault(a => a.Info.Name == "building");
			Assert.That(building, Is.Not.Null);
			Assert.That(building.Owner, Is.EqualTo(enemy));
			Assert.That(building.Location, Is.EqualTo(new CPos(4, 5)));
			Assert.That(enemy.PlayerActor.Trait<PlayerResources>().Cash, Is.EqualTo(50));
		}

		[TestCase(1, false)]
		[TestCase(4, false)]
		[TestCase(5, true)]
		public void CampaignAccessAuditWaitsForFirstTriggerEvaluation(int tick, bool expected)
		{
			Create("campaignunit", new CPos(5, 5));
			var runtime = CampaignRuntime("1,8,0,0", "0");
			typeof(RetailCampaignRuntime).GetField("ticks", CampaignPrivate).SetValue(runtime, tick);
			CampaignCall(runtime, "ValidateCampaignAccess");
			Assert.That(typeof(RetailCampaignRuntime).GetField("accessAuditPassed", CampaignPrivate).GetValue(runtime), Is.EqualTo(expected));
		}

		[Test]
		public void CampaignLocalObjectiveTransfersAttachedBaseOnlyWhenConditionIsMet()
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var building = Create("building", new CPos(5, 5), enemy);
			var unrelated = Create("victim", new CPos(8, 5), enemy);
			var runtime = CampaignRuntime("1,36,0,2", "1,14,0,0,0,0,0,0,A");
			AttachCampaignActor(runtime, building);
			CampaignCall(runtime, "EvaluateTriggers");
			Tick(1);
			Assert.That(building.Owner, Is.EqualTo(enemy));
			((HashSet<int>)typeof(RetailCampaignRuntime).GetField("locals", CampaignPrivate).GetValue(runtime)).Add(2);
			CampaignCall(runtime, "EvaluateTriggers");
			Tick(1);
			Assert.That(building.Owner, Is.EqualTo(owner));
			Assert.That(unrelated.Owner, Is.EqualTo(enemy));
		}

		[Test]
		public void CampaignConversionTransfersHouseUnitsAndBuildings()
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var units = new[] { Create("building", new CPos(5, 5), enemy), Create("victim", new CPos(8, 5), enemy) };
			var runtime = CampaignRuntime("1,8,0,0", "1,36,0,0,0,0,0,0,A");
			CampaignCall(runtime, "EvaluateTriggers");
			Tick(1);
			Assert.That(units.All(a => a.Owner == owner), Is.True);
		}

		[Test]
		public void CampaignCapturedBuildingUnlocksAttachedUnitsThroughNormalEvaluation()
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var building = Create("building", new CPos(5, 5), enemy);
			var reward = Create("victim", new CPos(8, 5), enemy);
			var runtime = CampaignRuntime("1,32,0,0", "1,14,0,0,0,0,0,0,A", "Owner");
			AttachCampaignActor(runtime, reward);
			CampaignCall(runtime, "EvaluateTriggers");
			Tick(1);
			Assert.That(reward.Owner, Is.EqualTo(enemy));
			building.ChangeOwner(owner);
			Tick(1);
			CampaignCall(runtime, "EvaluateTriggers");
			Tick(1);
			Assert.That(reward.Owner, Is.EqualTo(owner));
		}

		[TestCase(14, false)]
		[TestCase(14, true)]
		[TestCase(36, false)]
		[TestCase(36, true)]
		public void CampaignScriptedTransferQueuesOnlyControllableUnitsAfterOwnershipChanges(int opcode, bool mapScenario)
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var unit = Create("campaignunit", new CPos(8, 5), enemy);
			var building = Create("building", new CPos(5, 5), enemy);
			var runtime = CampaignRuntime("1,8,0,0", $"1,{opcode},0,0,0,0,0,0,A", mapScenario: mapScenario);
			if (opcode == 14)
			{
				AttachCampaignActor(runtime, unit);
				AttachCampaignActor(runtime, building);
			}
			var pending = (Dictionary<Actor, int>)typeof(RetailCampaignRuntime)
				.GetField("pendingCampaignHandoffs", CampaignPrivate).GetValue(runtime);
			CampaignCall(runtime, "EvaluateTriggers");
			Assert.That(unit.Owner, Is.EqualTo(enemy));
			Assert.That(pending, Is.Empty);
			Tick(1);
			Assert.That(unit.Owner, Is.EqualTo(owner));
			Assert.That(building.Owner, Is.EqualTo(owner));
			Assert.That(pending.Keys, Is.EqualTo(mapScenario ? System.Array.Empty<Actor>() : new[] { unit }));
		}

		[Test]
		public void CampaignVisibleBonusUnitsTransferToPlayer()
		{
			var reward = Create("victim", new CPos(8, 5), world.Players.First(p => p.InternalName == "Enemy"));
			var runtime = CampaignRuntime("1,4,0,0", "1,14,0,0,0,0,0,0,A");
			AttachCampaignActor(runtime, reward);
			CampaignCall(runtime, "EvaluateTriggers");
			Tick(1);
			Assert.That(reward.Owner, Is.EqualTo(owner));
		}
	}
}

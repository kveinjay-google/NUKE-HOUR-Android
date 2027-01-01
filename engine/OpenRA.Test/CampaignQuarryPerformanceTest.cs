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
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using OpenRA.Mods.RA2.Missions;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Traits;

namespace OpenRA.Test
{
	public partial class ChronoInfantryTemporalRuntimeTest
	{
		[Test]
		public void CampaignQuarryBuildingTiesFollowActorIdAndRequireLiveHostiles()
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var hunter = Create("campaignunit", new CPos(8, 5), enemy);
			var removed = Create("building", new CPos(8, 6));
			world.Remove(removed);
			var friendly = Create("building", new CPos(8, 4), enemy);
			var first = Create("building", new CPos(12, 5));
			var second = Create("building", new CPos(4, 5));
			var hp = first.Trait<IHealth>().HP;
			Assert.That(first.ActorID, Is.LessThan(second.ActorID));

			var runtime = CampaignRuntime("1,8,0,0", "0");
			typeof(RetailCampaignRuntime).GetMethod("OrderActorsToHuntQuarry", CampaignPrivate)
				.Invoke(runtime, new object[] { new[] { hunter }, 2, false, true });
			Tick(100);

			Assert.That(first.Trait<IHealth>().HP, Is.LessThan(hp));
			Assert.That(second.Trait<IHealth>().HP, Is.EqualTo(hp));
			Assert.That(friendly.Trait<IHealth>().HP, Is.EqualTo(hp));
		}

		[Test]
		public void CampaignQuarryEachMemberPicksItsOwnNearestBuilding()
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var left = Create("campaignunit", new CPos(4, 5), enemy);
			var right = Create("campaignunit", new CPos(14, 5), enemy);
			var first = Create("building", new CPos(4, 8));
			var second = Create("building", new CPos(14, 8));
			var hp = first.Trait<IHealth>().HP;

			var runtime = CampaignRuntime("1,8,0,0", "0");
			typeof(RetailCampaignRuntime).GetMethod("OrderActorsToHuntQuarry", CampaignPrivate)
				.Invoke(runtime, new object[] { new[] { left, right }, 2, false, true });
			Tick(100);

			Assert.That(first.Trait<IHealth>().HP, Is.LessThan(hp));
			Assert.That(second.Trait<IHealth>().HP, Is.LessThan(hp));
		}

		[Test]
		public void CampaignQuarryRemovingFinishedTeamsDoesNotSkipTheirSuccessors()
		{
			var runtime = CampaignRuntime("1,8,0,0", "0");
			var scripts = (IList)typeof(RetailCampaignRuntime).GetField("teamScripts", CampaignPrivate).GetValue(runtime);
			var member = Create("campaignunit", new CPos(8, 5));
			scripts.Add(QuarryTeam(new List<Actor>()));
			scripts.Add(QuarryTeam(new List<Actor>()));
			var waiting = QuarryTeam(new List<Actor> { member });
			scripts.Add(waiting);

			typeof(RetailCampaignRuntime).GetMethod("TickTeamScripts", CampaignPrivate).Invoke(runtime, null);

			Assert.That(scripts.Count, Is.EqualTo(1));
			Assert.That(scripts[0], Is.SameAs(waiting));
			Assert.That(waiting.GetType().GetField("Step").GetValue(waiting), Is.EqualTo(1));
		}

		[Test]
		public void CampaignQuarryWaitingTeamsAvoidPerTickArrayAndStepEnumeratorChurn()
		{
			const int teamCount = 32;
			const int iterations = 100;
			var runtime = CampaignRuntime("1,8,0,0", "0");
			var scripts = (IList)typeof(RetailCampaignRuntime).GetField("teamScripts", CampaignPrivate).GetValue(runtime);
			for (var i = 0; i < teamCount; i++)
				scripts.Add(QuarryTeam(new List<Actor> { Create("campaignunit", new CPos(2 + i % 8, 3 + i / 8)) }));

			var tick = (Action)typeof(RetailCampaignRuntime).GetMethod("TickTeamScripts", CampaignPrivate)
				.CreateDelegate(typeof(Action), runtime);
			for (var i = 0; i < 10; i++)
				tick();

			var before = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < iterations; i++)
				tick();
			var bytes = GC.GetAllocatedBytesForCurrentThread() - before;

			TestContext.Progress.WriteLine($"Waiting teams={teamCount}, ticks={iterations}, allocated={bytes} bytes.");
			Assert.That(scripts.Count, Is.EqualTo(teamCount));
			// Allow the campaign viewport callback's capture, but not another
			// boxed read-only step enumerator per team per tick.
			Assert.That(bytes, Is.LessThan(56L * iterations * teamCount));
		}

		static object QuarryTeam(List<Actor> actors)
		{
			var steps = new List<Ra2MissionScriptStep> { new Ra2MissionScriptStep(5, 1) }.AsReadOnly();
			return Activator.CreateInstance(typeof(RetailCampaignRuntime).GetNestedType("TeamScriptState", BindingFlags.NonPublic),
				"quarry", actors, new Ra2MissionScript("quarry", steps, ""), null);
		}
	}
}

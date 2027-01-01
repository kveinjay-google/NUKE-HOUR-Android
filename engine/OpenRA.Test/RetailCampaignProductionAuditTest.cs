#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is
 * made available under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version.
 */
#endregion

using System.Reflection;
using NUnit.Framework;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Network;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class RetailCampaignProductionAuditTest
	{
		[TestCase(true, false, "mtnk", false, true)]
		[TestCase(false, false, "shad", true, false)]
		[TestCase(false, true, "shad", false, false)]
		[TestCase(false, true, "mtnk", true, false)]
		[TestCase(false, true, "shad", true, true)]
		public void HoveringAircraftCanBeReassignedOnlyByTheNavalProbe(bool idle, bool enabled, string actor, bool holding, bool expected)
		{
			var method = typeof(RetailCampaignRuntime).GetMethod("ExpansionDefenseIdleOrderAllowed", BindingFlags.NonPublic | BindingFlags.Static);
			Assert.That(method, Is.Not.Null);
			Assert.That(method.Invoke(null, new object[] { idle, enabled, actor, holding }), Is.EqualTo(expected));
		}

		[TestCase(false, false, "fv")]
		[TestCase(false, true, "fv")]
		[TestCase(true, false, "mtnk")]
		[TestCase(true, true, "shad")]
		public void ExpansionDefenseNavalProbeOnlyChangesSecondVehicleBatch(bool firstBatchRequested, bool navalProbe, string expected)
		{
			var method = typeof(RetailCampaignRuntime).GetMethod("ExpansionDefenseVehicleItem", BindingFlags.NonPublic | BindingFlags.Static);
			Assert.That(method, Is.Not.Null);
			Assert.That(method.Invoke(null, new object[] { firstBatchRequested, navalProbe }), Is.EqualTo(expected));
		}

		[TestCase(false, 1000, 0, false)]
		[TestCase(true, 999, 0, false)]
		[TestCase(true, 1000, 0, true)]
		[TestCase(true, 1000, 63, true)]
		[TestCase(true, 1000, 64, false)]
		[TestCase(true, -1000, 0, false)]
		public void ExpansionProgressTraceIsOptInPeriodicAndBounded(bool enabled, int tick, int count, bool expected)
		{
			var method = typeof(RetailCampaignRuntime).GetMethod("ExpansionProgressTraceAllowed", BindingFlags.NonPublic | BindingFlags.Static);
			Assert.That(method, Is.Not.Null);
			Assert.That(method.Invoke(null, new object[] { enabled, tick, count }), Is.EqualTo(expected));
		}
		[TestCase(false, true, false, true, false)]
		[TestCase(true, false, false, true, false)]
		[TestCase(true, true, true, true, false)]
		[TestCase(true, true, false, false, false)]
		[TestCase(true, true, false, true, true)]
		public void DefenseReinforcementRequiresOptInPhaseEmptyQueueAndBuildable(bool enabled, bool phase, bool queued, bool buildable, bool expected)
		{
			var method = typeof(RetailCampaignRuntime).GetMethod("ExpansionDefenseProductionAllowed", BindingFlags.NonPublic | BindingFlags.Static);
			Assert.That(method, Is.Not.Null);
			Assert.That(method.Invoke(null, new object[] { enabled, phase, queued, buildable }), Is.EqualTo(expected));
		}
		[TestCase("e1", DeployState.Deployed, true)]
		[TestCase("e1", DeployState.Deploying, false)]
		[TestCase("e1", DeployState.Undeployed, false)]
		[TestCase("ggi", DeployState.Deployed, false)]
		public void DefenseProbeUndeploysOnlyStationaryDeployedGi(string actor, DeployState state, bool expected)
		{
			var method = typeof(RetailCampaignRuntime).GetMethod("ExpansionDefenseNeedsUndeploy", BindingFlags.NonPublic | BindingFlags.Static);
			Assert.That(method, Is.Not.Null);
			Assert.That(method.Invoke(null, new object[] { actor, state }), Is.EqualTo(expected));
		}
		[TestCase(false, true, true, 300, false)]
		[TestCase(true, false, true, 300, false)]
		[TestCase(true, true, false, 300, false)]
		[TestCase(true, true, true, 249, false)]
		[TestCase(true, true, true, 250, true)]
		[TestCase(true, true, true, -1, false)]
		public void ExpansionDefenseStalledRetargetRequiresExplicitFlagInvalidTargetAndTimeout(bool enabled, bool attacking, bool invalid, int elapsed, bool expected)
		{
			var method = typeof(RetailCampaignRuntime).GetMethod("ExpansionDefenseStalledRetargetAllowed", BindingFlags.NonPublic | BindingFlags.Static);
			Assert.That(method, Is.Not.Null);
			Assert.That(method.Invoke(null, new object[] { enabled, attacking, invalid, elapsed }), Is.EqualTo(expected));
		}
		[TestCase(false, false, false, false)]
		[TestCase(true, false, false, true)]
		[TestCase(false, true, false, true)]
		[TestCase(true, true, true, false)]
		[TestCase(true, false, true, false)]
		public void ExpansionDefensePhaseIsOptInBeforeHandoffAndNeverRunsAfterIsland(bool early, bool defense, bool island, bool expected)
		{
			var method = typeof(RetailCampaignRuntime).GetMethod("ExpansionDefensePhaseActive", BindingFlags.NonPublic | BindingFlags.Static);
			Assert.That(method, Is.Not.Null);
			Assert.That(method.Invoke(null, new object[] { early, defense, island }), Is.EqualTo(expected));
		}

		[TestCase(false, false, "capowr07", false)]
		[TestCase(true, false, "capowr07", false)]
		[TestCase(true, true, "capowr07", true)]
		[TestCase(true, true, "capowr07.rubble", false)]
		[TestCase(true, true, "tany", true)]
		[TestCase(false, true, "tany", false)]
		public void CampaignDamageTraceRequiresOptInAndRestrictsPowerPlantTypes(bool trace, bool plants, string actor, bool expected)
		{
			var method = typeof(RetailCampaignDamageEvents).GetMethod("ShouldTraceActor", BindingFlags.NonPublic | BindingFlags.Static);
			Assert.That(method, Is.Not.Null);
			Assert.That(method.Invoke(null, new object[] { trace, plants, actor }), Is.EqualTo(expected));
		}

		[TestCase(0, true)]
		[TestCase(1, true)]
		[TestCase(2, false)]
		[TestCase(-1, false)]
		public void ExpansionDefenseLimitsRepeatedAttemptsPerActorAndTarget(int attempts, bool expected)
		{
			var guard = typeof(RetailCampaignRuntime).GetMethod("ExpansionDefenseAttemptAllowed", BindingFlags.NonPublic | BindingFlags.Static);
			Assert.That(guard, Is.Not.Null);
			Assert.That(guard.Invoke(null, new object[] { attempts }), Is.EqualTo(expected));
		}
		[TestCase(false, true, true, false)]
		[TestCase(true, false, true, false)]
		[TestCase(true, true, false, false)]
		[TestCase(true, true, true, true)]
		public void ExpansionIslandNavalProbeRequiresExplicitFlagVisibleEnemy(bool enabled, bool visible, bool enemy, bool expected)
		{
			var guard = typeof(RetailCampaignRuntime).GetMethod("ExpansionIslandNavalTargetAllowed", BindingFlags.NonPublic | BindingFlags.Static);
			Assert.That(guard, Is.Not.Null);
			Assert.That(guard.Invoke(null, new object[] { enabled, visible, enemy }), Is.EqualTo(expected));
		}

		[TestCase(false, "Move")]
		[TestCase(true, "AttackMove")]
		public void ExpansionIslandApproachUsesAttackMoveOnlyWhenExplicitlyRequested(bool requested, string expected)
		{
			var method = typeof(RetailCampaignRuntime).GetMethod("ExpansionIslandApproachOrder", BindingFlags.NonPublic | BindingFlags.Static);
			Assert.That(method, Is.Not.Null);
			Assert.That(method.Invoke(null, new object[] { requested }), Is.EqualTo(expected));
		}

		[TestCase(false, true, 0, false)]
		[TestCase(true, false, 0, false)]
		[TestCase(true, true, 0, true)]
		[TestCase(true, true, 255, true)]
		[TestCase(true, true, 256, true)]
		[TestCase(true, true, 1023, true)]
		[TestCase(true, true, 1024, false)]
		[TestCase(true, true, -1, false)]
		public void ExpansionDefenseProbeRequiresTransitionIdleAndBoundedOrders(bool transitioned, bool idle, int issued, bool expected)
		{
			var guard = typeof(RetailCampaignRuntime).GetMethod("ExpansionDefenseProbeReady", BindingFlags.NonPublic | BindingFlags.Static);
			Assert.That(guard, Is.Not.Null);
			Assert.That(guard.Invoke(null, new object[] { transitioned, idle, issued }), Is.EqualTo(expected));
		}

		[TestCase(false, 0, 0, true)]
		[TestCase(true, 100, 100, false)]
		[TestCase(true, 349, 100, false)]
		[TestCase(true, 350, 100, true)]
		[TestCase(true, 99, 100, false)]
		public void ExpansionDefenseRetryDoesNotSpendBudgetOnRepeatedTargets(bool seen, int now, int previous, bool expected)
		{
			var guard = typeof(RetailCampaignRuntime).GetMethod("ExpansionDefenseRetryReady", BindingFlags.NonPublic | BindingFlags.Static);
			Assert.That(guard, Is.Not.Null);
			Assert.That(guard.Invoke(null, new object[] { seen, now, previous }), Is.EqualTo(expected));
		}

		[TestCase(false, true, 0, 125, false)]
		[TestCase(true, false, 0, 125, false)]
		[TestCase(true, true, 0, 124, false)]
		[TestCase(true, true, 0, 125, true)]
		[TestCase(true, true, 15, 125, true)]
		[TestCase(true, true, 16, 125, false)]
		[TestCase(true, true, -1, 125, false)]
		public void ExpansionIslandProbeWaitsForActualHandoffAndBoundsInputs(bool handedOff, bool idle, int issued, int elapsed, bool expected)
		{
			var guard = typeof(RetailCampaignRuntime).GetMethod("ExpansionIslandProbeReady", BindingFlags.NonPublic | BindingFlags.Static);
			Assert.That(guard, Is.Not.Null);
			Assert.That(guard.Invoke(null, new object[] { handedOff, idle, issued, elapsed }), Is.EqualTo(expected));
		}

		[TestCase(0, true, true)]
		[TestCase(1, true, false)]
		[TestCase(0, false, false)]
		public void ExpansionIslandProbeAttemptsAuthoredApproachBeforeVisibleObjective(int issued, bool validWaypoint, bool expected)
		{
			var guard = typeof(RetailCampaignRuntime).GetMethod("ExpansionIslandApproachFirst", BindingFlags.NonPublic | BindingFlags.Static);
			Assert.That(guard, Is.Not.Null);
			Assert.That(guard.Invoke(null, new object[] { issued, validWaypoint }), Is.EqualTo(expected));
		}

		[TestCase("gapowr", true)]
		[TestCase("mtnk", false)]
		public void RestoredTechnoPreservesMapInitializersWithoutRetainingDamage(string type, bool building)
		{
			var original = new ActorReference(type);
			original.Add(new OpenRA.Mods.Common.Traits.HealthInit(25));
			original.Add(new OpenRA.LocationInit(new CPos(5, 7)));
			var method = typeof(RetailCampaignRuntime).GetMethod("RestoredTechnoReference", BindingFlags.NonPublic | BindingFlags.Static);
			Assert.That(method, Is.Not.Null);
			var restored = (ActorReference)method.Invoke(null, new object[] { original, building });
			Assert.That(restored.Get<OpenRA.Mods.Common.Traits.HealthInit>().Value, Is.EqualTo(100));
			Assert.That(original.Get<OpenRA.Mods.Common.Traits.HealthInit>().Value, Is.EqualTo(25));
			Assert.That(restored.Get<OpenRA.LocationInit>().Value, Is.EqualTo(new CPos(5, 7)));
			Assert.That(System.Linq.Enumerable.Any(restored, x => x is OpenRA.Mods.Common.Traits.SkipMakeAnimsInit), Is.EqualTo(building));
		}

		[TestCase("yr-allied-01", "yr-allied-01", false, false, 1, true)]
		[TestCase("yr-allied-01", null, false, false, 1, false)]
		[TestCase("yr-allied-01", "allied-01", false, false, 1, false)]
		[TestCase("yr-allied-01", "yr-allied-01", true, false, 1, false)]
		[TestCase("yr-allied-01", "yr-allied-01", false, true, 1, false)]
		[TestCase("yr-allied-01", "yr-allied-01", false, false, 2, false)]
		[TestCase("yr-allied-02", "yr-allied-02", false, false, 1, true)]
		[TestCase("yr-allied-02", "yr-allied-01", false, false, 1, false)]
		[TestCase("yr-allied-02", "yr-allied-02", true, false, 1, false)]
		[TestCase("yr-allied-02", "yr-allied-02", false, true, 1, false)]
		[TestCase("yr-soviet-03", "yr-soviet-03", false, false, 1, true)]
		[TestCase("yr-soviet-03", null, false, false, 1, false)]
		[TestCase("yr-soviet-03", "yr-soviet-03", true, false, 1, false)]
		[TestCase("yr-soviet-03", "yr-soviet-03", false, true, 1, false)]
		[TestCase("yr-soviet-03", "yr-soviet-03", false, false, 2, false)]
		[TestCase("yr-soviet-01", "yr-soviet-01", false, false, 1, true)]
		[TestCase("yr-soviet-01", null, false, false, 1, false)]
		[TestCase("yr-soviet-01", "yr-soviet-03", false, false, 1, false)]
		[TestCase("yr-soviet-01", "yr-soviet-01", false, true, 1, false)]
		public void ExpansionCaptureProbeRequiresExactOfflineMissionRequest(string mission, string request,
			bool replay, bool multiplayer, int humans, bool expected)
		{
			var session = new Session();
			session.GlobalSettings.Multiplayer = multiplayer;
			for (var i = 0; i < humans; i++) session.Clients.Add(new Session.Client { Index = i, Slot = "Player" + i });
			var guard = typeof(RetailCampaignRuntime).GetMethod("ExpansionCaptureProbeAllowed", BindingFlags.NonPublic | BindingFlags.Static);
			Assert.That(guard, Is.Not.Null);
			Assert.That(guard.Invoke(null, new object[] { mission, request, replay, session }), Is.EqualTo(expected));
		}

		[TestCase(4, 4, false)]
		[TestCase(4, 3, false)]
		[TestCase(4, 5, true)]
		public void LegalProductionWaitsForPlacedActorConfirmation(int before, int current, bool expected)
		{
			var guard = typeof(RetailCampaignRuntime).GetMethod("LegalBuildingPlacementConfirmed", BindingFlags.NonPublic | BindingFlags.Static);
			Assert.That(guard, Is.Not.Null);
			Assert.That(guard.Invoke(null, new object[] { before, current }), Is.EqualTo(expected));
		}

		[Test]
		public void LegalCombatTargetRejectsNonSpatialPlayerActors()
		{
			var guard = typeof(RetailCampaignRuntime).GetMethod("LegalPlaythroughHasPosition", BindingFlags.NonPublic | BindingFlags.Static);
			Assert.That(guard, Is.Not.Null);
			var nonSpatial = (Actor)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Actor));
			Assert.That(guard.Invoke(null, new object[] { nonSpatial }), Is.False);
			Assert.That(guard.Invoke(null, new object[] { null }), Is.False);
		}

		[TestCase(true, 0, false)]
		[TestCase(true, 1, false)]
		[TestCase(true, 24, false)]
		[TestCase(true, 25, true)]
		[TestCase(false, 100, false)]
		public void LegalSeaSearchWaitsForQueuedOrderToReachSimulation(bool idle, int elapsed, bool expected)
		{
			var guard = typeof(RetailCampaignRuntime).GetMethod("LegalSeaSearchReady", BindingFlags.NonPublic | BindingFlags.Static);
			Assert.That(guard, Is.Not.Null);
			Assert.That(guard.Invoke(null, new object[] { idle, elapsed }), Is.EqualTo(expected));
		}

		[Test]
		public void LegalSeaSearchRouteStaysInsideAlliedFirstMissionPlayableProjection()
		{
			var field = typeof(RetailCampaignRuntime).GetField("LegalSeaSearchRoute", BindingFlags.NonPublic | BindingFlags.Static);
			Assert.That(field, Is.Not.Null);
			var route = (CPos[])field.GetValue(null);
			Assert.That(route.Length, Is.InRange(1, 8));
			foreach (var cell in route)
			{
				var projected = cell.ToMPos(MapGridType.RectangularIsometric);
				Assert.That(projected.U, Is.InRange(2, 47), $"{cell} outside map horizontal bounds");
				Assert.That(projected.V, Is.InRange(12, 113), $"{cell} outside playable rows or edge-height margin");
			}
		}

		[TestCase("allied-01", true, false, false, false, 1, true)]
		[TestCase("allied-01", false, false, false, false, 1, false)]
		[TestCase("allied-02", true, false, false, false, 1, false)]
		[TestCase("allied-01", true, true, false, false, 1, false)]
		[TestCase("allied-01", true, false, true, false, 1, false)]
		[TestCase("allied-01", true, false, false, true, 1, false)]
		[TestCase("allied-01", true, false, false, false, 2, false)]
		[TestCase("allied-01", true, false, false, false, 0, false)]
		public void AuditRequiresExplicitLocalSinglePlayerMissionRequest(string mission, bool requested,
			bool replay, bool multiplayer, bool dedicated, int humans, bool expected)
		{
			var session = new Session();
			session.GlobalSettings.Multiplayer = multiplayer;
			session.GlobalSettings.Dedicated = dedicated;
			for (var i = 0; i < humans; i++)
				session.Clients.Add(new Session.Client { Index = i, Slot = "Player" + i });

			var guard = typeof(RetailCampaignRuntime).GetMethod("ProductionAuditAllowed",
				BindingFlags.NonPublic | BindingFlags.Static);
			Assert.That(guard, Is.Not.Null, "The audit must expose one private guard used before any mutation.");
			Assert.That(guard.Invoke(null, new object[] { mission, requested, replay, session }), Is.EqualTo(expected));
		}
		[TestCase("allied-01", true, false, false, false, 1, true)]
		[TestCase("allied-01", false, false, false, false, 1, false)]
		[TestCase("allied-02", true, false, false, false, 1, false)]
		[TestCase("allied-01", true, true, false, false, 1, false)]
		[TestCase("allied-01", true, false, true, false, 1, false)]
		[TestCase("allied-01", true, false, false, true, 1, false)]
		[TestCase("allied-01", true, false, false, false, 2, false)]
		[TestCase("allied-01", true, false, false, false, 0, false)]
		public void LegalPlaythroughRequiresExplicitLocalSinglePlayerMissionRequest(string mission, bool requested,
			bool replay, bool multiplayer, bool dedicated, int humans, bool expected)
		{
			var session = new Session();
			session.GlobalSettings.Multiplayer = multiplayer;
			session.GlobalSettings.Dedicated = dedicated;
			for (var i = 0; i < humans; i++)
				session.Clients.Add(new Session.Client { Index = i, Slot = "Player" + i });

			var guard = typeof(RetailCampaignRuntime).GetMethod("LegalPlaythroughAllowed",
				BindingFlags.NonPublic | BindingFlags.Static);
			Assert.That(guard, Is.Not.Null, "The audit must expose one private guard used before any mutation.");
			Assert.That(guard.Invoke(null, new object[] { mission, requested, replay, session }), Is.EqualTo(expected));
		}
		[TestCase("soviet-09", true, false, false, false, 1, true)]
		[TestCase("soviet-09", false, false, false, false, 1, false)]
		[TestCase("allied-09", true, false, false, false, 1, false)]
		[TestCase("soviet-09", true, true, false, false, 1, false)]
		[TestCase("soviet-09", true, false, true, false, 1, false)]
		[TestCase("soviet-09", true, false, false, true, 1, false)]
		[TestCase("soviet-09", true, false, false, false, 2, false)]
		[TestCase("soviet-09", true, false, false, false, 0, false)]
		public void SovietFlowAuditRequiresExplicitLocalSinglePlayerMissionRequest(string mission, bool requested,
			bool replay, bool multiplayer, bool dedicated, int humans, bool expected)
		{
			var session = new Session();
			session.GlobalSettings.Multiplayer = multiplayer;
			session.GlobalSettings.Dedicated = dedicated;
			for (var i = 0; i < humans; i++)
				session.Clients.Add(new Session.Client { Index = i, Slot = "Player" + i });

			var guard = typeof(RetailCampaignRuntime).GetMethod("SovietFlowAuditAllowed",
				BindingFlags.NonPublic | BindingFlags.Static);
			Assert.That(guard, Is.Not.Null, "The audit must expose one private guard used before any mutation.");
			Assert.That(guard.Invoke(null, new object[] { mission, requested, replay, session }), Is.EqualTo(expected));
		}
	}
}

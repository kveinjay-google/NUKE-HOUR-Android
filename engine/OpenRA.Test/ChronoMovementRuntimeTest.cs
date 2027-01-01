using System;
using System.Linq;
using System.Reflection;
using OpenRA.Activities;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Scripting;
using OpenRA.Mods.Cnc.Activities;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Primitives;
using NUnit.Framework;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Test
{
	public sealed class ChronoTestMovementLayerInfo : TraitInfo, ICustomMovementLayerInfo
	{
		public override object Create(ActorInitializer init) => new ChronoTestMovementLayer(init.World);
	}

	public sealed class ChronoTestMovementLayer : ICustomMovementLayer
	{
		readonly World world;
		public ChronoTestMovementLayer(World world) { this.world = world; }
		public byte Index => CustomMovementLayerType.ElevatedBridge;
		public bool InteractsWithDefaultLayer => true;
		public bool ReturnToGroundLayerOnIdle => false;
		public bool Enabled = true;
		public bool EnabledForLocomotor(LocomotorInfo li) => Enabled && li.Name != "tracked";
		public short EntryMovementCost(LocomotorInfo li, CPos cell) => 0;
		public short ExitMovementCost(LocomotorInfo li, CPos cell) => 0;
		public byte GetTerrainIndex(CPos cell) => world.Map.Rules.TerrainInfo.GetTerrainIndex("Clear");
		public WPos CenterOfCell(CPos cell) => world.Map.CenterOfCell(cell) + new WVec(0, 0, 2048);
	}

	public partial class ChronoInfantryTemporalRuntimeTest
	{
		[Test]
		public void ChronoSharedInfantryCanTeleportOntoAndCollectCrate()
		{
			var cell = new CPos(14, 4);
			var crate = Create("testcrate", cell);
			var unit = Create("chronoshared", new CPos(4, 4));
			unit.QueueActivity(unit.Trait<IMove>().MoveTo(cell));
			Tick(5);
			Assert.That(unit.Location, Is.EqualTo(cell));
			Assert.That(crate.Disposed, Is.True);
		}

		[Test]
		public void ChronoScriptMoveToTeleportsWithoutAnIntermediateWalk()
		{
			var unit = Create("chrono", new CPos(4, 4));
			unit.QueueActivity(unit.Trait<IMove>().MoveTo(new CPos(14, 4)));
			Tick(1);
			Assert.That(unit.Generation, Is.EqualTo(1));
			Assert.That(unit.Location, Is.EqualTo(new CPos(14, 4)));
			Assert.That(unit.CenterPosition, Is.EqualTo(world.Map.CenterOfCell(unit.Location)));
		}

		[Test]
		public void ChronoExplicitAttackApproachTeleportsIntoWeaponRange()
		{
			var unit = Create("chrono", new CPos(4, 4));
			var enemy = Create("victim", new CPos(15, 4), world.Players.First(p => p.InternalName == "Enemy"));
			unit.Trait<AttackFrontal>().AttackTarget(Target.FromActor(enemy), AttackSource.Default, false, true, true);
			Tick(2);
			Assert.That(unit.Generation, Is.EqualTo(1));
			Assert.That(Target.FromActor(enemy).IsInRange(unit.CenterPosition, WDist.FromCells(5)), Is.True);
			Tick(150);
			Assert.That(enemy.IsDead || enemy.Trait<OpenRA.Mods.RA2.Traits.AffectedByTemporal>().IsFrozen, Is.True);
		}
		[TestCase("range")]
		[TestCase("range-min")]
		[TestCase("follow")]
		[TestCase("adjacent")]
		[TestCase("onto")]
		[TestCase("local")]
		[TestCase("script")]
		[TestCase("script-lane")]
		[TestCase("move-order")]
		public void ChronoMovementApiUsesInstantLanding(string kind)
		{
			var unit = Create("chrono", new CPos(4, 4));
			var target = Create("victim", new CPos(14, 4));
			var mobile = unit.Trait<Mobile>(); var move = unit.Trait<IMove>();
			var t = Target.FromActor(target);
			switch (kind)
			{
				case "range": unit.QueueActivity(move.MoveWithinRange(t, WDist.FromCells(2))); break;
				case "range-min": unit.QueueActivity(move.MoveWithinRange(t, WDist.FromCells(1), WDist.FromCells(3))); break;
				case "follow": unit.QueueActivity(move.MoveFollow(unit, t, WDist.Zero, WDist.FromCells(2))); break;
				case "adjacent": unit.QueueActivity(move.MoveToTarget(unit, t)); break;
				case "onto": unit.QueueActivity(move.MoveOntoTarget(unit, t, new WVec(1024,0,0), new WAngle(768))); break;
				case "local": unit.QueueActivity(move.LocalMove(unit, unit.CenterPosition, world.Map.CenterOfCell(new CPos(13, 4)))); break;
				case "script": new MobileProperties(null, unit).Move(new CPos(13, 4)); break;
				case "script-lane": new MobileProperties(null, unit).ScriptedMove(new CPos(13, 4)); break;
				case "move-order": ((IResolveOrder)mobile).ResolveOrder(unit, new Order("Move", unit, Target.FromCell(world, new CPos(13, 4)), false)); break;
			}
			Tick(1);
			Assert.That(unit.Generation, Is.EqualTo(1), kind);
			Assert.That(unit.CenterPosition, Is.EqualTo(world.Map.CenterOfCell(kind == "local" ? new CPos(13, 4) : unit.Location)), kind);
			if (kind == "script" || kind == "script-lane" || kind == "move-order")
				Assert.That(unit.Location, Is.EqualTo(new CPos(13, 4)));
			Tick(100);
			if (kind == "onto")
			{
				Assert.That(unit.Location, Is.EqualTo(new CPos(15, 4)));
				Assert.That(mobile.Facing, Is.EqualTo(new WAngle(768)));
			}
			Assert.That(mobile.MoveResult, Is.EqualTo(kind == "follow" ? MoveResult.InProgress : MoveResult.CompleteDestinationReached));
		}

		[TestCase("auto")]
		[TestCase("attack-move")]
		[TestCase("guard")]
		public void ChronoAutomaticActivitiesUseTeleport(string kind)
		{
			var unit = Create("chronohunt", new CPos(4, 4));
			if (kind == "guard")
				unit.Trait<Guard>().GuardTarget(unit, Target.FromActor(Create("victim", new CPos(14, 4))));
			else
			{
				Create("victim", new CPos(15, 4), world.Players.First(p => p.InternalName == "Enemy"));
				if (kind == "attack-move")
					unit.TraitsImplementing<IResolveOrder>().Single(t => t.GetType().Name == "AttackMove")
						.ResolveOrder(unit, new Order("AttackMove", unit, Target.FromCell(world, new CPos(17, 4)), false));
			}
			var origin = unit.CenterPosition;
			for (var i = 0; i < 30 && unit.Generation == 0; i++)
			{
				Tick(1);
				if (unit.Generation == 0) Assert.That(unit.CenterPosition, Is.EqualTo(origin));
			}
			Assert.That(unit.Generation, Is.EqualTo(1));
		}

		[Test]
		public void ChronoFollowRetargetsMovingActorAfterRechargeAndStopsAtDeath()
		{
			var unit = Create("chrono", new CPos(4, 4));
			var target = Create("victim", new CPos(10, 4));
			unit.QueueActivity(unit.Trait<IMove>().MoveFollow(unit, Target.FromActor(target), WDist.Zero, WDist.FromCells(2)));
			Tick(1); var first = unit.CenterPosition;
			target.Trait<Mobile>().SetPosition(target, new CPos(17, 4));
			Tick(5); Assert.That(unit.CenterPosition, Is.EqualTo(first));
			Tick(120); Assert.That(unit.Generation, Is.EqualTo(2));
			Assert.That(Target.FromActor(target).IsInRange(unit.CenterPosition, WDist.FromCells(2)), Is.True);
			target.Kill(unit); Tick(2); Assert.That(unit.IsIdle, Is.True);
		}

		[Test]
		public void ChronoQueuesScriptMovesWithoutWalkingAndCancellationKeepsPhaseIn()
		{
			var unit = Create("chrono", new CPos(4, 4)); var move = unit.Trait<IMove>();
			unit.QueueActivity(move.MoveTo(new CPos(9, 4))); unit.QueueActivity(move.MoveTo(new CPos(15, 4)));
			Tick(1); var first = unit.CenterPosition;
			Tick(10); Assert.That(unit.CenterPosition, Is.EqualTo(first));
			unit.CancelActivity(); Tick(80);
			Assert.That(unit.Generation, Is.EqualTo(1)); Assert.That(unit.Location, Is.EqualTo(new CPos(9, 4)));
			Assert.That(unit.Trait<Mobile>().IsTraitPaused, Is.False);
		}

		[Test]
		public void ChronoBlockedDestinationWaitsAndRetriesWithoutFallbackWalk()
		{
			var unit = Create("chrono", new CPos(4, 4)); var blocker = Create("victim", new CPos(14, 4));
			unit.QueueActivity(unit.Trait<IMove>().MoveTo(blocker.Location)); Tick(30);
			Assert.That(unit.Generation, Is.Zero); Assert.That(unit.Location, Is.EqualTo(new CPos(4, 4)));
			blocker.Dispose(); Tick(12);
			Assert.That(unit.Generation, Is.EqualTo(1)); Assert.That(unit.Location, Is.EqualTo(new CPos(14, 4)));
		}

		[TestCase("water")]
		[TestCase("unexplored")]
		public void ChronoRejectsInvalidLandingUntilItsOrderIsCancelled(string reason)
		{
			var unit = Create("chrono", new CPos(4, 4)); var cell = new CPos(14, 4);
			if (reason == "water") world.Map.Tiles[cell] = new TerrainTile(1, 0);
			else { owner.Shroud.ResetExploration(); Tick(1); }
			unit.QueueActivity(unit.Trait<IMove>().MoveTo(cell)); Tick(30);
			Assert.That(unit.Generation, Is.Zero); Assert.That(unit.Location, Is.EqualTo(new CPos(4, 4)));
			unit.CancelActivity(); Tick(1); Assert.That(unit.IsIdle, Is.True);
		}

		[Test]
		public void ChronoCargoEntryUsesTeleportAndCancelledEntryRestoresItsReservedCell()
		{
			var unit = Create("chronopassenger", new CPos(4, 4)); var carrier = Create("carrier", new CPos(14, 4));
			((IResolveOrder)unit.Trait<Passenger>()).ResolveOrder(unit, new Order("EnterTransport", unit, Target.FromActor(carrier), false));
			for (var i = 0; i < 180 && unit.CenterPosition != carrier.CenterPosition; i++) Tick(1);
			Assert.That(unit.Generation, Is.EqualTo(2));
			Assert.That(unit.CenterPosition, Is.EqualTo(carrier.CenterPosition));
			unit.CancelActivity(); Tick(1); unit.CancelActivity(); Tick(100);
			Assert.That(unit.IsInWorld, Is.True); Assert.That(carrier.Trait<Cargo>().PassengerCount, Is.Zero);
			Assert.That(unit.CenterPosition, Is.EqualTo(world.Map.CenterOfCell(unit.Location)));
		}

		[Test]
		public void ChronoCargoEntryCompletesOnlyAfterArrivalPhaseIn()
		{
			var unit = Create("chronopassenger", new CPos(4, 4)); var carrier = Create("carrier", new CPos(14, 4));
			((IResolveOrder)unit.Trait<Passenger>()).ResolveOrder(unit, new Order("EnterTransport", unit, Target.FromActor(carrier), false));
			Tick(200); Assert.That(unit.IsInWorld, Is.False);
			Assert.That(carrier.Trait<Cargo>().Passengers.Single(), Is.SameAs(unit));
			Assert.That(unit.Trait<Mobile>().IsTraitPaused, Is.False);
		}

		[Test]
		public void ChronoLandingUsesAFreeInfantrySubCell()
		{
			var blocker = Create("chronoshared", new CPos(14, 4)); var unit = Create("chronoshared", new CPos(4, 4));
			unit.QueueActivity(unit.Trait<IMove>().MoveTo(blocker.Location)); Tick(1);
			Assert.That(unit.Generation, Is.EqualTo(1)); Assert.That(unit.Location, Is.EqualTo(blocker.Location));
			Assert.That(unit.Trait<Mobile>().ToSubCell, Is.Not.EqualTo(blocker.Trait<Mobile>().ToSubCell));
			Assert.That(unit.CenterPosition, Is.Not.EqualTo(blocker.CenterPosition));
		}

		[Test]
		public void ChronoPreservesBridgeLayerAndReturnHeight()
		{
			var cell = new CPos(14, 4, CustomMovementLayerType.ElevatedBridge); var unit = Create("chrono", new CPos(4, 4));
			Assert.That(unit.Trait<Mobile>().CanEnterCell(cell), Is.True, "Fixture custom layer must be traversable");
			unit.QueueActivity(unit.Trait<IMove>().MoveTo(cell)); Tick(80);
			Assert.That(unit.Location, Is.EqualTo(cell), $"generation={unit.Generation}, explored={owner.Shroud.IsExplored(cell)}, stay={unit.Trait<Mobile>().CanStayInCell(cell)}, activity={unit.CurrentActivity}"); Assert.That(unit.CenterPosition.Z, Is.EqualTo(2048));
			unit.Trait<Mobile>().SetCenterPosition(unit, unit.CenterPosition + new WVec(128,0,0));
			unit.QueueActivity(unit.Trait<IMove>().ReturnToCell(unit)); unit.CancelActivity(); Tick(30);
			Assert.That(unit.CenterPosition, Is.EqualTo(world.Map.CenterOfCell(cell) + new WVec(0,0,2048)));
		}

		[Test]
		public void ChronoRejectsCustomLayersUnavailableToItsLocomotor()
		{
			var unit = Create("chrono", new CPos(4, 4));
			world.WorldActor.Trait<ChronoTestMovementLayer>().Enabled = false;
			unit.QueueActivity(unit.Trait<IMove>().MoveTo(new CPos(14, 4, CustomMovementLayerType.ElevatedBridge)));
			Tick(30);
			Assert.That(unit.Generation, Is.Zero);
			Assert.That(unit.Location, Is.EqualTo(new CPos(4, 4)));
		}

		[Test]
		public void ChronoStrictTeleportRejectsAReservedDestinationInsteadOfDrifting()
		{
			var unit = Create("chrono", new CPos(4, 4)); var cell = new CPos(14, 4);
			var teleport = new Teleport(unit, cell, null, false, false, null, destinationSubCell: SubCell.FullCell, exactDestination: true);
			Create("victim", cell); unit.QueueActivity(teleport); Tick(1);
			Assert.That(teleport.Successful, Is.False); Assert.That(unit.Generation, Is.Zero);
			Assert.That(unit.Location, Is.EqualTo(new CPos(4, 4)));
		}

		[Test]
		public void OrdinaryInfantryStillWalksWithoutChronoPhaseIn()
		{
			var unit = Create("victim", new CPos(4, 4)); var origin = unit.CenterPosition;
			unit.QueueActivity(unit.Trait<IMove>().MoveTo(new CPos(14, 4))); Tick(5);
			Assert.That(unit.Generation, Is.Zero); Assert.That(unit.Location, Is.Not.EqualTo(new CPos(14, 4)));
			Assert.That(unit.CenterPosition, Is.Not.EqualTo(origin));
		}

		[Test]
		public void ChronoScatterDuringPhaseInWaitsThenTeleports()
		{
			var unit = Create("chrono", new CPos(4, 4)); TeleportOrder(unit, new CPos(8, 4), false); Tick(1);
			((IResolveOrder)unit.Trait<Mobile>()).ResolveOrder(unit, new Order("Scatter", unit, false));
			Tick(5); Assert.That(unit.Generation, Is.EqualTo(1));
			Tick(60); Assert.That(unit.Generation, Is.EqualTo(2));
			Assert.That(unit.IsIdle, Is.True); Assert.That(unit.Location, Is.Not.EqualTo(new CPos(8, 4)));
		}

		[Test]
		public void ChronoUsesHiddenTargetsKnownPositionWithoutReadingItsNewPosition()
		{
			var unit = Create("chrono", new CPos(4, 4));
			var enemy = Create("hiddenvictim", new CPos(15, 4), world.Players.First(p => p.InternalName == "Enemy"));
			typeof(Shroud).GetField("fogEnabled", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(owner.Shroud, true);
			Assert.That(enemy.CanBeViewedByPlayer(owner), Is.False);
			var known = world.Map.CenterOfCell(new CPos(9, 4));
			unit.QueueActivity(unit.Trait<IMove>().MoveWithinRange(Target.FromActor(enemy), WDist.FromCells(1), known));
			enemy.Trait<Mobile>().SetPosition(enemy, new CPos(17, 8)); Tick(100);
			Assert.That(unit.Generation, Is.EqualTo(1));
			Assert.That(Target.FromPos(known).IsInRange(unit.CenterPosition, WDist.FromCells(1)), Is.True);
			Assert.That(Target.FromActor(enemy).IsInRange(unit.CenterPosition, WDist.FromCells(1)), Is.False);
		}

		[Test]
		public void ChronoReturnChoosesFreeSubCellAndSurvivesRepeatedStop()
		{
			var unit = Create("chronoshared", new CPos(4, 4)); var blocker = Create("chronoshared", new CPos(4, 4));
			unit.Trait<Mobile>().SetCenterPosition(unit, world.Map.CenterOfCell(new CPos(3, 4)));
			unit.QueueActivity(unit.Trait<IMove>().ReturnToCell(unit)); unit.CancelActivity(); Tick(1); unit.CancelActivity(); Tick(30);
			Assert.That(unit.Trait<Mobile>().ToSubCell, Is.Not.EqualTo(blocker.Trait<Mobile>().ToSubCell));
			Assert.That(unit.CenterPosition, Is.EqualTo(world.Map.CenterOfSubCell(unit.Location, unit.Trait<Mobile>().ToSubCell)));
		}

		[Test]
		public void ChronoEstimatedMovementDurationIncludesExistingChargeAndDistance()
		{
			var unit = Create("chrono", new CPos(4, 4)); var move = unit.Trait<IMove>();
			Assert.That(move.EstimatedMoveDuration(unit, unit.CenterPosition, world.Map.CenterOfCell(new CPos(8, 4))), Is.EqualTo(21));
			TeleportOrder(unit, new CPos(8, 4), false); Tick(1);
			Assert.That(move.EstimatedMoveDuration(unit, unit.CenterPosition, world.Map.CenterOfCell(new CPos(12, 4))), Is.EqualTo(42));
		}

		[Test]
		public void ChronoBridgeAdjacentEntryAndLocalMovementKeepTheLayer()
		{
			var layer = CustomMovementLayerType.ElevatedBridge;
			var unit = Create("chronopassenger", new CPos(4, 4, layer));
			var carrier = Create("carrier", new CPos(14, 4, layer));
			unit.QueueActivity(unit.Trait<IMove>().MoveToTarget(unit, Target.FromActor(carrier))); Tick(100);
			Assert.That(unit.Location.Layer, Is.EqualTo(layer));
			Assert.That(unit.Trait<IMove>().CanEnterTargetNow(unit, Target.FromActor(carrier)), Is.True);
			var cell = unit.Location; var local = unit.CenterPosition + new WVec(128,0,0);
			unit.QueueActivity(unit.Trait<IMove>().LocalMove(unit, unit.CenterPosition, local)); Tick(30);
			Assert.That(unit.Location, Is.EqualTo(cell)); Assert.That(unit.CenterPosition, Is.EqualTo(local));
			((IResolveOrder)unit.Trait<Passenger>()).ResolveOrder(unit, new Order("EnterTransport", unit, Target.FromActor(carrier), false));
			Tick(100); Assert.That(unit.IsInWorld, Is.False);
			Assert.That(carrier.Trait<Cargo>().Passengers.Single(), Is.SameAs(unit));
		}

		[Test]
		public void ChronoQueuedHiddenTargetLinesUseOnlyTheKnownPosition()
		{
			var unit = Create("chrono", new CPos(4, 4));
			var enemy = Create("hiddenvictim", new CPos(10, 4), world.Players.First(p => p.InternalName == "Enemy"));
			var known = enemy.CenterPosition;
			var move = unit.Trait<IMove>().MoveWithinRange(Target.FromActor(enemy), WDist.FromCells(1), targetLineColor: Color.Red);
			typeof(Shroud).GetField("fogEnabled", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(owner.Shroud, true);
			enemy.Trait<Mobile>().SetPosition(enemy, new CPos(17, 8));
			Assert.That(move.GetTargets(unit).Single().CenterPosition, Is.EqualTo(known));
			Assert.That(move.TargetLineNodes(unit).Single().Target.CenterPosition, Is.EqualTo(known));
		}

		[Test]
		public void ChronoStaleTargetAtQueueCreationRetainsSuppliedLastKnownPosition()
		{
			var unit = Create("chrono", new CPos(4, 4)); var enemy = Enemy();
			var stale = Target.FromActor(enemy); var known = enemy.CenterPosition; enemy.Kill(unit);
			unit.QueueActivity(unit.Trait<IMove>().MoveWithinRange(stale, WDist.FromCells(1), known)); Tick(50);
			Assert.That(unit.Generation, Is.EqualTo(1));
			Assert.That(Target.FromPos(known).IsInRange(unit.CenterPosition, WDist.FromCells(1)), Is.True);
		}

		[TestCase("invalid", false)]
		[TestCase("invalid", true)]
		[TestCase("unexplored", false)]
		[TestCase("unexplored", true)]
		[TestCase("occupied", false)]
		[TestCase("occupied", true)]
		public void StoppingAfterProductionRallyStartsWaitingRestoresExitAndAcceptsReplacement(string reason, bool replacement)
		{
			var replacementExecuted = false;
			var exit = new CPos(4, 4);
			var rally = reason == "invalid" ? new CPos(40, 40) : new CPos(18, 10);
			if (reason == "unexplored")
			{
				owner.Shroud.ResetExploration();
				owner.Shroud.ExploreProjectedCells(world.Map.ProjectedCellsCovering(exit.ToMPos(world.Map)));
			}
			if (reason == "occupied")
				foreach (var cell in world.Map.FindTilesInCircle(rally, 10))
					Create("victim", cell);

			var unit = world.CreateActor("chrono", new TypeDictionary { new OwnerInit(owner),
				new LocationInit(exit), new CenterPositionInit(world.Map.CenterOfCell(new CPos(3, 4))),
				new CreationActivityDelayInit(2), new RallyPointInit(new[] { rally }) });
			Tick(20);
			Assert.That(unit.Generation, Is.Zero);
			Assert.That(unit.IsIdle, Is.False, "The first rally child must already be retrying.");
			unit.CancelActivity();
			Tick(1);
			unit.CancelActivity();
			if (replacement)
				unit.QueueActivity(new CallFunc(() => replacementExecuted = true));
			Tick(60);
			Assert.That(unit.IsIdle, Is.True);
			Assert.That(unit.Location, Is.EqualTo(exit));
			Assert.That(unit.CenterPosition, Is.EqualTo(world.Map.CenterOfCell(exit)));
			Assert.That(unit.Generation, Is.EqualTo(1));
			if (replacement)
				Assert.That(replacementExecuted, Is.True);
		}

		[Test]
		public void ChronoProductionRallySelectsDifferentFreeSubCells()
		{
			Actor Produce(CPos exit) => world.CreateActor("chronoshared", new TypeDictionary { new OwnerInit(owner),
				new LocationInit(exit), new CenterPositionInit(world.Map.CenterOfCell(exit + new CVec(-1,0))),
				new CreationActivityDelayInit(2), new RallyPointInit(new[] { new CPos(14,4) }) });
			var a = Produce(new CPos(4,4)); var b = Produce(new CPos(4,5)); Tick(100);
			Assert.That(a.Location, Is.EqualTo(new CPos(14,4))); Assert.That(b.Location, Is.EqualTo(a.Location));
			Assert.That(a.Trait<Mobile>().ToSubCell, Is.Not.EqualTo(b.Trait<Mobile>().ToSubCell));
			Assert.That(a.CenterPosition, Is.Not.EqualTo(b.CenterPosition));
		}

		[Test]
		public void ChronoProductionStillHonorsEveryQueuedRallyWaypoint()
		{
			var unit = world.CreateActor("chrono", new TypeDictionary { new OwnerInit(owner),
				new LocationInit(new CPos(4,4)), new CenterPositionInit(world.Map.CenterOfCell(new CPos(3,4))),
				new CreationActivityDelayInit(2), new RallyPointInit(new[] { new CPos(10,4), new CPos(16,4) }) });
			Tick(5); Assert.That(unit.Generation, Is.EqualTo(1)); Assert.That(unit.Location, Is.EqualTo(new CPos(10,4)));
			Tick(120); Assert.That(unit.Generation, Is.EqualTo(2)); Assert.That(unit.Location, Is.EqualTo(new CPos(16,4)));
		}

		[Test]
		public void ForceOnlyPortableChronoKeepsOrdinaryWalkingMovement()
		{
			var unit = Create("chronoforce", new CPos(4,4)); var origin = unit.CenterPosition;
			unit.QueueActivity(unit.Trait<IMove>().MoveTo(new CPos(14,4))); Tick(5);
			Assert.That(unit.Generation, Is.Zero); Assert.That(unit.CenterPosition, Is.Not.EqualTo(origin));
			Assert.That(unit.Location, Is.Not.EqualTo(new CPos(14,4)));
		}

		[Test]
		public void ChronoRangeLandingUsesActualChosenSubCellPosition()
		{
			var unit = Create("chronoshared", new CPos(4,4)); var target = Create("victim", new CPos(14,4));
			Create("chronoshared", new CPos(12,4));
			unit.QueueActivity(unit.Trait<IMove>().MoveWithinRange(Target.FromActor(target), WDist.FromCells(1), WDist.FromCells(2))); Tick(100);
			Assert.That(unit.Generation, Is.EqualTo(1));
			Assert.That(Target.FromActor(target).IsInRange(unit.CenterPosition, WDist.FromCells(2)), Is.True);
			Assert.That(Target.FromActor(target).IsInRange(unit.CenterPosition, WDist.FromCells(1)), Is.False);
		}

	}
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.Mods.Common.HitShapes;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	public class TargetRangePerformanceTest
	{
		const int Iterations = 10000;
		const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
		static T Empty<T>() => (T)FormatterServices.GetUninitializedObject(typeof(T));
		static void Set(object target, string field, object value) => target.GetType().GetField(field, Fields).SetValue(target, value);

		sealed class Position : IOccupySpace
		{
			public WPos CenterPosition { get; set; }
			public CPos TopLeft => CPos.Zero;
			public (CPos Cell, SubCell SubCell)[] OccupiedCells() => Array.Empty<(CPos, SubCell)>();
		}

		sealed class PositionTrait : ITargetablePositions, IDisabledTrait
		{
			public bool IsTraitDisabled { get; set; }
			public IEnumerable<WPos> Values;
			public IEnumerable<WPos> TargetablePositions(Actor self) => Values;
		}

		static Actor CreateActor(WPos center, IEnumerable<WPos> positions = null)
		{
			var actor = Empty<Actor>();
			Set(actor, "<IsInWorld>k__BackingField", true);
			Set(actor, "<OccupiesSpace>k__BackingField", new Position { CenterPosition = center });
			var traits = positions == null ? Array.Empty<ITargetablePositions>() : new ITargetablePositions[] { new PositionTrait { Values = positions } };
			Set(actor, "<EnabledTargetablePositions>k__BackingField", traits);
			Set(actor, "enabledTargetableWorldPositions", traits.SelectMany(tp => tp.TargetablePositions(actor)));
			return actor;
		}

		static Target Frozen(params WPos[] positions)
		{
			var actor = Empty<FrozenActor>();
			Set(actor, "targetablePositions", positions == null ? null : new List<WPos>(positions));
			return Target.FromFrozenActor(actor);
		}

		// Keep the original production algorithm as the behavioral/allocation reference.
		static bool Original(Target target, WPos origin, WDist range)
		{
			if (target.Type == TargetType.Invalid)
				return false;

			return target.Positions.Any(t => (t - origin).HorizontalLengthSquared <= range.LengthSquared);
		}

		[TestCase(3, 4, 9000, 5, true)]
		[TestCase(3, 4, -9000, 5, true)]
		[TestCase(3, 4, 0, 4, false)]
		[TestCase(3, 4, 0, -5, true)]
		[TestCase(0, 0, 9000, 0, true)]
		[TestCase(1, 0, 0, 0, false)]
		[TestCase(int.MaxValue, 0, 0, int.MaxValue, true)]
		[TestCase(int.MinValue, 0, 0, int.MinValue, true)]
		public void RangePreservesInclusiveHorizontalAndSignedArithmetic(int x, int y, int z, int distance, bool expected)
		{
			var position = new WPos(x, y, z);
			var targets = new[] { Target.FromPos(position), Frozen(position), Target.FromActor(CreateActor(position)) };
			foreach (var target in targets)
			{
				Assert.That(Original(target, WPos.Zero, new WDist(distance)), Is.EqualTo(expected));
				Assert.That(target.IsInRange(WPos.Zero, new WDist(distance)), Is.EqualTo(expected));
			}
		}

		[Test]
		public void MultiplePositionsAndMovedOriginsMatchOriginal()
		{
			var positions = new[] { new WPos(9000, 0, 0), new WPos(3, 4, 1000), new WPos(-50, 20, -1000) };
			var actorTarget = Target.FromActor(CreateActor(positions[0], positions));
			var targets = new[] { actorTarget, Frozen(positions), Target.FromTargetPositions(actorTarget) };
			foreach (var target in targets)
			{
				Assert.That(target.IsInRange(WPos.Zero, new WDist(5)), Is.True, "A later position is on the boundary.");
				foreach (var origin in new[] { WPos.Zero, new WPos(100, -200, 300), new WPos(int.MinValue, int.MaxValue, 0) })
					foreach (var range in new[] { 0, 4, 5, -5, 100, int.MaxValue, int.MinValue })
						Assert.That(target.IsInRange(origin, new WDist(range)), Is.EqualTo(Original(target, origin, new WDist(range))));
			}
		}

		[Test]
		public void InvalidStaleDeadAndEmptyTargetsHaveNoRange()
		{
			Assert.That(Target.Invalid.IsInRange(WPos.Zero, WDist.MaxValue), Is.False);
			Assert.That(Frozen(null).IsInRange(WPos.Zero, WDist.MaxValue), Is.False);
			Assert.That(Frozen().IsInRange(WPos.Zero, WDist.MaxValue), Is.False);
			var actor = CreateActor(WPos.Zero, Array.Empty<WPos>());
			Assert.That(Target.FromActor(actor).IsInRange(WPos.Zero, WDist.MaxValue), Is.False);
			actor = CreateActor(WPos.Zero);
			var target = Target.FromActor(actor);
			actor.Generation++;
			Assert.That(target.IsInRange(WPos.Zero, WDist.MaxValue), Is.False);
			target = Target.FromActor(actor);
			Set(actor, "<IsInWorld>k__BackingField", false);
			Assert.That(target.IsInRange(WPos.Zero, WDist.MaxValue), Is.False);
			Set(actor, "<IsInWorld>k__BackingField", true);
			Set(actor, "<Disposed>k__BackingField", true);
			Assert.That(target.IsInRange(WPos.Zero, WDist.MaxValue), Is.False);
		}

		sealed class TrackedPositions
		{
			public int Visited;
			public int Disposed;
			public bool ThrowAfterFirst;
			public IEnumerable<WPos> Enumerate()
			{
				try
				{
					Visited++;
					yield return WPos.Zero;
					if (ThrowAfterFirst)
						throw new InvalidOperationException("enumeration failure");
					Visited++;
					yield return new WPos(100, 0, 0);
				}
				finally
				{
					Disposed++;
				}
			}
		}

		[TestCase(true)]
		[TestCase(false)]
		public void EnumeratorsAreDisposedAfterMatchExhaustionAndFailure(bool original)
		{
			var positions = new TrackedPositions { ThrowAfterFirst = true };
			var target = Target.FromActor(CreateActor(WPos.Zero, positions.Enumerate()));
			bool Check(WPos origin) => original ? Original(target, origin, WDist.Zero) : target.IsInRange(origin, WDist.Zero);
			Assert.That(Check(WPos.Zero), Is.True);
			Assert.That(positions.Visited, Is.EqualTo(1));
			Assert.That(positions.Disposed, Is.EqualTo(1));
			Assert.Throws<InvalidOperationException>(() => Check(new WPos(500, 0, 0)));
			Assert.That(positions.Disposed, Is.EqualTo(2));
			positions.ThrowAfterFirst = false;
			Assert.That(Check(new WPos(500, 0, 0)), Is.False);
			Assert.That(positions.Visited, Is.EqualTo(4));
			Assert.That(positions.Disposed, Is.EqualTo(3));
		}

		static long Measure(Target target, bool original, out int matches)
		{
			matches = 0;
			var before = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < Iterations; i++)
				if (original ? Original(target, WPos.Zero, new WDist(5)) : target.IsInRange(WPos.Zero, new WDist(5)))
					matches++;
			return GC.GetAllocatedBytesForCurrentThread() - before;
		}

		[TestCase("terrain")]
		[TestCase("actor-center")]
		[TestCase("actor-positions")]
		[TestCase("frozen")]
		[TestCase("invalid")]
		public void RepeatedRangeChecksRemoveCapturedPredicateAllocations(string kind)
		{
			var position = new WPos(3, 4, 500);
			var target = kind switch
			{
				"terrain" => Target.FromPos(position),
				"actor-center" => Target.FromActor(CreateActor(position)),
				"actor-positions" => Target.FromActor(CreateActor(position, new[] { new WPos(9000, 0, 0), position })),
				"frozen" => Frozen(position),
				_ => Target.Invalid
			};
			Measure(target, true, out _);
			Measure(target, false, out _);
			var original = Measure(target, true, out var originalMatches);
			var current = Measure(target, false, out var currentMatches);
			TestContext.WriteLine($"{kind}: calls={Iterations}, originalBytes={original}, currentBytes={current}, savedBytesPerCall={(original - current) / (double)Iterations:F1}");
			Assert.That(currentMatches, Is.EqualTo(originalMatches));
			Assert.That(currentMatches, Is.EqualTo(kind == "invalid" ? 0 : Iterations));
			Assert.That(original - current, Is.GreaterThanOrEqualTo((kind == "invalid" ? 24L : 80L) * Iterations));
		}

		static Target SingleShapeActor(WPos center, PositionTrait source)
		{
			var actor = CreateActor(center);
			var world = Empty<World>();
			var dict = typeof(World).GetField("TraitDict", Fields);
			dict.SetValue(world, Activator.CreateInstance(dict.FieldType, true));
			Set(actor, "World", world);
			actor.AddTrait(source);
			typeof(Actor).GetMethod("RestoreSnapshotDerivedCaches", Fields).Invoke(actor, null);
			return Target.FromActor(actor);
		}

		[Test]
		public void LineRadiusReadsLiveShapesAfterRestoreAndSkipsSingleSourceAllocation()
		{
			var radius = (Func<Actor, int>)typeof(Mods.Common.WorldExtensions)
				.GetMethod("LineIntersectionRadius", BindingFlags.Static | BindingFlags.NonPublic)
				.CreateDelegate(typeof(Func<Actor, int>));
			var actor = CreateActor(WPos.Zero);
			var world = Empty<World>();
			var dict = typeof(World).GetField("TraitDict", Fields);
			dict.SetValue(world, Activator.CreateInstance(dict.FieldType, true));
			Set(actor, "World", world);
			actor.AddTrait(Empty<BodyOrientation>());
			void Restore() => typeof(Actor).GetMethod("RestoreSnapshotDerivedCaches", Fields).Invoke(actor, null);
			HitShape AddShape(int width)
			{
				var info = new HitShapeInfo();
				Set(info, "Type", new CircleShape(new WDist(width)));
				var shape = new HitShape(actor, info);
				actor.AddTrait(shape);
				Restore();
				return shape;
			}

			Restore();
			Assert.That(radius(actor), Is.Zero);
			var first = AddShape(426);
			Assert.That(radius(actor), Is.EqualTo(426));
			var sum = 0;
			var start = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < Iterations; i++)
				sum += radius(actor);
			var bytes = GC.GetAllocatedBytesForCurrentThread() - start;
			Assert.That(sum, Is.EqualTo(426 * Iterations));
			Assert.That(bytes, Is.Zero);

			var disabled = typeof(ConditionalTrait<HitShapeInfo>).GetProperty(nameof(IDisabledTrait.IsTraitDisabled));
			disabled.SetValue(first, true);
			Assert.That(radius(actor), Is.Zero);
			disabled.SetValue(first, false);
			Assert.That(radius(actor), Is.EqualTo(426));
			var second = AddShape(768);
			Assert.That(radius(actor), Is.EqualTo(768));
			disabled.SetValue(second, true);
			Assert.That(radius(actor), Is.EqualTo(426));
			Assert.That(radius(SingleShapeActor(WPos.Zero, new PositionTrait()).Actor), Is.Zero);
		}

		static byte[] SerializePosition(Target snapshot) => new Order("Attack", null, snapshot, false).Serialize();

		[TestCase(true)]
		[TestCase(false)]
		public void UnchangedSinglePositionReusesOnlyThePrivateSnapshot(bool atCenter)
		{
			var center = new WPos(80, 90, 10);
			var points = new[] { atCenter ? center : new WPos(3, 4, 5) };
			var live = SingleShapeActor(center, new PositionTrait { Values = points });
			var first = Target.FromTargetPositions(live);
			var second = Target.FromTargetPositions(live);
			Assert.That(first.Positions, Is.Not.SameAs(second.Positions));
			Assert.That(first.Positions, Is.Not.SameAs(points));
			var previous = Target.RefreshTargetPositions(live, first);
			Assert.That(previous.Positions, Is.SameAs(first.Positions));

			var before = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < Iterations; i++)
				previous = Target.RefreshTargetPositions(live, previous);
			var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
			Assert.That(allocated, Is.Zero);
			Assert.That(previous.Positions, Is.SameAs(first.Positions));

			var bytes = SerializePosition(previous);
			Assert.That(bytes, Is.EqualTo(SerializePosition(second)));
			using var reader = new System.IO.BinaryReader(new System.IO.MemoryStream(bytes));
			var restored = Order.Deserialize(null, reader).Target;
			Assert.That(restored.CenterPosition, Is.EqualTo(center));
			Assert.That(restored.Positions, Is.EqualTo(points));
			Assert.That(restored.Positions, Is.Not.SameAs(previous.Positions));
			Assert.That(Target.RefreshTargetPositions(live, restored).Positions, Is.SameAs(restored.Positions));
		}

		[Test]
		public void SnapshotRefreshPreservesPriorCopiesAcrossCenterAndShapeChanges()
		{
			var center = new WPos(80, 90, 10);
			var points = new[] { new WPos(3, 4, 5) };
			var source = new PositionTrait { Values = points };
			var live = SingleShapeActor(center, source);
			var first = Target.RefreshTargetPositions(live, Target.Invalid);
			var originalBytes = SerializePosition(first);
			Assert.That(first.Positions, Is.Not.SameAs(points));

			((Position)live.Actor.OccupiesSpace).CenterPosition = new WPos(80, 90, 11);
			var moved = Target.RefreshTargetPositions(live, first);
			Assert.That(moved.Positions, Is.Not.SameAs(first.Positions));
			Assert.That(moved.CenterPosition, Is.EqualTo(live.CenterPosition));
			Assert.That(first.CenterPosition, Is.EqualTo(center));

			points[0] = new WPos(3, 4, 6);
			var shifted = Target.RefreshTargetPositions(live, moved);
			Assert.That(shifted.Positions, Is.Not.SameAs(moved.Positions));
			Assert.That(shifted.Positions, Is.Not.SameAs(points));
			Assert.That(shifted.Positions.Single(), Is.EqualTo(points[0]));
			Assert.That(moved.Positions.Single(), Is.EqualTo(new WPos(3, 4, 5)));
			Assert.That(SerializePosition(first), Is.EqualTo(originalBytes));

			source.Values = shifted.Positions;
			var independent = Target.RefreshTargetPositions(live, shifted);
			Assert.That(independent.Positions, Is.Not.SameAs(shifted.Positions));
			source.Values = new[] { points[0], points[0], center };
			var many = Target.RefreshTargetPositions(live, shifted);
			Assert.That(many.Positions, Is.EqualTo(source.Values));
			Assert.That(Target.RefreshTargetPositions(live, many).Positions, Is.Not.SameAs(many.Positions));
			source.Values = Array.Empty<WPos>();
			Assert.That(Target.RefreshTargetPositions(live, many).Positions, Is.Empty);
			source.IsTraitDisabled = true;
			Assert.That(Target.RefreshTargetPositions(live, many).Positions.Single(), Is.EqualTo(live.CenterPosition));
			live.Actor.Generation++;
			Assert.Throws<InvalidOperationException>(() => Target.RefreshTargetPositions(live, shifted));
		}

		[Test]
		public void RefreshKeepsFactoryFallbackAndEnumeratesDeferredPositionsOnce()
		{
			var previous = Target.FromPos(WPos.Zero);
			foreach (var target in new[] { previous, Frozen(WPos.Zero) })
			{
				var copy = Target.RefreshTargetPositions(target, previous);
				Assert.That(copy.Positions, Is.Not.SameAs(previous.Positions));
				Assert.That(SerializePosition(copy), Is.EqualTo(SerializePosition(Target.FromTargetPositions(target))));
			}

			var deferred = new TrackedPositions();
			var live = SingleShapeActor(WPos.Zero, new PositionTrait { Values = deferred.Enumerate() });
			var snapshot = Target.RefreshTargetPositions(live, previous);
			Assert.That(snapshot.Positions, Is.EqualTo(new[] { WPos.Zero, new WPos(100, 0, 0) }));
			Assert.That(deferred.Visited, Is.EqualTo(2));
			Assert.That(deferred.Disposed, Is.EqualTo(1));
			deferred.ThrowAfterFirst = true;
			Assert.Throws<InvalidOperationException>(() => Target.RefreshTargetPositions(live, previous));
			Assert.That(deferred.Disposed, Is.EqualTo(2));
		}

		[Test]
		public void RestoredSingleShapeIsLiveWhileSnapshotsRemainIndependent()
		{
			var actor = CreateActor(new WPos(80, 0, 0));
			var world = Empty<World>();
			var dict = typeof(World).GetField("TraitDict", Fields);
			dict.SetValue(world, Activator.CreateInstance(dict.FieldType, true));
			Set(actor, "World", world);
			var positions = new[] { new WPos(3, 4, 500), new WPos(5, 0, 0), new WPos(-5, 0, 0) };
			var source = new PositionTrait { Values = positions };
			actor.AddTrait(source);
			void Restore() => typeof(Actor).GetMethod("RestoreSnapshotDerivedCaches", Fields).Invoke(actor, null);
			Restore();
			var live = Target.FromActor(actor);
			var copy = Target.FromTargetPositions(live);
			var retained = live.Positions;
			Assert.That(retained.ClosestToIgnoringPath(WPos.Zero), Is.EqualTo(positions[1]));
			Assert.That(Measure(live, false, out _), Is.Zero);
			positions[0] = positions[1] = positions[2] = new WPos(10, 0, 0);
			Assert.That(live.IsInRange(WPos.Zero, new WDist(5)), Is.False);
			Assert.That(copy.IsInRange(WPos.Zero, new WDist(5)), Is.True);
			source.IsTraitDisabled = true;
			Assert.That(retained, Is.Empty);
			Assert.That(live.Positions.Single(), Is.EqualTo(actor.CenterPosition));
			source.IsTraitDisabled = false;
			source.Values = Array.Empty<WPos>();
			Assert.That(live.IsInRange(WPos.Zero, WDist.MaxValue), Is.False);
			Assert.That(live.Positions.ClosestToIgnoringPath(WPos.Zero), Is.EqualTo(default(WPos)));
			actor.AddTrait(new PositionTrait { Values = new[] { WPos.Zero } });
			Restore();
			Assert.That(live.IsInRange(WPos.Zero, WDist.Zero), Is.True);
		}

		[Test]
		public void NearestPointKeepsFirstTieAndAvoidsHeapCapture()
		{
			var points = new[] { new WPos(2, 2, 2), new WPos(0, 0, -2), new WPos(2, 0, 0) };
			var origin = WPos.Zero;
			Assert.That(points.Select(p => p).ClosestToIgnoringPath(origin), Is.EqualTo(points[1]));
			Assert.That(new List<WPos>().ClosestToIgnoringPath(origin), Is.EqualTo(default(WPos)));
			Assert.That(points.ClosestToIgnoringPath(origin), Is.EqualTo(points[1]));

			var count = 0;
			var before = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < Iterations; i++)
				if (points.ClosestToIgnoringPath(origin) == points[1])
					count++;
			var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
			Assert.That(count, Is.EqualTo(Iterations));
			Assert.That(allocated, Is.Zero);
		}

		sealed class ShapeFacing : IFacing
		{
			public WAngle TurnSpeed => WAngle.Zero;
			public WAngle Facing { get; set; }
			public WRot Orientation => new WRot(new WAngle(13), new WAngle(23), Facing);
		}

		sealed class ShapeCells : ITargetableCells
		{
			public int Reads;
			(CPos Cell, SubCell SubCell)[] ITargetableCells.TargetableCells()
			{
				Reads++;
				return Array.Empty<(CPos, SubCell)>();
			}
		}

		static HitShape MakeShape(Actor actor, HitShapeInfo info, int facings)
		{
			var world = Empty<World>();
			var dict = typeof(World).GetField("TraitDict", Fields);
			dict.SetValue(world, Activator.CreateInstance(dict.FieldType, true));
			Set(actor, "World", world);
			var body = Empty<BodyOrientation>();
			Set(body, "info", new BodyOrientationInfo());
			Set(body, "quantizedFacings", new Lazy<int>(() => facings));
			actor.AddTrait(body);
			var shape = new HitShape(actor, info);
			actor.AddTrait(shape);
			return shape;
		}

		// The private iterator is still used by debug rendering and complex shapes.
		static Func<Actor, IEnumerable<WPos>> ShapeReference(HitShape shape) =>
			typeof(HitShape).GetMethod("TargetablePositions", Fields).CreateDelegate<Func<Actor, IEnumerable<WPos>>>(shape);

		[TestCase(0, false, false)]
		[TestCase(8, true, false)]
		[TestCase(0, true, true)]
		[TestCase(32, true, true)]
		public void SingleShapePreservesRotationAndPriorSnapshots(int facings, bool withTurret, bool shifted)
		{
			var actor = CreateActor(new WPos(111, -222, 33));
			var facing = new ShapeFacing();
			Set(actor, "facing", facing);
			var info = new HitShapeInfo();
			if (shifted)
				Set(info, "TargetableOffsets", new[] { new WVec(99, -72, 31) });
			var shape = MakeShape(actor, info, facings);
			var turret = Empty<Turreted>();
			if (withTurret)
			{
				var mount = new TurretedInfo();
				Set(mount, "Offset", new WVec(78, -94, 15));
				Set(turret, "Info", mount);
				Set(turret, "<LocalOrientation>k__BackingField", WRot.FromYaw(new WAngle(113)));
				Set(shape, "turret", turret);
			}

			typeof(Actor).GetMethod("RestoreSnapshotDerivedCaches", Fields).Invoke(actor, null);
			var live = Target.FromActor(actor);
			var original = ShapeReference(shape);
			WPos[] Read() => (WPos[])((ITargetablePositions)shape).TargetablePositions(actor);
			var first = Read();
			Assert.That(first, Is.EqualTo(original(actor).ToArray()));
			Assert.That(Read(), Is.SameAs(first));
			var snapshot = Target.FromTargetPositions(live);
			Assert.That(snapshot.Positions, Is.Not.SameAs(first));
			var bytes = SerializePosition(snapshot);
			var previous = first;
			void VerifyRefresh()
			{
				var retained = previous[0];
				var current = Read();
				Assert.That(current, Is.Not.SameAs(previous));
				Assert.That(current, Is.EqualTo(original(actor).ToArray()));
				Assert.That(previous[0], Is.EqualTo(retained));
				Assert.That(Read(), Is.SameAs(current));
				Assert.That(SerializePosition(snapshot), Is.EqualTo(bytes));
				previous = current;
			}

			((Position)actor.OccupiesSpace).CenterPosition = new WPos(223, 58, -11);
			VerifyRefresh();
			facing.Facing = new WAngle(389);
			VerifyRefresh();
			if (withTurret)
			{
				Set(turret, "<LocalOrientation>k__BackingField", WRot.FromYaw(new WAngle(637)));
				VerifyRefresh();
				Set(turret, "localOffset", new WVec(-33, 2, 7));
				VerifyRefresh();
			}
		}

		[TestCase(0, false)]
		[TestCase(2, false)]
		[TestCase(1, true)]
		public void ComplexShapesKeepOrderedOffsetsAndCellQueries(int count, bool useCells)
		{
			var actor = CreateActor(new WPos(3, -51, 19));
			var info = new HitShapeInfo();
			Set(info, "TargetableOffsets", Enumerable.Range(1, count).Select(i => new WVec(i, i * 30, 0)).ToArray());
			Set(info, "UseTargetableCellsOffsets", useCells);
			var shape = MakeShape(actor, info, 0);
			var cells = new ShapeCells();
			Set(shape, "targetableCells", cells);
			var points = ((ITargetablePositions)shape).TargetablePositions(actor);
			Assert.That(cells.Reads, Is.EqualTo(useCells ? 2 : 0));
			Assert.That(points, Is.EqualTo(ShapeReference(shape)(actor).ToArray()));
		}

		[Test]
		public void MovingSingleShapeAvoidsIteratorAllocation()
		{
			var actor = CreateActor(WPos.Zero);
			var position = (Position)actor.OccupiesSpace;
			var shape = MakeShape(actor, new HitShapeInfo(), 0);
			var original = ShapeReference(shape);
			var source = (ITargetablePositions)shape;
			long MeasureShape(bool reference, out long sum)
			{
				sum = 0;
				var start = GC.GetAllocatedBytesForCurrentThread();
				for (var i = 0; i < Iterations; i++)
				{
					position.CenterPosition = new WPos(i + 1, 20, -12);
					var points = reference ? original(actor).ToArray() : (WPos[])source.TargetablePositions(actor);
					sum += points[0].X;
				}

				return GC.GetAllocatedBytesForCurrentThread() - start;
			}

			original(actor).ToArray();
			source.TargetablePositions(actor);
			var before = MeasureShape(true, out var expected);
			var after = MeasureShape(false, out var actual);
			TestContext.WriteLine($"Moving HitShape bytes per update {before / Iterations} -> {after / Iterations}");
			Assert.That(actual, Is.EqualTo(expected));
			Assert.That(after, Is.LessThan(before));
			var start = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < Iterations; i++)
				source.TargetablePositions(actor);
			var unchanged = GC.GetAllocatedBytesForCurrentThread() - start;
			Assert.That(unchanged, Is.Zero);
		}
	}
}

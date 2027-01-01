// Copyright (c) The OpenRA Developers and Contributors
// This file is part of OpenRA, licensed under the GNU General Public License v3.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Orders;
using OpenRA.Mods.Common.Pathfinder;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class MassMovementReuseTest
	{
		const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
		static T Empty<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
		static void Set(object target, string name, object value) => target.GetType().GetField(name, Fields).SetValue(target, value);

		[TestCase(0, 0)]
		[TestCase(1, 1)]
		[TestCase(100, 50)]
		[TestCase(200, 300)]
		public void MoveTrimsAtFirstOccurrenceWithoutMutatingSharedPath(int count, int stop)
		{
			var actor = Empty<Actor>();
			var mobile = Empty<Mobile>();
			Set(actor, "<OccupiesSpace>k__BackingField", mobile);
			var destination = new CPos(stop, 2);
			Set(mobile, "<ToCell>k__BackingField", destination);
			var source = Enumerable.Range(0, count).Select(i => new CPos(i + 1, 2)).ToList();
			if (count > stop)
				source.Add(destination);

			var move = new Move(actor, _ => (count == 0, source));
			var eval = typeof(Move).GetMethod("EvalPath", Fields)
				.CreateDelegate<Func<BlockedByActor, (bool Already, List<CPos> Path)>>(move);
			var expected = source.TakeWhile(c => c != destination).ToArray();
			var first = eval(BlockedByActor.All);
			Assert.That(first.Already, Is.EqualTo(count == 0));
			Assert.That(first.Path, Is.EqualTo(expected));
			Assert.That(first.Path, Is.Not.SameAs(source));
			Assert.That(first.Path.Capacity, Is.EqualTo(expected.Length));
			first.Path.Add(CPos.Zero);
			Assert.That(eval(BlockedByActor.None).Path, Is.EqualTo(expected));
		}

		static PathSearch Search()
		{
			var info = new LocomotorInfo();
			Set(info, "TerrainSpeeds", new Dictionary<string, LocomotorInfo.TerrainInfo> { ["plain"] = new(100, 100) });
			var locomotor = Empty<Locomotor>();
			Set(locomotor, "Info", info);
			return PathSearch.ToTargetCellOverGraph(_ => null, locomotor, CPos.Zero, CPos.Zero);
		}

		[Test]
		public void NestedSearchesDoNotShareFrontiersOrRetainOversizedQueues()
		{
			static Primitives.PriorityQueue<GraphConnection, GraphConnection.CostComparer> Queue(PathSearch search)
				=> (Primitives.PriorityQueue<GraphConnection, GraphConnection.CostComparer>)typeof(PathSearch)
					.GetField("openQueue", Fields).GetValue(search);

			using var outer = Search();
			var inner = Search();
			var heap = Queue(inner);
			Assert.That(heap, Is.Not.SameAs(Queue(outer)));
			for (var i = 0; i < 64; i++)
				heap.Add(new GraphConnection(new CPos(i, 1), i));

			inner.Dispose();
			inner.Dispose();
			using var reused = Search();
			Assert.That(Queue(reused), Is.SameAs(heap));
			using var nested = Search();
			Assert.That(Queue(nested), Is.Not.SameAs(heap));
			Assert.That(reused.ExpandAll(), Is.EqualTo(new[] { CPos.Zero }));
			Assert.That(outer.ExpandAll(), Is.EqualTo(new[] { CPos.Zero }));

			for (var i = 0; i < 4096; i++)
				heap.Add(new GraphConnection(new CPos(0, 1), i));

			reused.Dispose();
			using var small = Search();
			Assert.That(Queue(small), Is.Not.SameAs(heap));
			Assert.That(small.ExpandAll(), Is.EqualTo(new[] { CPos.Zero }));
		}

		[Test]
		public void SparseSearchReturnsOnlyClearedTablesAndDetachesDisposedGraphs()
		{
			static Dictionary<CPos, CellInfo> Table(SparsePathGraph graph) =>
				(Dictionary<CPos, CellInfo>)typeof(SparsePathGraph).GetField("info", Fields).GetValue(graph);

			var pos = new CPos(3, 7);
			var visited = new CellInfo(CellStatus.Closed, 12, 34, pos);
			using var outer = new SparsePathGraph(_ => null);
			outer[pos] = visited;
			var inner = new SparsePathGraph(_ => null);
			inner[pos] = visited;
			var table = Table(inner);
			Assert.That(table, Is.Not.SameAs(Table(outer)));
			inner.Dispose();
			inner.Dispose();

			using var reused = new SparsePathGraph(_ => null);
			Assert.That(Table(reused), Is.SameAs(table));
			Assert.That(reused[pos].Status, Is.EqualTo(CellStatus.Unvisited));
			Assert.Throws<ObjectDisposedException>(() => _ = inner[pos]);
			Assert.Throws<ObjectDisposedException>(() => inner[pos] = visited);
			Assert.Throws<ObjectDisposedException>(() => inner.GetConnections(pos, null));
			using var third = new SparsePathGraph(_ => null);
			Assert.That(Table(third), Is.Not.SameAs(table));
			Assert.That(outer[pos], Is.EqualTo(visited));
			table.EnsureCapacity(4097);
			reused.Dispose();
			using var small = new SparsePathGraph(_ => null);
			Assert.That(Table(small), Is.Not.SameAs(table));
		}

		[Test]
		public void SparseSearchBoundsItsInitialHintWithoutLimitingTheSearch()
		{
			Assert.Throws<ArgumentOutOfRangeException>(() => new SparsePathGraph(_ => null, -1));
			using var graph = new SparsePathGraph(_ => null, int.MaxValue);
			for (var i = 0; i < 5000; i++)
				graph[new CPos(i % 100, i / 100)] = new CellInfo(CellStatus.Closed, i, i, CPos.Zero);
			for (var i = 0; i < 5000; i++)
				if (graph[new CPos(i % 100, i / 100)].CostSoFar != i)
					Assert.Fail($"Missing sparse cell {i}");
		}

		sealed class Issuer : IIssueOrder
		{
			public IEnumerable<IOrderTargeter> Orders { get; set; }
			public Order IssueOrder(Actor self, IOrderTargeter order, in Target target, bool queued) => throw new NotSupportedException();
		}

		sealed class Probe : IOrderTargeter
		{
			public string OrderID => "Test";
			public int OrderPriority { get; set; }
			public bool IsQueued => false;
			public Func<Target, bool> Accept;
			public bool CanTarget(Actor self, in Target target, ref TargetModifiers modifiers, ref string cursor)
			{
				if (cursor != null || modifiers != TargetModifiers.ForceMove)
					throw new InvalidOperationException("State leaked between probes.");

				cursor = "valid";
				modifiers = TargetModifiers.None;
				return Accept == null || Accept(target);
			}

			public bool TargetOverridesSelection(Actor self, in Target target, List<Actor> actorsAt, CPos xy, TargetModifiers modifiers)
				=> throw new NotSupportedException();
		}

		static IOrderTargeter Resolve(IIssueOrder[] traits)
		{
			var target = Target.Invalid;
			UnitOrderGenerator.ResolveOrder(traits, null, ref target, default, TargetModifiers.ForceMove, out var match);
			return match.Order;
		}

		[Test]
		public void ReentrantOrderProbesPreservePriorityTiesAndRefreshEveryQuery()
		{
			var first = new Probe { OrderPriority = int.MinValue };
			var second = new Probe { OrderPriority = int.MinValue };
			var nested = new Probe();
			var calls = 0;
			var reject = new Probe
			{
				OrderPriority = int.MaxValue,
				Accept = _ =>
				{
					calls++;
					Assert.That(Resolve(new[] { new Issuer { Orders = new[] { nested } } }), Is.SameAs(nested));
					return false;
				}
			};
			var traits = new[] { new Issuer { Orders = new[] { first, reject } }, new Issuer { Orders = new[] { second } } };
			Assert.That(Resolve(traits), Is.SameAs(first));
			second.OrderPriority++;
			Assert.That(Resolve(traits), Is.SameAs(second));
			Assert.That(calls, Is.EqualTo(2));
			reject.Accept = _ => throw new InvalidOperationException();
			Assert.Throws<InvalidOperationException>(() => Resolve(traits));
			traits[0].Orders = Array.Empty<IOrderTargeter>();
			Assert.That(Resolve(traits), Is.SameAs(second));
		}

		[Test]
		public void FailedActorProbeRetriesTheCellWithCleanModifiers()
		{
			var grid = Empty<MapGrid>();
			Set(grid, "Type", MapGridType.Rectangular);
			Set(grid, "SubCellOffsets", Array.Empty<WVec>());
			var map = Empty<Map>();
			Set(map, "Grid", grid);
			var world = Empty<World>();
			Set(world, "Map", map);
			var actor = Empty<Actor>();
			Set(actor, "World", world);
			var cell = new CPos(3, 5);
			var target = Target.FromPos(WPos.Zero);
			var calls = 0;
			var probe = new Probe { Accept = t => { calls++; return t.TerrainCell == cell; } };
			var issuer = new Issuer { Orders = new[] { probe } };
			var found = UnitOrderGenerator.ResolveOrder(new[] { issuer }, actor, ref target, cell, TargetModifiers.ForceMove, out var match);
			Assert.That(found, Is.True);
			Assert.That(match.Trait, Is.SameAs(issuer));
			Assert.That(match.Cursor, Is.EqualTo("valid"));
			Assert.That(target.TerrainCell, Is.EqualTo(cell));
			Assert.That(calls, Is.EqualTo(2));
		}

		[Test]
		public void WarmedSelectionAvoidsPerTargeterSortAllocations()
		{
			var probes = Enumerable.Range(0, 8).Select(i => new Probe { OrderPriority = i }).ToArray();
			var traits = new[] { new Issuer { Orders = probes } };
			Assert.That(Resolve(traits), Is.SameAs(probes[^1]));
			var before = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < 1024; i++)
				Resolve(traits);

			var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
			TestContext.WriteLine($"1024 warmed order queries with 8 targeters allocated {allocated} bytes.");
			Assert.That(allocated, Is.LessThan(192 * 1024));
		}
	}
}

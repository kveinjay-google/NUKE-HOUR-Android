// Copyright (c) The OpenRA Developers and Contributors
// This file is part of OpenRA, licensed under the GNU General Public License v3.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using OpenRA.Mods.Common.Pathfinder;
using OpenRA.Mods.Common.Saves;
using OpenRA.Mods.Common.Traits;
using OpenRA.Saves;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class PathSearchReuseTest
	{
		const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
		static T Empty<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
		static void Set(object target, string name, object value) => target.GetType().GetField(name, Fields).SetValue(target, value);

		static Map CreateMap(MapGridType type, int size)
		{
			var grid = Empty<MapGrid>();
			Set(grid, "Type", type);
			var map = Empty<Map>();
			Set(map, "Grid", grid);
			Set(map, "<MapSize>k__BackingField", new int2(size, size));
			return map;
		}

		// Only replace the world loader. Use the actual movement costs, graph and priority queue.
		static (World World, Locomotor Locomotor) CreateWorld()
		{
			var map = CreateMap(MapGridType.Rectangular, 32);
			Set(map, "<Tiles>k__BackingField", new CellLayer<TerrainTile>(map));
			var world = Empty<World>();
			var actorMap = Empty<ActorMap>();
			actorMap.CustomMovementLayers = new ICustomMovementLayer[] { null };
			Set(world, "ActorMap", actorMap);
			Set(world, "Map", map);
			var info = new LocomotorInfo();
			Set(info, "UseMapTerrainBounds", true);
			Set(info, "TerrainSpeeds", new Dictionary<string, LocomotorInfo.TerrainInfo> { ["plain"] = new(100, 100) });
			var locomotor = Empty<Locomotor>();
			var costs = new CellLayer<short>(map);
			costs.Clear(100);
			Set(locomotor, "Info", info);
			Set(locomotor, "world", world);
			Set(locomotor, "cellsCost", new[] { costs });
			return (world, locomotor);
		}

		[TestCase(MapGridType.Rectangular, 1, 1)]
		[TestCase(MapGridType.Rectangular, 16, 3)]
		[TestCase(MapGridType.RectangularIsometric, 16, 32)]
		[TestCase(MapGridType.RectangularIsometric, 16, 33)]
		[TestCase(MapGridType.RectangularIsometric, 192, 4097)]
		public void ReusedLayersRestoreAllFieldsAcrossSparseAndBulkClears(MapGridType type, int size, int writes)
		{
			var pool = new CellInfoLayerPool(CreateMap(type, size));
			var cells = Enumerable.Range(0, writes).Select(i => new MPos(i % size, i / size).ToCPos(type)).ToArray();
			var marker = new CellInfo(CellStatus.Closed, 30, 40, new CPos(1, 2, 4));
			using var otherLease = pool.Get();
			var other = otherLease.GetLayer();
			other[cells[0]] = marker;
			var lease = pool.Get();
			var layer = lease.GetLayer();
			foreach (var cell in cells)
			{
				layer[cell] = new CellInfo(CellStatus.Open, 100, 120, cell);
				layer[cell] = marker;
			}

			if (writes == 3)
			{
				layer[cells[0]] = default;
				layer[cells[0]] = marker;
			}

			lease.Dispose();
			lease.Dispose();

			using (var next = pool.Get())
			{
				var reused = next.GetLayer();
				Assert.That(reused, Is.SameAs(layer));
				Assert.That(cells.Select(c => reused[c]), Is.All.EqualTo(default(CellInfo)));
				Assert.That(next.GetLayer(), Is.Not.SameAs(layer));
				reused[cells[0]] = marker;
			}

			using var last = pool.Get();
			var rented = new[] { last.GetLayer(), last.GetLayer() };
			Assert.That(rented, Does.Contain(layer));
			Assert.That(layer[cells[0]], Is.EqualTo(default(CellInfo)));
			Assert.That(other[cells[0]], Is.EqualTo(marker));
		}

		sealed class TestLayer : ICustomMovementLayer
		{
			public byte Index => 1;
			public bool InteractsWithDefaultLayer => true;
			public bool ReturnToGroundLayerOnIdle => false;
			public bool EnabledForLocomotor(LocomotorInfo li) => true;
			public short EntryMovementCost(LocomotorInfo li, CPos cell) => 7;
			public short ExitMovementCost(LocomotorInfo li, CPos cell) => 9;
			public byte GetTerrainIndex(CPos cell) => 0;
			public WPos CenterOfCell(CPos cell) => default;
		}

		[Test]
		public void MovementLayersShareCoordinatesWithoutSharingState()
		{
			var (world, locomotor) = CreateWorld();
			((ActorMap)world.ActorMap).CustomMovementLayers = new ICustomMovementLayer[] { null, new TestLayer() };
			var costs = new CellLayer<short>(world.Map);
			costs.Clear(100);
			Set(locomotor, "cellsCost", new[] { costs, costs });
			var ground = new CPos(3, 3);
			var upper = new CPos(3, 3, 1);
			foreach (var source in new[] { ground, upper, ground })
			{
				var target = source == ground ? upper : ground;
				using var search = PathSearch.ToTargetCell(world, locomotor, null, new[] { source }, target, BlockedByActor.None, 100);
				Assert.That(search.Graph[target], Is.EqualTo(default(CellInfo)));
				Assert.That(search.FindPath(), Is.EqualTo(new[] { target, source }));
				Assert.That(search.Graph[target].CostSoFar, Is.EqualTo(source == ground ? 7 : 9));
			}
		}

		[TestCase(false)]
		[TestCase(true)]
		public void OnlyTheExpansionBufferIsReusedAndNeighborOrderIsStable(bool useGrid)
		{
			var (world, locomotor) = CreateWorld();
			var source = new CPos(3, 3);
			var right = new CPos(4, 3);
			Grid? grid = useGrid ? new Grid(CPos.Zero, new CPos(8, 8), true) : null;
			using var search = PathSearch.ToTargetCell(world, locomotor, null, new[] { source }, right,
				BlockedByActor.None, 100, laneBias: false, grid: grid);
			var graph = (DensePathGraph)search.Graph;
			var owned = search.Graph.GetConnections(source, search.TargetPredicate);
			var scratch = graph.GetConnections(source, search.TargetPredicate, null);
			Assert.That(scratch, Is.EqualTo(owned));
			graph[right] = new CellInfo(CellStatus.Open, 100, 100, source);
			var next = graph.GetConnections(right, search.TargetPredicate, scratch);
			Assert.That(next, Is.SameAs(scratch));
			Assert.That(next.Select(c => c.Destination), Is.EqualTo(new[] { new CPos(5, 2), new CPos(5, 3), new CPos(5, 4) }));
			Assert.That(next.Select(c => c.Cost), Is.EqualTo(new[] { 141, 100, 141 }));
			Assert.That(search.Graph.GetConnections(right, search.TargetPredicate), Is.Not.SameAs(owned));
			Assert.That(owned.Select(c => c.Destination), Is.EqualTo(CVec.Directions.Select(d => source + d)));
		}

		[Test]
		public void ReentrantHeuristicCannotOverwriteOuterEnumeration()
		{
			var (world, locomotor) = CreateWorld();
			var a = new CPos(4, 4);
			var b = new CPos(24, 24);
			PathSearch current = null;
			var entered = false;
			int Heuristic(CPos cell, bool accessible)
			{
				if (accessible && !entered)
				{
					entered = true;
					Assert.That(current.ExpandToTarget(), Is.True);
				}

				return 0;
			}

			using var search = PathSearch.ToTargetCell(world, locomotor, null, new[] { a, b }, a,
				BlockedByActor.None, 100, heuristic: Heuristic);
			current = search;
			search.TargetPredicate = _ => true;
			Assert.That(search.ExpandToTarget(), Is.True);
			Assert.That(entered, Is.True);
			foreach (var source in new[] { a, b })
				Assert.That(CVec.Directions.Select(d => search.Graph[source + d].PreviousNode), Is.All.EqualTo(source));

			Assert.That(search.ExpandAll(), Has.Count.EqualTo(32 * 32 - 2));
		}

		[Test]
		public void BidirectionalAndRepeatedSingleSearchesPreservePathAndSparseEdges()
		{
			var (world, locomotor) = CreateWorld();
			var path = Enumerable.Range(2, 13).Select(x => new CPos(x, 7)).ToArray();
			var a = path[0];
			var b = path[path.Length - 1];
			PathSearch Search(CPos from, CPos to) => PathSearch.ToTargetCell(world, locomotor, null,
				new[] { from }, to, BlockedByActor.None, 100, laneBias: false);
			using (var first = Search(a, b))
			using (var second = Search(b, a))
				Assert.That(PathSearch.FindBidiPath(first, second), Is.EqualTo(path));

			using (var repeated = Search(a, b))
				Assert.That(repeated.FindPath(), Is.EqualTo(path.Reverse()));

			var edges = new List<GraphConnection> { new GraphConnection(b, 1200) };
			using var sparse = PathSearch.ToTargetCellOverGraph(c => c == a ? edges : null, locomotor, a, b);
			Assert.That(sparse.FindPath(), Is.EqualTo(new[] { b, a }));
			Assert.That(edges.Single().Destination, Is.EqualTo(b));
		}

		[Test]
		public void DenseExpansionDoesNotAllocateAListPerCell()
		{
			var (world, locomotor) = CreateWorld();
			PathSearch Search() => PathSearch.ToTargetCellByPredicate(world, locomotor, null, new[] { CPos.Zero },
				_ => false, BlockedByActor.None, laneBias: false);
			using (var warm = Search())
				Assert.That(warm.ExpandAll(), Has.Count.EqualTo(32 * 32));

			using var search = Search();
			var before = GC.GetAllocatedBytesForCurrentThread();
			var found = search.ExpandToTarget();
			var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
			Assert.That(found, Is.False);
			Assert.That(search.Graph[new CPos(31, 31)].Status, Is.EqualTo(CellStatus.Closed));
			TestContext.WriteLine($"1024 dense expansions allocated {allocated} bytes including queue growth.");
			Assert.That(allocated, Is.LessThan(16 * 1024));
		}

		[Test]
		public void RepeatedEstimatesReuseSearchLocalStateAcrossDifferentTargets()
		{
			var (_, locomotor) = CreateWorld();
			var finder = Empty<HierarchicalPathFinder>();
			var points = Enumerable.Range(0, 4).Select(i => new CPos(5 + 10 * i, 5)).ToArray();
			var estimator = PathSearch.DefaultCostEstimator(locomotor);
			var gridType = typeof(HierarchicalPathFinder).GetNestedType("GridInfo", BindingFlags.NonPublic);
			var grids = Array.CreateInstance(gridType, points.Length);
			for (var i = 0; i < points.Length; i++)
				grids.SetValue(Activator.CreateInstance(gridType, new CPos?[] { points[i] }, new Dictionary<CPos, CPos>()), i);

			Set(finder, "gridInfos", grids);
			Set(finder, "gridXs", points.Length);
			Set(finder, "mapBounds", new OpenRA.Mods.Common.Pathfinder.Grid(CPos.Zero, new CPos(40, 10), false));
			Set(finder, "costEstimator", estimator);
			var create = typeof(HierarchicalPathFinder).GetMethod("Heuristic", Fields)
				.CreateDelegate<Func<PathSearch, int, HashSet<CPos>, List<CPos>, Func<CPos, bool, int>>>(finder);
			List<GraphConnection> Edges(CPos from) => points.Where(p => Math.Abs(p.X - from.X) == 10)
				.Select(p => new GraphConnection(p, estimator(from, p))).ToList();
			using var forward = PathSearch.ToTargetCellOverGraph(Edges, locomotor, points[0], points[0]);
			using var backward = PathSearch.ToTargetCellOverGraph(Edges, locomotor, points[3], points[3]);
			var fromLeft = create(forward, 4, null, null);
			var fromRight = create(backward, 4, null, null);
			for (var i = 0; i < points.Length; i++)
			{
				Assert.That(fromLeft(points[i], true), Is.EqualTo(i * 1000));
				Assert.That(fromRight(points[3 - i], true), Is.EqualTo(i * 1000));
				Assert.That(forward.TargetPredicate(points[i]), Is.True);
				Assert.That(backward.TargetPredicate(points[3 - i]), Is.True);
			}

			var sum = 0;
			var before = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < 4096; i++)
			{
				var cell = points[i % points.Length];
				sum += fromLeft(cell, true) + fromRight(cell, true);
			}

			var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
			TestContext.WriteLine($"8192 cached estimates allocated {bytes} bytes.");
			Assert.That(sum, Is.EqualTo(4096 * 3000));
			Assert.That(bytes, Is.LessThan(1024));
		}

		[Test]
		public void SavedHeuristicRoundTripsWithoutSearchBuffers()
		{
			var (world, locomotor) = CreateWorld();
			var codec = new SnapshotGraphCodec(GameSaveSnapshotRegistry.Create());
			var roots = new Dictionary<string, object> { ["estimate"] = PathSearch.DefaultCostEstimator(locomotor) };
			var bytes = codec.Capture(roots);
			var destination = new CPos(4, 3);
			using (var search = PathSearch.ToTargetCell(world, locomotor, null, new[] { CPos.Zero }, destination, BlockedByActor.None, 100))
				Assert.That(search.FindPath()[0], Is.EqualTo(destination));

			Assert.That(codec.Capture(roots), Is.EqualTo(bytes));
			var restored = (Func<CPos, CPos, int>)codec.Restore(bytes)["estimate"];
			Assert.That(restored(CPos.Zero, destination), Is.EqualTo(523));
		}
	}
}

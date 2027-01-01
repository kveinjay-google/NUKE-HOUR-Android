// Copyright (c) The OpenRA Developers and Contributors
// This file is part of OpenRA, licensed under the GNU General Public License v3.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Pathfinder;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class SiegeApproachTest
	{
		[Test]
		public void TemporaryConnectionsBelongToOneSearchUntilBothDirectionsFinish()
		{
			var root = new CPos(3, 1);
			var other = new CPos(4, 2);
			var from = new CPos(9, 4);
			var graph = new Dictionary<CPos, List<GraphConnection>>
			{
				[root] = new() { new(other, 9) },
				[other] = new() { new(root, 8) }
			};
			var type = typeof(HierarchicalPathFinder).GetNestedType("AbstractGraphWithInsertedEdges", BindingFlags.NonPublic);
			var ctor = type.GetConstructors().Single();
			IDisposable Overlay(int count)
			{
				var sources = Enumerable.Repeat(new GraphEdge(from, root, 0), count).ToList();
				Func<CPos, CPos, int> cost = (a, b) => 1;
				return (IDisposable)ctor.Invoke(new object[] { graph, sources, null, cost });
			}

			Func<CPos, List<GraphConnection>> Edges(IDisposable obj) =>
				type.GetMethod("GetConnections").CreateDelegate<Func<CPos, List<GraphConnection>>>(obj);
			using var outer = Overlay(2);
			var readOuter = Edges(outer);
			var outerEdges = readOuter(root).ToArray();
			var first = Overlay(1);
			var read = Edges(first);
			var rented = new[] { read(root), read(other), read(from) };
			Assert.That(rented.Distinct().Count(), Is.EqualTo(3));
			first.Dispose();
			first.Dispose();
			Assert.Throws<ObjectDisposedException>(() => read(root));

			using var second = Overlay(1);
			var next = Edges(second);
			foreach (var list in new[] { next(root), next(other), next(from) })
				Assert.That(rented.Any(r => ReferenceEquals(r, list)), Is.True);
			Assert.That(next(root).Select(e => e.Destination), Is.EqualTo(new[] { other, from }));
			Assert.That(next(from).Select(e => e.Destination), Is.EqualTo(new[] { other, root }));
			using var nested = Overlay(3);
			Assert.That(Edges(nested)(root), Is.Not.SameAs(next(root)));
			Assert.That(next(root).Count, Is.EqualTo(2));
			Assert.That(readOuter(root), Is.EqualTo(outerEdges));
			Assert.That(graph[root].Single().Destination, Is.EqualTo(other));
			using var large = Overlay(160);
			var oversized = Edges(large)(root);
			large.Dispose();
			using var small = Overlay(1);
			var readSmall = Edges(small);
			foreach (var key in new[] { root, other, from })
				Assert.That(readSmall(key), Is.Not.SameAs(oversized));
		}

		[Test]
		public void TemporaryEdgeTablesHaveSeparateLifetimesAndDropOversizedStorage()
		{
			var cell = new CPos(2, 4);
			var graph = new Dictionary<CPos, List<GraphConnection>> { [cell] = new() };
			var type = typeof(HierarchicalPathFinder).GetNestedType("AbstractGraphWithInsertedEdges", BindingFlags.NonPublic);
			var ctor = type.GetConstructors().Single();
			IDisposable Overlay(int count)
			{
				var sources = Enumerable.Range(0, count).Select(i => new GraphEdge(new CPos(8, i), cell, 0)).ToList();
				Func<CPos, CPos, int> cost = (a, b) => 1;
				return (IDisposable)ctor.Invoke(new object[] { graph, sources, null, cost });
			}

			Dictionary<CPos, List<GraphConnection>> Table(IDisposable obj) =>
				(Dictionary<CPos, List<GraphConnection>>)type.GetField("changedEdges", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(obj);

			using var outer = Overlay(2);
			var first = Overlay(1);
			var table = Table(first);
			first.Dispose();
			Assert.That(table.Count, Is.Zero);
			Assert.That(Table(first), Is.Null);
			using var empty = Overlay(0);
			Assert.That(Table(empty), Is.SameAs(table));
			Assert.That(Table(outer)[cell].Count, Is.EqualTo(2));
			var large = Overlay(600);
			var largeTable = Table(large);
			Assert.That(largeTable.Count, Is.EqualTo(601));
			large.Dispose();
			using var small = Overlay(1);
			Assert.That(Table(small), Is.Not.SameAs(largeTable));
			Assert.That(Table(small).Count, Is.EqualTo(2));
			Assert.That(graph[cell].Count, Is.Zero);
		}

		[Test]
		public void AttackAnnulusMatchesBothOriginalRangeChecks()
		{
			var inside = typeof(MoveWithinRange).GetMethod("InsideAttackAnnulus", BindingFlags.NonPublic | BindingFlags.Static)
				.CreateDelegate<Func<WPos, WPos[], WDist, WDist, bool>>();
			var near = new WPos(3, 4, -9000);
			var far = new WPos(6, 8, 400);
			var sets = new[] { Array.Empty<WPos>(), new[] { near }, new[] { far }, new[] { far, near }, new[] { near, far, WPos.Zero } };
			var limits = new[] { 0, 4, 5, -5, 10, 11, int.MaxValue, int.MinValue };
			foreach (var positions in sets)
				foreach (var origin in new[] { WPos.Zero, new WPos(0, 1, 1024), new WPos(int.MinValue, 0, 1) })
					foreach (var min in limits)
						foreach (var max in limits)
						{
							var minimum = new WDist(min);
							var maximum = new WDist(max);
							bool InRange(WDist range) => positions.Any(p => (p - origin).HorizontalLengthSquared <= range.LengthSquared);
							Assert.That(inside(origin, positions, minimum, maximum), Is.EqualTo(InRange(maximum) && !InRange(minimum)));
						}
		}

		// Reproduce the former lazy overlay as an independent reference for edge order, costs and duplicates.
		static Dictionary<CPos, IEnumerable<GraphConnection>> Original(Dictionary<CPos, List<GraphConnection>> graph,
			IEnumerable<GraphEdge> additions, Func<CPos, CPos, int> cost)
		{
			var changed = new Dictionary<CPos, IEnumerable<GraphConnection>>();
			foreach (var edge in additions)
			{
				var a = edge.Source;
				var b = edge.Destination;
				var links = graph.GetValueOrDefault(b) ?? new List<GraphConnection>();
				changed[a] = links.Select(c => new GraphConnection(c.Destination, cost(a, c.Destination)))
					.Append(new GraphConnection(b, cost(a, b)));
				changed[b] = (changed.TryGetValue(b, out var tail) ? tail : links).Append(new GraphConnection(a, cost(b, a)));
				foreach (var link in links)
				{
					var p = link.Destination;
					changed[p] = (changed.TryGetValue(p, out var prior) ? prior : graph[p]).Append(new GraphConnection(a, cost(p, a)));
				}
			}

			return changed;
		}

		[TestCase(0, false)]
		[TestCase(1, true)]
		[TestCase(256, false)]
		[TestCase(256, true)]
		public void OverlappingSourcesMatchOldGraphWithoutMutatingSharedEdges(int count, bool withTarget)
		{
			var a = new CPos(1, 1);
			var b = new CPos(2, 2);
			var c = new CPos(3, 3);
			var isolated = new CPos(4, 4);
			var graph = new Dictionary<CPos, List<GraphConnection>>
			{
				[a] = new() { new(b, 7), new(c, 3) },
				[b] = new() { new(a, 8), new(c, 5) },
				[c] = new() { new(a, 2), new(b, 9) }
			};
			var original = graph.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray());
			Func<CPos, CPos, int> cost = (x, y) => 2 * x.X + y.Y;
			var sources = Enumerable.Range(0, count).Select(i =>
				new GraphEdge(new CPos(10 + i % 32, 12), i % 5 == 0 ? isolated : i % 2 == 0 ? a : b, 0)).ToList();
			GraphEdge? target = withTarget ? new GraphEdge(new CPos(10, 12), c, 0) : null;
			var expected = Original(graph, withTarget ? sources.Append(target.Value) : sources, cost);
			var type = typeof(HierarchicalPathFinder).GetNestedType("AbstractGraphWithInsertedEdges", BindingFlags.NonPublic);
			using var overlay = (IDisposable)type.GetConstructors().Single().Invoke(new object[] { graph, sources, target, cost });
			var get = type.GetMethod("GetConnections").CreateDelegate<Func<CPos, List<GraphConnection>>>(overlay);
			foreach (var p in graph.Keys.Concat(expected.Keys).Append(CPos.Zero).Distinct())
			{
				IEnumerable<GraphConnection> edges = expected.TryGetValue(p, out var changed) ? changed :
					graph.GetValueOrDefault(p) ?? new List<GraphConnection>();
				Assert.That(get(p), Is.EqualTo(edges.ToArray()));
				if (expected.ContainsKey(p))
					Assert.That(get(p), Is.SameAs(get(p)));
			}

			foreach (var pair in original)
				Assert.That(graph[pair.Key], Is.EqualTo(pair.Value));
			Assert.That(graph.Count, Is.EqualTo(original.Count));
		}
	}
}

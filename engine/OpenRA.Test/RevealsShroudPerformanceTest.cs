#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class RevealsShroudPerformanceTest
	{
		const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

		sealed class Modifier : IRevealsShroudModifier
		{
			public int Value = 100;
			public int Reads;
			public Action OnRead;

			int IRevealsShroudModifier.GetRevealsShroudModifier()
			{
				Reads++;
				OnRead?.Invoke();
				return Value;
			}
		}

		static RevealsShroud Create(int range, params Modifier[] modifiers)
		{
			var world = (World)RuntimeHelpers.GetUninitializedObject(typeof(World));
			var traits = typeof(World).GetField("TraitDict", Private);
			traits.SetValue(world, Activator.CreateInstance(traits.FieldType, true));
			var actor = (Actor)RuntimeHelpers.GetUninitializedObject(typeof(Actor));
			typeof(Actor).GetField(nameof(Actor.World)).SetValue(actor, world);
			foreach (var modifier in modifiers)
				actor.AddTrait(modifier);

			var info = new RevealsShroudInfo();
			typeof(AffectsShroudInfo).GetField(nameof(info.Range)).SetValue(info, new WDist(range));
			var reveal = new RevealsShroud(info);
			((INotifyCreated)reveal).Created(actor);
			return reveal;
		}

		sealed class FootprintFixture
		{
			public readonly Map Map = (Map)RuntimeHelpers.GetUninitializedObject(typeof(Map));
			readonly Actor actor = (Actor)RuntimeHelpers.GetUninitializedObject(typeof(Actor));
			readonly Mobile mobile = (Mobile)RuntimeHelpers.GetUninitializedObject(typeof(Mobile));
			readonly LocomotorInfo locomotor = new();
			readonly Func<Actor, PPos[]> project;
			readonly RevealsShroud reveal;
			readonly WDist min, max;
			readonly int heightDelta;

			static void Set(object target, string field, object value) =>
				target.GetType().GetField(field, Private | BindingFlags.Public).SetValue(target, value);

			public FootprintFixture(MapGridType type, int range = 8192, int minimum = 0, int delta = -1, int search = 16, int width = 64, int height = 64)
			{
				Set(Map, "Grid", new MapGrid(new MiniYaml(null, new[]
				{
					new MiniYamlNode("Type", type.ToString()),
					new MiniYamlNode("MaximumTileSearchRange", search.ToString(System.Globalization.CultureInfo.InvariantCulture)),
				})));
				Set(Map, "<MapSize>k__BackingField", new int2(width, height));
				Set(Map, "<Tiles>k__BackingField", new CellLayer<TerrainTile>(Map));
				Set(Map, "<Height>k__BackingField", new CellLayer<byte>(Map));
				Set(Map, "<Ramp>k__BackingField", new CellLayer<byte>(Map));
				Set(Map, "projectedHeight", new CellLayer<byte>(Map));
				var world = (World)RuntimeHelpers.GetUninitializedObject(typeof(World));
				Set(world, "Map", Map);
				Set(actor, "World", world);
				Set(actor, "<OccupiesSpace>k__BackingField", mobile);
				var info = new MobileInfo();
				Set(info, "<LocomotorInfo>k__BackingField", locomotor);
				Set(mobile, "Info", info);
				min = new WDist(minimum);
				max = new WDist(range);
				heightDelta = delta;
				reveal = Create(range);
				Set(reveal.Info, "MinRange", min);
				Set(reveal.Info, "MaxHeightDelta", delta);
				project = typeof(AffectsShroud).GetMethod("ProjectedCells", Private).CreateDelegate<Func<Actor, PPos[]>>(reveal);
			}

			public void Position(CPos from, CPos to, bool shares = false)
			{
				Set(locomotor, "SharesCell", shares);
				Set(mobile, "<FromCell>k__BackingField", from);
				Set(mobile, "<ToCell>k__BackingField", to);
			}

			public PPos[] Project() => project(actor);

			public Shroud MakeShroud() => new Shroud(actor, new ShroudInfo());

			public Player MakePlayer()
			{
				var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
				Set(player, "Shroud", MakeShroud());
				return player;
			}

			public Action StartRefresh(Player owner, Player ally, Player enemy)
			{
				owner.AlliedPlayersMask = ally.PlayerMask = new OpenRA.Primitives.LongBitSet<PlayerBitMask>("Multi3");
				owner.EnemyPlayersMask = enemy.PlayerMask = new OpenRA.Primitives.LongBitSet<PlayerBitMask>("Multi2");
				Set(actor, "<Owner>k__BackingField", owner);
				actor.World.Players = new[] { ally, owner, enemy };
				var update = typeof(AffectsShroud).GetMethod("UpdateShroudCells", Private).CreateDelegate<Action<Actor>>(reveal);
				return () => update(actor);
			}

			public PPos[] Source(Player player)
			{
				var sources = (System.Collections.IDictionary)typeof(Shroud).GetField("sources", Private).GetValue(player.Shroud);
				var source = sources[reveal];
				return source == null ? null : (PPos[])source.GetType().GetField("ProjectedCells").GetValue(source);
			}

			public void Compare()
			{
				var expected = new HashSet<PPos>();
				foreach (var cell in mobile.OccupiedCells())
					expected.UnionWith(Shroud.ProjectedCellsInRange(Map, Map.CenterOfCell(cell.Item1), min, max, heightDelta));

				var actual = Project();
				Assert.That(actual.AsSpan().SequenceEqual(expected.ToArray()), Is.True,
					$"{Map.Grid.Type} {mobile.FromCell} to {mobile.ToCell}, range {max.Length}, expected {expected.Count}, got {actual.Length}");
			}
		}

		[TestCase(MapGridType.Rectangular)]
		[TestCase(MapGridType.RectangularIsometric)]
		public void FootprintMatchesOrderedUnionOnBothRowParitiesAndMapEdges(MapGridType type)
		{
			foreach (var range in new[] { 1024, 4096, 8192, 12288, 13312, 6531 })
			{
				var f = new FootprintFixture(type, range);
				foreach (var uv in new[] { new MPos(0, 0), new MPos(63, 63), new MPos(0, 63), new MPos(63, 0),
					new MPos(15, 33), new MPos(24, 32), new MPos(1, 7), new MPos(62, 62), new MPos(0, 0) })
				{
					var from = uv.ToCPos(type);
					for (var dx = -1; dx <= 1; dx++)
						for (var dy = -1; dy <= 1; dy++)
						{
							var to = from + new CVec(dx, dy);
							f.Position(from, to);
							f.Compare();
							if (type == MapGridType.RectangularIsometric && f.Map.Tiles.Contains(from) && f.Map.Tiles.Contains(to))
							{
								f.Map.Height[from] = f.Map.Height[to] = 3;
								f.Compare();
								f.Map.Height[from] = f.Map.Height[to] = 0;
							}

							f.Position(from, to, true);
							f.Compare();
						}
				}

				f.Position(new CPos(2044, 2039), new CPos(2045, 2040));
				f.Compare();
				f.Position(new CPos(10, 5, 2), new CPos(40, 12, 2));
				f.Compare();
			}
		}

		[TestCase(MapGridType.Rectangular)]
		[TestCase(MapGridType.RectangularIsometric)]
		public void CachedFootprintsClipToEachTileLayerWithoutMirroringNegativeColumns(MapGridType type)
		{
			foreach (var (width, height) in new[] { (64, 64), (5, 3), (1, 1), (64, 64) })
			{
				var f = new FootprintFixture(type, 4096, width: width, height: height);
				foreach (var uv in new[] { new MPos(0, 0), new MPos(0, 1), new MPos(width - 1, 0),
					new MPos(width - 1, height - 1), new MPos(4, 1), new MPos(22, 33) })
				{
					var from = uv.ToCPos(type);
					foreach (var step in new[] { CVec.Zero, new CVec(1, 0), new CVec(-1, 0), new CVec(0, 1), new CVec(0, -1) })
					{
						f.Position(from, from + step);
						f.Compare();
					}
				}

				if (type == MapGridType.RectangularIsometric)
				{
					f.Map.Height[CPos.Zero] = 9;
					f.Position(CPos.Zero, CPos.Zero);
					f.Compare();
				}
			}
		}

		[TestCase(0, 9)]
		[TestCase(1, 0)]
		public void ClippedIsometricFootprintsStillUseTheFastPath(int row, int height)
		{
			var grid = MapGridType.RectangularIsometric;
			var f = new FootprintFixture(grid, 4096, width: 1, height: row + 1);
			var pos = new MPos(0, row).ToCPos(grid);
			f.Map.Height[pos] = (byte)height;
			var range = new WDist(4096);
			Assert.That(Shroud.TryProjectAdjacentCells(f.Map, pos, pos, range, out var cells), Is.True);
			Assert.That(cells, Is.EqualTo(Shroud.ProjectedCellsInRange(f.Map, pos, range).ToArray()));
		}

		[TestCase(Shroud.SourceType.Visibility, "visibleCount")]
		[TestCase(Shroud.SourceType.PassiveVisibility, "passiveVisibleCount")]
		[TestCase(Shroud.SourceType.Shroud, "generatedShroudCount")]
		public void SourceUpdatesCountOverlapsAndIgnoreOutOfBoundsCells(Shroud.SourceType type, string field)
		{
			var f = new FootprintFixture(MapGridType.RectangularIsometric);
			f.Map.Bounds = new OpenRA.Primitives.Rectangle(2, 3, 4, 5);
			var shroud = f.MakeShroud();
			T Read<T>(string name) => (T)typeof(Shroud).GetField(name, Private).GetValue(shroud);
			var counts = Read<ProjectedCellLayer<short>>(field);
			var touched = Read<ProjectedCellLayer<bool>>("touched");
			var explored = Read<ProjectedCellLayer<bool>>("explored");
			var a = new object();
			var b = new object();
			var first = new PPos(2, 3);
			var last = new PPos(5, 7);
			var outside = new[] { new PPos(1, 3), new PPos(2, 2), new PPos(6, 7), new PPos(5, 8) };
			((ITick)shroud).Tick(null);
			shroud.AddSource(a, type, outside);
			shroud.RemoveSource(a);
			Assert.That(Read<bool>("anyCellTouched"), Is.False);
			Assert.That(Read<bool>("shroudGenerationEnabled") || Read<bool>("passiveVisibilityEnabled"), Is.False);

			shroud.AddSource(a, type, new[] { first, first, last, outside[0] });
			shroud.AddSource(b, type, new[] { first, last });
			Assert.That(Read<bool>("anyCellTouched"), Is.True);
			Assert.That(Read<bool>("shroudGenerationEnabled"), Is.EqualTo(type == Shroud.SourceType.Shroud));
			Assert.That(Read<bool>("passiveVisibilityEnabled"), Is.EqualTo(type == Shroud.SourceType.PassiveVisibility));
			Assert.That(counts[first], Is.EqualTo(3));
			Assert.That(counts[last], Is.EqualTo(2));
			Assert.Throws<InvalidOperationException>(() => shroud.AddSource(a, type, new[] { first }));
			shroud.RemoveSource(a);
			shroud.RemoveSource(a);
			Assert.That(counts[first], Is.EqualTo(1));
			Assert.That(counts[last], Is.EqualTo(1));
			touched.SetAll(false);
			shroud.RemoveSource(b);
			Assert.That(counts.All(c => c == 0), Is.True);
			Assert.That(touched[first] && touched[last], Is.True);
			Assert.That(explored[first], Is.EqualTo(type != Shroud.SourceType.Shroud));
			foreach (var cell in outside)
				Assert.That(touched[cell] || explored[cell], Is.False);
		}

		[TestCase(0, -1)]
		[TestCase(1024, -1)]
		[TestCase(0, 0)]
		public void FootprintReadsLiveHeightAndRampsAndKeepsEarlierSourceArrays(int min, int delta)
		{
			var f = new FootprintFixture(MapGridType.RectangularIsometric, 8192, min, delta);
			var from = new CPos(26, 6);
			var to = from + new CVec(0, 1);
			f.Position(from, to);
			var first = f.Project();
			var original = first.ToArray();
			foreach (var height in new byte[] { 0, 2, 3, 4, 8, 0 })
				foreach (var ramp in new byte[] { 0, 1, 7, 0 })
				{
					f.Map.Height[from] = height;
					f.Map.Height[to] = height;
					f.Map.Ramp[to] = ramp;
					f.Compare();
					f.Map.Height[to] = 0;
					f.Compare();
				}

			Assert.That(first, Is.EqualTo(original));
			if (first.Length > 0)
				Assert.That(f.Project(), Is.Not.SameAs(first));
		}

		[TestCase(MapGridType.Rectangular, 0, 0)]
		[TestCase(MapGridType.Rectangular, 32, 32)]
		[TestCase(MapGridType.RectangularIsometric, 0, 1)]
		[TestCase(MapGridType.RectangularIsometric, 32, 33)]
		public void RefreshSharesOnlyAnExactOrderedFootprint(MapGridType grid, int u, int v)
		{
			var f = new FootprintFixture(grid);
			var shroud = f.MakeShroud();
			var ally = f.MakeShroud();
			var key = new object();
			var from = new MPos(u, v).ToCPos(grid);
			var to = from + new CVec(1, 0);
			var range = new WDist(8192);
			f.Position(from, to);
			var snapshot = f.Project();
			var expected = snapshot.ToArray();
			Assert.That(snapshot.Length, Is.GreaterThan(2));

			PPos[] Refresh(Shroud owner, object source)
			{
				Assert.That(Shroud.TryReprojectAdjacentCells(f.Map, from, to, range, owner, source, out var cells), Is.True);
				return cells;
			}

			shroud.AddSource(key, Shroud.SourceType.Visibility, snapshot);
			ally.AddSource(key, Shroud.SourceType.Visibility, snapshot);
			Assert.That(Refresh(shroud, key), Is.SameAs(snapshot));
			Assert.That(Refresh(shroud, new object()), Is.Not.SameAs(snapshot));
			Assert.That(Refresh(shroud, null), Is.Not.SameAs(snapshot));
			var other = new FootprintFixture(grid);
			Assert.That(Shroud.TryReprojectAdjacentCells(other.Map, from, to, range, shroud, key, out var independent), Is.True);
			Assert.That(independent, Is.EqualTo(snapshot));
			Assert.That(independent, Is.Not.SameAs(snapshot));
			Assert.That(f.Project(), Is.Not.SameAs(snapshot));
			shroud.RemoveSource(key);
			Assert.That(Refresh(shroud, key), Is.Not.SameAs(snapshot));

			var reordered = snapshot.ToArray();
			(reordered[^2], reordered[^1]) = (reordered[^1], reordered[^2]);
			foreach (var old in new[] { reordered, snapshot[..^1], snapshot.Append(snapshot[0]).ToArray(), Array.Empty<PPos>() })
			{
				shroud.AddSource(key, Shroud.SourceType.Visibility, old);
				var result = Refresh(shroud, key);
				Assert.That(result, Is.Not.SameAs(old));
				Assert.That(result, Is.EqualTo(expected));
				shroud.RemoveSource(key);
			}

			Assert.That(Refresh(ally, key), Is.SameAs(snapshot));
			Assert.That(snapshot, Is.EqualTo(expected));
			ally.RemoveSource(key);
		}

		[Test]
		public void FootprintRefreshChecksHeightRangeAndSearchLimitBeforeReuse()
		{
			var f = new FootprintFixture(MapGridType.RectangularIsometric);
			var from = new MPos(28, 28).ToCPos(f.Map);
			var to = from + new CVec(1, 0);
			f.Position(from, to);
			var shroud = f.MakeShroud();
			var key = new object();
			var range = new WDist(8192);
			var snapshot = f.Project();
			var expected = snapshot.ToArray();
			shroud.AddSource(key, Shroud.SourceType.Visibility, snapshot);
			Assert.That(Shroud.TryReprojectAdjacentCells(f.Map, from, to, new WDist(7000), shroud, key, out _), Is.False);
			var small = new FootprintFixture(MapGridType.RectangularIsometric, search: 8);
			Assert.That(Shroud.TryReprojectAdjacentCells(small.Map, from, to, range, shroud, key, out _), Is.False);
			f.Map.Height[from] = f.Map.Height[to] = 3;
			Assert.That(Shroud.TryReprojectAdjacentCells(f.Map, from, to, range, shroud, key, out var shifted), Is.True);
			Assert.That(shifted, Is.Not.SameAs(snapshot));
			Assert.That(shifted, Is.EqualTo(f.Project()));
			f.Map.Height[to] = 0;
			Assert.That(Shroud.TryReprojectAdjacentCells(f.Map, from, to, range, shroud, key, out _), Is.False);
			Assert.That(snapshot, Is.EqualTo(expected));
		}

		[Test]
		public void RefreshReappliesAlliedVisibilityAndPreservesOldFootprints()
		{
			var f = new FootprintFixture(MapGridType.Rectangular);
			f.Map.Bounds = new OpenRA.Primitives.Rectangle(0, 0, 64, 64);
			var owner = f.MakePlayer();
			var ally = f.MakePlayer();
			var enemy = f.MakePlayer();
			var update = f.StartRefresh(owner, ally, enemy);
			var pos = new CPos(24, 24);
			f.Position(pos, pos);
			update();
			var snapshot = f.Source(owner);
			var expected = f.Project();
			Assert.That(snapshot, Is.EqualTo(expected));
			Assert.That(f.Source(ally), Is.SameAs(snapshot));
			Assert.That(f.Source(enemy), Is.Null);

			ProjectedCellLayer<T> Layer<T>(Player p, string name) =>
				(ProjectedCellLayer<T>)typeof(Shroud).GetField(name, Private).GetValue(p.Shroud);
			var friends = new[] { owner, ally };
			foreach (var p in friends)
			{
				Layer<bool>(p, "touched").SetAll(false);
				Layer<bool>(p, "explored").SetAll(false);
			}

			update();
			foreach (var p in friends)
			{
				Assert.That(f.Source(p), Is.SameAs(snapshot));
				Assert.That(expected.All(c => Layer<short>(p, "visibleCount")[c] == 1), Is.True);
				Assert.That(expected.All(c => Layer<bool>(p, "touched")[c] && Layer<bool>(p, "explored")[c]), Is.True);
			}

			var next = pos + new CVec(1, 0);
			f.Position(next, next);
			update();
			var moved = f.Project();
			Assert.That(snapshot, Is.EqualTo(expected));
			Assert.That(moved, Is.Not.EqualTo(expected));
			foreach (var p in friends)
			{
				Assert.That(f.Source(p), Is.EqualTo(moved));
				var counts = Layer<short>(p, "visibleCount");
				Assert.That(expected.Except(moved).All(c => counts[c] == 0), Is.True);
				Assert.That(moved.All(c => counts[c] == 1), Is.True);
			}

			Assert.That(f.Source(owner), Is.SameAs(f.Source(ally)));
			Assert.That(f.Source(enemy), Is.Null);
			Assert.That(Layer<short>(enemy, "visibleCount").All(c => c == 0), Is.True);
		}

		[Test]
		public void RefreshKeepsDuplicateCountsThroughBoundsAndTypeChanges()
		{
			var f = new FootprintFixture(MapGridType.Rectangular);
			f.Map.Bounds = new OpenRA.Primitives.Rectangle(0, 0, 32, 32);
			var shroud = f.MakeShroud();
			var key = new object();
			var inside = new PPos(10, 12);
			var outside = new PPos(48, 46);
			var cells = new[] { inside, outside, inside };
			ProjectedCellLayer<T> Layer<T>(string name) =>
				(ProjectedCellLayer<T>)typeof(Shroud).GetField(name, Private).GetValue(shroud);
			var visible = Layer<short>("visibleCount");
			var passive = Layer<short>("passiveVisibleCount");
			var hidden = Layer<short>("generatedShroudCount");
			var touched = Layer<bool>("touched");
			var explored = Layer<bool>("explored");
			shroud.RefreshSource(key, Shroud.SourceType.Visibility, cells);
			Assert.That(visible[inside], Is.EqualTo(2));
			Assert.That(visible[outside], Is.Zero);
			f.Map.Bounds = new OpenRA.Primitives.Rectangle(0, 0, 64, 64);
			shroud.RefreshSource(key, Shroud.SourceType.Visibility, cells);
			Assert.That(visible[inside], Is.EqualTo(2));
			Assert.That(visible[outside], Is.EqualTo(1));
			shroud.RefreshSource(key, Shroud.SourceType.PassiveVisibility, cells);
			Assert.That(visible.All(n => n == 0), Is.True);
			touched.SetAll(false);
			explored.SetAll(false);
			shroud.RefreshSource(key, Shroud.SourceType.PassiveVisibility, cells);
			Assert.That(passive[inside], Is.EqualTo(2));
			Assert.That(passive[outside], Is.EqualTo(1));
			Assert.That(cells.All(c => touched[c] && explored[c]), Is.True);
			shroud.RefreshSource(key, Shroud.SourceType.Shroud, cells);
			Assert.That(passive.All(n => n == 0), Is.True);
			touched.SetAll(false);
			explored.SetAll(false);
			shroud.RefreshSource(key, Shroud.SourceType.Shroud, cells);
			Assert.That(hidden[inside], Is.EqualTo(2));
			Assert.That(hidden[outside], Is.EqualTo(1));
			Assert.That(cells.All(c => touched[c] && !explored[c]), Is.True);
			shroud.RefreshSource(key, Shroud.SourceType.Shroud, new[] { outside });
			Assert.That(hidden[inside], Is.Zero);
			Assert.That(hidden[outside], Is.EqualTo(1));
			shroud.RemoveSource(key);
			Assert.That(hidden.All(n => n == 0), Is.True);
		}

		[Test]
		public void RepeatedSourceRefreshTouchesCellsWithoutAllocating()
		{
			var f = new FootprintFixture(MapGridType.Rectangular);
			f.Map.Bounds = new OpenRA.Primitives.Rectangle(0, 0, 64, 64);
			var shroud = f.MakeShroud();
			var key = new object();
			var cells = new[] { new PPos(24, 18), new PPos(25, 18) };
			shroud.AddSource(key, Shroud.SourceType.Visibility, cells);
			shroud.RefreshSource(key, Shroud.SourceType.Visibility, cells);
			var before = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < 4096; i++)
				shroud.RefreshSource(key, Shroud.SourceType.Visibility, cells);

			var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
			TestContext.WriteLine($"Repeated source refresh: {bytes} bytes / 4096 updates.");
			Assert.That(bytes, Is.Zero);
		}

		[Test]
		public void ExactFootprintRefreshAvoidsAllocatingAnotherArray()
		{
			var f = new FootprintFixture(MapGridType.RectangularIsometric);
			var from = new MPos(20, 21).ToCPos(f.Map);
			var to = from + new CVec(1, 0);
			f.Position(from, to);
			var shroud = f.MakeShroud();
			var key = new object();
			var range = new WDist(8192);
			var snapshot = f.Project();
			shroud.AddSource(key, Shroud.SourceType.Visibility, snapshot);
			Assert.That(Shroud.TryReprojectAdjacentCells(f.Map, from, to, range, shroud, key, out _), Is.True);
			var before = GC.GetAllocatedBytesForCurrentThread();
			var matches = 0;
			for (var i = 0; i < 4096; i++)
				if (Shroud.TryReprojectAdjacentCells(f.Map, from, to, range, shroud, key, out var cells) && cells == snapshot)
					matches++;

			var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
			TestContext.WriteLine($"Repeated projections: {bytes} bytes / {matches} matches.");
			Assert.That(matches, Is.EqualTo(4096));
			Assert.That(bytes, Is.Zero);
		}

		[Test]
		public void WarmFootprintStillChecksMapSearchLimit()
		{
			var from = new CPos(30, 3);
			var full = new FootprintFixture(MapGridType.RectangularIsometric);
			full.Position(from, from);
			full.Compare();
			var small = new FootprintFixture(MapGridType.RectangularIsometric, search: 8);
			small.Position(from, from);
			Assert.Throws<ArgumentOutOfRangeException>(() => small.Project());
		}

		[TestCase(0, 32, 1)]
		[TestCase(3, 32, 6)]
		[TestCase(3, 32, -6)]
		public void WarmTwoCellFootprintAllocatesOnlyResultAndSmallFixedOverhead(int height, int x, int y)
		{
			var f = new FootprintFixture(MapGridType.RectangularIsometric);
			var from = new CPos(x, y);
			var to = new CPos(x + 1, y);
			f.Map.Height[from] = f.Map.Height[to] = (byte)height;
			f.Position(from, to);
			f.Compare();
			var cells = f.Project().Length;
			Assert.That(cells, Is.GreaterThan(190));
			var sum = 0;
			var before = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < 512; i++)
				sum += f.Project().Length;

			var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
			TestContext.WriteLine($"Two-cell footprint, {cells} cells, {bytes / 512} bytes per query.");
			Assert.That(sum, Is.EqualTo(cells * 512));
			Assert.That(bytes, Is.LessThanOrEqualTo(512L * (8 * cells + 192)));
		}

		[Test]
		public void RangeReadsEveryLiveModifierInOrderAndTruncatesOnlyAtTheEnd()
		{
			var order = new List<int>();
			var first = new Modifier { OnRead = () => order.Add(1) };
			var last = new Modifier { Value = 133, OnRead = () => order.Add(2) };
			var reveal = Create(113, first, last);
			foreach (var percent in new[] { 100, 67, 0, -67, 120, 100 })
			{
				order.Clear();
				first.Value = percent;
				var expected = OpenRA.Mods.Common.Util.ApplyPercentageModifiers(113, new[] { percent, last.Value });
				Assert.That(reveal.Range.Length, Is.EqualTo(expected));
				Assert.That(order, Is.EqualTo(new[] { 1, 2 }));
			}
		}

		[Test]
		public void DisabledRangeSkipsCallbacksAndReenablingPreservesOverflow()
		{
			var modifier = new Modifier();
			var reveal = Create(int.MaxValue, modifier);
			Assert.That(reveal.Range.Length, Is.EqualTo(int.MaxValue));
			modifier.Value = 101;
			var disabled = typeof(AffectsShroud).GetProperty("CachedTraitDisabled", Private);
			disabled.SetValue(reveal, true);
			Assert.That(reveal.Range, Is.EqualTo(WDist.Zero));
			Assert.That(modifier.Reads, Is.EqualTo(1));
			disabled.SetValue(reveal, false);
			Assert.Throws<OverflowException>(() => { _ = reveal.Range; });
			modifier.Value = 100;
			Assert.That(reveal.Range.Length, Is.EqualTo(int.MaxValue));
			Assert.That(modifier.Reads, Is.EqualTo(3));
		}

		[Test]
		public void RangeDoesNotAdvanceAnActiveSnapshotCursor()
		{
			var reveal = Create(100, new Modifier { Value = 125 }, new Modifier { Value = 80 });
			var query = (IEnumerable<int>)typeof(RevealsShroud).GetField("rangeModifiers", Private).GetValue(reveal);
			using var cursor = query.GetEnumerator();
			Assert.That(cursor.MoveNext(), Is.True);
			Assert.That(cursor.Current, Is.EqualTo(125));
			Assert.That(reveal.Range.Length, Is.EqualTo(100));
			Assert.That(cursor.Current, Is.EqualTo(125));
			Assert.That(cursor.MoveNext(), Is.True);
			Assert.That(cursor.Current, Is.EqualTo(80));
			Assert.That(cursor.MoveNext(), Is.False);
		}

		[TestCase(0)]
		[TestCase(1)]
		[TestCase(3)]
		public void WarmedRangeDoesNotAllocateIteratorClones(int count)
		{
			var modifiers = new Modifier[count];
			for (var i = 0; i < count; i++)
				modifiers[i] = new Modifier { Value = i == 0 ? 125 : 100 };

			var reveal = Create(1024, modifiers);
			var expected = count == 0 ? 1024 : 1280;
			Assert.That(reveal.Range.Length, Is.EqualTo(expected));
			Assert.That(reveal.Range.Length, Is.EqualTo(expected));
			var sum = 0;
			var before = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < 2048; i++)
				sum += reveal.Range.Length;
			var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
			Assert.That(sum, Is.EqualTo(2048 * expected));
			Assert.That(allocated, Is.Zero);
			foreach (var modifier in modifiers)
				Assert.That(modifier.Reads, Is.EqualTo(2050));
		}
	}
}

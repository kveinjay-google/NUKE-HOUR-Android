using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture]
	public class ElevatedBridgeGeometryLifecycleTest
	{
		const byte Road = 1;
		const byte Impassable = 2;
		const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
		static T Empty<T>() => (T)FormatterServices.GetUninitializedObject(typeof(T));
		static void Set(object target, string field, object value) => target.GetType().GetField(field, Fields).SetValue(target, value);

		sealed class Terrain : ITerrainInfo
		{
			public string Id => "bridge-test";
			public TerrainTypeInfo[] TerrainTypes => Array.Empty<TerrainTypeInfo>();
			public TerrainTileInfo GetTerrainInfo(TerrainTile tile) => throw new NotSupportedException();
			public bool TryGetTerrainInfo(TerrainTile tile, out TerrainTileInfo info) { info = null; return false; }
			public byte GetTerrainIndex(string type) => type == "Road" ? Road : Impassable;
			public byte GetTerrainIndex(TerrainTile tile) => throw new NotSupportedException();
			public TerrainTile DefaultTerrainTile => default;
			public Color[] HeightDebugColors => Array.Empty<Color>();
			public IEnumerable<Color> RestrictedPlayerColors => Array.Empty<Color>();
			public float MinHeightColorBrightness => 0;
			public float MaxHeightColorBrightness => 1;
		}

		// Production layer constructor, WorldLoaded and mutation methods run normally.
		// Only unrelated map assets, renderer and world actor construction are omitted.
		sealed class Fixture
		{
			public readonly World World = Empty<World>();
			public readonly Map Map = Empty<Map>();
			public readonly ElevatedBridgeLayer Layer;
			public ICustomMovementLayer Movement => Layer;

			public Fixture(params ElevatedBridgePlaceholderInfo[] placeholders)
			{
				var grid = new MapGrid(new MiniYaml(null, new[]
				{
					new MiniYamlNode("Type", "RectangularIsometric"),
					new MiniYamlNode("MaximumTerrainHeight", "16"),
				}));
				Set(Map, "Grid", grid);
				Set(Map, "<MapSize>k__BackingField", new int2(32, 32));
				var heights = new CellLayer<byte>(MapGridType.RectangularIsometric, new Size(32, 32));
				heights.Clear(4);
				Set(Map, "<Height>k__BackingField", heights);
				Set(Map, "<Ramp>k__BackingField", new CellLayer<byte>(MapGridType.RectangularIsometric, new Size(32, 32)));
				var rules = Empty<Ruleset>();
				Set(rules, "TerrainInfo", new Terrain());
				Set(Map, "<Rules>k__BackingField", rules);
				Set(World, "Map", Map);
				var traits = typeof(World).GetField("TraitDict", Fields);
				traits.SetValue(World, Activator.CreateInstance(traits.FieldType, true));
				var actor = Empty<Actor>();
				Set(actor, "World", World);
				Set(actor, "Info", new ActorInfo("world", placeholders));
				Set(World, "WorldActor", actor);
				Layer = new ElevatedBridgeLayer(actor, new ElevatedBridgeLayerInfo());
			}

			public void Bake() => Layer.WorldLoaded(World, null);
		}

		static ElevatedBridgePlaceholderInfo Span(int x = 10)
		{
			var span = new ElevatedBridgePlaceholderInfo();
			Set(span, "Location", new CPos(x, 4));
			Set(span, "Orientation", ElevatedBridgePlaceholderOrientation.X);
			Set(span, "Height", (byte)4);
			Set(span, "Length", 3);
			return span;
		}

		[Test]
		public void WaypointSparksCollideOnlyWithIntactDecksTheyCross()
		{
			var span = Span();
			Set(span, "Height", (byte)8);
			var fixture = new Fixture(span);
			fixture.Bake();
			var cell = new CPos(11, 5);
			var cells = new[] { cell };
			fixture.Layer.EnableBridgeCells(cells);
			var center = fixture.Movement.CenterOfCell(cell);
			var below = center - new WVec(0, 0, 12);
			var above = center + new WVec(0, 0, 12);
			var crosses = typeof(RetailCampaignRuntime).GetMethod("SparkCrossesBridge", BindingFlags.Static | BindingFlags.NonPublic);
			bool Collides(WPos start, WPos end) =>
				(bool)crosses.Invoke(null, new object[] { fixture.Map, fixture.Layer, start, end });

			Assert.That(Collides(below, above), Is.True);
			Assert.That(Collides(above, below), Is.True);
			Assert.That(Collides(below, below - new WVec(0, 0, 12)), Is.False);
			fixture.Layer.DisableBridgeCells(cells);
			Assert.That(Collides(above, below), Is.False);
			fixture.Layer.EnableBridgeCells(cells);
			Assert.That(Collides(above, below), Is.True);
		}

		[Test]
		public void DeckPickingPreservesLayerAndRejectsDestroyedSpan()
		{
			var span = Span();
			Set(span, "Height", (byte)8);
			var f = new Fixture(span);
			f.Bake();
			var c = new CPos(11, 5);
			f.Layer.EnableBridgeCells(new[] { c });
			int2 Project(WPos p) => new int2(p.X / 16, (p.Y - p.Z) / 32);
			var pixel = Project(f.Movement.CenterOfCell(c));
			Assert.That(f.Layer.TryPickDeck(Project(f.Map.CenterOfCell(c)), Project, out _), Is.False, "Ground under a raised bridge is not its deck.");
			Assert.That(f.Layer.TryPickDeck(pixel, Project, out var picked), Is.True);
			Assert.That(picked, Is.EqualTo(new CPos(c.X, c.Y, CustomMovementLayerType.ElevatedBridge)));
			Assert.That(OpenRA.Traits.Target.FromCell(f.World, picked).TerrainCell, Is.EqualTo(picked));
			f.Layer.DisableBridgeCells(new[] { c });
			Assert.That(f.Layer.TryPickDeck(pixel, Project, out _), Is.False);
		}

		[TestCase(true)]
		[TestCase(false)]
		public void SegmentFootprintCannotEnableCellsOutsideBakedGeometry(bool addedBeforeBake)
		{
			var fixture = new Fixture(Span());
			var covered = new CPos(11, 6);
			var outside = new CPos(11, 7);
			var footprint = new[] { covered, outside, new CPos(11, 8) };
			if (!addedBeforeBake) fixture.Bake();
			fixture.Layer.EnableBridgeCells(footprint);
			Assert.That(fixture.Movement.GetTerrainIndex(outside), Is.EqualTo(Impassable));
			if (addedBeforeBake)
			{
				Assert.That(fixture.Movement.GetTerrainIndex(covered), Is.EqualTo(Impassable), "No cell is enabled before its geometry exists.");
				fixture.Bake();
			}

			Assert.That(fixture.Movement.GetTerrainIndex(covered), Is.EqualTo(Road));
			Assert.That(fixture.Movement.CenterOfCell(covered), Is.EqualTo(fixture.Map.CenterOfCell(covered)));
			Assert.That(fixture.Movement.GetTerrainIndex(outside), Is.EqualTo(Impassable));
			Assert.That(fixture.Movement.GetTerrainIndex(footprint[2]), Is.EqualTo(Impassable));
		}

		[Test]
		public void SegmentRemovedBeforeBakeDoesNotBecomePassableAfterBake()
		{
			var fixture = new Fixture(Span());
			var cells = new[] { new CPos(11, 5) };
			fixture.Layer.EnableBridgeCells(cells);
			fixture.Layer.DisableBridgeCells(cells);
			fixture.Bake();
			Assert.That(fixture.Movement.GetTerrainIndex(cells[0]), Is.EqualTo(Impassable));
			fixture.Layer.EnableBridgeCells(cells);
			Assert.That(fixture.Movement.GetTerrainIndex(cells[0]), Is.EqualTo(Road));
		}

		[TestCase(true)]
		[TestCase(false)]
		public void DestructionAndRepairPreserveBakedCentersAndRejectUncoveredCells(bool addedBeforeBake)
		{
			var fixture = new Fixture(Span());
			var inside = new CPos(11, 5);
			var outside = new CPos(11, 7);
			var cells = new[] { inside, outside };
			if (!addedBeforeBake) fixture.Bake();
			fixture.Layer.EnableBridgeCells(cells);
			if (addedBeforeBake) fixture.Bake();
			var center = fixture.Movement.CenterOfCell(inside);
			fixture.Layer.DisableBridgeCells(cells);
			Assert.That(fixture.Movement.GetTerrainIndex(inside), Is.EqualTo(Impassable));
			fixture.Layer.EnableBridgeCells(cells);
			Assert.That(fixture.Movement.GetTerrainIndex(inside), Is.EqualTo(Road));
			Assert.That(fixture.Movement.CenterOfCell(inside), Is.EqualTo(center));
			Assert.That(fixture.Movement.GetTerrainIndex(outside), Is.EqualTo(Impassable));
		}

		[Test]
		public void NoPlaceholdersNeverCreatesPassableCellsFromSegments()
		{
			var fixture = new Fixture();
			var cell = new CPos(11, 5);
			fixture.Layer.EnableBridgeCells(new[] { cell });
			fixture.Bake();
			fixture.Layer.EnableBridgeCells(new[] { cell });
			Assert.That(fixture.Movement.EnabledForLocomotor(null), Is.False);
			Assert.That(fixture.Movement.GetTerrainIndex(cell), Is.EqualTo(Impassable));
		}

		[Test]
		public void CompleteBridgeRetainsRampTransitionsAndContinuousDeckCenters()
		{
			var span = Span();
			var fixture = new Fixture(span);
			fixture.Layer.EnableBridgeCells(span.BridgeCells());
			fixture.Bake();
			foreach (var cell in span.BridgeCells())
			{
				Assert.That(fixture.Movement.GetTerrainIndex(cell), Is.EqualTo(Road));
				Assert.That(fixture.Movement.CenterOfCell(cell), Is.EqualTo(fixture.Map.CenterOfCell(cell)));
			}
			foreach (var cell in span.EndCells())
			{
				Assert.That(fixture.Movement.EntryMovementCost(null, cell), Is.Zero);
				Assert.That(fixture.Movement.ExitMovementCost(null, cell), Is.Zero);
			}
		}

		[Test]
		public void OverlappingSameHeightPlaceholdersKeepTheUnionOfTheirGeometry()
		{
			var first = Span();
			var second = Span(12);
			var fixture = new Fixture(first, second);
			fixture.Layer.EnableBridgeCells(first.BridgeCells());
			fixture.Layer.EnableBridgeCells(second.BridgeCells());
			fixture.Bake();
			foreach (var cell in second.BridgeCells())
			{
				Assert.That(fixture.Movement.GetTerrainIndex(cell), Is.EqualTo(Road));
				Assert.That(fixture.Movement.CenterOfCell(cell), Is.EqualTo(fixture.Map.CenterOfCell(cell)));
			}
		}
	}
}

using System;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	public class MobileCustomLayerPositionTest
	{
		const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
		static T Empty<T>() => (T)FormatterServices.GetUninitializedObject(typeof(T));
		static void Set(object target, string field, object value) => target.GetType().GetField(field, Fields).SetValue(target, value);

		sealed class Deck : ICustomMovementLayer
		{
			readonly Map map;
			public Deck(Map map) { this.map = map; }
			public byte Index => CustomMovementLayerType.ElevatedBridge;
			public bool InteractsWithDefaultLayer => true;
			public bool ReturnToGroundLayerOnIdle => false;
			public bool EnabledForLocomotor(LocomotorInfo info) => true;
			public short EntryMovementCost(LocomotorInfo info, CPos cell) => 0;
			public short ExitMovementCost(LocomotorInfo info, CPos cell) => 0;
			public byte GetTerrainIndex(CPos cell) => 0;
			public WPos CenterOfCell(CPos cell)
			{
				var ground = map.CenterOfCell(cell);
				return new WPos(ground.X, ground.Y, 8 * map.CellHeightStep.Length);
			}
		}

		sealed class Notifications : INotifyCenterPositionChanged, INotifyFinishedMoving
		{
			public int Centers;
			public int Finished;
			void INotifyCenterPositionChanged.CenterPositionChanged(Actor self, byte oldLayer, byte newLayer) { Centers++; }
			void INotifyFinishedMoving.FinishedMoving(Actor self, byte oldLayer, byte newLayer) { Finished++; }
		}

		sealed class Fixture
		{
			public readonly Map Map = Empty<Map>();
			public readonly Actor Actor = Empty<Actor>();
			public readonly Mobile Mobile = Empty<Mobile>();
			public readonly Deck Bridge;
			public readonly Notifications Notify = new();

			public Fixture(bool sharesCell = true)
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
				var world = Empty<World>();
				Set(world, "Map", Map);
				Bridge = new Deck(Map);
				var actorMap = Empty<ActorMap>();
				actorMap.CustomMovementLayers = new ICustomMovementLayer[Bridge.Index + 1];
				actorMap.CustomMovementLayers[Bridge.Index] = Bridge;
				Set(world, "ActorMap", actorMap);
				Set(Actor, "World", world);
				Set(Actor, "<OccupiesSpace>k__BackingField", Mobile);
				var info = new MobileInfo();
				var locomotor = new LocomotorInfo();
				Set(locomotor, "SharesCell", sharesCell);
				Set(info, "<LocomotorInfo>k__BackingField", locomotor);
				Set(info, "TerrainOrientationAdjustmentMargin", WDist.Zero);
				Set(Mobile, "Info", info);
				Set(Mobile, "self", Actor);
				Set(Mobile, "orientation", WRot.None);
				Set(Mobile, "terrainRampOrientation", WRot.None);
				Set(Mobile, "notifyCenterPositionChanged", new INotifyCenterPositionChanged[] { Notify });
				Set(Mobile, "notifyFinishedMoving", new INotifyFinishedMoving[] { Notify });
				Set(Mobile, "notifyCustomLayerChanged", Array.Empty<INotifyCustomLayerChanged>());
			}
		}

		[TestCase(SubCell.FullCell)]
		[TestCase(SubCell.First)]
		public void CompletingConsecutiveBridgeCellsKeepsDeckHeightAndSubcellOffset(SubCell requested)
		{
			var fixture = new Fixture(sharesCell: requested != SubCell.FullCell);
			for (var x = 10; x <= 14; x++)
			{
				var cell = new CPos(x, 5, CustomMovementLayerType.ElevatedBridge);
				fixture.Map.Height[cell] = (byte)(x % 3);
				fixture.Map.Ramp[cell] = (byte)(x % 2);
				var validSubcell = fixture.Mobile.GetValidSubCell(requested);
				var expected = fixture.Bridge.CenterOfCell(cell) + fixture.Map.Grid.OffsetOfSubCell(validSubcell);
				fixture.Mobile.SetLocation(cell, validSubcell, cell, validSubcell);
				fixture.Mobile.SetCenterPosition(fixture.Actor, expected);
				// MoveSecondHalf.OnComplete calls this overload at every completed cell.
				fixture.Mobile.SetPosition(fixture.Actor, cell, requested);
				Assert.That(fixture.Mobile.CenterPosition, Is.EqualTo(expected), $"Completed bridge cell {cell}");
				Assert.That(fixture.Mobile.ToCell, Is.EqualTo(cell));
				Assert.That(fixture.Mobile.ToSubCell, Is.EqualTo(validSubcell));
			}
			Assert.That(fixture.Notify.Finished, Is.EqualTo(5));
			Assert.That(fixture.Notify.Centers, Is.EqualTo(10));
		}

		[TestCase(0)]
		[TestCase(1)]
		[TestCase(3)]
		public void GroundPositionStillProjectsSubcellOntoTerrain(int ramp)
		{
			var fixture = new Fixture();
			var cell = new CPos(11, 5);
			fixture.Map.Ramp[cell] = (byte)ramp;
			var expected = fixture.Map.CenterOfCell(cell) + fixture.Map.Grid.OffsetOfSubCell(SubCell.First);
			expected -= new WVec(0, 0, fixture.Map.DistanceAboveTerrain(expected).Length);
			fixture.Mobile.SetPosition(fixture.Actor, cell, SubCell.First);
			Assert.That(fixture.Mobile.CenterPosition, Is.EqualTo(expected));
			Assert.That(fixture.Map.DistanceAboveTerrain(fixture.Mobile.CenterPosition), Is.EqualTo(WDist.Zero));
			Assert.That(fixture.Mobile.Orientation, Is.EqualTo(fixture.Map.TerrainOrientation(cell)));
		}

		[Test]
		public void BridgeDoesNotInheritRiverbedSlopeOrLaterMovementInterpolation()
		{
			var fixture = new Fixture();
			var cell = new CPos(11, 5, CustomMovementLayerType.ElevatedBridge);
			fixture.Map.Ramp[cell] = 1;
			fixture.Mobile.SetPosition(fixture.Actor, cell, SubCell.First);
			Assert.That(fixture.Map.TerrainOrientation(cell), Is.Not.EqualTo(WRot.None));
			Assert.That(fixture.Mobile.Orientation, Is.EqualTo(WRot.None));
			// MovePart can write an interpolated ground orientation after SetCenterPosition.
			fixture.Mobile.SetTerrainRampOrientation(fixture.Map.TerrainOrientation(cell));
			Assert.That(fixture.Mobile.Orientation, Is.EqualTo(WRot.None));
		}

		[TestCase(true)]
		[TestCase(false)]
		public void LayerTransitionDoesNotApplyUnderlyingSlopeAndGroundAlignmentResumes(bool entering)
		{
			var fixture = new Fixture();
			var ground = new CPos(11, 5);
			var bridge = new CPos(11, 5, CustomMovementLayerType.ElevatedBridge);
			fixture.Map.Ramp[ground] = 1;
			fixture.Mobile.SetPosition(fixture.Actor, ground, SubCell.First);
			Assert.That(fixture.Mobile.Orientation, Is.EqualTo(fixture.Map.TerrainOrientation(ground)));
			fixture.Mobile.SetLocation(entering ? ground : bridge, SubCell.First, entering ? bridge : ground, SubCell.First);
			fixture.Mobile.SetCenterPosition(fixture.Actor, fixture.Bridge.CenterOfCell(bridge));
			fixture.Mobile.SetTerrainRampOrientation(fixture.Map.TerrainOrientation(ground));
			Assert.That(fixture.Mobile.Orientation, Is.EqualTo(WRot.None));
			fixture.Mobile.SetPosition(fixture.Actor, ground, SubCell.First);
			Assert.That(fixture.Mobile.Orientation, Is.EqualTo(fixture.Map.TerrainOrientation(ground)));
		}
	}
}

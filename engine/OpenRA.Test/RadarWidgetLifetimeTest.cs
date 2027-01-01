using System;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	public class RadarWidgetLifetimeTest
	{
		const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
		static T Bare<T>() => (T)FormatterServices.GetUninitializedObject(typeof(T));
		static void Set(object target, string name, object value) => target.GetType().GetField(name, Fields).SetValue(target, value);
		static object Get(object target, string name) => target.GetType().GetField(name, Fields).GetValue(target);
		static Action<T> Callback<T>(RadarWidget radar, string name) => (Action<T>)Delegate.CreateDelegate(typeof(Action<T>), radar,
			typeof(RadarWidget).GetMethod(name, Fields, null, new[] { typeof(T) }, null));

		[TestCase(false)]
		[TestCase(true)]
		public void DisposeDetachesLiveWorldEventsBeforeReleasingSheet(bool playerTerrain)
		{
			// No renderer needed: reproduce the removed radar with a still-ticking world.
			var radar = Bare<RadarWidget>();
			var world = Bare<World>();
			var map = Bare<Map>();
			var tiles = new CellLayer<TerrainTile>(MapGridType.Rectangular, new Size(2, 2));
			Set(map, "<Tiles>k__BackingField", tiles);
			Set(world, "Map", map);
			var shroud = Bare<Shroud>();
			var terrain = Bare<PlayerRadarTerrain>();
			var sheet = new Sheet(SheetType.BGRA, new Size(2, 2));
			Set(radar, "world", world);
			Set(radar, "radarTerrainLayers", Array.Empty<IRadarTerrainLayer>());
			Set(radar, "shroud", shroud);
			Set(radar, "radarSheet", sheet);
			Set(radar, "radarData", sheet.GetData());
			Set(radar, "playerRadarTerrain", playerTerrain ? terrain : null);
			shroud.OnShroudChanged += Callback<PPos>(radar, "UpdateShroudCell");
			world.RenderPlayerChanged += Callback<Player>(radar, "WorldOnRenderPlayerChanged");
			if (playerTerrain) terrain.CellTerrainColorChanged += Callback<MPos>(radar, "CellTerrainColorChanged");
			else tiles.CellEntryChanged += Callback<CPos>(radar, "CellTerrainColorChanged");
			var calls = 0;
			shroud.OnShroudChanged += _ => calls++;

			radar.Dispose();
			Assert.DoesNotThrow(() => ((Action<PPos>)Get(shroud, "OnShroudChanged"))?.Invoke(default));
			Assert.That(calls, Is.EqualTo(1), "Other radar listeners must remain subscribed.");
			Assert.That(Get(world, "RenderPlayerChanged"), Is.Null);
			Assert.That(Get(playerTerrain ? (object)terrain : tiles, playerTerrain ? "CellTerrainColorChanged" : "CellEntryChanged"), Is.Null);
			Assert.That(Get(radar, "radarData"), Is.Null);
			Assert.Throws<ObjectDisposedException>(() => sheet.CommitBufferedData());
			Assert.DoesNotThrow(radar.Dispose);
		}
	}
}

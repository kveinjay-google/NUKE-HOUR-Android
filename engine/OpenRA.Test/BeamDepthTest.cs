using System;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Graphics;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture]
	public class BeamDepthTest
	{
		[TestCase(0)]
		[TestCase(2047)]
		[TestCase(-128)]
		public void BeamDepthOffsetChangesDepthWithoutMovingItsVisiblePath(int offset)
		{
#pragma warning disable SYSLIB0050
			var renderer = (WorldRenderer)FormatterServices.GetUninitializedObject(typeof(WorldRenderer));
#pragma warning restore SYSLIB0050
			typeof(WorldRenderer).GetField("TileSize").SetValue(renderer, new Size(60, 30));
			typeof(WorldRenderer).GetField("TileScale").SetValue(renderer, 1024);
			var source = new WPos(1024, 2048, 0); var delta = new WVec(2048, 1024, 0);
			var beam = new BeamRenderable(source, offset, delta, BeamRenderableShape.Cylindrical, new WDist(50), Color.White);
			var points = beam.ScreenEndpoints(renderer);
			var start = renderer.Screen3DPosition(source); var end = renderer.Screen3DPosition(source + delta);
			Assert.That(points.Start.XY, Is.EqualTo(start.XY)); Assert.That(points.End.XY, Is.EqualTo(end.XY));
			Assert.That(points.Start.Z, Is.EqualTo(start.Z + offset * 30f / 1024));
			Assert.That(points.End.Z, Is.EqualTo(end.Z + offset * 30f / 1024));
		}
	}
}

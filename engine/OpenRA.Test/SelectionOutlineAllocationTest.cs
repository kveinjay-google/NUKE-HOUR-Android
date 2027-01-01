// Copyright (c) The OpenRA Developers and Contributors
// This file is part of OpenRA, licensed under the GNU General Public License v3.

using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Graphics;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture, NonParallelizable]
	public sealed class SelectionOutlineAllocationTest
	{
		const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
		static T Empty<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
		static void Set(object target, string name, object value) => target.GetType().GetField(name, Fields).SetValue(target, value);
		static int Count(SpriteRenderer sprites) => (int)typeof(SpriteRenderer).GetField("vertexCount", Fields).GetValue(sprites);

		// Record actual SpriteRenderer vertices in memory without flushing to a GPU.
		[TestCase(1f)]
		[TestCase(1.75f)]
		public void SelectionBoxesKeepEveryVertexAndAvoidTemporaryArrays(float zoom)
		{
			const int iterations = 64;
			const int verticesPerIteration = (4 * 2 + 6 * 3 + 4) * 4;
			var output = new Vertex[verticesPerIteration * iterations];
			var renderer = Empty<Renderer>();
			var sprites = Empty<SpriteRenderer>();
			Set(sprites, "renderer", renderer);
			Set(sprites, "vertices", output);
			Set(renderer, "<TempVertexBufferSize>k__BackingField", output.Length);
			var cr = new RgbaColorRenderer(sprites);
			Set(renderer, "<RgbaColorRenderer>k__BackingField", cr);
			var viewport = Empty<Viewport>();
			Set(viewport, "graphicSettings", new GraphicSettings { UIScale = 1.25f });
			Set(viewport, "zoom", zoom);
			Set(viewport, "<CenterLocation>k__BackingField", new int2(17, -14));
			var wr = Empty<WorldRenderer>();
			Set(wr, "<Viewport>k__BackingField", viewport);
			var color = Color.FromArgb(143, 217, 108, 44);
			var rect = new Rectangle(-30, 45, 63, 28);
			var polygon = new Polygon(new[]
			{
				new int2(12, 76), new int2(12, 44), new int2(50, 25),
				new int2(88, 44), new int2(88, 76), new int2(50, 95)
			});
			var box = new SelectionBoxAnnotationRenderable(WPos.Zero, rect, color);
			var iso = new IsometricSelectionBoxAnnotationRenderable(WPos.Zero, polygon, color);
			var a = new float3(5, 4, 1);
			var b = new float3(44, 30, 2);
			void Draw()
			{
				box.Render(wr);
				iso.Render(wr);
				cr.DrawRect(a, b, 2, color);
			}

			var previous = Game.Renderer;
			try
			{
				Game.Renderer = renderer;
				var tl = viewport.WorldToViewPx(new float2(rect.Left, rect.Top)).ToFloat2();
				var br = viewport.WorldToViewPx(new float2(rect.Right, rect.Bottom)).ToFloat2();
				var tr = new float2(br.X, tl.Y);
				var bl = new float2(tl.X, br.Y);
				var u = new float2(4, 0);
				var v = new float2(0, 4);
				cr.DrawLine(new float3[] { tl + u, tl, tl + v }, 1, color, true);
				cr.DrawLine(new float3[] { tr - u, tr, tr + v }, 1, color, true);
				cr.DrawLine(new float3[] { br - u, br, br - v }, 1, color, true);
				cr.DrawLine(new float3[] { bl + u, bl, bl - v }, 1, color, true);
				var left = new float2(-12, -6);
				var right = new float2(12, -6);
				var top = new float2(0, -13);
				var offsets = new[]
				{
					-right, -left, -top, right, -top, -left, -left, top, right,
					left, right, top, -right, top, left, left, -top, -right
				};
				for (var i = 0; i < 6; i++)
				{
					var p = viewport.WorldToViewPx(polygon.Vertices[i]).ToFloat2();
					cr.DrawLine(new float3[] { p + offsets[3 * i], p, p + offsets[3 * i + 1] }, 1, color, true);
					cr.DrawLine(new float3[] { p, p + offsets[3 * i + 2] }, 1, color, true);
				}

				cr.DrawPolygon(new[] { a, new float3(b.X, a.Y, a.Z), b, new float3(a.X, b.Y, b.Z) }, 2, color);
				Assert.That(Count(sprites), Is.EqualTo(verticesPerIteration));
				var expected = output[..verticesPerIteration];
				Set(sprites, "vertexCount", 0);
				Draw();
				Assert.That(Count(sprites), Is.EqualTo(verticesPerIteration));
				Assert.That(output[..verticesPerIteration], Is.EqualTo(expected));

				Set(sprites, "vertexCount", 0);
				var before = GC.GetAllocatedBytesForCurrentThread();
				for (var i = 0; i < iterations; i++)
					Draw();

				var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
				Assert.That(Count(sprites), Is.EqualTo(output.Length));
				TestContext.WriteLine($"64 rectangular and isometric selection pairs plus outlines allocated {allocated} bytes.");
				Assert.That(allocated, Is.Zero);
			}
			finally
			{
				Game.Renderer = previous;
			}
		}
	}
}

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Util = OpenRA.Mods.Cnc.Util;
using OpenRA.Mods.Cnc.Traits;
using OpenRA.Mods.Cnc.Traits.Render;

namespace OpenRA.Test
{
	[TestFixture]
	public class FloatingDiskVoxelLightingTest
	{
		[Test]
		public void RotatingDiskNormalsNeverClampOpaqueHullPixelsToBlack()
		{
			var root = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
			while (root != null && !Directory.Exists(Path.Combine(root.FullName, "OpenRA.Mods.RA2")))
				root = root.Parent;
			Assert.That(root, Is.Not.Null);
			var manifest = MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/mod.yaml"));
			var sources = manifest.Single(n => n.Key == "Rules").Value.Nodes.Select(n =>
				MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2", n.Key.Substring(4))));
			var disk = MiniYaml.Merge(sources).Single(n => n.Key == "disk");
			var lighting = FieldLoader.Load<RenderVoxelsInfo>(disk.Value.NodeWithKey("RenderVoxels").Value);
			var normals = (float[])typeof(VoxelNormalsPalette).GetField("RA2Normals", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
			var lightPitch = new WAngle(256) - lighting.LightPitch;
			var yaw = Util.MakeFloatMatrix(new WRot(WAngle.Zero, WAngle.Zero, -lighting.LightYaw).AsMatrix());
			var pitch = Util.MakeFloatMatrix(new WRot(WAngle.Zero, -lightPitch, WAngle.Zero).AsMatrix());
			var inverseLight = Util.MatrixInverse(Util.MatrixMultiply(pitch, yaw));
			var minimum = float.MaxValue;
			for (var facing = 0; facing < 1024; facing += 8)
			{
				var rotation = Util.MakeFloatMatrix(WRot.FromYaw(new WAngle(facing)).AsMatrix());
				var light = Util.MatrixVectorMultiply(Util.MatrixMultiply(Util.MatrixInverse(rotation), inverseLight), new float[] { 0, 0, 1, 1 });
				var length = MathF.Sqrt(light[0] * light[0] + light[1] * light[1] + light[2] * light[2]);
				for (var normal = 0; normal < normals.Length / 3; normal++)
				{
					// Match palette packing/decoding and model.frag's vec4 dot, including alpha=1.
					var dot = 1f;
					for (var axis = 0; axis < 3; axis++)
					{
						var encoded = (byte)((normals[normal * 3 + axis] + 1) / 2 * 255 + 0.5f);
						dot += (2f * encoded / 255 - 1) * light[axis] / length;
					}

					for (var channel = 0; channel < 3; channel++)
						minimum = MathF.Min(minimum, lighting.LightAmbientColor[channel] + lighting.LightDiffuseColor[channel] * MathF.Max(dot, 0));
				}
			}

			Assert.That(minimum, Is.GreaterThan(0f),
				"Negative inherited ambient lighting clamps rotating hull normals to black even with valid RA2 models and no shadows.");
		}
	}
}

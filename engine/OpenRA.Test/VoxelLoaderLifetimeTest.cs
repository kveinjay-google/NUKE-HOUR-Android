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
using System.IO;
using System.Reflection;
using NUnit.Framework;
using OpenRA.FileSystem;
using OpenRA.Graphics;
using OpenRA.Primitives;
using OpenRA.Mods.Cnc.FileFormats;
using OpenRA.Mods.Cnc.Graphics;

namespace OpenRA.Test
{
	[TestFixture]
	[NonParallelizable]
	public class VoxelLoaderLifetimeTest
	{
		// Two one-voxel sections, each with a distinct color, normal and transform.
		// The files are intentionally tiny and independent of imported game data.
		sealed class ModelFiles : IReadOnlyFileSystem
		{
			readonly byte[] vxl = VxlFile();
			readonly byte[] hva = HvaFile();

			public Stream Open(string filename) => filename switch
			{
				"unit.vxl" => new MemoryStream(vxl, writable: false),
				"motion.hva" => new MemoryStream(hva, writable: false),
				_ => throw new FileNotFoundException(filename)
			};

			public bool TryOpen(string filename, out Stream stream)
			{
				stream = Exists(filename) ? Open(filename) : null;
				return stream != null;
			}

			public bool Exists(string filename) => filename is "unit.vxl" or "motion.hva";
			public bool IsExternalFile(string filename) => false;
			public bool TryGetPackageContaining(string path, out IReadOnlyPackage package, out string filename)
			{
				package = null;
				filename = path;
				return false;
			}
		}

		static void WriteName(BinaryWriter writer, string name) =>
			writer.Write(System.Text.Encoding.ASCII.GetBytes(name.PadRight(16, '\0')));

		static void WriteTransform(BinaryWriter writer, int limb, int frame)
		{
			foreach (var value in new float[] { 1, 0, 0, limb, 0, 1, 0, frame, 0, 0, 1, 0 })
				writer.Write(value);
		}

		static byte[] VxlFile(int limbCount = 2)
		{
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream);
			WriteName(writer, "Voxel Animation");
			writer.Write(1);
			writer.Write(limbCount);
			writer.Write(limbCount);
			const int SectionBytes = 13;
			writer.Write(2 * SectionBytes);
			writer.Write(new byte[770]);
			for (var i = 0; i < 2; i++)
			{
				WriteName(writer, "part" + i);
				writer.Write(i);
				writer.Write(1);
				writer.Write(2);
			}

			for (var i = 0; i < 2; i++)
			{
				writer.Write(0);
				writer.Write(4);
				writer.Write(new byte[] { 0, 1, (byte)(71 + i), (byte)(31 + i), 1 });
			}

			for (var i = 0; i < 2; i++)
			{
				writer.Write(i * SectionBytes);
				writer.Write(i * SectionBytes + 4);
				writer.Write(i * SectionBytes + 8);
				writer.Write(1f);
				WriteTransform(writer, 0, 0);
				foreach (var value in new float[] { 0, 0, 0, 1, 1, 1 })
					writer.Write(value);

				writer.Write(new byte[] { 1, 1, 1, (byte)NormalType.RedAlert2 });
			}

			return stream.ToArray();
		}

		static byte[] HvaFile(int frames = 2, int limbs = 2)
		{
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream);
			WriteName(writer, "motion");
			writer.Write(frames);
			writer.Write(limbs);
			WriteName(writer, "part0");
			WriteName(writer, "part1");
			for (var frame = 0; frame < 2; frame++)
				for (var limb = 0; limb < 2; limb++)
					WriteTransform(writer, limb, frame);

			return stream.ToArray();
		}

		[TestCase(0)]
		[TestCase(33)]
		public void VxlRejectsInvalidLimbCountBeforeReadingSections(int limbs)
		{
			using var stream = new MemoryStream(VxlFile(limbs));
			Assert.Throws<InvalidDataException>(() => new VxlReader(stream));
		}

		[TestCase(0, 1)]
		[TestCase(4097, 1)]
		[TestCase(1, 0)]
		[TestCase(1, 33)]
		public void HvaRejectsInvalidDimensionsBeforeReadingMatrices(int frames, int limbs)
		{
			using var stream = new MemoryStream(HvaFile(frames, limbs));
			Assert.Throws<InvalidDataException>(() => new HvaReader(stream, "motion.hva"));
		}

		static List<ModelVertex[]> Vertices(VoxelLoader loader) =>
			(List<ModelVertex[]>)typeof(VoxelLoader).GetField("vertices", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(loader);

		[Test]
		public void DeferredGeometryMatchesEagerAnimationAndBuildsAllSectionsExactlyOnce()
		{
			var previousSettings = Game.Settings;
			var previousRenderer = Game.Renderer;
			try
			{
				Game.Settings = new Settings(null, new Arguments(Array.Empty<string>()));
				Game.Settings.Graphics.SheetSize = 16;
				Game.Renderer = null;
				var files = new ModelFiles();
				using var eager = new VoxelLoader(files, false);
				using var deferred = new VoxelLoader(files, true);
				IModel expected = eager.Load("unit", "motion");
				IModel actual = deferred.Load("unit", "motion");
				Assert.That(actual, Is.TypeOf<Voxel>());
				Assert.That(actual.Frames, Is.EqualTo(2));
				Assert.That(actual.Sections, Is.EqualTo(2));
				Assert.That(actual.Size, Is.EqualTo(expected.Size));
				Assert.That(actual.AggregateBounds, Is.EqualTo(expected.AggregateBounds));
				for (uint frame = 0; frame < actual.Frames; frame++)
				{
					Assert.That(actual.Bounds(frame), Is.EqualTo(expected.Bounds(frame)));
					for (uint limb = 0; limb < actual.Sections; limb++)
						Assert.That(actual.TransformationMatrix(limb, frame), Is.EqualTo(expected.TransformationMatrix(limb, frame)));
				}

				Assert.That(Vertices(eager), Has.Count.EqualTo(2));
				Assert.That(Vertices(deferred), Is.Empty, "Animation metadata must not allocate any geometry.");
				var first = actual.RenderData(0);
				Assert.That(Vertices(deferred), Has.Count.EqualTo(2));
				Assert.That(first.Sheet.GetData(), Does.Contain((byte)71));
				Assert.That(first.Sheet.GetData(), Does.Contain((byte)32));
				for (uint limb = 0; limb < actual.Sections; limb++)
				{
					var source = expected.RenderData(limb);
					var result = actual.RenderData(limb);
					Assert.That(result.Start, Is.EqualTo(source.Start));
					Assert.That(result.Count, Is.EqualTo(36));
					Assert.That(result.Count, Is.EqualTo(source.Count));
					Assert.That(result.Sheet.GetData(), Is.EqualTo(source.Sheet.GetData()));
					Assert.That(Vertices(deferred)[(int)limb], Is.EqualTo(Vertices(eager)[(int)limb]));
				}

				Assert.That(deferred.Load("unit", "motion"), Is.SameAs(actual));
				Assert.That(actual.RenderData(0).Sheet, Is.SameAs(first.Sheet));
				Assert.That(Vertices(deferred), Has.Count.EqualTo(2), "Repeated draws must reuse both sections.");
			}
			finally { Game.Settings = previousSettings; Game.Renderer = previousRenderer; }
		}

		[Test]
		public void DeferredModelCannotCreateGeometryAfterWorldDisposal()
		{
			var previousSettings = Game.Settings;
			var previousRenderer = Game.Renderer;
			try
			{
				Game.Settings = new Settings(null, new Arguments(Array.Empty<string>()));
				Game.Settings.Graphics.SheetSize = 16;
				Game.Renderer = null;
				using var loader = new VoxelLoader(new ModelFiles(), true);
				IModel model = loader.Load("unit", "motion");
				Assert.That(Vertices(loader), Is.Empty);
				loader.Dispose();
				Assert.Throws<ObjectDisposedException>(() => model.RenderData(0));
				Assert.That(Vertices(loader), Is.Empty);
			}
			finally { Game.Settings = previousSettings; Game.Renderer = previousRenderer; }
		}

		sealed class CountingTexture : ITexture
		{
			public int Disposals;
			public Size Size => new(16, 16);
			public TextureScaleFilter ScaleFilter { get; set; }
			public void Dispose() => Disposals++;
			public byte[] GetData() => new byte[16 * 16 * 4];
			public void SetData(byte[] colors, int width, int height) { }
			public void SetFloatData(float[] data, int width, int height) { }
			public void SetDataFromReadBuffer(Rectangle rect) { }
		}

		[Test]
		public void DisposedSheetDropsPixelsAndCannotReallocateOrUpload()
		{
			var texture = new CountingTexture();
			var sheet = new Sheet(SheetType.Indexed, texture);
			Assert.That(sheet.GetData().Length, Is.EqualTo(1024));
			sheet.Dispose();
			sheet.Dispose();
			Assert.Multiple(() =>
			{
				Assert.That(texture.Disposals, Is.EqualTo(1));
				Assert.That(typeof(Sheet).GetField("data", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(sheet), Is.Null);
				Assert.Throws<System.ObjectDisposedException>(() => sheet.GetData());
				Assert.Throws<System.ObjectDisposedException>(() => sheet.GetTexture());
			});
		}

		[Test]
		public void RetainedDisposedLoaderReleasesGeometryAndRejectsNewWork()
		{
			var previousSettings = Game.Settings;
			var previousRenderer = Game.Renderer;
			try
			{
				Game.Settings = new Settings(null, new Arguments(System.Array.Empty<string>()));
				Game.Settings.Graphics.SheetSize = 16;
				Game.Renderer = null;
				var limb = new VxlLimb { Size = new byte[] { 1, 1, 1 }, VoxelMap = new Dictionary<byte, VxlElement>[1, 1] };
				limb.VoxelMap[0, 0] = new Dictionary<byte, VxlElement> { [0] = new(1, 1) };
				using var loader = new VoxelLoader(null);
				var model = loader.GenerateRenderData(limb);
				var vertices = (List<ModelVertex[]>)typeof(VoxelLoader).GetField("vertices", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(loader);
				Assert.That(vertices.Count, Is.GreaterThan(0));
				loader.Dispose();
				loader.Dispose();
				Assert.Multiple(() =>
				{
					Assert.That(vertices, Is.Empty, "A stale UI/world reference must not retain disposed geometry.");
					Assert.That(typeof(Sheet).GetField("data", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(model.Sheet), Is.Null);
					Assert.Throws<System.ObjectDisposedException>(() => loader.GenerateRenderData(limb));
					Assert.Throws<System.ObjectDisposedException>(() => loader.Load("unused", "unused"));
				});
			}
			finally { Game.Settings = previousSettings; Game.Renderer = previousRenderer; }
		}

		[TestCase(1, 200)]
		[TestCase(20, 200)]
		public void EveryAtlasSurvivesUntilLoaderDisposalAndIsReleasedAcrossMapTransitions(int transitions, int models)
		{
			var previousSettings = Game.Settings;
			var previousRenderer = Game.Renderer;
			var textures = new List<CountingTexture>();
			try
			{
				Game.Settings = new Settings(null, new Arguments(System.Array.Empty<string>()));
				Game.Settings.Graphics.SheetSize = 16;
				Game.Renderer = null;
				var limb = new VxlLimb
				{
					Size = new byte[] { 1, 1, 1 },
					VoxelMap = new Dictionary<byte, VxlElement>[1, 1]
				};
				limb.VoxelMap[0, 0] = new Dictionary<byte, VxlElement> { [0] = new(1, 1) };
				for (var transition = 0; transition < transitions; transition++)
				{
					var sheets = new HashSet<Sheet>();
					using (var loader = new VoxelLoader(null))
					{
						for (var model = 0; model < models; model++)
						{
							var data = loader.GenerateRenderData(limb);
							if (sheets.Add(data.Sheet))
							{
								var texture = new CountingTexture();
								textures.Add(texture);
								typeof(Sheet).GetField("texture", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(data.Sheet, texture);
							}
						}

						Assert.That(sheets.Count, Is.GreaterThan(1), "Exercise real voxel atlas overflow.");
						foreach (var sheet in sheets)
							Assert.That(((CountingTexture)sheet.GetTexture()).Disposals, Is.Zero, "Live models still reference every atlas.");
					}
				}

				var released = textures.FindAll(t => t.Disposals == 1).Count;
				TestContext.WriteLine($"transitions={transitions}, modelsPerTransition={models}, atlases={textures.Count}, released={released}, retained={textures.Count - released}");
				Assert.That(released, Is.EqualTo(textures.Count), "All overflow atlas textures must be disposed exactly once.");
			}
			finally
			{
				Game.Settings = previousSettings;
				Game.Renderer = previousRenderer;
			}
		}
	}
}

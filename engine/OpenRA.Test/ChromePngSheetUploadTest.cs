using System;
using System.IO;
using NUnit.Framework;
using OpenRA.FileFormats;
using OpenRA.Graphics;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture, NonParallelizable]
	public class ChromePngSheetUploadTest
	{
		[TestCase("content|uibits/production-cameos-hd/allies/one.png", 320, true, true)]
		[TestCase("content|uibits/production-cameos-wide/allies/one.png", 432, true, true)]
		[TestCase("content|uibits/production-cameos-wide/allies/one.png", 432, false, false)]
		[TestCase("content|uibits/production-cameos-hd/allies/one.png", 128, true, false)]
		[TestCase("uibits/production-cameos-wide/allies/one.png", 432, true, false)]
		public void OnlySmallEncodedRestoredIconsDeferAndSurviveSourceChanges(string file, int width, bool low, bool deferred)
		{
			var platform = typeof(Platform).GetField("hostPlatformOverride",
				System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
			var previousPlatform = platform.GetValue(null);
			var previousPolicy = IosMemoryPolicy.Current;
			try
			{
				Platform.OverrideHostPlatform(PlatformType.iOS);
				IosMemoryPolicy.StartSession(true, low ? IosMemoryMode.Low : IosMemoryMode.Standard);
				var pixels = new byte[width * 256 * 4];
				for (var i = 0; i < pixels.Length; i += 4)
				{
					pixels[i] = (byte)(i / 4 % 7);
					pixels[i + 1] = 125;
					pixels[i + 2] = 233;
					pixels[i + 3] = 129;
				}

				var bytes = new Png(pixels, SpriteFrameType.Rgba32, width, 256).Save();
				var loader = new OpenRA.Mods.Common.SpriteLoaders.PngSheetLoader();
				using var stream = new MemoryStream(bytes);
				Assert.That(loader.TryParseSprite(stream, file, out var frames, out _), Is.True);
				using var reference = new SheetBuilder(SheetType.BGRA, 512);
				var expected = reference.Add(frames[0]);
				var files = new Icons(bytes);
				using var cache = new SpriteCache(files, new ISpriteLoader[] { loader }, 512, 512);
				var token = cache.ReserveSprites(file, null, default);
				cache.LoadReservations(null, false, false);
				var sprite = cache.ResolveSprites(token)[0];
				var sheet = sprite.Sheet;
				Assert.That(sprite.Bounds, Is.EqualTo(expected.Bounds));
				var field = typeof(Sheet).GetField("data", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
				Assert.That(field.GetValue(sheet) == null, Is.EqualTo(deferred));
				Array.Clear(bytes, 0, bytes.Length);
				Assert.That(sheet.GetData().AsSpan().SequenceEqual(expected.Sheet.GetData()), Is.True);
				Assert.That(files.OpenCount, Is.EqualTo(1));
				Assert.That(sheet.GetData(), Is.SameAs(sheet.GetData()));
			}
			finally
			{
				platform.SetValue(null, previousPlatform);
				typeof(IosMemoryPolicy).GetProperty(nameof(IosMemoryPolicy.Current)).SetValue(null, previousPolicy);
			}
		}

		sealed class Icons : OpenRA.FileSystem.IReadOnlyFileSystem
		{
			readonly byte[] bytes;
			public int OpenCount;
			public Icons(byte[] bytes) { this.bytes = bytes; }
			public Stream Open(string filename) { OpenCount++; return new MemoryStream(bytes, false); }
			public bool TryOpen(string filename, out Stream stream) { stream = Open(filename); return true; }
			public bool Exists(string filename) => true;
			public bool IsExternalFile(string filename) => false;
			public bool TryGetPackageContaining(string path, out OpenRA.FileSystem.IReadOnlyPackage package, out string filename)
			{
				package = null;
				filename = path;
				return false;
			}
		}

		[Test]
		public void PowerOfTwoRgbaSheetDoesNotAllocateASecondFullPixelBuffer()
		{
			var previous = Game.Renderer;
			Game.Renderer = null;
			try
			{
				const int width = 1024;
				var pixels = new byte[width * width * 4];
				var encoded = new Png(pixels, SpriteFrameType.Rgba32, width, width).Save();
				using var stream = new MemoryStream(encoded);
				var before = GC.GetAllocatedBytesForCurrentThread();
				using var sheet = new Sheet(SheetType.BGRA, stream);
				var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
				TestContext.WriteLine($"rgba1024SheetAllocatedBytes={allocated}");
				Assert.That(allocated, Is.LessThan(pixels.Length * 3L / 2),
					"Decoded pixels must be reused for upload instead of duplicated.");
			}
			finally { Game.Renderer = previous; }
		}

		[TestCase(0)]
		[TestCase(1)]
		[TestCase(128)]
		[TestCase(255)]
		public void ReusedRgbaBufferPreservesPremultipliedChannels(byte alpha)
		{
			var previous = Game.Renderer;
			Game.Renderer = null;
			try
			{
				var pixels = new byte[] { 27, 119, 231, alpha };
				using var stream = new MemoryStream(new Png(pixels, SpriteFrameType.Rgba32, 1, 1).Save());
				using var sheet = new Sheet(SheetType.BGRA, stream);
				var color = Util.PremultiplyAlpha(Color.FromArgb(alpha, 27, 119, 231));
				Assert.That(sheet.GetData(), Is.EqualTo(new byte[] { color.B, color.G, color.R, color.A }));
			}
			finally { Game.Renderer = previous; }
		}

		[TestCase(3, 5, 4, 8)]
		[TestCase(8, 4, 8, 4)]
		public void PngSheetsPreservePixelsAndPadForCrossPlatformTextureUpload(int width, int height, int textureWidth, int textureHeight)
		{
			var previous = Game.Renderer;
			Game.Renderer = null;
			try
			{
				var pixels = new byte[width * height * 4];
				for (var i = 0; i < pixels.Length; i++)
					pixels[i] = i % 4 == 3 ? byte.MaxValue : (byte)(i + 1);
				using var stream = new MemoryStream(new Png(pixels, SpriteFrameType.Bgra32, width, height).Save());
				using var sheet = new Sheet(SheetType.BGRA, stream);
				Assert.That(sheet.Size, Is.EqualTo(new Size(textureWidth, textureHeight)));
				var actual = sheet.GetData();
				for (var y = 0; y < textureHeight; y++)
					for (var x = 0; x < textureWidth; x++)
						for (var channel = 0; channel < 4; channel++)
							Assert.That(actual[(y * textureWidth + x) * 4 + channel],
								Is.EqualTo(x < width && y < height ? pixels[(y * width + x) * 4 + channel] : 0));
			}
			finally { Game.Renderer = previous; }
		}
	}
}

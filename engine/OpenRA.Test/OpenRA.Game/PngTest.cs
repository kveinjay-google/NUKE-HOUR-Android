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

using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRA.FileFormats;
using OpenRA.Graphics;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture]
	public class PngTests
	{
		[Test]
		public void Save_ShouldProduceValidPngFile()
		{
			// Arrange
			var colors = Enumerable.Range(0, 256).Select(i => Color.FromArgb(i, i, i)).ToArray();
			var png = new Png(new byte[10 * 20], SpriteFrameType.Indexed8, 10, 20, colors);

			// Act
			var result = png.Save();

			// Assert
			Assert.IsTrue(Png.Verify(new MemoryStream(result)));
		}

		[Test]
		public void Save_Method_Should_Write_Indexed8_Palette_If_256_Colors_Or_Less()
		{
			// Arrange
			var colors = Enumerable.Range(0, 256).Select(i => Color.FromArgb(i, i, i)).ToArray();
			var png = new Png(new byte[10 * 20], SpriteFrameType.Indexed8, 10, 20, colors);

			// Act
			var result = png.Save();

			// Assert
			// Byte at index 25 contains color type information
			// 0x03 represents Indexed8 with a palette
			var colorTypeByte = result[25];
			Assert.That(colorTypeByte, Is.EqualTo(0x03));
		}

		[Test]
		public void Save_Method_Should_Write_Rgba32_If_Alpha_Channel_Required()
		{
			// Arrange
			var png = new Png(new byte[10 * 20 * 4], SpriteFrameType.Rgba32, 10, 20);

			// Act
			var result = png.Save();

			// Assert
			// Byte at index 25 contains color type information
			// 0x06 represents RGBA32 with alpha
			var colorTypeByte = result[25];
			Assert.That(colorTypeByte, Is.EqualTo(0x06));
		}

		[Test]
		public void Save_ShouldThrowException_WhenDataLenghtNotEqualExpectedLenght()
		{
			// Arrange
			var colors = Enumerable.Range(0, 256).Select(i => Color.FromArgb(i, i, i)).ToArray();

			// Act
			void TestDelegate() => new Png(new byte[10 * 20], SpriteFrameType.Indexed8, 100, 20, colors);

			// Assert
			var ex = Assert.Throws<InvalidDataException>(TestDelegate);
			Assert.That(ex.Message, Is.EqualTo("Input data does not match expected length"));
		}

		[Test]
		public void PngConstructor_InvalidSignature_ThrowsInvalidDataException()
		{
			// Arrange
			byte[] invalidSignature = { 0x00, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07 };

			// Act & Assert
			var exception = Assert.Throws<InvalidDataException>(() => new Png(new MemoryStream(invalidSignature)));
			StringAssert.Contains("PNG Signature is bogus", exception.Message);
		}

		[Test]
		public void PngConstructor_HeaderNotFirst_ThrowsInvalidDataException()
		{
			// Arrange
			var invalidPngData = new byte[]
			{
				0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a,
				0x00, 0x00, 0x00, 0x00, 0x49, 0x45, 0x4e, 0x44,
				0x00, 0x00, 0x00, 0x00,
			};

			// Act & Assert
			var exception = Assert.Throws<InvalidDataException>(() => new Png(new MemoryStream(invalidPngData)));
			StringAssert.Contains("Invalid PNG file - header does not appear first.", exception.Message);
		}

		[Test]
		public void PngConstructor_DuplicateIhdrHeader_ThrowsInvalidDataException()
		{
			// Arrange
			var invalidPngData = new byte[]
			{
				0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a,
				0x00, 0x00, 0x00, 0x0d, 0x49, 0x48, 0x44, 0x52,
				0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
				0x49, 0x48, 0x44, 0x52, 0x00, 0x00, 0x00, 0x00,
			};

			using (var stream = new MemoryStream(invalidPngData))
			{
				// Act & Assert
				var exception = Assert.Throws<EndOfStreamException>(() => new Png(stream));
			}
		}

		public void PngConstructor_CompressionMethodNotSupported_ThrowsInvalidDataException()
		{
			// Arrange
			var invalidPngData = new byte[]
			{
				0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a,
				0x00, 0x00, 0x00, 0x0d, 0x49, 0x48, 0x44, 0x52,
				0x00, 0x00, 0x00, 0x00, 0x08, 0x02, 0x00, 0x00,
				0x49, 0x48, 0x44, 0x52, 0x00, 0x00, 0x00, 0x00,
			};

			using (var stream = new MemoryStream(invalidPngData))
			{
				// Act & Assert
				var exception = Assert.Throws<InvalidDataException>(() => new Png(stream));
				Assert.AreEqual("Compression method not supported", exception.Message);
			}
		}

		[Test]
		public void Constructor_ThrowsExceptionForNullPaletteIfTypeIsIndexed8()
		{
			// Arrange
			const int Width = 100;
			const int Height = 100;
			const SpriteFrameType Type = SpriteFrameType.Indexed8;

			// Act and Assert
			Assert.Throws<InvalidDataException>(() => new Png(new byte[Width * Height], Type, Width, Height, null));
		}

		[TestCase("iVBORw0KGgoAAAANSUhEUgAAAAUAAAADBAMAAACpGNjLAAAAMFBMVEUAAQIDBAUGBwgJCgsMDQ4PEBESExQVFhcYGRobHB0eHyAhIiMkJSYnKCkqKywtLi+tl47vAAAAAXRSTlOArV5bRgAAAAN0RVh0awB2ywTzkAAAAAVJREFUeJxjFFKT4j4vAAAAD0lEQVSSYVIUEmBhFBIAAAUoAL6iG/ZhAAAAAElFTkSuQmCC", new byte[] { 1, 2, 3, 4, 5, 3, 3, 4, 6, 6, 3, 4, 5, 8, 7 })]
		[TestCase("iVBORw0KGgoAAAANSUhEUgAAAAkAAAABAQMAAAA2DBY+AAAABlBMVEUAAQIDBAUkTtcmAAAAAXRSTlOArV5bRgAAAAN0RVh0awB2ywTzkAAAAAVJREFUeJxjXHUOSE5JAAAABklEQVQNAAIwAYIYp/RIAAAAAElFTkSuQmCC", new byte[] { 1, 0, 1, 0, 1, 0, 1, 0, 1 })]
		[TestCase("iVBORw0KGgoAAAANSUhEUgAAAAcAAAACAgMAAADp8S7zAAAADFBMVEUAAQIDBAUGBwgJCgvcTDicAAAAAXRSTlOArV5bRgAAAAN0RVh0awB2ywTzkAAAAAVJREFUeJxjkH7+1Q+DAAAACUlEQVTCzDcTAATbAarTKBU9AAAAAElFTkSuQmCC", new byte[] { 0, 1, 2, 3, 3, 2, 1, 0, 1, 2, 3, 0, 1, 2 })]
		public void PackedRowsAreUnfilteredBeforeUnpacking(string fixture, byte[] expected)
		{
			using var stream = new MemoryStream(System.Convert.FromBase64String(fixture));
			var image = new Png(stream);
			Assert.That(image.Data, Is.EqualTo(expected));
			Assert.That(image.Palette[0].A, Is.EqualTo(128));
			Assert.That(image.EmbeddedData["k"], Is.EqualTo("v"));
		}

		[TestCase("iVBORw0KGgoAAAANSUhEUgAAAAIAAAABAQMAAADO7O3JAAAABlBMVEUAAQIDBAUkTtcmAAAAA3RSTlMAAAD6dsTeAAAAA3RFWHRrAHbLBPOQAAAABUlEQVR4nGNgAF3UsgUAAAAFSURBVAAAAgABOA+9MQAAAABJRU5ErkJggg==")]
		[TestCase("iVBORw0KGgoAAAANSUhEUgAAAAIAAAABAgMAAACJTJcZAAAADFBMVEUAAQIDBAUGBwgJCgvcTDicAAAAAXRSTlOArV5bRgAAAAN0RVh0awB2ywTzkAAAAAVJREFUeJxjYABd1LIFAAAAA0lEQVQAAAIXxC+OAAAAAElFTkSuQmCC")]
		[TestCase("iVBORw0KGgoAAAANSUhEUgAAAAIAAAABAQMAAADO7O3JAAAABlBMVEUAAQIDBAUkTtcmAAAAAXRSTlOArV5bRgAAAAN0RVh0awB2ywTzkAAAAAVJREFUeJxjYGAQZtNdAAAABklEQVQAAAADAAFFt5cPAAAAAElFTkSuQmCC")]
		public void RejectsInvalidPaletteAlphaLengthAndIncompleteOrExcessImageData(string fixture)
		{
			using var stream = new MemoryStream(System.Convert.FromBase64String(fixture));
			Assert.Throws<InvalidDataException>(() => new Png(stream));
		}

		[TestCase(0, 1, 8)]
		[TestCase(1, -1, 8)]
		[TestCase(65536, 65536, 8)]
		[TestCase(1, 1, 3)]
		public void RejectsInvalidIndexedHeaderBeforeAllocatingPixels(int width, int height, byte bits)
		{
			var bytes = new Png(new byte[1], SpriteFrameType.Indexed8, 1, 1, new[] { Color.FromArgb(0, 0, 0) }).Save();
			System.BitConverter.GetBytes(System.Net.IPAddress.HostToNetworkOrder(width)).CopyTo(bytes, 16);
			System.BitConverter.GetBytes(System.Net.IPAddress.HostToNetworkOrder(height)).CopyTo(bytes, 20);
			bytes[24] = bits;
			Assert.Throws<InvalidDataException>(() => new Png(new MemoryStream(bytes)));
		}

		[Test]
		public void RoundTripsMultipleInflateBuffers()
		{
			var pixels = new byte[131 * 129 * 4];
			new System.Random(9851).NextBytes(pixels);
			var encoded = new Png(pixels, SpriteFrameType.Rgba32, 131, 129).Save();
			var decoded = new Png(new MemoryStream(encoded));
			Assert.That(decoded.Data, Is.EqualTo(pixels));
		}

		[Test]
		public void RepeatedPngReadsReuseCompressedStorage()
		{
			var pixels = new byte[320 * 192 * 4];
			new System.Random(735).NextBytes(pixels);
			var data = new Png(pixels, SpriteFrameType.Rgba32, 320, 192).Save();
			using var input = new MemoryStream(data);
			for (var i = 0; i < 3; i++)
			{
				input.Position = 0;
				Assert.That(new Png(input).Data.SequenceEqual(pixels), Is.True);
			}

			const int Reads = 8;
			var start = System.GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < Reads; i++)
			{
				input.Position = 0;
				System.GC.KeepAlive(new Png(input));
			}

			var allocated = System.GC.GetAllocatedBytesForCurrentThread() - start;
			Assert.That(allocated, Is.LessThan(Reads * (pixels.Length + 64 * 1024)));
		}

		[TestCase(1, 1)]
		[TestCase(4096, 5)]
		[TestCase(512, 301)]
		[TestCase(9, 256)]
		public void PngStorageBoundariesAcceptDifferentImageLengths(int width, int height)
		{
			var pixels = new byte[width * height * 4];
			new System.Random(225).NextBytes(pixels);
			var encoded = new Png(pixels, SpriteFrameType.Rgba32, width, height).Save();
			using var stream = new MemoryStream(encoded);
			Assert.That(new Png(stream).Data.SequenceEqual(pixels), Is.True);
		}

		// The first row uses each of None, Sub, Up, Average and Paeth.
		// The second always uses Up and depends on the reconstructed first row.
		[TestCase("iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAABytg0kAAAAF0lEQVR4nGNg5tT8zaR0hZ+JEQiYgAAAHJoCRtu+iAMAAAAASUVORK5CYII=")]
		[TestCase("iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAABytg0kAAAAF0lEQVR4nGNk5tT8/V9ytQgTIxAwAQEAJ4gDF/RU6qEAAAAASUVORK5CYII=")]
		[TestCase("iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAABytg0kAAAAF0lEQVR4nGNi5tT8zaR0hZ+JEQiYgAAAHL4CSMmMPbQAAAAASUVORK5CYII=")]
		[TestCase("iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAABytg0kAAAAF0lEQVR4nGNm5tT8zSh3YBITIxAwAQEAINUCs7WPFRcAAAAASUVORK5CYII=")]
		[TestCase("iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAABytg0kAAAAF0lEQVR4nGNh5tT8/V9ytQgTIxAwAQEAJ74DGoGJ3yEAAAAASUVORK5CYII=")]
		public void FirstRowUsesImplicitZeroNeighbors(string fixture)
		{
			using var stream = new MemoryStream(System.Convert.FromBase64String(fixture));
			Assert.That(new Png(stream).Data, Is.EqualTo(new byte[]
			{
				3, 9, 41, 251, 2, 34, 212, 15,
				4, 10, 42, 252, 4, 36, 214, 17
			}));
		}

		[Test]
		public void LimitsTextEntriesAndPreservesEmptyValues()
		{
			var png = new Png(new byte[4], SpriteFrameType.Rgba32, 1, 1);
			for (var i = 0; i < 4096; i++)
				png.EmbeddedData.Add("key" + i, string.Empty);

			using var allowed = new MemoryStream(png.Save());
			var decoded = new Png(allowed);
			Assert.That(decoded.EmbeddedData.Count, Is.EqualTo(4096));
			Assert.That(decoded.EmbeddedData["key4095"], Is.Empty);

			png.EmbeddedData.Add("excess", "value");
			using var excessive = new MemoryStream(png.Save());
			Assert.Throws<InvalidDataException>(() => new Png(excessive));
		}

		[Test]
		public void RepeatedKeywordsCountAsSeparateTextChunks()
		{
			var png = new Png(new byte[4], SpriteFrameType.Rgba32, 1, 1);
			var plain = png.Save();
			png.EmbeddedData.Add("k", "a");
			var first = png.Save();
			png.EmbeddedData["k"] = "b";
			var second = png.Save();
			var start = plain.Length - 12;
			var chunkSize = first.Length - plain.Length;
			using var stream = new MemoryStream();
			stream.Write(plain, 0, start);
			for (var i = 0; i < 4095; i++)
				stream.Write(first, start, chunkSize);
			stream.Write(second, start, chunkSize + 12);
			stream.Position = 0;
			Assert.That(new Png(stream).EmbeddedData["k"], Is.EqualTo("b"));

			stream.Position -= 12;
			stream.Write(first, start, chunkSize + 12);
			stream.Position = 0;
			Assert.Throws<InvalidDataException>(() => new Png(stream));
		}

		// Simulate the large final chunk without allocating the declared payload.
		sealed class DeclaredTail : MemoryStream
		{
			public DeclaredTail(byte[] bytes)
				: base(bytes, false) { }

			public override long Length => base.Length + 8 * 1024 * 1024 + 4;
		}

		[Test]
		public void TextLimitIncludesEarlierChunksBeforeReadingTheNextPayload()
		{
			var png = new Png(new byte[4], SpriteFrameType.Rgba32, 1, 1);
			png.EmbeddedData.Add("first", "value");
			var bytes = png.Save();
			// Replace IEND with the header of an 8 MiB tEXt chunk.
			new byte[] { 0, 128, 0, 0, 116, 69, 88, 116 }.CopyTo(bytes, bytes.Length - 12);
			using var stream = new DeclaredTail(bytes);
			Assert.Throws<InvalidDataException>(() => new Png(stream));
		}
	}
}

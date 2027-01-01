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
using System.IO;
using NUnit.Framework;
using OpenRA.FileSystem;
using OpenRA.Graphics;
using OpenRA.Mods.Common.SpriteLoaders;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class ArchiveSpriteReadTest
	{
		sealed class Archive : MemoryStream
		{
			public int Reads;
			public int Disposals;
			public long HighWater;

			public Archive(byte[] bytes)
				: base(bytes, false) { }

			public override int Read(Span<byte> buffer)
			{
				Reads++;
				var count = base.Read(buffer);
				HighWater = Math.Max(HighWater, Position);
				return count;
			}

			protected override void Dispose(bool disposing)
			{
				if (disposing)
					Disposals++;
				base.Dispose(disposing);
			}
		}

		sealed class Files : IReadOnlyFileSystem
		{
			public const int Prefix = 37;
			public readonly Archive File;
			readonly int length;

			public Files(byte[] contents, int truncate = 0)
			{
				var archive = new byte[Prefix + contents.Length + 31];
				contents.CopyTo(archive, Prefix);
				File = new Archive(archive);
				length = contents.Length - truncate;
			}

			public bool TryOpen(string filename, out Stream stream)
			{
				stream = new SegmentStream(File, Prefix, length);
				return true;
			}

			public bool TryGetPackageContaining(string path, out IReadOnlyPackage package, out string filename) =>
				throw new NotSupportedException();
			public Stream Open(string filename) => throw new NotSupportedException();
			public bool Exists(string filename) => true;
			public bool IsExternalFile(string filename) => false;
		}

		static byte[] CompressedImage()
		{
			using var output = new MemoryStream();
			using var writer = new BinaryWriter(output);
			foreach (var word in new ushort[] { 0, 16, 1024, 3 })
				writer.Write(word);
			for (var i = 0; i < 3; i++)
			{
				writer.Write(0);
				writer.Write((ushort)16);
				writer.Write((ushort)1024);
				writer.Write((byte)3);
				writer.Write(new byte[11]);
				writer.Write(8 + 3 * 24 + i * 1024 * 18);
			}

			for (var y = 0; y < 3 * 1024; y++)
			{
				writer.Write((ushort)18);
				for (var x = 0; x < 16; x++)
					writer.Write((byte)(1 + (x + y) % 251));
			}

			return output.ToArray();
		}

		[Test]
		public void BufferedSeeksReportPositionsRelativeToTheEntry()
		{
			var bytes = CompressedImage();
			var files = new Files(bytes);
			Assert.That(files.TryOpen("entry.shp", out var entry), Is.True);
			using var stream = new BufferedStream(entry, 16384);
			Assert.That(stream.ReadByte(), Is.EqualTo(bytes[0]));
			Assert.That(stream.Seek(6000, SeekOrigin.Begin), Is.EqualTo(6000));
			Assert.That(stream.ReadByte(), Is.EqualTo(bytes[6000]));
			Assert.That(stream.Seek(-500, SeekOrigin.Current), Is.EqualTo(5501));
			Assert.That(stream.ReadByte(), Is.EqualTo(bytes[5501]));
			Assert.That(stream.Seek(-2, SeekOrigin.End), Is.EqualTo(bytes.Length - 2));
			Assert.That(stream.ReadByte(), Is.EqualTo(bytes[bytes.Length - 2]));
			Assert.That(files.File.HighWater, Is.LessThanOrEqualTo(Files.Prefix + bytes.Length));
		}

		[Test]
		public void CompressedFramesReadInBlocksAcrossScanlinesAndReleaseTheLease()
		{
			var bytes = CompressedImage();
			var files = new Files(bytes);
			using var cache = new SpriteCache(files, new ISpriteLoader[] { new ShpTSLoader() }, 16, 16);
			var frames = cache.LoadFramesUncached("TANK.SHP");
			Assert.That(files.File.Disposals, Is.EqualTo(1));
			Assert.That(files.File.HighWater, Is.EqualTo(Files.Prefix + bytes.Length));
			Assert.That(files.File.Reads, Is.InRange(1, 8));
			Assert.That(frames.Length, Is.EqualTo(3));
			for (var i = 0; i < frames.Length; i++)
			{
				var expected = new byte[1024 * 16];
				for (var y = 0; y < 1024; y++)
					Array.Copy(bytes, 8 + 3 * 24 + (i * 1024 + y) * 18 + 2, expected, y * 16, 16);
				Assert.That(frames[i].Data, Is.EqualTo(expected));
			}
		}

		[Test]
		public void TruncatedFrameCannotReadTheFollowingArchiveEntry()
		{
			var bytes = CompressedImage();
			var files = new Files(bytes, 1);
			using var cache = new SpriteCache(files, new ISpriteLoader[] { new ShpTSLoader() }, 16, 16);
			var error = Assert.Throws<InvalidDataException>(() => cache.LoadFramesUncached("broken.shp"));
			Assert.That(error.Message, Does.Contain("broken.shp"));
			Assert.That(error.Message, Does.Contain("length=" + (bytes.Length - 1)));
			Assert.That(files.File.HighWater, Is.LessThanOrEqualTo(Files.Prefix + bytes.Length - 1));
			Assert.That(files.File.Disposals, Is.EqualTo(1));
		}

		sealed class FallbackLoader : ISpriteLoader
		{
			public bool TryParseSprite(Stream s, string filename, out ISpriteFrame[] frames, out TypeDictionary metadata)
			{
				Assert.That(s.Position, Is.Zero);
				Assert.That(s.ReadByte(), Is.EqualTo(11));
				s.Position = s.Length - 1;
				Assert.That(s.ReadByte(), Is.EqualTo(19));
				Assert.That(s.ReadByte(), Is.EqualTo(-1));
				metadata = null;
				frames = Array.Empty<ISpriteFrame>();
				return true;
			}
		}

		[Test]
		public void RejectedShpProbeLeavesTheEntryAvailableToOtherLoaders()
		{
			var files = new Files(new byte[] { 11, 12, 13, 14, 15, 16, 17, 18, 19 });
			using var cache = new SpriteCache(files, new ISpriteLoader[] { new ShpTSLoader(), new FallbackLoader() }, 16, 16);
			Assert.That(cache.LoadFramesUncached("example.shp"), Is.Empty);
			Assert.That(files.File.Disposals, Is.EqualTo(1));
			Assert.That(files.File.HighWater, Is.EqualTo(Files.Prefix + 9));
		}
	}
}

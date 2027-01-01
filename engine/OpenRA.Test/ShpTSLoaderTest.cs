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
using System.Linq;
using NUnit.Framework;
using OpenRA.Graphics;
using OpenRA.Mods.Common.SpriteLoaders;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class ShpTSLoaderTest
	{
		sealed class CountingStream : MemoryStream
		{
			public int Repositions;
			public long HighWater;
			public CountingStream(byte[] data)
				: base(data, false) { }

			public override long Position
			{
				get => base.Position;
				set { Repositions++; base.Position = value; }
			}

			public override int Read(byte[] buffer, int offset, int count)
			{
				var n = base.Read(buffer, offset, Math.Min(count, 7));
				HighWater = Math.Max(HighWater, Position);
				return n;
			}

			public override int Read(Span<byte> buffer)
			{
				var n = base.Read(buffer[..Math.Min(buffer.Length, 7)]);
				HighWater = Math.Max(HighWater, Position);
				return n;
			}
		}

		static byte[] Sprite(byte[] pixels, params (int Width, int Height, int Format, long Offset)[] frames)
		{
			using var output = new MemoryStream();
			using var writer = new BinaryWriter(output);
			writer.Write((ushort)0);
			writer.Write((ushort)8);
			writer.Write((ushort)6);
			writer.Write((ushort)frames.Length);
			foreach (var (width, height, format, offset) in frames)
			{
				writer.Write((ushort)3);
				writer.Write((ushort)2);
				writer.Write((ushort)width);
				writer.Write((ushort)height);
				writer.Write((byte)format);
				writer.Write(new byte[11]);
				writer.Write((uint)offset);
			}

			writer.Write(pixels);
			return output.ToArray();
		}

		static bool Parse(Stream input, out ISpriteFrame[] frames) =>
			new ShpTSLoader().TryParseSprite(input, "test.shp", out frames, out _);

		[Test]
		public void ContiguousRawAnimationReadsSequentiallyDespiteShortReads()
		{
			const int Count = 128;
			const int Start = 8 + Count * 24;
			var pixels = Enumerable.Range(0, Count * 16).Select(i => (byte)(i % 251)).ToArray();
			var data = Sprite(pixels, Enumerable.Range(0, Count).Select(i => (4, 4, i % 2, (long)Start + 16 * i)).ToArray());
			using var stream = new CountingStream(data);
			Assert.That(Parse(stream, out var frames), Is.True);
			Assert.That(stream.Position, Is.Zero);
			Assert.That(stream.Repositions, Is.LessThanOrEqualTo(2));
			Assert.That(frames.Length, Is.EqualTo(Count));
			for (var i = 0; i < Count; i++)
			{
				Assert.That(frames[i].Data, Is.EqualTo(pixels.Skip(i * 16).Take(16)));
				Assert.That(((IRawIndexedFrame)frames[i]).RawPixelOffset, Is.EqualTo(Start + i * 16));
			}
		}

		[Test]
		public void MixedFormatsPreservePaddingBlankOffsetsAndSharedOrUnorderedPixels()
		{
			const int Start = 8 + 6 * 24;
			var bytes = Sprite(new byte[]
			{
				1, 2, 3, 4,
				5, 0, 5, 6, 7, 8, 9, 10,
				6, 0, 11, 0, 2, 12, 4, 0, 0, 4,
				13, 14, 15
			}, (0, 0, 1, 0), (4, 2, 3, Start + 12), (2, 2, 1, Start),
				(3, 2, 2, Start + 4), (3, 1, 0, Start + 22), (2, 2, 0, Start));
			using var stream = new CountingStream(bytes);
			Assert.That(Parse(stream, out var frames), Is.True);
			Assert.That(stream.Position, Is.Zero);
			Assert.That(frames[0].Data, Is.Null);
			Assert.That(frames[1].Data, Is.EqualTo(new byte[] { 11, 0, 0, 12, 0, 0, 0, 0 }));
			Assert.That(frames[2].Data, Is.EqualTo(new byte[] { 1, 2, 3, 4 }));
			Assert.That(frames[3].Data, Is.EqualTo(new byte[] { 5, 6, 7, 0, 8, 9, 10, 0 }));
			Assert.That(frames[4].Data, Is.EqualTo(new byte[] { 13, 14, 15, 0, 0, 0, 0, 0 }));
			Assert.That(frames[4].Size, Is.EqualTo(new Size(4, 2)));
			Assert.That(frames[4].FrameSize, Is.EqualTo(new Size(8, 6)));
			Assert.That(frames[4].Offset, Is.EqualTo(new float2(1, 0)));
			Assert.That(frames[5].Data, Is.EqualTo(frames[2].Data));
			foreach (var i in new[] { 0, 1, 3, 4 })
				Assert.That(((IRawIndexedFrame)frames[i]).RawPixelOffset, Is.EqualTo(-1));
		}

		[Test]
		public void FailedProbesRewindToOriginalPosition()
		{
			foreach (var bytes in new[]
			{
				Array.Empty<byte>(), new byte[7], new byte[8],
				Sprite(Array.Empty<byte>(), (0, 0, 0, 0)),
				Sprite(Array.Empty<byte>(), (2, 2, 4, 32)),
				Sprite(Array.Empty<byte>(), (2, 2, 1, 32)).Take(31).ToArray()
			})
			{
				using var stream = new MemoryStream(new byte[] { 17, 23 }.Concat(bytes).ToArray());
				stream.Position = 2;
				Assert.That(Parse(stream, out var frames), Is.False);
				Assert.That(frames, Is.Null);
				Assert.That(stream.Position, Is.EqualTo(2));
			}
		}

		[Test]
		public void InvalidLaterHeadersFailBeforeReadingAnyPayload()
		{
			foreach (var bad in new (int, int, int, long)[]
			{
				(2, 2, 0, 55), (2, 2, 0, uint.MaxValue), (2, 2, 0, 57),
				(65535, 65535, 3, 56), (8, 4, 3, 56), (2, 2, 2, 59)
			})
			{
				var bytes = Sprite(new byte[4], (2, 2, 0, 56), bad);
				using var stream = new CountingStream(bytes);
				Assert.Throws<InvalidDataException>(() => Parse(stream, out _));
				Assert.That(stream.Position, Is.Zero);
				Assert.That(stream.HighWater, Is.LessThanOrEqualTo(56));
			}
		}

		[Test]
		public void RetailEndOfRowTransparentPaddingNeverWritesIntoTheNextRow()
		{
			// Some retail SHPs encode an extra transparent pixel on a non-final row.
			var data = Sprite(new byte[] { 5, 0, 7, 0, 2, 4, 0, 8, 9 }, (2, 2, 3, 32));
			using var stream = new MemoryStream(data);
			Assert.That(Parse(stream, out var frames), Is.True);
			Assert.That(frames[0].Data, Is.EqualTo(new byte[] { 7, 0, 8, 9 }));
		}

		[Test]
		public void MalformedScanlinesDoNotCrossRowsOrReadPastStream()
		{
			foreach (var bytes in new[]
			{
				Sprite(new byte[] { 1, 0 }, (2, 1, 2, 32)),
				Sprite(new byte[] { 4, 0, 1 }, (2, 1, 2, 32)),
				Sprite(new byte[] { 5, 0, 1, 2, 3 }, (2, 1, 2, 32)),
				Sprite(new byte[] { 1, 0 }, (2, 1, 3, 32)),
				Sprite(new byte[] { 3, 0, 0 }, (2, 1, 3, 32)),
				Sprite(new byte[] { 4, 0, 0, 4 }, (2, 1, 3, 32)),
				Sprite(new byte[] { 4, 0, 1, 2, 4, 0, 0, 3 }, (2, 2, 3, 32)),
				Sprite(new byte[] { 5, 0, 0, 3, 9 }, (2, 1, 3, 32)),
				Sprite(new byte[] { 5, 0, 1, 2, 3 }, (2, 1, 3, 32)),
				Sprite(new byte[] { 6, 0, 0, 1 }, (2, 1, 3, 32))
			})
			{
				using var stream = new MemoryStream(bytes);
				Assert.Throws<InvalidDataException>(() => Parse(stream, out _));
				Assert.That(stream.Position, Is.Zero);
			}
		}
	}
}

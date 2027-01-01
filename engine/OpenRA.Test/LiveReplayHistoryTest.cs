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
using NUnit.Framework;
using OpenRA.Server;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class LiveReplayHistoryTest
	{
		[Test]
		public void PreservesInitialOrdersAndLiveTailWithoutSharingMutablePackets()
		{
			var history = new LiveReplayHistory(1024, 10);
			var data = new byte[] { 1, 2 };
			history.Append(0, data, 0);
			data[0] = 99;
			var reader = history.CreateReader(1024);
			Assert.That(reader.TryRead(out var from, out var packet), Is.EqualTo(LiveReplayReadResult.Record));
			Assert.That(from, Is.Zero);
			Assert.That(packet, Is.EqualTo(new byte[] { 0, 0, 0, 0, 1, 2 }));
			packet[4] = 88;
			var other = history.CreateReader(1024);
			other.TryRead(out _, out packet);
			Assert.That(packet[4], Is.EqualTo(1));
			Assert.That(reader.TryRead(out _, out _), Is.EqualTo(LiveReplayReadResult.Waiting));
			history.Append(123, new byte[] { 3 }, 7);
			Assert.That(reader.TryRead(out from, out packet), Is.EqualTo(LiveReplayReadResult.Record));
			Assert.That(from, Is.EqualTo(7));
			Assert.That(BitConverter.ToInt32(packet, 0), Is.EqualTo(123));
			history.Complete();
			Assert.That(reader.TryRead(out _, out _), Is.EqualTo(LiveReplayReadResult.Completed));
			Assert.That(history.Append(124, Array.Empty<byte>(), 7), Is.False);
		}

		[TestCase(12, 10)]
		[TestCase(1024, 1)]
		public void CapacityOverflowInvalidatesEntireHistoryInsteadOfSkippingFrames(int bytes, int records)
		{
			var history = new LiveReplayHistory(bytes, records);
			Assert.That(history.Append(0, Array.Empty<byte>(), 0), Is.True);
			var reader = history.CreateReader(1024);
			Assert.That(history.Append(1, Array.Empty<byte>(), 1), Is.False);
			Assert.That(history.Available, Is.False);
			Assert.That(history.StoredBytes, Is.Zero);
			Assert.That(reader.TryRead(out _, out _), Is.EqualTo(LiveReplayReadResult.Unavailable));
			Assert.That(history.Append(2, Array.Empty<byte>(), 1), Is.False);
		}

		[Test]
		public void SlowReaderFailsPermanentlyWhileFastReaderAndWriterContinue()
		{
			var history = new LiveReplayHistory(1024, 20);
			var slow = history.CreateReader(12);
			var fast = history.CreateReader(12);
			history.Append(1, Array.Empty<byte>(), 1);
			Assert.That(fast.TryRead(out _, out _), Is.EqualTo(LiveReplayReadResult.Record));
			history.Append(2, Array.Empty<byte>(), 1);
			Assert.That(slow.TryRead(out _, out _), Is.EqualTo(LiveReplayReadResult.TooSlow));
			Assert.That(slow.TryRead(out _, out _), Is.EqualTo(LiveReplayReadResult.TooSlow));
			Assert.That(fast.TryRead(out _, out _), Is.EqualTo(LiveReplayReadResult.Record));
			Assert.That(history.Available, Is.True);
		}

		[Test]
		public void StatelessCursorCanReplayFromBeginningAndRejectsUnknownOffsets()
		{
			var history = new LiveReplayHistory();
			Assert.That(history.Epoch, Is.Not.EqualTo(new LiveReplayHistory().Epoch));
			history.Append(0, new byte[] { 1 }, 0);
			history.Append(0, new byte[] { 2 }, 0);
			Assert.That(history.Read(0, out _, out var first), Is.EqualTo(LiveReplayReadResult.Record));
			Assert.That(history.Read(0, out _, out var retry), Is.EqualTo(LiveReplayReadResult.Record));
			Assert.That(retry, Is.EqualTo(first));
			Assert.That(history.Read(-1, out _, out _), Is.EqualTo(LiveReplayReadResult.InvalidCursor));
			Assert.That(history.Read(3, out _, out _), Is.EqualTo(LiveReplayReadResult.InvalidCursor));
			Assert.That(history.Read(2, out _, out _), Is.EqualTo(LiveReplayReadResult.Waiting));
		}

		[Test]
		public void OversizedPacketFailsClosedBeforeAllocation()
		{
			var history = new LiveReplayHistory();
			Assert.That(history.Append(1, new byte[LiveReplayHistory.MaximumPacketBytes], 1), Is.False);
			Assert.That(history.Available, Is.False);
			Assert.That(history.Count, Is.Zero);
		}

		[TestCase(-1)]
		[TestCase(0)]
		[TestCase(int.MaxValue)]
		public void RejectsUnsafeLimitsBeforeAllocating(int value)
		{
			Assert.Throws<ArgumentOutOfRangeException>(() => new LiveReplayHistory(value, 10));
			Assert.Throws<ArgumentOutOfRangeException>(() => new LiveReplayHistory(1024, value));
			Assert.Throws<ArgumentOutOfRangeException>(() => new LiveReplayHistory().CreateReader(value));
		}
	}
}

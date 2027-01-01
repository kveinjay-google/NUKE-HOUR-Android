using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRA.Network;

namespace OpenRA.Test
{
	[TestFixture, NonParallelizable]
	public sealed class BoundedConnectionWriterTest
	{
		sealed class ControlledStream : MemoryStream
		{
			public readonly TaskCompletionSource<bool> Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
			public readonly TaskCompletionSource<bool> Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
			public bool Fail;
			public bool BlockSecond;
			public readonly TaskCompletionSource<bool> SecondEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
			readonly TaskCompletionSource<bool> secondRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);
			int writes;
			public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token = default)
			{
				Entered.TrySetResult(true);
				if (Interlocked.Increment(ref writes) > 1 && BlockSecond)
				{
					SecondEntered.TrySetResult(true);
					await secondRelease.Task.WaitAsync(token);
				}
				else
					await Release.Task.WaitAsync(token);
				if (Fail) throw new IOException("Injected write failure");
				await base.WriteAsync(buffer, token);
			}
		}

		[TestCase(1, 100, 1)]
		[TestCase(10, 1, 1)]
		[Test, Timeout(3000)]
		public async Task LimitsIncludeActiveWriteAndOverflowCloses(int batchLimit, int byteLimit, int size)
		{
			using var stream = new ControlledStream();
			var closes = 0;
			using var writer = new BoundedConnectionWriter(stream, () => Interlocked.Increment(ref closes), batchLimit: batchLimit, byteLimit: byteLimit);
			Assert.That(writer.Enqueue(new byte[size]), Is.True);
			await stream.Entered.Task.WaitAsync(TimeSpan.FromSeconds(1));
			Assert.That(writer.Enqueue(new byte[size]), Is.False);
			await writer.Completion.WaitAsync(TimeSpan.FromSeconds(1));
			Assert.That(closes, Is.EqualTo(1));
			Assert.That(writer.FailureReason, Is.EqualTo(ConnectionWriteFailure.Overflow));
		}

		[Test, Timeout(3000)]
		public async Task OwnedFifoBatchesDrainAndCloseOnce()
		{
			using var stream = new ControlledStream();
			var closes = 0;
			using var writer = new BoundedConnectionWriter(stream, () => Interlocked.Increment(ref closes));
			var data = new byte[] { 1, 2 };
			Assert.That(writer.Enqueue(data), Is.True);
			await stream.Entered.Task.WaitAsync(TimeSpan.FromSeconds(1));
			data[0] = 9;
			Assert.That(writer.Enqueue(new byte[] { 3, 4 }), Is.True);
			writer.Complete();
			Assert.That(writer.Enqueue(data), Is.False);
			stream.Release.SetResult(true);
			await writer.Completion.WaitAsync(TimeSpan.FromSeconds(1));
			writer.Dispose();
			writer.Complete();
			Assert.That(stream.ToArray(), Is.EqualTo(new byte[] { 1, 2, 3, 4 }));
			Assert.That(closes, Is.EqualTo(1));
		}

		[Test, Timeout(3000)]
		public async Task DeadlineCancelsBlockedWriteAndPendingBatches()
		{
			using var stream = new ControlledStream();
			var closes = 0;
			using var writer = new BoundedConnectionWriter(stream, () => Interlocked.Increment(ref closes), deadlineMilliseconds: 100);
			Assert.That(writer.Enqueue(new byte[1]), Is.True);
			await stream.Entered.Task.WaitAsync(TimeSpan.FromSeconds(1));
			Assert.That(writer.Enqueue(new byte[1]), Is.True);
			writer.Complete();
			await writer.Completion.WaitAsync(TimeSpan.FromSeconds(1));
			Assert.That(closes, Is.EqualTo(1));
			Assert.That(stream.Length, Is.Zero);
			Assert.That(writer.FailureReason, Is.EqualTo(ConnectionWriteFailure.Deadline));
		}

		[Test, Timeout(3000)]
		public async Task OwnedLocalWriteSurvivesSuspensionBudgetAndDrainsInOrder()
		{
			using var stream = new ControlledStream();
			using var writer = new BoundedConnectionWriter(stream, () => { }, deadlineMilliseconds: 50, ownedLocalSession: true);
			writer.Enqueue(new byte[] { 1 });
			await stream.Entered.Task.WaitAsync(TimeSpan.FromSeconds(1));
			writer.Enqueue(new byte[] { 2 });
			await Task.Delay(150);
			Assert.That(writer.Completion.IsCompleted, Is.False);
			stream.Release.SetResult(true);
			writer.Complete();
			await writer.Completion.WaitAsync(TimeSpan.FromSeconds(1));
			Assert.That(stream.ToArray(), Is.EqualTo(new byte[] { 1, 2 }));
			Assert.That(writer.FailureReason, Is.EqualTo(ConnectionWriteFailure.None));
		}

		[TestCase(false)]
		[TestCase(true)]
		[Timeout(3000)]
		public async Task OwnedLocalShutdownStillCancelsBlockedWriter(bool graceful)
		{
			using var stream = new ControlledStream();
			var closes = 0;
			using var writer = new BoundedConnectionWriter(stream, () => Interlocked.Increment(ref closes),
				deadlineMilliseconds: 50, ownedLocalSession: true);
			writer.Enqueue(new byte[1]);
			await stream.Entered.Task.WaitAsync(TimeSpan.FromSeconds(1));
			if (graceful) writer.Complete(); else writer.Dispose();
			await writer.Completion.WaitAsync(TimeSpan.FromSeconds(1));
			Assert.That(closes, Is.EqualTo(1));
			Assert.That(writer.Enqueue(new byte[1]), Is.False);
		}

		[Test, Timeout(3000)]
		public async Task OwnedLocalOverflowRemainsBoundedDuringSuspension()
		{
			using var stream = new ControlledStream();
			using var writer = new BoundedConnectionWriter(stream, () => { }, batchLimit: 1, ownedLocalSession: true);
			Assert.That(writer.Enqueue(new byte[1]), Is.True);
			await stream.Entered.Task.WaitAsync(TimeSpan.FromSeconds(1));
			Assert.That(writer.Enqueue(new byte[1]), Is.False);
			await writer.Completion.WaitAsync(TimeSpan.FromSeconds(1));
			Assert.That(writer.FailureReason, Is.EqualTo(ConnectionWriteFailure.Overflow));
		}

		[Test, Timeout(3000)]
		public async Task QueueWaitConsumesTheSameDeadlineAsTheWrite()
		{
			using var stream = new ControlledStream { BlockSecond = true };
			using var writer = new BoundedConnectionWriter(stream, () => { }, deadlineMilliseconds: 500);
			Assert.That(writer.Enqueue(new byte[1]), Is.True);
			await stream.Entered.Task.WaitAsync(TimeSpan.FromSeconds(1));
			Assert.That(writer.Enqueue(new byte[1]), Is.True);
			await Task.Delay(350);
			stream.Release.SetResult(true);
			await stream.SecondEntered.Task.WaitAsync(TimeSpan.FromSeconds(1));
			await writer.Completion.WaitAsync(TimeSpan.FromMilliseconds(350));
			Assert.That(stream.Length, Is.EqualTo(1), "The queued batch must expire without a fresh full write budget.");
		}

		[TestCase(false)]
		[TestCase(true)]
		[Timeout(3000)]
		public async Task CancellationAndWriteFailureStopWorker(bool fail)
		{
			using var stream = new ControlledStream { Fail = fail };
			var closes = 0;
			using var writer = new BoundedConnectionWriter(stream, () => Interlocked.Increment(ref closes));
			Assert.That(writer.Enqueue(new byte[1]), Is.True);
			await stream.Entered.Task.WaitAsync(TimeSpan.FromSeconds(1));
			if (fail) stream.Release.SetResult(true);
			else writer.Dispose();
			await writer.Completion.WaitAsync(TimeSpan.FromSeconds(1));
			writer.Dispose();
			Assert.That(closes, Is.EqualTo(1));
			Assert.That(writer.Enqueue(new byte[1]), Is.False);
			Assert.That(writer.FailureReason, Is.EqualTo(fail ? ConnectionWriteFailure.WriteFailure : ConnectionWriteFailure.None));
		}

		[TestCase(0, 1, 1)]
		[TestCase(-1, 1, 1)]
		[TestCase(int.MaxValue, 1, 1)]
		[TestCase(1, -1, 1)]
		[TestCase(1, int.MaxValue, 1)]
		[TestCase(1, 1, -1)]
		public void InvalidLimitsFailBeforeWorkerCreation(int batches, int bytes, int deadline)
		{
			using var stream = new MemoryStream();
			Assert.Throws<ArgumentOutOfRangeException>(() => new BoundedConnectionWriter(stream, () => { }, batchLimit: batches, byteLimit: bytes, deadlineMilliseconds: deadline));
		}
	}
}

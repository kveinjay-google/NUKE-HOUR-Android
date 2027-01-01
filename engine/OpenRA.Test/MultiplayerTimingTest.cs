using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.IO;
using System.Text.Json;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRA.Network;

namespace OpenRA.Test
{
	[TestFixture, NonParallelizable]
	public sealed class MultiplayerTimingTest
	{
		[OneTimeTearDown]
		public void ExportOptInDiagnosticFixture()
		{
			var folder = Environment.GetEnvironmentVariable("NUKEHOUR_TIMING_TEST_OUTPUT");
			if (MultiplayerTiming.Enabled && !string.IsNullOrEmpty(folder))
			{
				Directory.CreateDirectory(folder);
				MultiplayerTiming.Save(Path.Combine(folder, "collector-and-lockstep.json"));
			}
		}

		[TestCase(-1)] [TestCase(0)] [TestCase(65537)] [TestCase(int.MaxValue)]
		public void CapacityRejectsUnsafeValuesBeforeAllocation(int capacity) => Assert.Throws<ArgumentOutOfRangeException>(() => new MultiplayerTimingBuffer(capacity));

		[Test]
		public void RingIsBoundedOrderedAndSnapshotDoesNotAliasStorage()
		{
			var b = new MultiplayerTimingBuffer(16);
			for (var i = 0; i < 50; i++) b.Record(MultiplayerMetric.ClientSocketWrite, i, 2, i, i * 10);
			var first = b.Snapshot();
			Assert.That(first.Samples.Select(x => x.Frame), Is.EqualTo(Enumerable.Range(34, 16)));
			Assert.That(first.Overwritten, Is.EqualTo(34));
			Assert.That(first.Counts[(int)MultiplayerMetric.ClientSocketWrite], Is.EqualTo(50));
			Assert.That(first.DurationTotals[(int)MultiplayerMetric.ClientSocketWrite], Is.EqualTo(1225));
			Assert.That(first.DurationMaxima[(int)MultiplayerMetric.ClientSocketWrite], Is.EqualTo(49));
			b.Record(MultiplayerMetric.WorldTick);
			Assert.That(first.Samples[0].Frame, Is.EqualTo(34));
			Assert.That(b.Snapshot().Samples.Last().Metric, Is.EqualTo(MultiplayerMetric.WorldTick));
		}

		[Test]
		public void SlowEpisodesAndMinorMetricsSurviveBusyTrafficAndResetClearsSession()
		{
			var b = new MultiplayerTimingBuffer(16);
			b.Record(MultiplayerMetric.ServerEventExecution, Stopwatch.Frequency / 5, 9, 1);
			for (var i = 0; i < 2000; i++) b.Record(MultiplayerMetric.ClientOrderArrival, value: i);
			var snapshot = b.Snapshot();
			Assert.That(snapshot.Samples.Any(s => s.Metric == MultiplayerMetric.ServerEventExecution), Is.False);
			Assert.That(snapshot.SlowSamples.Single().Client, Is.EqualTo(9));
			Assert.That(snapshot.RecentByMetric.Count(s => s.Metric == MultiplayerMetric.ClientOrderArrival), Is.EqualTo(256));
			Assert.That(snapshot.RecentByMetric.Count(s => s.Metric == MultiplayerMetric.ServerEventExecution), Is.EqualTo(1));
			Assert.That(snapshot.ValueMaxima[(int)MultiplayerMetric.ClientOrderArrival], Is.EqualTo(1999));
			b.Reset(); var empty = b.Snapshot();
			Assert.That(empty.TotalRecords, Is.Zero); Assert.That(empty.SlowSamples, Is.Empty);
			Assert.That(empty.RecentByMetric, Is.Empty);
		}

		[Test]
		public void WarmMeasurementsHaveNoPerRecordManagedAllocationAndExceptionsAreRecorded()
		{
			var b = new MultiplayerTimingBuffer(16);
			for (var i = 0; i < 1000; i++) using (b.Measure(MultiplayerMetric.WorldTick)) { }
			var before = GC.GetAllocatedBytesForCurrentThread(); var watch = Stopwatch.GetTimestamp();
			for (var i = 0; i < 10000; i++) using (b.Measure(MultiplayerMetric.WorldTick)) { }
			var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
			var duration = Stopwatch.GetTimestamp() - watch;
			TestContext.Progress.WriteLine($"10000 timing scopes: {bytes} B, {duration * 1000.0 / Stopwatch.Frequency:F3} ms");
			if (MultiplayerTiming.Enabled)
			{
				for (var i = 0; i < 100; i++) MultiplayerTiming.Frame(i);
				var frameStart = Stopwatch.GetTimestamp(); var frameAllocStart = GC.GetAllocatedBytesForCurrentThread();
				for (var i = 0; i < 1000; i++) MultiplayerTiming.Frame(i);
				var frameBytes = GC.GetAllocatedBytesForCurrentThread() - frameAllocStart;
				var frameTime = Stopwatch.GetTimestamp() - frameStart;
				var folder = Environment.GetEnvironmentVariable("NUKEHOUR_TIMING_TEST_OUTPUT");
				if (!string.IsNullOrEmpty(folder))
				{
					Directory.CreateDirectory(folder);
					File.WriteAllText(Path.Combine(folder, "overhead.json"), JsonSerializer.Serialize(new {
						scopeIterations = 10000, scopeAllocatedBytes = bytes, scopeElapsedMs = duration * 1000d / Stopwatch.Frequency,
						frameIterations = 1000, frameAllocatedBytes = frameBytes, frameElapsedMs = frameTime * 1000d / Stopwatch.Frequency }));
				}
			}
			Assert.That(bytes, Is.Zero);
			Assert.Throws<InvalidOperationException>(() => { using var scope = b.Measure(MultiplayerMetric.ClientSocketWrite); throw new InvalidOperationException(); });
			Assert.That(b.Snapshot().Counts[(int)MultiplayerMetric.ClientSocketWrite], Is.EqualTo(1));
		}

		[Test]
		public void ConcurrentProducersStayBoundedAndAccountForEveryAttempt()
		{
			var b = new MultiplayerTimingBuffer(16);
			Parallel.For(0, 4, new ParallelOptions { MaxDegreeOfParallelism = 4 }, c =>
			{
				for (var i = 0; i < 2000; i++) b.Record(MultiplayerMetric.ServerEventAge, i, c, i);
			});
			var s = b.Snapshot();
			Assert.That(s.TotalRecords + s.DroppedContention, Is.EqualTo(8000));
			Assert.That(s.Samples.Length, Is.EqualTo(16));
		}

		[TestCase(2)] [TestCase(4)] [TestCase(6)] [TestCase(8)]
		public void MissingPeerPreventsProductionTryTickFromAdvancing(int players)
		{
			using var om = new OrderManager(new EchoConnection());
			for (var id = 1; id <= players; id++) om.LobbyInfo.Clients.Add(new Session.Client { Index = id });
			om.StartGame();
			for (var id = 1; id < players; id++) om.ReceiveOrders(id, (1, new OrderPacket(Array.Empty<Order>())));
			var before = om.LocalFrameNumber;
			for (var i = 0; i < 20; i++) { Assert.That(om.TryTick(), Is.False); Thread.Sleep(5); }
			Assert.That(om.LocalFrameNumber, Is.EqualTo(before));
			Assert.That(om.DiagnosticFirstMissingClient, Is.EqualTo(players));
			Assert.That(om.DiagnosticMissingOrderCount, Is.EqualTo(1));
		}
	}
}

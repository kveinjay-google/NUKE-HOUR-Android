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
using OpenRA.Support;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class RenderFrameSamplerTest
	{
		[Test]
		public void ReportsPresentReturnCadenceSeparatelyFromRenderAndEndFramePhases()
		{
			var sampler = new RenderFrameSampler(8, 1000) { Enabled = true };
			var world = new object();
			foreach (var present in new long[] { 100, 110, 130, 160, 200 })
				Record(sampler, world, present);

			var summary = sampler.Snapshot();
			Assert.That(summary.RetainedFrames, Is.EqualTo(5));
			Assert.That(summary.FrameInterval.Count, Is.EqualTo(4));
			Assert.That(summary.FrameInterval.P50Milliseconds, Is.EqualTo(25));
			Assert.That(summary.FrameInterval.P95Milliseconds, Is.EqualTo(38.5).Within(0.00001));
			Assert.That(summary.FrameInterval.P99Milliseconds, Is.EqualTo(39.7).Within(0.00001));
			Assert.That(summary.RenderDuration.P50Milliseconds, Is.EqualTo(8));
			Assert.That(summary.Compose.P50Milliseconds, Is.EqualTo(2));
			Assert.That(summary.InputDispatch.P50Milliseconds, Is.EqualTo(1));
			Assert.That(summary.PresentCall.P50Milliseconds, Is.EqualTo(3));
		}

		[Test]
		public void FixedCapacityRetainsFirstFramesAndReportsDroppedFrames()
		{
			var sampler = new RenderFrameSampler(2, 1000) { Enabled = true };
			var world = new object();
			for (var i = 1; i <= 10; i++)
				Record(sampler, world, i * 10);

			var summary = sampler.Snapshot();
			Assert.That(summary.Capacity, Is.EqualTo(2));
			Assert.That(summary.TotalFrames, Is.EqualTo(10));
			Assert.That(summary.RetainedFrames, Is.EqualTo(2));
			Assert.That(summary.DroppedFrames, Is.EqualTo(8));
			Assert.That(summary.FrameInterval.Count, Is.EqualTo(1));
		}

		[Test]
		public void DisabledSamplerRejectsFramesAndDoesNotBridgeInactiveGap()
		{
			var sampler = new RenderFrameSampler(8, 1000);
			var world = new object();
			Record(sampler, world, 10);
			Assert.That(sampler.BeginFrame(20, world).IsValid, Is.False);
			Assert.That(sampler.Snapshot().TotalFrames, Is.Zero);
			sampler.Enabled = true;
			Record(sampler, world, 30);
			sampler.Enabled = false;
			Record(sampler, world, 10000);
			sampler.Enabled = true;
			Record(sampler, world, 20000);
			Record(sampler, world, 20010);
			Assert.That(sampler.Snapshot().FrameInterval.Count, Is.EqualTo(1));
			Assert.That(sampler.Snapshot().FrameInterval.P99Milliseconds, Is.EqualTo(10));
		}

		[Test]
		public void ResetRejectsInFlightFrameAndExcludesOldSamplesAndGap()
		{
			var sampler = new RenderFrameSampler(8, 1000) { Enabled = true };
			var world = new object();
			Record(sampler, world, 10);
			var stale = sampler.BeginFrame(20, world);
			sampler.Reset();
			sampler.EndFrame(stale, 30, new RenderFrameTimings(2, 1, 3, 29), world);
			Record(sampler, world, 10000);
			Record(sampler, world, 10020);
			Assert.That(sampler.Snapshot().TotalFrames, Is.EqualTo(2));
			Assert.That(sampler.Snapshot().FrameInterval.P50Milliseconds, Is.EqualTo(20));
		}

		[Test]
		public void WorldChangeDropsOldWorldSamplesAndRejectsFrameChangedDuringInput()
		{
			var sampler = new RenderFrameSampler(8, 1000) { Enabled = true };
			var oldWorld = new object();
			var newWorld = new object();
			Record(sampler, oldWorld, 10);
			var stale = sampler.BeginFrame(20, oldWorld);
			sampler.EndFrame(stale, 30, new RenderFrameTimings(2, 1, 3, 29), newWorld);
			Record(sampler, newWorld, 10000);
			Record(sampler, newWorld, 10020);
			Assert.That(sampler.Snapshot().TotalFrames, Is.EqualTo(2));
			Assert.That(sampler.Snapshot().FrameInterval.P99Milliseconds, Is.EqualTo(20));
		}

		[Test]
		public void TimestampConversionUsesSpecifiedFrequency()
		{
			var sampler = new RenderFrameSampler(8, 1000000) { Enabled = true };
			var world = new object();
			Record(sampler, world, 10000);
			Record(sampler, world, 20000);
			Assert.That(sampler.Snapshot().FrameInterval.P50Milliseconds, Is.EqualTo(10));
		}

		[Test]
		public void EmptyAndSingleFrameHaveNoInventedInterval()
		{
			var sampler = new RenderFrameSampler(8, 1000) { Enabled = true };
			Assert.That(sampler.Snapshot().FrameInterval.Count, Is.Zero);
			Assert.That(sampler.Snapshot().FrameInterval.P99Milliseconds, Is.Zero);
			Record(sampler, new object(), 10);
			Assert.That(sampler.Snapshot().FrameInterval.Count, Is.Zero);
		}

		[Test]
		public void RecordingDoesNotAllocateAfterConstructionAndWarmup()
		{
			var sampler = new RenderFrameSampler(32768, 1000) { Enabled = true };
			var world = new object();
			for (var i = 1; i <= 1000; i++)
				Record(sampler, world, i * 10);

			var before = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 1001; i <= 40000; i++)
				Record(sampler, world, i * 10);
			var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
			Assert.That(allocated, Is.Zero);
		}

		[TestCase(0)]
		[TestCase(-1)]
		[TestCase(int.MaxValue)]
		public void RejectsInvalidCapacityBeforeAllocating(int capacity)
		{
			Assert.Throws<ArgumentOutOfRangeException>(() => new RenderFrameSampler(capacity, 1000));
		}

		[Test]
		public void RejectsInvalidFrequencyBeforeAllocating()
		{
			Assert.Throws<ArgumentOutOfRangeException>(() => new RenderFrameSampler(8, 0));
			Assert.Throws<ArgumentOutOfRangeException>(() => new RenderFrameSampler(8, -1));
		}

		[Test]
		public void DisabledRecordingDoesNotAllocate()
		{
			var sampler = new RenderFrameSampler(8, 1000);
			var world = new object();
			Record(sampler, world, 10);
			var before = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 1; i < 1000; i++)
				Record(sampler, world, i * 10);
			var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
			Assert.That(allocated, Is.Zero);
			Assert.That(sampler.Snapshot().TotalFrames, Is.Zero);
		}

		[Test]
		public void RejectsDuplicateCompletionAndInvalidTimestamps()
		{
			var sampler = new RenderFrameSampler(8, 1000) { Enabled = true };
			var world = new object();
			var frame = sampler.BeginFrame(10, world);
			sampler.EndFrame(frame, 20, new RenderFrameTimings(2, 1, 3, 19), world);
			sampler.EndFrame(frame, 20, new RenderFrameTimings(2, 1, 3, 19), world);
			frame = sampler.BeginFrame(25, world);
			sampler.EndFrame(frame, 20, new RenderFrameTimings(2, 1, 3, 19), world);
			Record(sampler, world, 10000);
			Assert.That(sampler.Snapshot().TotalFrames, Is.EqualTo(2));
			Assert.That(sampler.Snapshot().FrameInterval.Count, Is.Zero);
		}

		[Test]
		public void AdditiveSummaryKeepsLegacyFrameTimeAndPresentFields()
		{
			var sampler = new RenderFrameSampler(8, 1000) { Enabled = true };
			Record(sampler, new object(), 10);
			var legacy = new[] { new PerformanceBenchmarkSample(0, 60, 99, 1, 1, 0, 0, 0, 0, presentMilliseconds: 77) };
			var summary = PerformanceBenchmarkSummary.Create(legacy, sampler.Snapshot());
			Assert.That(summary.FrameTimeP95Milliseconds, Is.EqualTo(99));
			Assert.That(summary.PresentP95Milliseconds, Is.EqualTo(77));
			Assert.That(summary.RenderFrames.RenderDuration.P95Milliseconds, Is.EqualTo(8));
			Assert.That(summary.RenderFrames.PresentCall.P95Milliseconds, Is.EqualTo(3));
			Assert.That(PerformanceBenchmarkSummary.Create(Array.Empty<PerformanceBenchmarkSample>(), sampler.Snapshot())
				.RenderFrames.TotalFrames, Is.EqualTo(1));
		}

		[Test]
		public void OnlyAcceptedFramesIncrementPairedCountEvenAfterStorageFills()
		{
			var sampler = new RenderFrameSampler(1, 1000) { Enabled = true };
			var world = new object();
			Record(sampler, world, 10);
			var frame = sampler.BeginFrame(15, world);
			var timings = new RenderFrameTimings(2, 1, 3, 19);
			sampler.EndFrame(frame, 20, timings, world, true);
			sampler.EndFrame(frame, 20, timings, world, true);
			sampler.EndFrame(sampler.BeginFrame(21, world), 22, timings, world, true);
			sampler.Enabled = false;
			sampler.EndFrame(default, 24, timings, world, true);
			Assert.That(sampler.PairedFrames, Is.EqualTo(1));
			Assert.That(sampler.Snapshot().TotalFrames, Is.EqualTo(2));
			sampler.Reset();
			Assert.That(sampler.PairedFrames, Is.Zero);
		}

		[Test]
		public void AWorldSwitchDiscardsPreviousAndOutstandingPairedFrames()
		{
			var sampler = new RenderFrameSampler(2, 1000) { Enabled = true };
			var world = new object();
			sampler.EndFrame(sampler.BeginFrame(10, world), 20, new RenderFrameTimings(2, 1, 3, 19), world, true);
			Assert.That(sampler.PairedFrames, Is.EqualTo(1));
			var pending = sampler.BeginFrame(21, world);
			sampler.EndFrame(pending, 30, new RenderFrameTimings(2, 1, 3, 29), new object(), true);
			Assert.That(sampler.PairedFrames, Is.Zero);
			Assert.That(sampler.Snapshot().TotalFrames, Is.Zero);
		}

		static void Record(RenderFrameSampler sampler, object world, long present)
		{
			var frame = sampler.BeginFrame(present - 7, world);
			sampler.EndFrame(frame, present + 1, new RenderFrameTimings(2, 1, 3, present), world);
		}
	}
}

#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software under the GNU General Public License.
 */
#endregion

using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRA.Mods.Common.Widgets.Logic;
using Reading = OpenRA.Support.RuntimeResourceSampler.DisplayReading;
using OpenRA.Support;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class RuntimeResourceSamplerTest
	{
		[Test]
		public void DisplayReaderCollectsOnlyVisibleCounters()
		{
			var read = RuntimeResourceSampler.CreateDisplayReader();
			var result = read();
			Assert.That(result.Resources.ManagedMemoryBytes, Is.GreaterThan(0));
			Assert.That(result.Resources.TotalAllocatedBytes, Is.Null);
			Assert.That(result.Resources.Generation0Collections, Is.Null);
			Assert.That(result.Resources.Generation1Collections, Is.Null);
			Assert.That(result.Resources.Generation2Collections, Is.Null);
			Assert.That(result.Resources.ThermalState, Is.Null);
			Assert.That(result.ManagedMs, Is.GreaterThanOrEqualTo(0));
			Assert.That(result.ProcessMs, Is.GreaterThanOrEqualTo(0));
		}

		[Test]
		public void DisplayNeverWaitsOrAccumulatesWorkAndKeepsTheLastCompletedReading()
		{
			var pending = new TaskCompletionSource<Reading>();
			var requests = 0;
			var cache = new PerformanceResourceCache(() => { requests++; return pending.Task; });
			Assert.That(cache.Sample(0, out _).Resources.ManagedMemoryBytes, Is.Null);
			pending.SetResult(new Reading(new RuntimeResourceSample(15, 8192, 4096), 7, 0.1));
			pending = new TaskCompletionSource<Reading>();
			var sample = cache.Sample(16, out var updated);
			Assert.That(updated, Is.True);
			Assert.That(sample.Resources.ManagedMemoryBytes, Is.EqualTo(4096));
			Assert.That(sample.Resources.ResidentMemoryBytes, Is.EqualTo(8192));
			Assert.That(sample.Resources.CpuPercent, Is.EqualTo(15));
			Assert.That(sample.ManagedMs, Is.EqualTo(7));
			cache.Sample(499, out updated);
			Assert.That(updated, Is.False);
			Assert.That(requests, Is.EqualTo(1));
			cache.Sample(500, out _);
			Assert.That(cache.Requested, Is.True);
			Assert.That(cache.Sample(501, out _).Resources.ManagedMemoryBytes, Is.EqualTo(4096));
			Assert.That(cache.Requested, Is.False);
			for (var i = 502; i < 5000; i++)
				cache.Sample(i, out _);
			Assert.That(requests, Is.EqualTo(2));
			Assert.That(cache.Sample(5000, out _).Resources.ManagedMemoryBytes, Is.Null);
			pending.SetResult(new Reading(new RuntimeResourceSample(20, 8312, 5000), 8, 0.2));
			pending = new TaskCompletionSource<Reading>();
			Assert.That(cache.Sample(5001, out _).Resources.ManagedMemoryBytes, Is.Null);
			Assert.That(requests, Is.EqualTo(3));
		}

		[Test]
		public void DisplayThrottlesQueueFailureObservesFaultsAndRecovers()
		{
			var requests = 0;
			var cache = new PerformanceResourceCache(() => (++requests) switch
			{
				1 => throw new InvalidOperationException(),
				2 => Task.FromException<Reading>(new InvalidOperationException()),
				_ => Task.FromResult(new Reading(new RuntimeResourceSample(10, 1024, 512), 1, 1))
			});
			cache.Sample(0, out _);
			cache.Sample(499, out _);
			Assert.That(requests, Is.EqualTo(1));
			cache.Sample(500, out _);
			Assert.That(cache.Sample(501, out _).Resources.ManagedMemoryBytes, Is.Null);
			Assert.That(requests, Is.EqualTo(2));
			cache.Sample(10, out _);
			Assert.That(cache.Sample(11, out _).Resources.ManagedMemoryBytes, Is.EqualTo(512));
			Assert.That(requests, Is.EqualTo(3));
		}

		[Test]
		public void MachResidentMemoryUsesTheArm64SafeBasicInfoAbi()
		{
			var sampler = typeof(RuntimeResourceSampler);
			var flavor = sampler.GetField("MachTaskBasicInfoFlavor", BindingFlags.NonPublic | BindingFlags.Static);
			Assert.That(flavor, Is.Not.Null);
			Assert.That(flavor.GetRawConstantValue(), Is.EqualTo(20));
			var info = sampler.GetNestedType("MachTaskBasicInfo", BindingFlags.NonPublic);
			Assert.That(info, Is.Not.Null);
			Assert.That(Marshal.SizeOf(info), Is.EqualTo(48));
			Assert.That(Marshal.OffsetOf(info, "ResidentSize").ToInt32(), Is.EqualTo(8));
			Assert.That(Marshal.OffsetOf(info, "ResidentSizeMax").ToInt32(), Is.EqualTo(16));
			Assert.That(Marshal.OffsetOf(info, "UserTime").ToInt32(), Is.EqualTo(24));
			Assert.That(Marshal.OffsetOf(info, "SystemTime").ToInt32(), Is.EqualTo(32));
			Assert.That(Marshal.OffsetOf(info, "Policy").ToInt32(), Is.EqualTo(40));
			Assert.That(Marshal.OffsetOf(info, "SuspendCount").ToInt32(), Is.EqualTo(44));

			var memory = Marshal.AllocHGlobal(48);
			try
			{
				Marshal.Copy(new byte[48], 0, memory, 48);
				const long resident = 5L * 1024 * 1024 * 1024 + 123;
				Marshal.WriteInt64(memory, 8, resident);
				Marshal.WriteInt64(memory, 16, resident + 1000);
				Marshal.WriteInt32(memory, 24, 7);
				var decoded = Marshal.PtrToStructure(memory, info);
				Assert.That(info.GetField("ResidentSize").GetValue(decoded), Is.EqualTo((ulong)resident));
			}
			finally
			{
				Marshal.FreeHGlobal(memory);
			}
		}

		[TestCase(500, 1000, 2, 25)]
		[TestCase(3000, 1000, 2, 100)]
		[TestCase(-10, 1000, 2, 0)]
		public void CpuPercentIsNormalizedAndClamped(double cpuMilliseconds, double elapsedMilliseconds,
			int processorCount, double expected)
		{
			Assert.That(RuntimeResourceSampler.CalculateCpuPercent(
				TimeSpan.FromMilliseconds(cpuMilliseconds), elapsedMilliseconds, processorCount), Is.EqualTo(expected));
		}

		[Test]
		public void SamplesAreCachedUntilTheIntervalExpires()
		{
			var elapsed = 0L;
			var cpu = TimeSpan.Zero;
			var reads = 0;
			var sampler = new RuntimeResourceSampler(
				() => elapsed,
				() => { reads++; return cpu; },
				() => 256 * 1024 * 1024,
				() => 64 * 1024 * 1024,
				2,
				500);

			elapsed = 100;
			cpu = TimeSpan.FromMilliseconds(50);
			sampler.Sample();
			Assert.That(reads, Is.EqualTo(1));

			elapsed = 499;
			cpu = TimeSpan.FromMilliseconds(200);
			sampler.Sample();
			Assert.That(reads, Is.EqualTo(1));

			elapsed = 600;
			var sample = sampler.Sample();
			Assert.That(reads, Is.EqualTo(2));
			Assert.That(sample.CpuPercent, Is.EqualTo(15).Within(0.001));
			Assert.That(sample.ResidentMemoryBytes, Is.EqualTo(256 * 1024 * 1024));
			Assert.That(sample.ManagedMemoryBytes, Is.EqualTo(64 * 1024 * 1024));
		}

		[Test]
		public void ProviderFailuresReturnUnavailableValues()
		{
			var sampler = new RuntimeResourceSampler(
				() => 0,
				() => throw new InvalidOperationException(),
				() => throw new InvalidOperationException(),
				() => throw new InvalidOperationException(),
				1,
				500);

			var sample = sampler.Sample();
			Assert.That(sample.CpuPercent, Is.Null);
			Assert.That(sample.ResidentMemoryBytes, Is.Null);
			Assert.That(sample.ManagedMemoryBytes, Is.Null);
		}

		[Test]
		public void ExtendedSampleIncludesAllocationsCollectionsAndThermalState()
		{
			var sampler = new RuntimeResourceSampler(
				() => 1000,
				() => TimeSpan.FromMilliseconds(10),
				() => 256 * 1024 * 1024,
				() => 64 * 1024 * 1024,
				() => 123456789,
				() => 4,
				() => 3,
				() => 2,
				() => "Serious",
				2,
				500);

			var sample = sampler.Sample();

			Assert.That(sample.TotalAllocatedBytes, Is.EqualTo(123456789));
			Assert.That(sample.Generation0Collections, Is.EqualTo(4));
			Assert.That(sample.Generation1Collections, Is.EqualTo(3));
			Assert.That(sample.Generation2Collections, Is.EqualTo(2));
			Assert.That(sample.ThermalState, Is.EqualTo("Serious"));
		}

		[Test]
		public void ExtendedProviderFailuresRemainUnavailable()
		{
			var sampler = new RuntimeResourceSampler(
				() => 1000,
				() => TimeSpan.Zero,
				() => 1,
				() => 1,
				() => throw new InvalidOperationException(),
				() => throw new InvalidOperationException(),
				() => throw new InvalidOperationException(),
				() => throw new InvalidOperationException(),
				() => throw new InvalidOperationException(),
				1,
				500);

			var sample = sampler.Sample();
			Assert.That(sample.TotalAllocatedBytes, Is.Null);
			Assert.That(sample.Generation0Collections, Is.Null);
			Assert.That(sample.Generation1Collections, Is.Null);
			Assert.That(sample.Generation2Collections, Is.Null);
			Assert.That(sample.ThermalState, Is.Null);
		}

		[TestCase(0, "0 MB")]
		[TestCase(1572864, "1.5 MB")]
		[TestCase(null, "N/A")]
		public void MemoryValuesHaveCompactFormatting(long? bytes, string expected)
		{
			Assert.That(RuntimeResourceSampler.FormatMegabytes(bytes), Is.EqualTo(expected));
		}

		[Test]
		public void IosUsesNativeResourceProviderInsteadOfUnsupportedProcessApis()
		{
			var elapsed = 0L;
			var cpu = TimeSpan.Zero;
			var nativeReads = 0;
			var sampler = RuntimeResourceSampler.CreateForPlatform(
				true,
				() => elapsed,
				() => throw new PlatformNotSupportedException(),
				() => throw new PlatformNotSupportedException(),
				() => 32 * 1024 * 1024,
				() =>
				{
					nativeReads++;
					return new RuntimeNativeResourceSample(cpu, 384 * 1024 * 1024);
				},
				4,
				500);

			elapsed = 100;
			cpu = TimeSpan.FromMilliseconds(40);
			sampler.Sample();
			elapsed = 600;
			cpu = TimeSpan.FromMilliseconds(240);
			var sample = sampler.Sample();

			Assert.That(nativeReads, Is.EqualTo(2));
			Assert.That(sample.CpuPercent, Is.EqualTo(10).Within(0.001));
			Assert.That(sample.ResidentMemoryBytes, Is.EqualTo(384 * 1024 * 1024));
			Assert.That(sample.ManagedMemoryBytes, Is.EqualTo(32 * 1024 * 1024));
		}
	}
}

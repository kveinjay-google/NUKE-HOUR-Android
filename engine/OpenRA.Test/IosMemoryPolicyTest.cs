using NUnit.Framework;

namespace OpenRA.Test
{
	[TestFixture]
	public class IosMemoryPolicyTest
	{
		[TestCase(0UL, false)]
		[TestCase(2147483648UL, true)]
		[TestCase(2147483649UL, true)]
		[TestCase(3221225472UL, true)]
		[TestCase(4294967296UL, true)]
		[TestCase(4294967297UL, false)]
		[TestCase(1073741824UL, true)]
		[TestCase(68719476736UL, false)]
		public void IosAutomaticUsesKnownPhysicalMemory(ulong memory, bool expected)
		{
			Assert.That(IosMemoryPolicy.ResolveLowMemory(true, IosMemoryMode.Automatic, memory, isAndroid: false), Is.EqualTo(expected));
		}

		[TestCase(0UL, false, false)]
		[TestCase(2147483648UL, false, true)]
		[TestCase(2147483649UL, false, false)]
		[TestCase(4294967296UL, false, false)]
		[TestCase(4294967296UL, true, true)]
		public void AndroidKeepsTwoGiBLimitAndSystemHint(ulong memory, bool hint, bool expected)
		{
			var policy = new IosMemoryPolicy(true, IosMemoryMode.Automatic, memory, hint, isAndroid: true);
			Assert.That(policy.LowMemory, Is.EqualTo(expected));
		}

		[Test]
		public void SystemLowRamIsOnlyAnAutomaticMobileHint()
		{
			Assert.That(IosMemoryPolicy.ResolveLowMemory(true, IosMemoryMode.Automatic, 8UL * 1024 * 1024 * 1024, true), Is.True);
			Assert.That(IosMemoryPolicy.ResolveLowMemory(true, IosMemoryMode.Automatic, 0, true), Is.True);
			Assert.That(IosMemoryPolicy.ResolveLowMemory(true, IosMemoryMode.Standard, 1, true), Is.False);
			Assert.That(IosMemoryPolicy.ResolveLowMemory(false, IosMemoryMode.Automatic, 1, true), Is.False);
		}

		[Test]
		public void ExplicitModesAndOtherPlatformsAreIsolated()
		{
			Assert.That(IosMemoryPolicy.ResolveLowMemory(true, IosMemoryMode.Low, 0), Is.True);
			Assert.That(IosMemoryPolicy.ResolveLowMemory(true, IosMemoryMode.Standard, 1), Is.False);
			Assert.That(IosMemoryPolicy.ResolveLowMemory(false, IosMemoryMode.Low, 1), Is.False);
		}

		[Test]
		[NonParallelizable]
		public void LoadingProbesOnlySampleMemoryBoundariesAndTolerateFailure()
		{
			var previous = IosLoadStageJournal.ResourceSampler;
			try
			{
				var samples = 0;
				IosLoadStageJournal.ResourceSampler = () =>
				{
					samples++;
					return "nativeFootprintBytes=1024 appMemoryAvailableBytes=2048";
				};

				var stages = new[] { "old-world-disposed", "create-world", "world-created", "load-complete",
					"after-game-start", "memory-warning", "sprites-ready", "voxels-ready",
					"snapshot-create-world", "snapshot-restore-graph", "snapshot-graph-restored",
					"snapshot-scratch-reclaimed", "snapshot-create-renderer", "snapshot-restore-presentation", "snapshot-loaded" };
				foreach (var stage in stages)
				{
					IosLoadStageJournal.Record(stage, "map=test");
					Assert.That(IosLoadStageJournal.LatestStage,
						Does.EndWith($" {stage} map=test nativeFootprintBytes=1024 appMemoryAvailableBytes=2048"));
				}

				IosLoadStageJournal.Record("music-stream-begin");
				Assert.That(IosLoadStageJournal.LatestStage, Does.EndWith(" music-stream-begin"));
				Assert.That(samples, Is.EqualTo(stages.Length));

				IosLoadStageJournal.ResourceSampler = () => throw new System.InvalidOperationException();
				IosLoadStageJournal.Record("world-created", "map=test");
				Assert.That(IosLoadStageJournal.LatestStage, Does.EndWith(" world-created map=test"));
			}
			finally
			{
				IosLoadStageJournal.ResourceSampler = previous;
			}
		}

		[Test]
		public void PressureSuppressesVideoWithoutChangingLiveTextureDensity()
		{
			var policy = new IosMemoryPolicy(true, IosMemoryMode.Standard, 2147483648UL);
			Assert.That(policy.AllowMenuVideo, Is.True);
			policy.RecordMemoryWarning();
			policy.RecordMemoryWarning();
			Assert.That(policy.AllowMenuVideo, Is.False);
			Assert.That(policy.TextureScale(3), Is.EqualTo(3));
		}

		[Test]
		public void LowModeCapsArtworkWithoutUpscalingSmallDisplays()
		{
			var policy = new IosMemoryPolicy(true, IosMemoryMode.Low, 0);
			Assert.That(policy.AllowMenuVideo, Is.False);
			Assert.That(policy.TextureScale(3), Is.EqualTo(1));
			Assert.That(policy.TextureScale(.75f), Is.EqualTo(.75f));
		}
	}
}

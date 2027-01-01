using System;
using NUnit.Framework;
using OpenRA;
using OpenRA.Mods.RA2.Projectiles;

namespace OpenRA.Test
{
	[TestFixture]
	public class RepublicFireStreamTest
	{
		[TestCase(1, 2)]
		[TestCase(6, 10)]
		[TestCase(25, 42)]
		[TestCase(108, 180)]
		public void SourceFramesUseFifteenToTwentyFiveTickConversion(int frames, int ticks)
		{
			Assert.That(RepublicFireStreamInfo.SourceFramesToTicks(frames), Is.EqualTo(ticks));
		}

		[TestCase(-1)]
		[TestCase(0)]
		[TestCase(int.MaxValue)]
		public void InvalidFrameCountsAreRejectedBeforeResourceCreation(int frames)
		{
			Assert.Throws<ArgumentOutOfRangeException>(() => RepublicFireStreamInfo.SourceFramesToTicks(frames));
		}

		[Test]
		public void InvalidParticleLimitsAreRejectedAtProjectileCreationBoundary()
		{
			foreach (var limit in new[] { -1, 0, 65, int.MaxValue })
			{
				var info = new RepublicFireStreamInfo();
				FieldLoader.Load(info, new MiniYaml(null, new[] { new MiniYamlNode("MaxParticles", limit.ToString()) }));
				Assert.Throws<ArgumentOutOfRangeException>(() => info.Create(null));
			}
		}
		[TestCase("Lifetime", "601")]
		[TestCase("ParticleLifetime", "601")]
		[TestCase("MaxEC", "501")]
		public void InvalidDurationsAndMaxEcAreRejectedAtAdmission(string field, string value)
		{
			var info = new RepublicFireStreamInfo();
			FieldLoader.Load(info, new MiniYaml(null, new[] { new MiniYamlNode(field, value) }));
			Assert.Throws<ArgumentOutOfRangeException>(() => info.ValidateConfiguration());
		}

		[Test]
		public void DamageEndBeforeStartIsRejectedAtAdmission()
		{
			var info = new RepublicFireStreamInfo();
			FieldLoader.Load(info, new MiniYaml(null, new[] {
				new MiniYamlNode("DamageStartFrames", "10"), new MiniYamlNode("DamageEndFrames", "9") }));
			Assert.Throws<ArgumentOutOfRangeException>(() => info.ValidateConfiguration());
		}

	}
}

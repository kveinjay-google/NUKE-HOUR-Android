using System;
using System.Reflection;
using NUnit.Framework;
using OpenRA.Platforms.Default;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class MobileSpriteTexturePolicyTest
	{
		[TestCase(PlatformType.Android, true, false)]
		[TestCase(PlatformType.Android, false, true)]
		[TestCase(PlatformType.iOS, true, true)]
		[TestCase(PlatformType.OSX, true, true)]
		public void OnlyAndroidSkipsSwappingAfterTheWindowHides(PlatformType platform, bool hidden, bool present)
		{
			Assert.That(Renderer.ShouldPresent(platform, hidden), Is.EqualTo(present));
		}

		[TestCase(PlatformType.Android, GLProfile.Embedded, 2400, 1080, 2400, 1080)]
		[TestCase(PlatformType.Android, GLProfile.Embedded, 2559, 1179, 2559, 1179)]
		[TestCase(PlatformType.Android, GLProfile.Modern, 2400, 1080, 4096, 2048)]
		[TestCase(PlatformType.iOS, GLProfile.Embedded, 2048, 1080, 2048, 2048)]
		[TestCase(PlatformType.iOS, GLProfile.Embedded, 2400, 1080, 4096, 2048)]
		[TestCase(PlatformType.OSX, GLProfile.Modern, 2560, 1440, 4096, 2048)]
		public void ScreenTargetsMatchAllocationPolicy(PlatformType platform, GLProfile profile,
			int width, int height, int expectedWidth, int expectedHeight)
		{
			var target = Renderer.CalculateScreenBufferSize(new Primitives.Size(width, height), platform, profile);
			Assert.That(target, Is.EqualTo(new Primitives.Size(expectedWidth, expectedHeight)));
			Assert.That(Texture.SupportsFramebufferDimensions(target.Width, target.Height, platform, profile), Is.True);
			Assert.That(Texture.SupportsFramebufferDimensions(width, height, platform, profile), Is.EqualTo(target.Width == width && target.Height == height));
			Assert.That(Texture.SupportsFramebufferDimensions(0, height, platform, profile), Is.False);
			Assert.That(Texture.SupportsFramebufferDimensions(width, -1, platform, profile), Is.False);
		}

		[TestCase(PlatformType.Android, GLProfile.Embedded, 96, 32, true)]
		[TestCase(PlatformType.iOS, GLProfile.Embedded, 96, 32, true)]
		[TestCase(PlatformType.Android, GLProfile.Modern, 96, 32, false)]
		[TestCase(PlatformType.iOS, GLProfile.Modern, 96, 32, false)]
		[TestCase(PlatformType.Windows, GLProfile.Embedded, 96, 32, false)]
		[TestCase(PlatformType.Linux, GLProfile.Modern, 96, 32, false)]
		[TestCase(PlatformType.OSX, GLProfile.Modern, 128, 32, true)]
		[TestCase(PlatformType.Android, GLProfile.Embedded, 0, 32, false)]
		[TestCase(PlatformType.Android, GLProfile.Embedded, -96, 32, false)]
		[TestCase(PlatformType.iOS, GLProfile.Embedded, 96, 0, false)]
		public void SpriteUploadsRespectPlatformProfileAndPositiveDimensions(
			PlatformType platform, GLProfile profile, int width, int height, bool expected)
		{
			var policy = typeof(Texture).GetMethod("SupportsSpriteDimensions",
				BindingFlags.Static | BindingFlags.NonPublic, null,
				new[] { typeof(int), typeof(int), typeof(PlatformType), typeof(GLProfile) }, null);
			Assert.That(policy, Is.Not.Null, "Both mobile GLES 3 hosts need an explicit sprite upload policy.");
			Assert.That(policy.Invoke(null, new object[] { width, height, platform, profile }), Is.EqualTo(expected));
		}
	}
}

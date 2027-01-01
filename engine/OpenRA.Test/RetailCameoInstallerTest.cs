using System;
using System.IO;
using NUnit.Framework;
using OpenRA.Mods.RA2.Content;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class RetailCameoInstallerTest
	{
		[Test]
		public void CacheRequiresMatchingSourceAndIntactPixels()
		{
			var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
			var path = Path.Combine(directory, "icon.png");
			try
			{
				Assert.That(RetailCameoInstaller.CacheValid(path, "source-a"), Is.False);
				RetailCameoInstaller.WriteCache(path, new byte[] { 1, 2, 3 }, "source-a");
				Assert.That(RetailCameoInstaller.CacheValid(path, "source-a"), Is.True);
				Assert.That(RetailCameoInstaller.CacheValid(path, "source-b"), Is.False);
				Assert.That(Directory.GetFiles(directory, "*.pending"), Is.Empty);
				File.WriteAllBytes(path, new byte[] { 3, 2, 1 });
				Assert.That(RetailCameoInstaller.CacheValid(path, "source-a"), Is.False);
				RetailCameoInstaller.WriteCache(path, new byte[] { 1, 2, 3 }, "source-a");
				Assert.That(RetailCameoInstaller.CacheValid(path, "source-a"), Is.True);
				File.WriteAllText(path + ".restoration", new string('x', 4097));
				Assert.That(RetailCameoInstaller.CacheValid(path, "source-a"), Is.False);
			}
			finally
			{
				if (Directory.Exists(directory))
					Directory.Delete(directory, true);
			}
		}

		[TestCase(-1, 48, 320, 256)]
		[TestCase(60, 48, 513, 256)]
		[TestCase(60, 48, 320, 0)]
		public void RestorationRejectsUnboundedDimensionsBeforeAllocation(int width, int height, int targetWidth, int targetHeight)
		{
			Assert.Throws<ArgumentOutOfRangeException>(() =>
				RetailCameoInstaller.Restore(Array.Empty<byte>(), width, height, null, targetWidth, targetHeight));
		}
	}
}

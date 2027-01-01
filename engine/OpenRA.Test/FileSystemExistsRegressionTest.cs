using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using OpenRA.FileSystem;
using FS = OpenRA.FileSystem.FileSystem;

namespace OpenRA.Test
{
	[TestFixture]
	public class FileSystemExistsRegressionTest
	{
		sealed class Package : IReadOnlyPackage
		{
			public string Name => "test";
			public bool Present = true;
			public bool Enumerate = true;
			public IEnumerable<string> Contents => Enumerate ? new[] { "present.shp" } : Array.Empty<string>();
			public bool Contains(string filename) => Present && filename == "present.shp";
			public Stream GetStream(string filename) => Contains(filename) ? new MemoryStream(new byte[] { 1 }) : null;
			public IReadOnlyPackage OpenPackage(string filename, FS context) => null;
			public void Dispose() { }
		}

		static FS Files() => new("test", new Dictionary<string, Manifest>(), Array.Empty<IPackageLoader>());

		[Test]
		public void FailedOpenNeverMakesMissingFileExist()
		{
			var files = Files();
			Assert.That(files.Exists("missing.shp"), Is.False);
			Assert.That(files.TryOpen("missing.shp", out _), Is.False);
			Assert.That(files.Exists("missing.shp"), Is.False);
			Assert.That(files.Exists("missing.shp"), Is.False);
		}

		[Test]
		public void IndexedFileRemovedFromPackageDoesNotExist()
		{
			var files = Files(); var package = new Package(); files.Mount(package);
			Assert.That(files.Exists("present.shp"), Is.True);
			package.Present = false;
			Assert.That(files.Exists("present.shp"), Is.False);
		}

		[Test]
		public void UnenumeratedPackageFileCanStillExistAndOpen()
		{
			var files = Files(); files.Mount(new Package { Enumerate = false });
			Assert.That(files.Exists("present.shp"), Is.True);
			Assert.That(files.TryOpen("present.shp", out var stream), Is.True);
			stream.Dispose();
		}

		[Test]
		public void ExplicitMountDoesNotFallBackToAnotherPackage()
		{
			var files = Files(); files.Mount(new Package { Present = false }, "pinned");
			files.Mount(new Package());
			Assert.That(files.TryOpen("pinned|present.shp", out _), Is.False);
			Assert.That(files.Exists("pinned|present.shp"), Is.False);
			Assert.That(files.Exists("present.shp"), Is.True);
		}

		[Test]
		public void LaterMountRecoversAnEarlierMissingLookup()
		{
			var files = Files();
			Assert.That(files.TryOpen("present.shp", out _), Is.False);
			files.Mount(new Package(), "added");
			Assert.That(files.Exists("present.shp"), Is.True);
			Assert.That(files.Exists("added|present.shp"), Is.True);
			files.UnmountAll();
			Assert.That(files.Exists("present.shp"), Is.False);
		}
	}
}

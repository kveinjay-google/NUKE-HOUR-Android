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

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using OpenRA.FileSystem;
using OpenRA.Mods.Cnc.FileFormats;
using OpenRA.Mods.Cnc.FileSystem;
using FS = OpenRA.FileSystem.FileSystem;
using Mix = OpenRA.Mods.Cnc.FileSystem.MixLoader.MixFile;

namespace OpenRA.Test
{
	[TestFixture]
	public class MixFilenameCacheTest
	{
		const string LocalDatabase = "local mix database.dat";

		sealed class Database : IReadOnlyPackage
		{
			const string File = "global mix database.dat";
			readonly byte[] data;

			public string Name => "fixture";
			public IEnumerable<string> Contents => new[] { File };
			public int Opens { get; private set; }

			public Database(params string[] names)
			{
				using var stream = new MemoryStream();
				using var writer = new BinaryWriter(stream);
				writer.Write(names.Length);
				foreach (var name in names)
				{
					writer.Write(Encoding.ASCII.GetBytes(name));
					writer.Write((byte)0);
					writer.Write((byte)0);
				}

				data = stream.ToArray();
			}

			public bool Contains(string filename) => filename == File;

			public Stream GetStream(string filename)
			{
				if (!Contains(filename))
					return null;

				Opens++;
				return new MemoryStream(data, false);
			}

			public IReadOnlyPackage OpenPackage(string filename, FS context) => null;
			public void Dispose() { }
		}

		static FS Files(MixLoader loader) => new("test", new Dictionary<string, Manifest>(), new IPackageLoader[] { loader });

		static (uint Hash, byte[] Data) Entry(string name, PackageHashType type, params byte[] data) =>
			(PackageEntry.HashFilename(name, type), data);

		static byte[] Archive(params (uint Hash, byte[] Data)[] entries)
		{
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream);
			writer.Write((ushort)0);
			writer.Write((ushort)0);
			writer.Write((ushort)entries.Length);
			writer.Write((uint)entries.Sum(e => e.Data.Length));
			var offset = 0u;
			foreach (var entry in entries)
			{
				writer.Write(entry.Hash);
				writer.Write(offset);
				writer.Write((uint)entry.Data.Length);
				offset += (uint)entry.Data.Length;
			}

			foreach (var entry in entries)
				writer.Write(entry.Data);

			return stream.ToArray();
		}

		static Mix Parse(FS files, byte[] bytes)
		{
			Assert.That(files.TryParsePackage(new MemoryStream(bytes, false), "sample.mix", out var package), Is.True);
			return (Mix)package;
		}

		static byte[] Read(IReadOnlyPackage package, string name)
		{
			using var contents = package.GetStream(name);
			Assert.That(contents, Is.Not.Null);
			using var buffer = new MemoryStream();
			contents.CopyTo(buffer);
			return buffer.ToArray();
		}

		[TestCase(PackageHashType.Classic)]
		[TestCase(PackageHashType.CRC32)]
		public void MatchesDirectConstructorIncludingAliasesAndLocalNames(PackageHashType type)
		{
			var globals = new[] { "base.shp", "base.shp", "BASE.SHP", "unused.shp" };
			var local = new XccLocalDatabase(new[] { "base.shp", "extra.shp", "extra.shp", "Base.shp" }).Data();
			var bytes = Archive(Entry("extra.shp", type, 1, 2), Entry("base.shp", type, 3),
				Entry("unknown.shp", type, 4), Entry(LocalDatabase, type, local));
			var files = Files(new MixLoader());
			files.Mount(new Database(globals));
			using var expected = new Mix(new MemoryStream(bytes, false), "sample.mix", globals);
			using var actual = Parse(files, bytes);
			Assert.That(actual.EntryCount, Is.EqualTo(4));
			Assert.That(actual.Contents, Is.EqualTo(new[] { "base.shp", "BASE.SHP", "extra.shp", "Base.shp" }));
			Assert.That(actual.Contents, Is.EqualTo(expected.Contents));
			Assert.That(actual.Contains("unknown.shp"), Is.False);
			Assert.That(actual.ContainsHash("unknown.shp"), Is.True);
			Assert.That(actual.GetStream("unknown.shp"), Is.Null);
			Assert.That(actual.ContainsHash("unused.shp"), Is.False);
			var index = actual.Index;
			foreach (var pair in expected.Index)
			{
				var entry = index[pair.Key];
				Assert.That(actual.Contains(pair.Key), Is.True);
				Assert.That((entry.Hash, entry.Offset, entry.Length), Is.EqualTo((pair.Value.Hash, pair.Value.Offset, pair.Value.Length)));
				Assert.That(Read(actual, pair.Key), Is.EqualTo(Read(expected, pair.Key)));
			}
		}

		[Test]
		public void ReusesOnlyGlobalNamesWhenAnArchiveIsReplaced()
		{
			var loader = new MixLoader();
			var files = Files(loader);
			var database = new Database("shared.bin", "shared.bin");
			files.Mount(database);
			var local = new XccLocalDatabase(new[] { "local.bin" }).Data();
			using var first = Parse(files, Archive(Entry("shared.bin", PackageHashType.Classic, 1),
				Entry(LocalDatabase, PackageHashType.Classic, local), Entry("local.bin", PackageHashType.Classic, 2)));
			Assert.That(first.Contains("local.bin"), Is.True);
#if !NUKEHOUR_STARTUP_TIMING_ONLY
			var cache = loader.CachedNames;
			Assert.That(cache, Is.Not.Null);
			Assert.That(cache.Candidates.Length, Is.EqualTo(1));
#endif
			using var second = Parse(files, Archive(Entry("local.bin", PackageHashType.CRC32, 3),
				Entry("shared.bin", PackageHashType.CRC32, 4, 5)));
			Assert.That(Read(second, "shared.bin"), Is.EqualTo(new byte[] { 4, 5 }));
			Assert.That(second.Contains("local.bin"), Is.False);
			Assert.That(second.ContainsHash("local.bin"), Is.True);
			Assert.That(Read(first, "shared.bin"), Is.EqualTo(new byte[] { 1 }));
			Assert.That(database.Opens, Is.EqualTo(1));
#if !NUKEHOUR_STARTUP_TIMING_ONLY
			Assert.That(loader.CachedNames, Is.SameAs(cache));
#endif
		}

		[Test]
		public void RetriesMissingDatabaseAndKeepsLoadersIndependent()
		{
			var bytes = Archive(Entry("first.bin", PackageHashType.CRC32, 7), Entry("second.bin", PackageHashType.CRC32, 8));
			var files = Files(new MixLoader());
			using var before = Parse(files, bytes);
			Assert.That(before.Contents, Is.Empty);
			files.Mount(new Database("first.bin"));
			using var after = Parse(files, bytes);
			Assert.That(after.Contents, Is.EqualTo(new[] { "first.bin" }));
			var other = Files(new MixLoader());
			other.Mount(new Database("second.bin"));
			using var independent = Parse(other, bytes);
			Assert.That(independent.Contents, Is.EqualTo(new[] { "second.bin" }));
			Assert.That(before.Contents, Is.Empty);
		}

		[Test]
		public void EmptyGlobalDatabaseStillAllowsLocalLookup()
		{
			var files = Files(new MixLoader());
			files.Mount(new Database());
			var local = new XccLocalDatabase(new[] { "only.bin" }).Data();
			using var mix = Parse(files, Archive(Entry(LocalDatabase, PackageHashType.CRC32, local), Entry("only.bin", PackageHashType.CRC32, 6)));
			Assert.That(Read(mix, "only.bin"), Is.EqualTo(new byte[] { 6 }));
		}

		[Test]
		public void PrefersClassicOnTieAndSelectsChildFormatIndependently()
		{
			var files = Files(new MixLoader());
			var database = new Database("child.mix", "alternative.bin", "inside.bin");
			files.Mount(database);
			var child = Archive(Entry("inside.bin", PackageHashType.CRC32, 42));
			using var parent = Parse(files, Archive(Entry("alternative.bin", PackageHashType.CRC32, 1),
				Entry("child.mix", PackageHashType.Classic, child)));
			Assert.That(parent.Contents, Is.EqualTo(new[] { "child.mix" }));
			using var nested = parent.OpenPackage("child.mix", files);
			Assert.That(nested, Is.TypeOf<Mix>());
			Assert.That(Read(nested, "inside.bin"), Is.EqualTo(new byte[] { 42 }));
			Assert.That(database.Opens, Is.EqualTo(1));
		}

		[Test]
		public void InvalidEntriesAndLocalDatabasesStillFailAfterWarmup()
		{
			var files = Files(new MixLoader());
			files.Mount(new Database("entry.bin"));
			var valid = Archive(Entry("entry.bin", PackageHashType.CRC32, 9));
			using var initial = Parse(files, valid);
			var shortDatabase = Archive(Entry(LocalDatabase, PackageHashType.Classic, new byte[51]));
			foreach (var invalid in new[] { valid[..^1], shortDatabase })
			{
				using var input = new MemoryStream(invalid, false);
				Assert.Throws<InvalidDataException>(() => files.TryParsePackage(input, "sample.mix", out _));
				Assert.That(input.CanRead, Is.False);
			}

			using var recovered = Parse(files, valid);
			Assert.That(Read(recovered, "entry.bin"), Is.EqualTo(new byte[] { 9 }));
		}

		[Test]
		public void OversizedCustomDatabaseFallsBackWithoutDroppingTail()
		{
			var loader = new MixLoader();
			var files = Files(loader);
			var names = Enumerable.Range(0, 65536).Select(i => i.ToString("X4")).Append("tail.bin").ToArray();
			files.Mount(new Database(names));
			using var mix = Parse(files, Archive(Entry("tail.bin", PackageHashType.CRC32, 5)));
			Assert.That(loader.CachedNames, Is.Null);
			Assert.That(Read(mix, "tail.bin"), Is.EqualTo(new byte[] { 5 }));
		}
	}
}

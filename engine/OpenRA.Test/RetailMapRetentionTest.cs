// Copyright (c) The OpenRA Developers and Contributors
// This file is part of OpenRA, which is free software. It is
// made available under the terms of the GNU General Public License
// as published by the Free Software Foundation, either version 3 of
// the License, or (at your option) any later version.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using NUnit.Framework;
using OpenRA.Mods.RA2.Content;
using OpenRA.Network;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class RetailMapRetentionTest
	{
		const string Prefix = "retail-multi-hillbtwn-";
		string support, maps, saves, current, older;

		[SetUp]
		public void SetUp()
		{
			support = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "retail-retention-" + Guid.NewGuid().ToString("N"))).FullName;
			saves = Path.Combine(support, "Saves");
			maps = Directory.CreateDirectory(Path.Combine(support, "maps", "ra2", "nukehour-storage-v1")).FullName;
			current = Package(Prefix + "1234567890ab-v7.oramap");
			older = Package(Prefix + "abcdef123456-v6.oramap");
		}

		[TearDown]
		public void TearDown() => Directory.Delete(support, true);

		string Package(string name)
		{
			var path = Path.Combine(maps, name);
			using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
			using (var writer = new StreamWriter(archive.CreateEntry("map.yaml").Open()))
				writer.Write("MapFormat: 12\nRequiresMod: ra2\nPlayable: True\nPlayable: True\nActor0: mpspawn\nActor1: mpspawn\n");

			archive.CreateEntry("map.bin");
			return path;
		}

		IReadOnlyList<string> Candidates() =>
			RetailMapInstaller.RetirableMaps(support, "ra2", "multi.mix", "HILLBTWN.MPR", current);

		[Test]
		public void CleanInstallReturnsOnlyGeneratedPredecessorsAndNeverDeletesInTheProbe()
		{
			var second = Package(Prefix + "123456789abc-v7.oramap");
			Assert.That(Candidates(), Is.EquivalentTo(new[] { older, second }));
			Directory.CreateDirectory(Path.Combine(saves, "ra2", "nukehour-storage-v1", "empty"));
			Assert.That(SaveDirectory.IsEmptyTree(saves), Is.True);
			Assert.That(Candidates(), Is.EquivalentTo(new[] { older, second }));
			Assert.That(File.Exists(current) && File.Exists(older) && File.Exists(second), Is.True);
		}

		[TestCase("ra2/nukehour-storage-v1/old.orasav")]
		[TestCase("ra2/nukehour-storage-v1/备份/二级/test.ORASAV")]
		[TestCase("ra2/nukehour-classic-v1/old.OrASaV")]
		[TestCase("ra2/nukehour-storage-v1-mod-inactive/old.orasav")]
		[TestCase("ra2/future-format/save.other")]
		[TestCase("ra2/nukehour-storage-v1/old.orasav.tmp")]
		[TestCase("a-different-mod/slot.orasav")]
		public void AnySaveOrUnknownFilePreservesAllHistory(string name)
		{
			var path = Path.Combine(saves, name);
			Directory.CreateDirectory(Path.GetDirectoryName(path));
			File.WriteAllText(path, "unreadable preview");
			Assert.That(SaveDirectory.IsEmptyTree(saves), Is.False);
			Assert.That(Candidates(), Is.Empty);
			Assert.That(File.Exists(older), Is.True);
			Assert.That(File.ReadAllText(path), Is.EqualTo("unreadable preview"));
		}

		[TestCase("hillbtwn-east-abcdef123456-v7.oramap")]
		[TestCase("hillbtwn-abcdef12345-v7.oramap")]
		[TestCase("hillbtwn-ABCDEF123456-v7.oramap")]
		[TestCase("hillbtwn-abcdef123456-v8.oramap")]
		[TestCase("hillbtwn-abcdef123456-v07.oramap")]
		[TestCase("hillbtwn-abcdef123456-v0.oramap")]
		[TestCase("hillbtwn-abcdef123456-v7-copy.oramap")]
		[TestCase("hillbtwn-abcdef123456-v7.oramap.oramap")]
		public void NeverSelectSimilarNames(string name)
		{
			var preserved = Package("retail-multi-" + name);
			Assert.That(Candidates(), Is.EquivalentTo(new[] { older }));
			Assert.That(File.Exists(preserved), Is.True);
		}

		[Test]
		public void UnknownContentAndFaultsConservativelyKeepAll()
		{
			File.WriteAllText(Path.Combine(maps, Prefix + "000000000000-v4.oramap"), "truncated");
			Assert.That(Candidates(), Is.Empty);
			Assert.That(SaveDirectory.IsEmptyTree(Path.Combine(support, "missing")), Is.False);
		}

		[Test]
		public void SaveRootMustBeAnOrdinaryDirectoryIfPresent()
		{
			File.WriteAllText(saves, "unavailable");
			Assert.That(Candidates(), Is.Empty);
		}

		[Test]
		public void LinkedSaveRootCannotCertifyAnEmptyTree()
		{
			var empty = Directory.CreateDirectory(Path.Combine(support, "empty")).FullName;
			Directory.CreateSymbolicLink(saves, empty);
			Assert.That(Candidates(), Is.Empty);
			Assert.That(SaveDirectory.IsEmptyTree(saves), Is.False);
		}

		[TestCase("directory")]
		[TestCase("broken")]
		[TestCase("file")]
		public void NestedLinksAreNeverUsedAsEvidenceOfAbsence(string kind)
		{
			var profile = Directory.CreateDirectory(Path.Combine(saves, "ra2", "profile")).FullName;
			var alias = Path.Combine(profile, "link");
			if (kind == "file")
				File.CreateSymbolicLink(alias, current);
			else
				Directory.CreateSymbolicLink(alias, kind == "broken" ? Path.Combine(support, "missing") : saves);

			Assert.That(SaveDirectory.IsEmptyTree(saves), Is.False);
			Assert.That(Candidates(), Is.Empty);
		}

		[Test]
		public void MapLinkCannotBeConsideredForRemoval()
		{
			File.CreateSymbolicLink(Path.Combine(maps, Prefix + "000000000000-v7.oramap"), current);
			Assert.That(Candidates(), Is.Empty);
			Assert.That(File.Exists(current), Is.True);
		}

		[Test]
		public void OtherArchiveOrDifferentLocationCannotAuthorizeCleanup()
		{
			Assert.That(RetailMapInstaller.RetirableMaps(support, "ra2", "other.mix", "hillbtwn.map", current), Is.Empty);
			Assert.That(RetailMapInstaller.RetirableMaps(support, "ra2", "multimd.mix", "hillbtwn.map", current), Is.Empty);
			Assert.That(RetailMapInstaller.RetirableMaps(support, "ra2", "multi.mix", "a/hillbtwn.map", current), Is.Empty);
			Assert.That(RetailMapInstaller.RetirableMaps(support, "ra2", "multi.mix", "hillbtwn.map",
				Path.Combine(support, Path.GetFileName(current))), Is.Empty);
		}
	}
}

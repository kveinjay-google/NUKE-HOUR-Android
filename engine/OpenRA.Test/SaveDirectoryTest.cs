using System;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using OpenRA.Network;

namespace OpenRA.Test
{
	[TestFixture]
	public class SaveDirectoryTest
	{
		string root;
		string profile;

		[SetUp]
		public void SetUp()
		{
			root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "save-list-" + Guid.NewGuid())).FullName;
			profile = Path.Combine(root, Manifest.ClassicYuriStorageVersion);
		}

		[TearDown]
		public void CleanUp() => Directory.Delete(root, true);

		[Test]
		public void MissingProfileStillFindsOtherModesWithoutMixingSlots()
		{
			Assert.That(SaveDirectory.List(profile, out var failed), Is.Empty);
			Assert.That(failed, Is.False);
			Assert.That(SaveDirectory.EmptyMessage(profile, failed), Is.EqualTo("label-gamesave-browser-empty"));
			var other = Directory.CreateDirectory(Path.Combine(root, "nukehour-storage-v1")).FullName;
			File.WriteAllText(Path.Combine(other, "战役.orasav"), "test");
			Assert.That(SaveDirectory.List(profile, out failed), Is.Empty);
			Assert.That(SaveDirectory.EmptyMessage(profile, failed), Is.EqualTo("label-gamesave-browser-switch-expanded"));
			Assert.That(Directory.Exists(profile), Is.False);
		}

		[Test]
		public void BrokenProfileIsNotReportedAsAnEmptyFolder()
		{
			File.WriteAllText(profile, "unavailable");
			Assert.That(SaveDirectory.List(profile, out var failed), Is.Empty);
			Assert.That(failed, Is.True);
			Assert.That(SaveDirectory.EmptyMessage(profile, failed), Is.EqualTo("label-gamesave-browser-inaccessible"));
		}

		[Test]
		public void NestedSlotKeepsItsOwnIdentityAndExtension()
		{
			var folder = Directory.CreateDirectory(Path.Combine(profile, "备份"));
			var other = Path.Combine(profile, "同名.orasav");
			var path = Path.Combine(folder.FullName, "同名.ORASAV");
			File.WriteAllText(other, "old");
			File.WriteAllText(path, "new");
			File.SetLastWriteTimeUtc(other, DateTime.UtcNow.AddDays(-1));
			File.WriteAllText(other + ".preview", "ignored");
			File.WriteAllText(other + ".tmp", "ignored");
			var saves = SaveDirectory.List(profile, out var failed);
			Assert.That(failed, Is.False);
			Assert.That(saves.Select(s => s.FullName), Is.EqualTo(new[] { path, other }));
			var key = SaveDirectory.Key(profile, path);
			Assert.That(SaveDirectory.DisplayName(profile, path), Is.EqualTo("备份/同名"));
			Assert.That(SaveDirectory.DisplayName(profile, other), Is.EqualTo("同名"));
			Assert.That(key, Is.EqualTo("备份/同名.ORASAV"));
			Assert.That(File.ReadAllText(SaveDirectory.Resolve(profile, key, true)), Is.EqualTo("new"));
			Assert.Throws<InvalidDataException>(() => SaveDirectory.Resolve(profile, key, false));
			Assert.That(SaveDirectory.Resolve(profile, "同名.orasav", false), Is.EqualTo(other));
			File.Move(path, path + ".moved");
			Assert.Throws<FileNotFoundException>(() => SaveDirectory.Resolve(profile, key, true));
		}

		[Test]
		public void NeverFollowFolderOrSaveLinks()
		{
			Directory.CreateDirectory(profile);
			var other = Directory.CreateDirectory(Path.Combine(root, "other")).FullName;
			var target = Path.Combine(other, "slot.orasav");
			File.WriteAllText(target, "test");
			Directory.CreateSymbolicLink(Path.Combine(profile, "alias"), other);
			File.CreateSymbolicLink(Path.Combine(profile, "slot.orasav"), target);
			Assert.That(SaveDirectory.List(profile, out _), Is.Empty);
			Assert.Throws<InvalidDataException>(() => SaveDirectory.Resolve(profile, "alias/slot.orasav", true));
			Assert.Throws<InvalidDataException>(() => SaveDirectory.Resolve(profile, "slot.orasav", true));
		}

		[TestCase("../slot.orasav")]
		[TestCase("a/../slot.orasav")]
		[TestCase("/slot.orasav")]
		[TestCase("a\\slot.orasav")]
		[TestCase("a//slot.orasav")]
		[TestCase("slot.orasav.preview")]
		[TestCase(null)]
		public void RejectUnsafeSlots(string key)
		{
			Directory.CreateDirectory(profile);
			Assert.Throws<InvalidDataException>(() => SaveDirectory.Resolve(profile, key, true));
		}

		[TestCase(".")]
		[TestCase("..")]
		[TestCase(".orasav")]
		[TestCase("name.tmp")]
		[TestCase("a/slot.orasav")]
		[TestCase("a\\slot.orasav")]
		[TestCase("a\n.orasav")]
		public void RejectInvalidNewSlots(string filename)
		{
			Assert.That(SaveDirectory.ValidLeaf(filename), Is.False);
			Assert.That(SaveDirectory.ValidLeaf("第二关.ORASAV"), Is.True);
		}

		[Test]
		public void DefaultNamesAreValidEvenForLongMapTitles()
		{
			var name = SaveDirectory.NewName(profile, "关卡/地图" + new string('击', 128));
			Assert.That(name, Does.Not.Contain("/"));
			Assert.That(Encoding.UTF8.GetByteCount(name), Is.LessThanOrEqualTo(180));
			Directory.CreateDirectory(profile);
			File.WriteAllText(Path.Combine(profile, name + ".orasav"), "protected");
			Assert.That(SaveDirectory.NewName(profile, name), Is.EqualTo(name + " (1)"));
			Assert.That(SaveDirectory.NewName(profile, "  "), Is.Not.Empty);
			Assert.That(SaveDirectory.ValidName("../oops"), Is.False);
			Assert.That(SaveDirectory.ValidName("   "), Is.False);
		}
	}
}

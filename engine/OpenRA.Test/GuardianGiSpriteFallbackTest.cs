using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRA.Mods.RA2.Graphics;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class GuardianGiSpriteFallbackTest
	{
		static MiniYamlNode Guardian()
		{
			var root = new DirectoryInfo(Environment.GetEnvironmentVariable("NUKEHOUR_SOURCE_ROOT") ?? TestContext.CurrentContext.TestDirectory);
			while (root != null && !Directory.Exists(Path.Combine(root.FullName, "OpenRA.Mods.RA2"))) root = root.Parent;
			return MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/sequences/allied-infantry.yaml"))
				.Single(n => n.Key == "ggi");
		}

		static string Field(MiniYamlNode node, string sequence, string field) =>
			node.Value.NodeWithKey(sequence).Value.NodeWithKey(field).Value.Value;

		[Test]
		public void YuriAssetsKeepAllOriginalGuardianFrames()
		{
			var source = Guardian();
			var result = Ra2SpriteSequenceLoader.PrepareGuardianSequences(source, true, true);
			Assert.That(result, Is.SameAs(source));
			Assert.That(Field(result, "Defaults", "Filename"), Is.EqualTo("ggi.shp"));
			Assert.That(Field(result, "shoot", "Start"), Is.EqualTo("204"));
			Assert.That(Field(result, "deployed", "Start"), Is.EqualTo("315"));
			Assert.That(Field(result, "shoot-deployed", "Start"), Is.EqualTo("323"));
			Assert.That(Field(result, "paradrop", "Start"), Is.EqualTo("371"));
		}

		[Test]
		public void BaseAssetsUseCompleteGiFrameLayoutAndCameo()
		{
			var source = Guardian();
			var result = Ra2SpriteSequenceLoader.PrepareGuardianSequences(source, false, false);
			Assert.That(Field(result, "Defaults", "Filename"), Is.EqualTo("gi.shp"));
			Assert.That(Field(result, "icon", "Filename"), Is.EqualTo("giicon.shp"));
			foreach (var item in new[] { ("shoot", "164"), ("prone-shoot", "212"), ("liedown", "260"),
				("standup", "276"), ("deployed", "292"), ("shoot-deployed", "315"), ("paradrop", "363"), ("cheer", "364") })
				Assert.That(Field(result, item.Item1, "Start"), Is.EqualTo(item.Item2), item.Item1);
			Assert.That(Field(result, "undeploy", "Facings"), Is.EqualTo("1"));
			Assert.That(Field(result, "undeploy", "Frames").Split(',').Select(x => int.Parse(x.Trim())),
				Is.EqualTo(Enumerable.Range(300, 15).Reverse()));
			Assert.That(Field(source, "Defaults", "Filename"), Is.EqualTo("ggi.shp"), "Fallback must not mutate shared YAML.");
		}

		[Test]
		public void MissingCameoDoesNotReplaceAnAvailableGuardianModel()
		{
			var result = Ra2SpriteSequenceLoader.PrepareGuardianSequences(Guardian(), true, false);
			Assert.That(Field(result, "Defaults", "Filename"), Is.EqualTo("ggi.shp"));
			Assert.That(Field(result, "icon", "Filename"), Is.EqualTo("giicon.shp"));
		}

		[Test]
		public void MissingTheaterVariantUsesExistingVariantOfTheSameAsset()
		{
			var node = MiniYaml.FromString("cabarr01:\n\tDefaults:\n\t\tTilesetFilenames:\n\t\t\tTEMPERATE: ctbarr01.shp\n\t\t\tSNOW: cabarr01.shp\n", "test").Single();
			var result = Ra2SpriteSequenceLoader.PrepareExpandedTheaterSequences(node, "TEMPERATE", name => name == "cabarr01.shp");
			var variants = result.Value.NodeWithKey("Defaults").Value.NodeWithKey("TilesetFilenames");
			Assert.That(variants.Value.NodeWithKey("TEMPERATE").Value.Value, Is.EqualTo("cabarr01.shp"));
			Assert.That(node.Value.NodeWithKey("Defaults").Value.NodeWithKey("TilesetFilenames").Value.NodeWithKey("TEMPERATE").Value.Value, Is.EqualTo("ctbarr01.shp"));
		}

		[Test]
		public void MissingRestoredCameoUsesBundledArtForTheSameUnit()
		{
			var node = MiniYaml.FromString("hd-production-yadome:\n\ticon:\n\t\tFilename: uibits/production-cameos-hd/yuri/yadome.png\n", "test").Single();
			var result = Ra2SpriteSequenceLoader.PrepareProductionCameos(node,
				name => name == "uibits/production-cameos-large/yuri/yadome.png");
			Assert.That(Field(result, "icon", "Filename"), Is.EqualTo("uibits/production-cameos-large/yuri/yadome.png"));
			Assert.That(Field(node, "icon", "Filename"), Is.EqualTo("uibits/production-cameos-hd/yuri/yadome.png"));
			Assert.That(Field(Ra2SpriteSequenceLoader.PrepareProductionCameos(node, _ => true), "icon", "Filename"),
				Is.EqualTo("uibits/production-cameos-hd/yuri/yadome.png"));
			Assert.That(Field(Ra2SpriteSequenceLoader.PrepareProductionCameos(node, _ => false), "icon", "Filename"),
				Is.EqualTo("uibits/production-cameos-hd/yuri/yadome.png"));
		}

		[Test]
		public void UnrelatedImagesNeverAcquireSilentFallbacks()
		{
			var other = new MiniYamlNode("another-unit", new MiniYaml(null));
			Assert.That(Ra2SpriteSequenceLoader.PrepareGuardianSequences(other, false, false), Is.SameAs(other));
		}
	}
}

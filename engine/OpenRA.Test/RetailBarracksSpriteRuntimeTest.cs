using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using OpenRA.FileSystem;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Graphics;
using OpenRA.Mods.Common.SpriteLoaders;
using OpenRA.Mods.RA2.Graphics;

namespace OpenRA.Test
{
	public partial class GuardianGiRuntimeTest
	{
		// Reporter D1Cit0g7 / Android 183: preload requested a missing theater
		// variant of cabarr01. Exercise the actual YAML and sprite decoder, without
		// distributing retail pixels or requiring a graphics device.
		[TestCase("TEMPERATE")]
		[TestCase("SNOW")]
		[TestCase("URBAN")]
		[TestCase("DESERT")]
		[TestCase("NEWURBAN")]
		[TestCase("LUNAR")]
		public void RetailBarracksPreloadUsesAvailableSameBuildingArt(string theater)
		{
			CheckRetailBarracksPreload(theater, "cabarr01.shp", true);
		}

		[Test]
		public void RetailBarracksPreloadKeepsAvailableTemperateArt()
		{
			CheckRetailBarracksPreload("TEMPERATE", "ctbarr01.shp", true);
		}

		[Test]
		public void RetailBarracksPreloadDoesNotHideCompletelyMissingContent()
		{
			CheckRetailBarracksPreload("TEMPERATE", null, false);
		}

		void CheckRetailBarracksPreload(string theater, string available, bool shouldLoad)
		{
			var root = Environment.GetEnvironmentVariable("RA2_SOURCE_ROOT");
			Assert.That(root, Is.Not.Null.And.Not.Empty);
			var source = MiniYaml.FromFile(Path.Combine(root, "mods/ra2/sequences/retail-map-additions.yaml"))
				.Single(n => n.Key == "cabarr01");
			var assets = Path.Combine(directory, "barracks-assets");
			Directory.CreateDirectory(assets);
			WriteBarracksTestShp(Path.Combine(assets, "isodepth.shp"));
			if (available != null) WriteBarracksTestShp(Path.Combine(assets, available));
			((OpenRA.FileSystem.FileSystem)mod.DefaultFileSystem).Mount(new Folder(assets));

			void Validate(ISpriteSequenceLoader loader)
			{
				using var cache = new SpriteCache(mod.DefaultFileSystem, new ISpriteLoader[] { new ShpTSLoader() }, 2048, 2048);
				var sequences = loader.ParseSequences(mod, theater, cache, source);
				Assert.That(sequences.Keys, Does.Contain("idle").And.Contain("damaged-idle"));
				var reservations = (IDictionary)typeof(SpriteCache).GetField("spriteReservations", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(cache);
				cache.ValidateReservationAssets(reservations.Keys.Cast<int>());
			}

			// Demonstrate the original failure with the old sequence loader.
			if (theater == "TEMPERATE" && available == "cabarr01.shp")
				Assert.That(() => Validate(new TilesetSpecificSpriteSequenceLoader(mod)),
					Throws.TypeOf<InvalidDataException>().With.Message.Contains("ctbarr01.shp"));
			if (shouldLoad)
				Assert.DoesNotThrow(() => Validate(new Ra2SpriteSequenceLoader(mod)));
			else
				Assert.That(() => Validate(new Ra2SpriteSequenceLoader(mod)),
					Throws.TypeOf<InvalidDataException>().With.Message.Contains("ctbarr01.shp"));
			Assert.That(MiniYaml.FromFile(Path.Combine(root, "mods/ra2/mod.yaml"))
				.Single(n => n.Key == "SpriteSequenceFormat").Value.Value, Is.EqualTo("Ra2SpriteSequence"));
		}

		static void WriteBarracksTestShp(string path)
		{
			// Four synthetic 2x2 frames cover idle, damage and both shadow frames.
			using var writer = new BinaryWriter(File.Create(path));
			foreach (ushort value in new ushort[] { 0, 2, 2, 4 }) writer.Write(value);
			for (var i = 0; i < 4; i++)
			{
				foreach (ushort value in new ushort[] { 0, 0, 2, 2 }) writer.Write(value);
				writer.Write(new byte[12]);
				writer.Write((uint)(8 + 24 * 4 + 4 * i));
			}
			writer.Write(Enumerable.Repeat((byte)1, 16).ToArray());
		}
	}
}

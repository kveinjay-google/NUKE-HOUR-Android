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

using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Test
{
	// Some fixtures exercise the legacy profile fallback with empty atlases.
	// Verify the remasters using the actual RA2 release catalog in isolation.
	internal sealed class RealFlagCatalog : IDisposable
	{
		static readonly System.Reflection.FieldInfo Catalog = typeof(ChromeProvider)
			.GetField("collections", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
		readonly object previous = Catalog.GetValue(null);
		readonly ModData previousMod = Game.ModData;

		public RealFlagCatalog([System.Runtime.CompilerServices.CallerFilePath] string file = "")
		{
			var root = Environment.GetEnvironmentVariable("RA2_TEST_REPOSITORY_ROOT") ??
				Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file), "..", ".."));
			var mod = Path.Combine(root, "mods", "ra2");
			var atlases = MiniYaml.FromFile(Path.Combine(mod, "chrome.yaml"))
				.Where(n => n.Key == "flags-russia-hd" || n.Key == "flags-yuri-hd")
				.ToDictionary(n => n.Key, n => FieldLoader.Load<ChromeProvider.Collection>(n.Value));
			Assert.That(atlases.Count, Is.EqualTo(2));
			foreach (var atlas in atlases.Values)
				Assert.That(File.Exists(Path.Combine(mod, atlas.Image)), Is.True, atlas.Image);
			Catalog.SetValue(null, atlases);
			Game.ModData = null;
		}

		public void Dispose()
		{
			Catalog.SetValue(null, previous);
			Game.ModData = previousMod;
		}
	}

	[TestFixture, NonParallelizable]
	public sealed class FactionFlagPresentationTest
	{
		[TestCase("america")]
		[TestCase("germany")]
		[TestCase("england")]
		[TestCase("france")]
		[TestCase("korea")]
		[TestCase("cuba")]
		[TestCase("libya")]
		[TestCase("iraq")]
		[TestCase("Random")]
		[TestCase("random-allies")]
		[TestCase("random-soviets")]
		[TestCase("spectator")]
		public void ClassicCountryFlagsAndRandomAliasesRetainTheirOriginalArt(string faction)
		{
			Assert.That(FactionFlagPresentation.CollectionFor("ra2", faction), Is.EqualTo("flags"));
			Assert.That(Region("flags", faction).Width, Is.EqualTo(45));
			Assert.That(Region("flags", faction).Height, Is.EqualTo(21));
		}

		[TestCase("russia", "flags-russia-hd", 112, 359, 1030, 536)]
		[TestCase("yuri", "flags-yuri-hd", 0, 0, 776, 404)]
		public void FlagsUseTheClothRegionAcrossLobbyAndGameplay(string faction, string atlas, int x, int y, int w, int h)
		{
			using var flags = new RealFlagCatalog();
			Assert.That(FactionFlagPresentation.CollectionFor("ra2", faction), Is.EqualTo(atlas));
			Assert.That(LobbyPosterPolicy.Flag(faction, null, null), Is.EqualTo((atlas, faction)));
			Assert.That(LobbyFactionCatalog.ResolveFlag(faction, null, true), Is.EqualTo((atlas, faction)));
			Assert.That(Region(atlas, faction), Is.EqualTo(new Rectangle(x, y, w, h)));
			Assert.That((double)w / h, Is.EqualTo(194d / 101).Within(.002));
			Assert.That(FactionFlagPresentation.CollectionFor("ra", faction), Is.EqualTo("flags"));
			Assert.That(FactionFlagPresentation.CollectionFor("cnc", faction), Is.EqualTo("flags"));
			Assert.That(FactionFlagPresentation.CollectionFor("other", "china"), Is.EqualTo("flags"));
			Assert.That(FactionFlagPresentation.CollectionFor("other", "japan"), Is.EqualTo("flags"));
		}

		[TestCase(45, 21)]
		[TestCase(32, 16)]
		[TestCase(23, 23)]
		[TestCase(0, 0)]
		public void WideFlagsFitTooltipReplayAndObserverWithoutClipping(int width, int height)
		{
			using var flags = new RealFlagCatalog();
			using var sheet = new Sheet(SheetType.BGRA, new Size(1280, 1280));
			foreach (var faction in new[] { "russia", "yuri" })
			{
				var source = new Sprite(sheet, Region("flags-" + faction + "-hd", faction), TextureChannel.RGBA);
				var flag = new ImageWidget { ImageName = faction, Bounds = new WidgetBounds(4, 2, width, height), GetSprite = () => source };
				FactionFlagPresentation.Configure(flag, "ra2");
				var display = flag.GetSprite();
				var targetHeight = height > 0 ? Math.Min(height, 21) : 21;
				var targetWidth = width > 0 ? width : 45;
				Assert.That(display.Size.X, Is.EqualTo(Math.Min(targetWidth, targetHeight * 194d / 101)).Within(.05));
				Assert.That(display.Size.Y, Is.EqualTo(Math.Min(targetHeight, targetWidth * 101d / 194)).Within(.05));
				Assert.That(display.Bounds, Is.EqualTo(source.Bounds));
				Assert.That(display.Sheet, Is.SameAs(source.Sheet));
				Assert.That(flag.GetSprite(), Is.SameAs(display), "Do not allocate sprites on every draw.");
			}
		}

		[TestCase("russia", "flags-russia-hd")]
		[TestCase("yuri", "flags-yuri-hd")]
		[TestCase("america", "flags")]
		public void ObserverColumnFillsAvailableWidthWithoutCoveringPlayerName(string faction, string collection)
		{
			using var flags = new RealFlagCatalog();
			using var sheet = new Sheet(SheetType.BGRA, new Size(1280, 1280));
			var sprite = new Sprite(sheet, Region(collection, faction), TextureChannel.RGBA);
			var flag = new ImageWidget { ImageName = faction, Bounds = new WidgetBounds(2, 2, 31, 0), GetSprite = () => sprite };
			FactionFlagPresentation.Configure(flag, "ra2");
			Assert.That(flag.GetSprite().Size.X, Is.EqualTo(31).Within(.001));
		}

		[Test]
		public void DynamicOwnerChangesRefreshArtAndRetainClassicCountrySprite()
		{
			using var flags = new RealFlagCatalog();
			using var sheet = new Sheet(SheetType.BGRA, new Size(1280, 1280));
			var yuri = new Sprite(sheet, Region("flags-yuri-hd", "yuri"), TextureChannel.RGBA);
			var russia = new Sprite(sheet, Region("flags-russia-hd", "russia"), TextureChannel.RGBA);
			var america = new Sprite(sheet, Region("flags", "america"), TextureChannel.RGBA);
			var ownerFaction = "yuri";
			var flag = new ImageWidget
			{
				GetImageName = () => ownerFaction,
				GetSprite = () => ownerFaction == "yuri" ? yuri : ownerFaction == "russia" ? russia : america,
			};
			FactionFlagPresentation.Configure(flag, "ra2");
			Assert.That(flag.GetImageCollection(), Is.EqualTo("flags-yuri-hd"));
			Assert.That(flag.GetSprite().Bounds, Is.EqualTo(yuri.Bounds));
			ownerFaction = "russia";
			Assert.That(flag.GetImageCollection(), Is.EqualTo("flags-russia-hd"));
			Assert.That(flag.GetSprite().Bounds, Is.EqualTo(russia.Bounds));
			ownerFaction = "america";
			Assert.That(flag.GetImageCollection(), Is.EqualTo("flags"));
			Assert.That(flag.GetSprite(), Is.SameAs(america));
		}

		[Test]
		public void ActiveModFlagRefreshesDynamicOwnersAndFitsTooltipBounds()
		{
			using var sheet = new Sheet(SheetType.BGRA, new Size(1280, 1280));
			var china = new Sprite(sheet, new Rectangle(0, 0, 320, 215), TextureChannel.RGBA);
			var america = new Sprite(sheet, Region("flags", "america"), TextureChannel.RGBA);
			var faction = "cuba";
			var flag = new ImageWidget { Bounds = new WidgetBounds(0, 0, 45, 21), GetImageName = () => faction, GetSprite = () => america };
			FactionFlagPresentation.Configure(flag, "ra2", "republic", f => f == "cuba" ? "china" : null,
				(collection, image) => { Assert.That(collection, Is.EqualTo("flags-china-hd")); Assert.That(image, Is.EqualTo("china")); return china; });
			Assert.That(flag.GetImageCollection(), Is.EqualTo("flags-china-hd"));
			Assert.That(flag.GetSprite().Size.Y, Is.EqualTo(21));
			Assert.That(flag.GetSprite().Size.X, Is.LessThanOrEqualTo(45));
			Assert.That(flag.GetSprite().Bounds, Is.EqualTo(china.Bounds));
			faction = "america";
			Assert.That(flag.GetImageCollection(), Is.EqualTo("flags"));
			Assert.That(flag.GetSprite(), Is.SameAs(america));
		}

		static Rectangle Region(string collection, string faction)
		{
			var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
			while (directory != null && !File.Exists(Path.Combine(directory.FullName, "engine", "OpenRA.Test", "FactionFlagPresentationTest.cs")))
				directory = directory.Parent;
			var root = Environment.GetEnvironmentVariable("RA2_TEST_REPOSITORY_ROOT") ?? directory?.FullName;
			Assert.That(root, Is.Not.Null, "Set RA2_TEST_REPOSITORY_ROOT for isolated test outputs.");
			var chrome = MiniYaml.FromFile(Path.Combine(root, "mods", "ra2", "chrome.yaml"));
			var regions = chrome.Single(n => n.Key == collection).Value.Nodes.Single(n => n.Key == "Regions");
			return FieldLoader.GetValue<Rectangle>(faction, regions.Value.Nodes.Single(n => n.Key == faction).Value.Value);
		}
	}
}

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

using NUnit.Framework;
using System.IO;
using System.Collections.Generic;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.RA2.Content;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class ProductionIconPresentationTest
	{
		[Test]
		public void ApprovedArtworkFitsAirWithoutCaptionCropping()
		{
			bool Exists(string name) => name == "art-production-yaweap";
			Assert.That(ProductionIconPresentation.ApprovedImage("YAWEAP", Exists), Is.EqualTo("art-production-yaweap"));
			Assert.That(ProductionIconPresentation.ApprovedImage("tnkd", Exists), Is.Null);
			var layout = ProductionIconPresentation.CaptionLayout(206, 30, false);
			Assert.That(layout.Rows, Is.EqualTo(163));
			var art = ProductionIconPresentation.ArtworkSlices(new Size(384, 192), new Size(344, layout.ArtworkRows));
			Assert.That(art.Horizontal, Is.False);
			Assert.That(art.Start, Is.EqualTo((layout.ArtworkRows - 128 * 344f / 384) / 2).Within(0.001));
		}

		[TestCase(477, 229, 31, false)] // Duo single column, physical pixels
		[TestCase(172, 72, 11, false)]
		[TestCase(172, 102, 10, false)]
		[TestCase(90, 53, 10, true)]
		[TestCase(60, 35, 9, false)]
		[TestCase(59, 47, 9, true)]
		[TestCase(344, 206, 30, false)]
		[TestCase(130, 110, 12, false)]
		public void CaptionAndFullArtworkPartitionEachCell(int width, int height, int font, bool wrap)
		{
			var layout = ProductionIconPresentation.CaptionLayout(height, font, wrap);
			Assert.That(layout.ArtworkRows, Is.InRange(layout.Rows, height));
			Assert.That(layout.Rows, Is.GreaterThan(height / 2));
			Assert.That(height - layout.Rows, Is.GreaterThanOrEqualTo(layout.LineHeight * (wrap ? 2 : 1)));
			var picture = new Size(width, layout.ArtworkRows);
			foreach (var source in new[] { new Size(384, 192), new Size(432, 191), new Size(320, 179) })
			{
				var geometry = ProductionIconPresentation.ArtworkSlices(source, picture);
				var (horizontal, border, start, end) = (geometry.Horizontal, geometry.First, geometry.Start, geometry.End);
				var span = horizontal ? width : picture.Height;
				var pixels = horizontal ? source.Width : source.Height;
				var scale = horizontal ? (float)picture.Height / source.Height : (float)width / source.Width;
				Assert.That(start, Is.GreaterThan(0));
				Assert.That(end, Is.InRange(start, (float)span));
				Assert.That(start + end, Is.EqualTo(span).Within(.001f));
				Assert.That(start, Is.GreaterThanOrEqualTo(border * scale - .001f));
				Assert.That(end - start, Is.EqualTo((pixels - 2 * border) * scale).Within(.001f));
				Assert.That(pixels - 2 * border, Is.GreaterThanOrEqualTo(horizontal ? pixels * 5 / 6 : pixels * 2 / 3));
			}
		}

		[Test]
		public void DuoSingleColumnExtendsOnlyTheOutsideOfTheRemaster()
		{
			var geometry = ProductionIconPresentation.ArtworkSlices(
				new Size(384, 192), new Size(477, 198));
			Assert.That(geometry.Horizontal, Is.True);
			Assert.That(geometry.First, Is.EqualTo(32));
			Assert.That(geometry.Start, Is.EqualTo(73.5f));
			Assert.That(geometry.End, Is.EqualTo(403.5f));
			Assert.That(ProductionIconPresentation.CaptionLayout(1, 13, true).Rows, Is.EqualTo(1));
			Assert.That(ProductionIconPresentation.CaptionLayout(35, 0, false).Rows, Is.EqualTo(35));
		}

		[TestCase(60, 48)]
		[TestCase(59, 47)]
		[TestCase(120, 72)]
		[TestCase(155, 56)]
		public void ArtworkFillsEveryCellAndMaskCoversSameBounds(int width, int height)
		{
			var cell = new Size(width, height);
			var art = new Size(432, ProductionIconPresentation.ArtworkHeight(256, 0.75f));
			Assert.That(art.Height, Is.EqualTo(191));
			var scale = ProductionIconPresentation.CoverScale(art, cell);
			var mask = new Size(60, 48);
			var shade = ProductionIconPresentation.MaskCoverScale(art, cell, mask, false, true);
			Assert.That(art.Width * scale, Is.GreaterThanOrEqualTo(width - 0.001f));
			Assert.That(art.Height * scale, Is.GreaterThanOrEqualTo(height - 0.001f));
			Assert.That(mask.Width * shade, Is.GreaterThanOrEqualTo(width - 0.001f));
			Assert.That(mask.Height * shade, Is.GreaterThanOrEqualTo(height - 0.001f));
		}

		[Test]
		public void PictureStopsBeforeBakedCaptionIncludingNonStandardCards()
		{
			var json = "{\"actors\":[{\"actor\":\"MTNK\",\"height\":256,\"caption_top\":179},{\"actor\":\"bad\",\"height\":0,\"caption_top\":0}]}";
			using var input = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json));
			var lookup = ProductionIconPresentation.ArtworkFractions(input);
			Assert.That(lookup.Count, Is.EqualTo(1));
			Assert.That(ProductionIconPresentation.ArtworkHeight(256, lookup["mtnk"]), Is.EqualTo(178));
			Assert.That(ProductionIconPresentation.ArtworkHeight(256, 0), Is.EqualTo(191));
			Assert.That(ProductionIconPresentation.ArtworkFractions(null), Is.Empty);
		}

		[TestCase("equipment-crate-purchase", 512, 384, true)]
		[TestCase("equipment-crate-purchase", 512, 480, false)]
		[TestCase("equipment-crate-purchase", 432, 384, false)]
		[TestCase("mtnk", 512, 384, false)]
		public void CrateUsesTheWholePictureOnlyWithoutThePrintedName(string actor, int width, int height, bool expected)
		{
			Assert.That(ProductionIconPresentation.IsUncaptionedCrate(actor, new Size(width, height)), Is.EqualTo(expected));
		}

		[Test]
		public void CaptionWrapPrefersWholeNamesAndReservesStatusSpace()
		{
			Assert.That(ProductionIconPresentation.CaptionLines("Grizzly Battle Tank", 56, true, s => s.Length * 5),
				Is.EqualTo(("Grizzly", "Battle Tank")));
			Assert.That(ProductionIconPresentation.CaptionLines("Sidecar Patrol", 56, true, s => s.Length * 5).Second, Is.Null);
			Assert.That(ProductionIconPresentation.CaptionLines("Grizzly Battle Tank", 56, false, s => s.Length * 5).Second, Is.Null);
			Assert.That(ProductionIconPresentation.CaptionLines("雷神精确打击车", 56, true, s => s.Length * 9).First, Is.EqualTo("雷神精确打击车"));
			Assert.That(ProductionIconPresentation.CaptionLayout(48, 10, false).Rows, Is.EqualTo(29));
			Assert.That(ProductionIconPresentation.CaptionLayout(28, 9, false).Rows, Is.EqualTo(13));
		}

		[Test]
		public void WarmGoldLabelsUseAnOpaqueDarkOutline()
		{
			Assert.That(ProductionIconPresentation.CaptionColor(true), Is.EqualTo(Color.FromArgb(255, 230, 150)));
			Assert.That(ProductionIconPresentation.CaptionColor(false), Is.EqualTo(Color.FromArgb(224, 210, 181)));
			Assert.That(ProductionIconPresentation.CaptionOutline, Is.EqualTo(Color.FromArgb(12, 13, 20)));
		}

		[TestCase(82, 11, false, 24)]
		[TestCase(53, 10, false, 19)]
		[TestCase(35, 9, false, 16)]
		[TestCase(46, 10, true, 23)]
		[TestCase(48, 8, true, 26)]
		[TestCase(30, 7, false, 15)]
		[TestCase(206, 30, false, 43)]
		[TestCase(35, 0, false, 0)]
		[TestCase(1, 9, true, 0)]
		public void LabelNeverAddsABottomStrip(int height, int font, bool wrap, int reserved)
		{
			var layout = ProductionIconPresentation.CaptionLayout(height, font, wrap);
			Assert.That(layout.Rows, Is.EqualTo(height - reserved));
			Assert.That(layout.ArtworkRows, Is.EqualTo(height));
		}

		[TestCase(172, 103, 11)]
		[TestCase(172, 82, 11)]
		[TestCase(172, 75, 10)]
		[TestCase(90, 53, 7)]
		[TestCase(60, 35, 6)]
		public void CaptionClearsTheEmptyApronAndStatus(int width, int height, int inset)
		{
			Assert.That(ProductionIconPresentation.StatusClearance(height), Is.EqualTo(inset));
			foreach (var name in new[] { "yagrnd", "yatech", "yapowr", "yabrck", "yarefn", "smin" })
			{
				var plan = ProductionIconPresentation.ArtworkSlices(new Size(384, 192), new Size(width, height), name);
				var ground = plan.Horizontal ? plan.GroundStart : plan.End;
				Assert.That((height - ground) * 2f, Is.LessThan(ProductionIconPresentation.CaptionGapPixels), name);
			}

			foreach (var wrap in new[] { false, true })
			{
				if (wrap && height < 46)
					continue;

				var layout = ProductionIconPresentation.CaptionLayout(height, 10, wrap);
				var top = height - inset - (wrap ? layout.LineHeight * 2 + 1 : layout.LineHeight);
				Assert.That(layout.Rows, Is.EqualTo(top - 2));
				Assert.That(layout.Rows - (3 + System.Math.Min(9, height / 4)) - 1, Is.GreaterThanOrEqualTo(6));
			}
		}

		[TestCase(int.MinValue, 0)]
		[TestCase(0, 0)]
		[TestCase(1, 0)]
		[TestCase(2, 1)]
		[TestCase(int.MaxValue, 11)]
		public void StatusClearanceIsBoundedForInvalidAndExtremeCells(int height, int expected)
		{
			Assert.That(ProductionIconPresentation.StatusClearance(height), Is.EqualTo(expected));
		}

		[TestCase(82, 14f, 2f)]
		[TestCase(53, 16f, 2f)]
		[TestCase(35, 10.67f, 2f)]
		[TestCase(75, 6f, 1f)]
		[TestCase(103, 19.5f, 3f)]
		public void OutlinedCaptionAlwaysLeavesThreePhysicalPixels(int height, float extent, float scale)
		{
			var center = ProductionIconPresentation.CaptionCenterY(height, extent, scale, scale);
			Assert.That((height - center) * scale - extent, Is.EqualTo(3f).Within(0.0001f));
		}

		[TestCase(363, 1.8574f, 1102, 2048)]
		[TestCase(397, 1.8574f, 1102, 2048)]
		[TestCase(457, 1.8574f, 1102, 2048)]
		[TestCase(571, 1.8574f, 1102, 2048)]
		[TestCase(645, 1.8574f, 1102, 2048)]
		[TestCase(565, 1.8333f, 1117, 2048)]
		[TestCase(285, 1.5f, 1365, 2048)]
		public void FractionalScaleUsesAbsoluteClipEdge(int bottom, float scale, int viewport, int buffer)
		{
			var raster = buffer / (float)viewport;
			foreach (var edge in new[] { 815, 821, 905, 999, bottom - 82, bottom })
			{
				var projected = ProductionIconPresentation.CellEdge(edge, scale, raster);
				Assert.That(projected * raster, Is.EqualTo(System.Math.Round(edge * (double)scale)).Within(0.0002d));
			}

			foreach (var extent in new[] { 7.35f, 9f, 12.125f })
			{
				var center = ProductionIconPresentation.CaptionCenterY(bottom, extent, scale, raster);
				var last = (center + extent / scale) * raster;
				Assert.That(System.Math.Round(bottom * (double)scale) - last, Is.EqualTo(3d).Within(0.0002d));
			}
		}

		[TestCase(172, 82)]
		[TestCase(90, 53)]
		[TestCase(60, 35)]
		[TestCase(477, 229)]
		[TestCase(344, 206)]
		[TestCase(130, 110)]
		[TestCase(155, 56)]
		public void GroundStaysBelowTheBaseAndNeverFillsTheCaption(int width, int height)
		{
			var size = new Size(384, 192);
			var cell = new Size(width, height);
			foreach (var actor in new[] { "yapowr", "yabrck", "yarefn", "smin", "yadome", "yagrnd", "yatech", "yapsyt", "yappet",
				"pcv", "gapile", "gatech", "gadept", "gaspysat", "gaweat", "shad", "amcv", "nanrct", "natech" })
			{
				var plan = ProductionIconPresentation.ArtworkSlices(size, cell, actor);
				Assert.That(plan.First, Is.Positive, actor);
				Assert.That(plan.Last, Is.Positive, actor);
				Assert.That(plan.Start, Is.Positive, actor);
				Assert.That(plan.End, Is.GreaterThan(plan.Start), actor);
				Assert.That(plan.End, Is.LessThan(plan.Horizontal ? width : height), actor);
				var floor = height - (plan.Horizontal ? plan.GroundStart : plan.End);
				Assert.That(floor, Is.Positive, actor);
				Assert.That(floor, Is.LessThan(height * 0.08f), actor);
				var scale = plan.Horizontal ? plan.GroundStart / plan.Ground : width / 384f;
				var span = (plan.Horizontal ? size.Width : size.Height) - plan.First - plan.Last;
				Assert.That(plan.End - plan.Start, Is.EqualTo(scale * span).Within(.001f), actor);
				Assert.That(floor, Is.LessThan((plan.Horizontal ? size.Height - plan.Ground : plan.Last) * scale), actor);
			}
		}

		[Test]
		public void ArtLandmarksAreRestrictedToMatchingRemasters()
		{
			var cell = new Size(90, 53);
			var legacy = new Size(432, 191);
			var original = new Size(384, 192);
			Assert.That(ProductionIconPresentation.ArtworkSlices(legacy, cell, "yapowr"),
				Is.EqualTo(ProductionIconPresentation.ArtworkSlices(legacy, cell)));
			Assert.That(ProductionIconPresentation.ArtworkSlices(original, cell, "yaweap"),
				Is.EqualTo(ProductionIconPresentation.ArtworkSlices(original, cell)));
			Assert.That(ProductionIconPresentation.ArtworkSlices(original, cell, "yapowr").Last, Is.EqualTo(15));
			Assert.That(ProductionIconPresentation.ArtworkSlices(original, cell, "yagrnd").Last, Is.EqualTo(31));
			Assert.That(ProductionIconPresentation.ArtworkSlices(original, new Size(1, 1), "yapowr").First, Is.Zero);
		}

		[TestCase(60, 27, 0)]
		[TestCase(60, 27, 6)]
		[TestCase(60, 27, 18)]
		[TestCase(42, 28, 18)]
		[TestCase(128, 35, 12)]
		public void PriceStaysLeftAndQueueFitsOnRight(int width, int price, int count)
		{
			var row = ProductionIconPresentation.TopRow(width, price, count, 4);
			Assert.That(row.PriceLeft, Is.EqualTo(3));
			Assert.That(row.PriceWidth, Is.GreaterThan(0));
			Assert.That(row.CountLeft + row.CountWidth, Is.EqualTo(width - 4));
			Assert.That(row.PriceLeft + row.PriceWidth, Is.LessThanOrEqualTo(row.CountLeft - (count > 0 ? 3 : 0)));
			if (count > 0)
				Assert.That(row.CountWidth, Is.GreaterThan(0));
		}

		[TestCase(0, "$0")]
		[TestCase(450, "$450")]
		[TestCase(1350, "$1350")]
		public void UnitPriceIsCompactAndUnabbreviated(int cost, string expected)
		{
			Assert.That(ProductionIconPresentation.Price(cost), Is.EqualTo(expected));
		}

		[Test]
		public void GeneratedSovietCameosResolveThroughMountedModBeforeOptionalLoading()
		{
			var root = new DirectoryInfo(System.Environment.GetEnvironmentVariable("NUKEHOUR_RANKED_TEST_ROOT")
				?? TestContext.CurrentContext.TestDirectory);
			while (root != null && !File.Exists(Path.Combine(root.FullName, "packaging", "nukehour-version.json"))) root = root.Parent;
			Assert.That(root, Is.Not.Null);
			var files = new OpenRA.FileSystem.FileSystem("ra2", new Dictionary<string, Manifest>(), System.Array.Empty<OpenRA.FileSystem.IPackageLoader>());
			files.Mount(new OpenRA.FileSystem.Folder(Path.Combine(root.FullName, "mods", "ra2")), "ra2");
			try
			{
				var nodes = MiniYaml.FromFile(Path.Combine(root.FullName, "mods", "ra2", "sequences", "production-cameos-soviet-hd-v2.yaml"));
				Assert.That(nodes.Count, Is.EqualTo(8));
				foreach (var node in nodes)
					Assert.That(OpenRA.Graphics.SequenceSet.OptionalImageAvailable(node, files.Exists), Is.True, node.Key);
			}
			finally { files.UnmountAll(); }
		}

		[TestCase("en", true, "wide-production-schp-en")]
		[TestCase("en", false, "hd-production-schp-en")]
		[TestCase("zh-CN", true, "wide-production-schp")]
		[TestCase("zh-CN", false, "hd-production-schp")]
		public void GeneratedCaptionMatchesLanguage(string language, bool single, string expected)
		{
			Assert.That(ProductionIconPresentation.AvailableActorImage("SCHP", single, _ => true, language), Is.EqualTo(expected));
		}

		[TestCase(false)]
		[TestCase(true)]
		public void MissingRestorationUsesBundledHighResolutionArtwork(bool singleColumn)
		{
			Assert.That(ProductionIconPresentation.AvailableActorImage("MTNK", singleColumn,
				image => image == "large-production-mtnk"), Is.EqualTo("large-production-mtnk"));
		}

		[TestCase("hd")]
		[TestCase("wide")]
		public void RepublicMissingRestorationDoesNotUseReimaginedDonorCard(string style)
		{
			const string expected = "uibits/production-cameos-large/allies/e1.png";
			Assert.That(RepublicModeProfile.ProductionCameoPath("PLA", "e1", style,
				path => path == expected), Is.Null);
		}

		[TestCase(true)]
		[TestCase(false)]
		public void ImportedEnlargementsCannotOverrideBundledGeneratedArtwork(bool single)
		{
			Assert.That(ProductionIconPresentation.AvailableActorImage("gapowr", single,
				image => image == "large-production-gapowr" || image.StartsWith("restored-"), "zh-CN"),
				Is.EqualTo("large-production-gapowr"));
		}

		[TestCase(true, "restored-wide-production-gapowr")]
		[TestCase(false, "restored-hd-production-gapowr")]
		public void ImportedEnlargementsRemainLastResort(bool single, string expected)
		{
			Assert.That(ProductionIconPresentation.AvailableActorImage("gapowr", single,
				image => image.StartsWith("restored-"), "zh-CN"), Is.EqualTo(expected));
		}

		[Test]
		public void DedicatedHdArtworkWinsOverLargeCard()
		{
			Assert.That(ProductionIconPresentation.AvailableActorImage("mtnk", false,
				image => image == "hd-production-mtnk" || image == "large-production-mtnk"), Is.EqualTo("hd-production-mtnk"));
		}

		[TestCase("hd")]
		[TestCase("wide")]
		[TestCase("large")]
		public void RepublicUsesApprovedClassicArtworkBeforeImportedRestorations(string style)
		{
			Assert.That(RepublicModeProfile.ProductionCameoPath("PLA", "e1", style, _ => true),
				Is.EqualTo("uibits/production-cameos-additions/pla.png"));
		}

		[TestCase("hd")]
		[TestCase("wide")]
		[TestCase("large")]
		public void RepublicLightTankUsesItsActualRhinoTemplateArtwork(string style)
		{
			Assert.That(RepublicModeProfile.ProductionCameoPath("LTNK", "htnk", style,
				path => path == "uibits/classic-remaster/yuri/ltnk.png" || path == "uibits/classic-remaster/soviets/htnk.png"),
				Is.EqualTo("uibits/classic-remaster/soviets/htnk.png"));
		}

		[TestCase("hd")]
		[TestCase("wide")]
		[TestCase("large")]
		public void RepublicTrainingCenterHasDedicatedGeneratedArtwork(string style)
		{
			Assert.That(RepublicModeProfile.ProductionCameoPath("CAARMR", "carufgl", style, _ => true),
				Is.EqualTo("uibits/production-cameos-additions/caarmr.png"));
		}

		[Test]
		public void RepublicUsesUserRestorationBeforeBundledArtwork()
		{
			const string expected = "content|uibits/production-cameos-hd/allies/e1.png";
			Assert.That(RepublicModeProfile.ProductionCameoPath("PLA", "e1", "hd",
				path => path == expected), Is.EqualTo(expected));
		}

		[TestCase(true)]
		[TestCase(false)]
		public void OptionalRestorationRequiresAnExistingStandaloneImage(bool present)
		{
			var node = new MiniYamlNode("hd-production-mtnk", new MiniYaml(null, new[] {
				new MiniYamlNode("icon", new MiniYaml(null, new[] {
					new MiniYamlNode("Filename", "content|uibits/production-cameos-hd/allies/mtnk.png") })) }));
			Assert.That(OpenRA.Graphics.SequenceSet.OptionalImageAvailable(node, _ => present), Is.EqualTo(present));
		}

		[TestCase(320, 256, 172, 102)]
		[TestCase(60, 48, 100, 80)]
		public void TouchCameosCoverEntireCell(int w, int h, int cw, int ch)
		{
			var scale = ProductionIconPresentation.CoverScale(new Size(w, h), new Size(cw, ch));
			Assert.That(w * scale, Is.GreaterThanOrEqualTo(cw));
			Assert.That(h * scale, Is.GreaterThanOrEqualTo(ch));
		}

		[Test]
		public void TouchClassicShellStillUsesHighDefinitionCameos()
		{
			var settings = new GameSettings { InterfaceStyle = InterfaceStyleMode.Classic };
			Assert.That(ProductionIconPresentation.IsHighDefinitionEnabled(settings, true), Is.True);
			Assert.That(ProductionIconPresentation.IsHighDefinitionEnabled(settings, false), Is.False);
		}

		[TestCase("allies", "en", "production-cancel-generated-allies-en")]
		[TestCase("soviets", "zh-CN", "production-cancel-generated-soviets-zh")]
		[TestCase("yuri", "zh-TW", "production-cancel-generated-yuri-zh")]
		public void CancelArtworkUsesFactionAndAppliedLanguage(string faction, string language, string expected)
		{
			Assert.That(ProductionFooterButtonWidget.ArtworkCollection(faction, language), Is.EqualTo(expected));
		}

		[TestCase("amradr", "hd-production-amradr")]
		[TestCase("ORCA", "hd-production-orca")]
		public void ActorImageUsesActorIdentity(string actor, string expected)
		{
			Assert.That(ProductionIconPresentation.ActorImage(actor), Is.EqualTo(expected));
		}

		[Test]
		public void RepublicSpecificCameoCanReuseItsDonorsHighDefinitionProductionArt()
		{
			var expected = "uibits/production-cameos-hd/allies/e1.png";
			var path = RepublicModeProfile.HighDefinitionCameoPath("PLA", "e1", candidate => candidate == expected);
			Assert.That(path, Is.EqualTo(expected));
		}

		[TestCase("hd", "production-cameos-hd")]
		[TestCase("wide", "production-cameos-wide")]
		[TestCase("large", "production-cameos-hd")]
		public void RepublicAliasesUseMatchingCameoAspectAndRetinaVariant(string style, string folder)
		{
			var expected = $"uibits/{folder}/allies/e1.png";
			Assert.That(RepublicModeProfile.ProductionCameoPath("PLA", "e1", style, p => p == expected), Is.EqualTo(expected));
		}

		[TestCase("amradr", "large-production-amradr")]
		[TestCase("ORCA", "large-production-orca")]
		public void LargeActorImageUsesDedicatedRetinaIdentity(string actor, string expected)
		{
			Assert.That(ProductionIconPresentation.LargeActorImage(actor), Is.EqualTo(expected));
		}

		[TestCase("cairf", "Paradrop.Allies", "hd-support-cairf-paradrop-allies")]
		[TestCase("YAPPET", "Psychic Dominator", "hd-support-yappet-psychic-dominator")]
		public void SupportImageUsesOwnerAndTraitIdentity(string owner, string trait, string expected)
		{
			Assert.That(ProductionIconPresentation.SupportImage(owner, trait), Is.EqualTo(expected));
		}

		[Test]
		public void WideCameoFillsTheExistingSingleColumnInteriorWithoutDistortion()
		{
			var source = new Size(432, 256);
			var cell = new Size(172, 102);
			var scale = ProductionIconPresentation.Scale(source, cell, allowUpscaling: true);
			Assert.That(source.Width * scale, Is.EqualTo(cell.Width).Within(.1));
			Assert.That(source.Height * scale, Is.EqualTo(cell.Height).Within(.1));
			var cover = ProductionIconPresentation.MaskCoverScale(source, cell, new Size(60, 48), true);
			Assert.That(60 * cover, Is.GreaterThanOrEqualTo(source.Width * scale));
			Assert.That(48 * cover, Is.GreaterThanOrEqualTo(source.Height * scale));
			Assert.That(ProductionIconPresentation.WideActorImage("YAREFN"), Is.EqualTo("wide-production-yarefn"));
		}

		[TestCase(320, 256, 60, 48, 0.1875f)]
		[TestCase(60, 48, 320, 256, 1f)]
		[TestCase(320, 256, 64, 64, 0.2f)]
		public void ScaleAspectFitsWithoutUpscaling(
			int sourceWidth, int sourceHeight, int destinationWidth, int destinationHeight, float expected)
		{
			Assert.That(ProductionIconPresentation.Scale(
				new Size(sourceWidth, sourceHeight), new Size(destinationWidth, destinationHeight)),
				Is.EqualTo(expected).Within(0.0001f));
		}

		[Test]
		public void ScaleCanUpscaleClassicCameosForLargeTouchCells()
		{
			Assert.That(ProductionIconPresentation.Scale(
				new Size(60, 48), new Size(180, 144), allowUpscaling: true),
				Is.EqualTo(3f).Within(0.0001f));
		}

		[TestCase(80, 64, false, 1.333333f)]
		[TestCase(180, 144, true, 3f)]
		[TestCase(160, 80, true, 1.666667f)]
		[TestCase(320, 256, false, 5.333333f)]
		public void MaskTracksDisplayedOriginalNotLegacyNativeSize(int w, int h, bool upscale, float expected)
		{
			Assert.That(ProductionIconPresentation.MaskCoverScale(new Size(320, 256), new Size(w, h),
				new Size(60, 48), upscale), Is.EqualTo(expected).Within(.0001));
		}
	}
}

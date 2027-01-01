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
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class IosMapChooserLayoutTest
	{
		[TestCase(-60, 2, 1)]
		[TestCase(60, 2, -1)]
		[TestCase(2, -60, 1)]
		[TestCase(2, 60, -1)]
		[TestCase(12, 12, 0)]
		public void PreviewSwipeUsesEitherAxisAndIgnoresSmallMovement(int x, int y, int expected)
		{
			Assert.That(MapPreviewWidget.PreviewSwipeDirection(new int2(x, y), 32), Is.EqualTo(expected));
		}

		[TestCase("2 Players", "Heartland", "2 Players  Heartland")]
		[TestCase("4 名玩家", "冰天雪地", "4 名玩家  冰天雪地")]
		[TestCase("8 Players", "", "8 Players")]
		public void MapCardCaptionPlacesTheMapNameAfterThePlayerCount(
			string playerCount, string mapTitle, string expected)
		{
			var method = typeof(MapChooserLogic).GetMethod("MapCardCaption",
				BindingFlags.Static | BindingFlags.NonPublic);
			Assert.That(method, Is.Not.Null);
			Assert.That(method!.Invoke(null, new object[] { playerCount, mapTitle }), Is.EqualTo(expected));
		}

		[TestCase(1280, 800)]
		[TestCase(1180, 820)]
		public void RoomyMapChooserShowsTwoCompleteCardRows(int width, int height)
		{
			var layout = IosMapChooserLayout.Create(Snapshot(width, height, width, height, 0, 0, 0, 0), true);
			Assert.That(2 * layout.CardHeight + 3 * layout.Gap, Is.LessThanOrEqualTo(layout.MapPane.Height));
			Assert.That(layout.CardPreview.Height, Is.GreaterThanOrEqualTo(48));
		}

		[Test]
		public void MapCategoriesKeepStableToolbarPositions()
		{
			var snapshot = Snapshot(1440, 900, 1440, 900, 0, 0, 0, 0);
			var layout = IosMapChooserLayout.Create(snapshot, true);
			var method = typeof(IosMapChooserLayout).GetMethod("UserTabFor", BindingFlags.Public | BindingFlags.Instance);
			Assert.That(method, Is.Not.Null);
			var alone = (Rectangle)method!.Invoke(layout, new object[] { false })!;
			var withSystem = (Rectangle)method.Invoke(layout, new object[] { true })!;
			Assert.That(alone.Left, Is.EqualTo(layout.SystemTab.Left));
			Assert.That(alone, Is.EqualTo(layout.SystemTab));
			Assert.That(withSystem, Is.EqualTo(layout.UserTab));
		}

		static readonly object[] Devices =
		{
			new object[] { 1558, 720, 844, 390, 47d, 0d, 47d, 21d },
			new object[] { 1560, 720, 932, 430, 59d, 0d, 59d, 21d },
			new object[] { 1180, 820, 1180, 820, 0d, 0d, 0d, 20d },
			new object[] { 1366, 1024, 1366, 1024, 0d, 0d, 0d, 20d }
		};

		[TestCaseSource(nameof(Devices))]
		public void MobileMapChooserUsesTheSafeAreaForListAndPreview(
			int effectiveWidth, int effectiveHeight, int nativeWidth, int nativeHeight,
			double safeLeft, double safeTop, double safeRight, double safeBottom)
		{
			var snapshot = Snapshot(effectiveWidth, effectiveHeight, nativeWidth, nativeHeight,
				safeLeft, safeTop, safeRight, safeBottom);
			var layout = IosMapChooserLayout.Create(snapshot, commandCenter: true, useMobileSurface: true);
			var margin = snapshot.LogicalPoints(snapshot.IsCompactPhone ? 2 : 8);
			Assert.That(layout.Panel.Left, Is.EqualTo(snapshot.SafeBounds.Left + margin));
			Assert.That(layout.Panel.Right, Is.EqualTo(snapshot.SafeBounds.Right - margin));
			Assert.That(layout.Panel.Top, Is.EqualTo(snapshot.SafeBounds.Top + margin));
			Assert.That(layout.Panel.Bottom, Is.EqualTo(snapshot.SafeBounds.Bottom - margin));
			Assert.That(layout.MapPane.Left, Is.EqualTo(0));
			Assert.That(layout.SelectedMap.Right, Is.EqualTo(layout.Panel.Width));
			Assert.That(layout.SelectedMap.Left, Is.EqualTo(layout.MapPane.Right + layout.Gap));
			Assert.That(layout.SelectedPreview.Height, Is.GreaterThanOrEqualTo(layout.MinimumTarget));
		}

		[TestCaseSource(nameof(Devices))]
		public void SequentialMapArrowsStayInFooterOutsidePreview(int w, int h, int nw, int nh,
			double left, double top, double right, double bottom)
		{
			var snapshot = Snapshot(w, h, nw, nh, left, top, right, bottom);
			var layout = IosMapChooserLayout.Create(snapshot, true, true);
			var previousProperty = typeof(IosMapChooserLayout).GetProperty("PreviousMap");
			var nextProperty = typeof(IosMapChooserLayout).GetProperty("NextMap");
			Assert.That(previousProperty, Is.Not.Null);
			Assert.That(nextProperty, Is.Not.Null);
			var previous = (Rectangle)previousProperty.GetValue(layout);
			var next = (Rectangle)nextProperty.GetValue(layout);
			Assert.That(layout.LocalPanel.Contains(previous), Is.True);
			Assert.That(layout.LocalPanel.Contains(next), Is.True);
			Assert.That(previous.Top, Is.EqualTo(layout.Footer.Top));
			Assert.That(next.Top, Is.EqualTo(layout.Footer.Top));
			Assert.That(layout.PageNumber.Right + layout.Gap, Is.EqualTo(next.Left));
			Assert.That(previous.IntersectsWith(layout.SelectedMap), Is.False);
			Assert.That(next.IntersectsWith(layout.SelectedMap), Is.False);
			Assert.That(previous.Width, Is.GreaterThanOrEqualTo(layout.MinimumTarget));
			Assert.That(next.Width, Is.EqualTo(previous.Width));
			Assert.That(next.Right, Is.LessThan(layout.ResultCount.Left));
			Assert.That(layout.SelectedPreview.Width, Is.EqualTo(layout.SelectedMap.Width - 4 * layout.Gap));
			Assert.That(layout.SelectedPreview.X, Is.EqualTo(2 * layout.Gap));
			AssertPhysicalTarget(previous, snapshot.LogicalPerPoint);
			AssertPhysicalTarget(next, snapshot.LogicalPerPoint);
		}

		[TestCase(812, 375, 812, 375, 44, 0, 44, 21)]
		[TestCase(1558, 720, 844, 390, 47, 0, 47, 21)]
		[TestCase(1560, 720, 932, 430, 59, 0, 59, 21)]
		[TestCase(1024, 768, 1024, 768, 0, 0, 0, 20)]
		[TestCase(1280, 720, 1280, 720, 0, 0, 0, 0)]
		[TestCase(1920, 1080, 1920, 1080, 0, 0, 0, 0)]
		public void SovietMapChooserKeepsListPreviewFiltersAndActionsSeparated(
			int effectiveWidth, int effectiveHeight, int nativeWidth, int nativeHeight,
			double safeLeft, double safeTop, double safeRight, double safeBottom)
		{
			var snapshot = Snapshot(effectiveWidth, effectiveHeight, nativeWidth, nativeHeight,
				safeLeft, safeTop, safeRight, safeBottom);
			var layout = IosMapChooserLayout.Create(snapshot, true);
			Assert.That(snapshot.SafeBounds.Contains(layout.Panel), Is.True);
			var regions = new[] { layout.Title, layout.TabBar, layout.MapPane, layout.SelectedMap, layout.Footer };
			for (var i = 0; i < regions.Length; i++)
			{
				Assert.That(layout.LocalPanel.Contains(regions[i]), Is.True);
				Assert.That(regions[i].Height, Is.GreaterThan(0));
				for (var j = 0; j < i; j++)
					Assert.That(regions[i].IntersectsWith(regions[j]), Is.False);
			}

			var previewPanel = new Rectangle(0, 0, layout.SelectedMap.Width, layout.SelectedMap.Height);
			foreach (var bounds in new[] { layout.SelectedPreview, layout.SelectedTitle, layout.SelectedDetails, layout.SelectedAuthor })
				Assert.That(previewPanel.Contains(bounds), Is.True);
			Assert.That(layout.SelectedPreview.Height / snapshot.LogicalPerPoint, Is.GreaterThanOrEqualTo(48));
			Assert.That(layout.SelectedPreview.Left, Is.GreaterThan(0), "Preview needs horizontal breathing room.");
			Assert.That(layout.SelectedPreview.Top, Is.GreaterThan(0), "Preview must not touch the panel top.");
			Assert.That(layout.SelectedPreview.Right, Is.LessThan(previewPanel.Right));
			foreach (var control in new[] { layout.SystemTab, layout.UserTab, layout.FilterInput, layout.GameModeFilter, layout.OrderBy })
				AssertPhysicalTarget(control, snapshot.LogicalPerPoint);
			for (var i = 0; i < 5; i++)
				AssertPhysicalTarget(layout.FooterButtonBounds(i), snapshot.LogicalPerPoint);

			var row = new ContainerWidget();
			foreach (var id in new[] { "PREVIEW", "TITLE", "DETAILS", "AUTHOR", "SIZE" })
				row.AddChild(BareLabel(id));
			#pragma warning disable SYSLIB0050
			var star = (ButtonWidget)FormatterServices.GetUninitializedObject(typeof(ButtonWidget));
#pragma warning restore SYSLIB0050
			typeof(Widget).GetField(nameof(Widget.Children))!.SetValue(star, new List<Widget>());
			star.Id = "CARD_FAVORITE";
			row.AddChild(star);
			var apply = typeof(MapChooserLogic).GetMethod("LayoutMapCard", BindingFlags.Static | BindingFlags.NonPublic);
			Assert.That(apply, Is.Not.Null);
			apply!.Invoke(null, new object[] { row, layout });
			Assert.That(row.Bounds.Height / snapshot.LogicalPerPoint, Is.GreaterThanOrEqualTo(48));
			var rowBounds = new Rectangle(0, 0, row.Bounds.Width, row.Bounds.Height);
			foreach (var id in new[] { "PREVIEW", "DETAILS" })
				Assert.That(rowBounds.Contains(row.Get(id).Bounds.ToRectangle()), Is.True);
			Assert.That(layout.CardPreview.Contains(row.Get("DETAILS").Bounds.ToRectangle()), Is.True);
			Assert.That(row.Get<LabelWidget>("DETAILS").Align, Is.EqualTo(TextAlign.Center));
			var mapTitle = row.Get<LabelWidget>("TITLE");
			Assert.That(mapTitle.Align, Is.EqualTo(TextAlign.Center));
			Assert.That(mapTitle.WordWrap, Is.True);
			Assert.That(mapTitle.Bounds.Width, Is.EqualTo(layout.CardPreview.Width));
			Assert.That(mapTitle.Bounds.Top, Is.GreaterThanOrEqualTo(layout.CardPreview.Bottom));
			var favorite = row.Get("CARD_FAVORITE").Bounds;
			Assert.That(favorite.Right, Is.EqualTo(layout.CardPreview.Right));
			Assert.That(favorite.Top, Is.EqualTo(layout.CardPreview.Top));
		}

		static LabelWidget BareLabel(string id)
		{
#pragma warning disable SYSLIB0050
			var label = (LabelWidget)FormatterServices.GetUninitializedObject(typeof(LabelWidget));
#pragma warning restore SYSLIB0050
			typeof(Widget).GetField(nameof(Widget.Children))!.SetValue(label, new List<Widget>());
			label.Id = id;
			return label;
		}

		[TestCase(1440, 900)]
		[TestCase(1672, 941)]
		[TestCase(1024, 768)]
		[TestCase(1920, 1080)]
		public void RoomyMapChooserFitsTheArtworkInteriorIncludingDiagonalFooterCorners(int width, int height)
		{
			var snapshot = Snapshot(width, height, width, height, 0, 0, 0, 0);
			var layout = IosMapChooserLayout.Create(snapshot, true);
			Assert.That(layout.Panel.Left, Is.GreaterThanOrEqualTo(width * .02));
			Assert.That(layout.Panel.Top, Is.GreaterThanOrEqualTo(height * .015));
			Assert.That(layout.Panel.Right, Is.LessThanOrEqualTo(width * .98));
			Assert.That(layout.Panel.Bottom, Is.LessThanOrEqualTo(height * .96));
			for (var i = 0; i < 5; i++)
			{
				var local = layout.FooterButtonBounds(i);
				var onArtwork = new Rectangle(local.X + layout.Panel.X, local.Y + layout.Panel.Y, local.Width, local.Height);
				Assert.That(layout.Panel.Contains(onArtwork), Is.True);
				Assert.That(onArtwork.Bottom, Is.LessThanOrEqualTo(height * .96));
				AssertPhysicalTarget(local, snapshot.LogicalPerPoint);
			}

			if (width == 1672 && height == 941)
				Assert.That(Rectangle.FromLTRB(33, 14, 1639, 904).Contains(layout.Panel), Is.True,
					"The generated bitmap's measured quiet rectangle must contain the complete UI.");
		}

		[Test]
		public void PhoneMapChooserKeepsItsCompactHeaderSpace()
		{
			var snapshot = Snapshot(812, 375, 812, 375, 44, 0, 44, 21);
			var shared = MultiplayerScreenLayout.ContentBounds(snapshot);
			var layout = IosMapChooserLayout.Create(snapshot, true);
			Assert.That(layout.Panel.Top, Is.EqualTo(snapshot.SafeBounds.Top + 2));
			Assert.That(layout.Panel.Bottom, Is.EqualTo(snapshot.SafeBounds.Bottom - 2));
		}

		[TestCase(1440, 900, 1440, 900, 3)]
		[TestCase(1672, 941, 1672, 941, 3)]
		[TestCase(1180, 820, 1180, 820, 3)]
		[TestCase(812, 375, 812, 375, 3)]
		public void CommandCenterMapCardsFormScrollableThumbnailGrid(
			int width, int height, int nativeWidth, int nativeHeight, int columns)
		{
			var snapshot = Snapshot(width, height, nativeWidth, nativeHeight, 0, 0, 0, 0);
			var layout = IosMapChooserLayout.Create(snapshot, true);
			Assert.That(layout.GridColumns, Is.EqualTo(columns));
			Assert.That(columns * layout.CardWidth + (columns + 1) * layout.Gap,
				Is.LessThanOrEqualTo(layout.MapPane.Width));
			Assert.That(layout.CardHeight / snapshot.LogicalPerPoint, Is.GreaterThanOrEqualTo(48));
			var card = new Rectangle(0, 0, layout.CardWidth, layout.CardHeight);
			Assert.That(card.Contains(layout.CardPreview), Is.True);
			Assert.That(card.Contains(layout.CardPlayerCount), Is.True);
			Assert.That(card.Contains(layout.CardTitle), Is.True);
			Assert.That(layout.CardPreview.Bottom, Is.LessThanOrEqualTo(layout.CardTitle.Top));
			Assert.That(layout.CardTitle.Width, Is.EqualTo(layout.CardPreview.Width));
			Assert.That(layout.CardPreview.Contains(layout.CardPlayerCount), Is.True);
			Assert.That(layout.CardPreview.Width, Is.GreaterThanOrEqualTo(layout.CardWidth - 2 * System.Math.Max(8, layout.Gap)));
		}

		[TestCaseSource(nameof(Devices))]
		public void MapChooserUsesMostOfTheSafeAreaWithoutOverlappingRows(
			int effectiveWidth, int effectiveHeight, int nativeWidth, int nativeHeight,
			double safeLeft, double safeTop, double safeRight, double safeBottom)
		{
			var snapshot = Snapshot(effectiveWidth, effectiveHeight, nativeWidth, nativeHeight,
				safeLeft, safeTop, safeRight, safeBottom);
			var layout = IosMapChooserLayout.Create(snapshot);

			Assert.That(snapshot.SafeBounds.Contains(layout.Panel), Is.True);
			Assert.That(layout.Panel.Width / (double)snapshot.SafeBounds.Width, Is.GreaterThanOrEqualTo(0.94));
			Assert.That(layout.Panel.Height / (double)snapshot.SafeBounds.Height, Is.GreaterThanOrEqualTo(0.90));
			Assert.That(layout.LocalPanel.Contains(layout.Title), Is.True);
			Assert.That(layout.LocalPanel.Contains(layout.MapPane), Is.True);
			Assert.That(layout.Title.Bottom, Is.LessThanOrEqualTo(layout.TabBar.Top));
			Assert.That(layout.TabBar.Bottom, Is.LessThanOrEqualTo(layout.MapPane.Top));
			Assert.That(layout.MapPane.Bottom, Is.LessThanOrEqualTo(layout.FilterRow.Top));
			Assert.That(layout.FilterRow.Bottom, Is.LessThanOrEqualTo(layout.Footer.Top));
			Assert.That(layout.MapPane.Height / snapshot.LogicalPerPoint, Is.GreaterThanOrEqualTo(132));
		}

		[TestCaseSource(nameof(Devices))]
		public void MapChooserInteractiveControlsMeetFortyEightPointTouchMinimum(
			int effectiveWidth, int effectiveHeight, int nativeWidth, int nativeHeight,
			double safeLeft, double safeTop, double safeRight, double safeBottom)
		{
			var snapshot = Snapshot(effectiveWidth, effectiveHeight, nativeWidth, nativeHeight,
				safeLeft, safeTop, safeRight, safeBottom);
			var layout = IosMapChooserLayout.Create(snapshot);

			AssertPhysicalTarget(layout.SystemTab, snapshot.LogicalPerPoint);
			AssertPhysicalTarget(layout.UserTab, snapshot.LogicalPerPoint);
			AssertPhysicalTarget(layout.FilterInput, snapshot.LogicalPerPoint);
			AssertPhysicalTarget(layout.GameModeFilter, snapshot.LogicalPerPoint);
			AssertPhysicalTarget(layout.OrderBy, snapshot.LogicalPerPoint);
			for (var i = 0; i < 5; i++)
				AssertPhysicalTarget(layout.FooterButtonBounds(i), snapshot.LogicalPerPoint);

			Assert.That(layout.ScrollbarWidth / snapshot.LogicalPerPoint, Is.GreaterThanOrEqualTo(48));
		}

		[Test]
		public void MapChooserEnablesTouchDraggingWhileRetainingDesktopYamlGeometry()
		{
			var root = RepositoryRoot();
			var source = File.ReadAllText(Path.Combine(root, "engine", "OpenRA.Mods.Common", "Widgets", "Logic", "MapChooserLogic.cs"));
			var yaml = File.ReadAllText(Path.Combine(root, "engine", "mods", "common", "chrome", "map-chooser.yaml"));

			Assert.That(source, Does.Contain("tabScrollpanel.EnableContentDragging = true"));
			Assert.That(source, Does.Contain("tabScrollpanel.ScrollbarWidth = Math.Max"));
			Assert.That(source, Does.Contain("IosMapChooserLayout.Create"));
			Assert.That(yaml, Does.Contain("Width: 900"));
			Assert.That(yaml, Does.Contain("Height: 600"));
		}

		[Test]
		public void SelectedMapNameIsCenteredAboveThePreview()
		{
			var yaml = File.ReadAllText(Path.Combine(RepositoryRoot(), "mods", "ra2", "chrome", "map-chooser.yaml"));
			var title = yaml.Substring(yaml.IndexOf("LabelWithTooltip@SELECTED_MAP_TITLE:"));
			title = title.Substring(0, title.IndexOf("ColorBlock@MAP_DETAILS_DIVIDER:"));
			Assert.That(title, Does.Contain("Align: Center"));
			Assert.That(title, Does.Not.Contain("Align: Left"));
		}

		[TestCase(932, 430)]
		[TestCase(812, 375)]
		[TestCase(1180, 820)]
		[TestCase(1920, 1080)]
		public void PreviewArrowsAreSymmetricInsetAndVerticallyCentered(int width, int height)
		{
			var snapshot = Snapshot(width, height, width, height, 0, 0, 0, 0);
			var layout = IosMapChooserLayout.Create(snapshot, true);
			var previous = layout.PreviewPreviousMap;
			var next = layout.PreviewNextMap;
			Assert.That(previous.X, Is.EqualTo(layout.SelectedMap.Width - next.Right));
			Assert.That(previous.X, Is.EqualTo(snapshot.LogicalPoints(28)));
			Assert.That(previous.Y, Is.EqualTo(next.Y));
			Assert.That(System.Math.Abs(previous.Y * 2 + previous.Height - layout.SelectedMap.Height), Is.LessThanOrEqualTo(1));
			var panel = new Rectangle(0, 0, layout.SelectedMap.Width, layout.SelectedMap.Height);
			Assert.That(panel.Contains(previous), Is.True);
			Assert.That(panel.Contains(next), Is.True);
		}

		[TestCase(956, 440, 62, 21, 1, 5)]
		[TestCase(956, 440, 62, 21, 2, 5)]
		[TestCase(951, 669, 0, 34, 1, 6)]
		[TestCase(951, 669, 0, 34, 2, 6)]
		[TestCase(740, 360, 44, 21, 1, 3)]
		[TestCase(1180, 820, 0, 20, 1, 6)]
		[TestCase(1440, 900, 0, 0, 1, 6)]
		public void SovietBrowserKeepsWholeRowsInsideSafeBounds(
			int width, int height, int side, int bottom, int scale, int rows)
		{
			var screen = Snapshot(width * scale, height * scale, width, height, side, 0, side, bottom);
			var layout = IosMapChooserLayout.SovietList(screen);
			Assert.That(layout.UsesList, Is.True);
			Assert.That(layout.GridColumns, Is.EqualTo(1));
			Assert.That(layout.MapsPerPage, Is.EqualTo(rows));
			Assert.That(screen.SafeBounds.Contains(layout.Panel), Is.True);
			Assert.That(layout.LocalPanel.Contains(layout.SelectedMap), Is.True);
			Assert.That(layout.LocalPanel.Contains(layout.MapPane), Is.True);
			Assert.That(layout.MapPane.Height, Is.EqualTo(rows * (layout.CardHeight + layout.Gap)));
			Assert.That(layout.CardHeight, Is.GreaterThanOrEqualTo(layout.MinimumTarget));
			Assert.That(layout.Title.Bottom, Is.LessThanOrEqualTo(layout.TabBar.Top));
			Assert.That(layout.TabBar.Bottom, Is.LessThan(layout.MapPane.Top));
			Assert.That(layout.MapPane.Right, Is.LessThan(layout.SelectedMap.Left));
			Assert.That(layout.SelectedMap.Bottom, Is.LessThan(layout.Footer.Top));
			Assert.That(layout.SelectedMap.Contains(layout.FavoriteAction), Is.True);
			Assert.That(layout.SelectedTitle.Right + layout.SelectedMap.X, Is.LessThanOrEqualTo(layout.FavoriteAction.Left));
			Assert.That(layout.SelectedTitle.Bottom, Is.LessThanOrEqualTo(layout.SelectedPreview.Top));
			Assert.That(layout.SelectedPreview.Bottom, Is.LessThanOrEqualTo(layout.SelectedDetails.Top));
			Assert.That(layout.PreviewZoom.Bottom, Is.LessThan(layout.PreviewNextMap.Top));
			Assert.That(layout.PreviewZoom.Bottom, Is.LessThanOrEqualTo(layout.SelectedPreview.Top));
			Assert.That(layout.PreviewZoom.Right + layout.Gap, Is.LessThanOrEqualTo(layout.SelectedTitle.Left));
			Assert.That(layout.SelectedTitle.Left, Is.EqualTo(layout.SelectedMap.Width - layout.SelectedTitle.Right));
			Assert.That(layout.CardPreview.Right, Is.LessThan(layout.CardTitle.Left));
			Assert.That(layout.CardTitle.Width, Is.GreaterThan(0));
			Assert.That(layout.CardTitle.Right, Is.LessThan(layout.CardPlayerCount.Left));
			Assert.That(layout.CardPlayerCount.Right, Is.LessThanOrEqualTo(layout.CardFavorite.Left));
			Assert.That(layout.CardFavorite.Right, Is.LessThanOrEqualTo(layout.CardWidth));
			Assert.That(layout.NextMap.Right, Is.LessThan(layout.ResultCount.Left));
			Assert.That(layout.ResultCount.Right, Is.LessThan(layout.FooterButtonBounds(4).Left));
			Assert.That(layout.FooterButtonBounds(4).Right, Is.LessThan(layout.FooterButtonBounds(3).Left));
			foreach (var bounds in new[] { layout.Search, layout.AllTab, layout.FavoritesTab, layout.CardFavorite,
				layout.PreviewZoom, layout.PreviousMap, layout.NextMap, layout.FooterButtonBounds(3), layout.FooterButtonBounds(4) })
				AssertPhysicalTarget(bounds, screen.LogicalPerPoint);

			Assert.That(IosMapChooserLayout.Create(screen, true, true).UsesList, Is.False);
		}


		static IosScreenSnapshot Snapshot(
			int effectiveWidth, int effectiveHeight, int nativeWidth, int nativeHeight,
			double safeLeft, double safeTop, double safeRight, double safeBottom)
		{
			return new IosScreenSnapshot(
				new Size(effectiveWidth, effectiveHeight),
				new Size(nativeWidth, nativeHeight),
				new IosSafeAreaInsets(safeLeft, safeTop, safeRight, safeBottom));
		}

		static void AssertPhysicalTarget(Rectangle bounds, double logicalPerPoint)
		{
			Assert.That(bounds.Width / logicalPerPoint, Is.GreaterThanOrEqualTo(48));
			Assert.That(bounds.Height / logicalPerPoint, Is.GreaterThanOrEqualTo(48));
		}

		static string RepositoryRoot([System.Runtime.CompilerServices.CallerFilePath] string sourceFile = "")
		{
			var root = TestContext.CurrentContext.TestDirectory;
			while (root != null && !Directory.Exists(Path.Combine(root, "engine", "OpenRA.Mods.Common", "Widgets")))
				root = Directory.GetParent(root)?.FullName;

			// External-volume test outputs need not be descendants of the source tree.
			if (root == null)
			{
				root = Path.GetDirectoryName(sourceFile);
				while (root != null && !Directory.Exists(Path.Combine(root, "engine", "OpenRA.Mods.Common", "Widgets")))
					root = Directory.GetParent(root)?.FullName;
			}

			Assert.That(root, Is.Not.Null, "Could not locate repository root.");
			return root!;
		}
	}
}

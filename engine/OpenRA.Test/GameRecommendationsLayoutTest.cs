using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture]
	public class GameRecommendationsLayoutTest
	{
		[TestCase(667, 320)]
		[TestCase(812, 375)]
		[TestCase(1180, 820)]
		[TestCase(1440, 900)]
		public void CoversUseOneTallUniformHorizontalRow(int width, int height)
		{
			var size = new Size(width, height);
			var layout = new GameRecommendationsLayout(new IosScreenSnapshot(size, size, default), 20);
			Assert.That(layout.Cards.Length, Is.EqualTo(20));
			Assert.That(layout.Scroll.Y, Is.GreaterThan(layout.Title.Bottom));
			Assert.That(layout.Back.Top, Is.GreaterThan(layout.Scroll.Bottom));
			Assert.That(layout.Back.Right, Is.LessThanOrEqualTo(width - 24));
			Assert.That(layout.Back.Bottom, Is.LessThanOrEqualTo(height - 34));
			Assert.That(layout.Cards.Select(c => c.ToRectangle().Size).Distinct().Count(), Is.EqualTo(1));
			Assert.That(layout.Cards.Select(c => c.Y).Distinct().Count(), Is.EqualTo(1));
			Assert.That(layout.GridWidth, Is.GreaterThan(layout.Scroll.Width));
			Assert.That(layout.Cards[0].Height, Is.LessThanOrEqualTo(layout.Scroll.Height * .94));
			foreach (var card in layout.Cards)
			{
				Assert.That(card.Width * 3, Is.EqualTo(card.Height * 2));
				Assert.That(card.Bottom, Is.LessThanOrEqualTo(layout.Scroll.Height));
			}
			Assert.That(layout.Cards[19].X, Is.GreaterThan(layout.Cards[18].Right));
		}

		[Test]
		public void CarouselEasesWithoutOvershootAndClampsAtBothEdges()
		{
			var next = CoverCarouselWidget.EaseOffset(0, -400, 1d / 60);
			Assert.That(next, Is.InRange(-399d, -1d));
			Assert.That(CoverCarouselWidget.EaseOffset(next, -400, .1), Is.LessThan(next));
			Assert.That(CoverCarouselWidget.ClampOffset(-1000, 600, 900), Is.EqualTo(-300));
			Assert.That(CoverCarouselWidget.ClampOffset(100, 600, 900), Is.Zero);
		}

		[Test]
		public void CameraInsetsConstrainPhoneCatalogAndBackButton()
		{
			var size = new Size(956, 440);
			var screen = new IosScreenSnapshot(size, size, new IosSafeAreaInsets(62, 0, 62, 20));
			var layout = new GameRecommendationsLayout(screen);
			Assert.That(layout.Scroll.Left, Is.EqualTo(screen.SafeBounds.Left));
			Assert.That(layout.Scroll.Right, Is.EqualTo(screen.SafeBounds.Right));
			Assert.That(layout.Back.Left, Is.GreaterThanOrEqualTo(screen.SafeBounds.Left));
			Assert.That(layout.Back.Right, Is.LessThanOrEqualTo(screen.SafeBounds.Right - screen.LogicalPoints(24)));
			Assert.That(layout.Back.Bottom, Is.LessThanOrEqualTo(screen.SafeBounds.Bottom - screen.LogicalPoints(34)));
			Assert.That(layout.GridHeight, Is.EqualTo(layout.Scroll.Height));
		}

		[Test]
		public void CoversFitInsideEqualTilesWithoutStretchingOrCropping()
		{
			var size = new Size(1180, 820);
			var layout = new GameRecommendationsLayout(new IosScreenSnapshot(size, size, default));
			foreach (var source in new[] { new Size(412, 472), new Size(704, 430) })
			{
				var tile = layout.Cards[0].ToRectangle().Size;
				var fitted = GameRecommendationsLayout.FitPoster(tile, source);
				Assert.That(fitted.Width / (double)fitted.Height, Is.EqualTo(source.Width / (double)source.Height).Within(.015));
				Assert.That(fitted.Right, Is.LessThanOrEqualTo(tile.Width));
				Assert.That(fitted.Bottom, Is.LessThanOrEqualTo(tile.Height));
				Assert.That(Math.Abs(fitted.X - (tile.Width - fitted.Right)), Is.LessThanOrEqualTo(1));
				Assert.That(Math.Abs(fitted.Y - (tile.Height - fitted.Bottom)), Is.LessThanOrEqualTo(1));
			}
		}

		[Test]
		public void BundledPageHasOneScrollingGridAndNoExplanatorySubtitle()
		{
			var root = new DirectoryInfo(Environment.GetEnvironmentVariable("NUKEHOUR_SOURCE_ROOT") ?? TestContext.CurrentContext.TestDirectory);
			while (root != null && !File.Exists(Path.Combine(root.FullName, "packaging/ios-version.props"))) root = root.Parent;
			Assert.That(root, Is.Not.Null);
			var nodes = MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/chrome/mainmenu.yaml"));
			var panel = nodes.Single(n => n.Key == "StretchBackground@GAME_RECOMMENDATIONS_PANEL");
			var children = panel.Value.Nodes.Single(n => n.Key == "Children").Value.Nodes;
			Assert.That(children.Any(n => n.Key == "Label@SUBTITLE"), Is.False);
			var scroll = children.Single(n => n.Key == "CoverCarousel@CATALOG_SCROLL");
			Assert.That(scroll.Value.Nodes.Single(n => n.Key == "DragThreshold").Value.Value, Is.EqualTo("8"));
			var grid = scroll.Value.Nodes.Single(n => n.Key == "Children").Value.Nodes.Single();
			var cards = grid.Value.Nodes.Single(n => n.Key == "Children").Value.Nodes;
			Assert.That(cards.Count, Is.EqualTo(GameRecommendationsCatalog.ProjectIds.Length));
			foreach (var card in cards)
			{
				var fields = card.Value.Nodes.Single(n => n.Key == "Children").Value.Nodes;
				Assert.That(fields.Select(n => n.Key), Is.EquivalentTo(new[] { "Image@POSTER" }));
				var poster = fields.Single().Value.Nodes;
				Assert.That(poster.Single(n => n.Key == "ImageCollection").Value.Value, Is.EqualTo("recommendation-cover-" + card.Key.Split('_').Last()));
				Assert.That(poster.Any(n => n.Key == "CoverToFit"), Is.False, "Complete frames and nameplates must not be cropped.");
			}
		}

		[Test]
		public void CatalogLinksAreDistinctOfficialProjectPages()
		{
			Assert.That(GameRecommendationsCatalog.ProjectIds, Is.Unique);
			Assert.That(GameRecommendationsCatalog.ProjectIds, Does.Contain("meteor"));
			Assert.That(GameRecommendationsCatalog.ProjectIds, Does.Not.Contain("hoi4"));
			foreach (var id in GameRecommendationsCatalog.ProjectIds)
			{
				var uri = new Uri(GameRecommendationsCatalog.ProjectUrl(id));
				Assert.That(uri.Host, Is.EqualTo("nukehour.com"));
				Assert.That(uri.Scheme, Is.EqualTo("https"));
				Assert.That(uri.AbsolutePath, Is.EqualTo("/project.html"));
			}
			Assert.Throws<ArgumentException>(() => GameRecommendationsCatalog.ProjectUrl("https://evil.invalid"));
		}
	}
}

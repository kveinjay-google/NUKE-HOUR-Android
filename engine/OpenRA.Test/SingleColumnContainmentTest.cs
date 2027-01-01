using System.Linq;
using NUnit.Framework;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture]
	public class SingleColumnContainmentTest
	{
		[TestCase(IosProductionPaletteMode.DoubleColumn)]
		[TestCase(IosProductionPaletteMode.CompactThreeColumns)]
		public void MultipleColumnsMatchApprovedCardAspect(IosProductionPaletteMode mode)
		{
			var snapshot = new IosScreenSnapshot(new Size(1564, 720), new Size(956, 440), new IosSafeAreaInsets(0, 0, 0, 0));
			var layout = IosProductionPaletteLayoutPolicy.Create(snapshot, IosIngameSidebarLayoutPolicy.Create(snapshot), mode);
			Assert.That(layout.IconSize.Y, Is.EqualTo(layout.IconSize.X * 256 / 432));
		}

		[TestCase(1558, 720, 844, 390)]
		[TestCase(1564, 720, 956, 440)]
		[TestCase(1047, 720, 523, 360)]
		[TestCase(951, 669, 951, 669)]
		[TestCase(1133, 744, 1133, 744)]
		[TestCase(1180, 820, 1180, 820)]
		[TestCase(2360, 1640, 1180, 820)]
		[TestCase(1366, 1024, 1366, 1024)]
		[TestCase(844, 390, 844, 390)]
		public void SingleColumnFitsAtLeastFourCompleteCellsAboveEitherFooter(
			int width, int height, int nativeWidth, int nativeHeight)
		{
			var snapshot = new IosScreenSnapshot(new Size(width, height), new Size(nativeWidth, nativeHeight), new IosSafeAreaInsets(47, 0, 47, 21));
			foreach (var compactFooter in new[] { false, true })
			{
				var shell = IosIngameSidebarLayoutPolicy.Create(snapshot, compactFooter);
				var layout = IosProductionPaletteLayoutPolicy.Create(snapshot, shell, IosProductionPaletteMode.LargeSingleColumn);
				var heights = IosProductionPaletteLayoutPolicy.BackgroundRowHeights(layout, shell.BottomCapY);
				var pitch = layout.IconSize.Y + layout.IconMargin.Y;
				Assert.That(layout.MaximumRows, Is.GreaterThanOrEqualTo(System.Math.Max(4, shell.BottomCapY / 116)));
				Assert.That(heights.Length, Is.EqualTo(layout.MaximumRows));
				Assert.That(heights.Sum(), Is.EqualTo(shell.BottomCapY));
				Assert.That(pitch, Is.EqualTo(shell.BottomCapY / layout.MaximumRows));

				// Actual inner raster edges: x=31..203 of 234, y=7..109 of 116.
				Assert.That(layout.PaletteX, Is.EqualTo((shell.ProductionBounds.Width * 31 + 233) / 234));
				Assert.That(layout.PaletteX + layout.IconSize.X, Is.EqualTo(shell.ProductionBounds.Width * 203 / 234));
				var y = 0;
				for (var i = 0; i < heights.Length; i++)
				{
					var top = layout.PaletteY + i * pitch;
					Assert.That(top, Is.GreaterThanOrEqualTo(y + (heights[i] * 7 + 115) / 116));
					Assert.That(top + layout.IconSize.Y, Is.LessThanOrEqualTo(y + heights[i] * 109 / 116));
					y += heights[i];
				}

				Assert.That(layout.IconSize.Y, Is.EqualTo(pitch * 109 / 116 - (heights[^1] * 7 + 115) / 116));
			}
		}

		[TestCase(1558, 720, 844, 390)]
		[TestCase(1564, 720, 956, 440)]
		[TestCase(1133, 744, 1133, 744)]
		[TestCase(1180, 820, 1180, 820)]
		[TestCase(2360, 1640, 1180, 820)]
		[TestCase(1366, 1024, 1366, 1024)]
		[TestCase(844, 390, 844, 390)]
		public void EveryDensityKeepsCameosInsideItsMatchingRasterRows(int width, int height, int nativeWidth, int nativeHeight)
		{
			var snapshot = new IosScreenSnapshot(new Size(width, height), new Size(nativeWidth, nativeHeight), new IosSafeAreaInsets(47, 0, 47, 21));
			var shell = IosIngameSidebarLayoutPolicy.Create(snapshot);
			foreach (var mode in new[]
			{
				IosProductionPaletteMode.LargeSingleColumn,
				IosProductionPaletteMode.DoubleColumn,
				IosProductionPaletteMode.CompactThreeColumns
			})
			{
				var layout = IosProductionPaletteLayoutPolicy.Create(snapshot, shell, mode);
				var backgrounds = IosProductionPaletteLayoutPolicy.BackgroundRowHeights(layout, shell.BottomCapY);
				var rowHeight = layout.IconSize.Y + layout.IconMargin.Y;
				if (layout.Columns == 1)
				{
					foreach (var background in backgrounds)
						Assert.That(background, Is.InRange(rowHeight, rowHeight + layout.MaximumRows - 1));
				}
				else
					Assert.That(backgrounds, Has.All.LessThanOrEqualTo(rowHeight));
				Assert.That(backgrounds.Sum(), Is.EqualTo(shell.BottomCapY));
				Assert.That(layout.PaletteY + layout.IconSize.Y, Is.LessThanOrEqualTo(rowHeight));
				Assert.That(layout.PaletteX, Is.GreaterThanOrEqualTo(24));
				Assert.That(layout.PaletteX + layout.GridWidth, Is.LessThanOrEqualTo(210));
			}
		}
	}
}

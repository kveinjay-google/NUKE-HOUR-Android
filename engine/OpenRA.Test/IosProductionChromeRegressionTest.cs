using System.Linq;
using NUnit.Framework;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Test
{
	[TestFixture]
	public class IosProductionChromeRegressionTest
	{
		[TestCase("mongolia", "soviets")]
		[TestCase("vietnam", "soviets")]
		[TestCase("india", "allies")]
		[TestCase("turkey", "allies")]
		public void FrontierTexturesStayInsideTheParentProductionFrame(string faction, string skin)
		{
			var frame = "classic-production-grid-" + skin;
			var texture = "classic-production-grid-" + faction;
			foreach (var (name, height, edges) in new[]
			{
				("one-column", 94, new[] { 26, 206 }),
				("two-column", 60, new[] { 26, 112, 120, 206 }),
				("three-column", 42, new[] { 26, 81, 88, 144, 151, 206 }),
				("three-column", 5, new[] { 26, 81, 88, 144, 151, 206 })
			})
			{
				var template = new ImageWidget { ImageName = name, ClickThrough = false };
				var row = (ImageWidget)ClassicProductionLogic.CloneProductionRow(template, 85, height, 234);
				ClassicProductionLogic.ConfigureProductionRow(row, faction, frame, texture);
				Assert.That(row.GetImageCollection(), Is.EqualTo(frame));
				Assert.That(row.ClickThrough, Is.False);
				Assert.That(row.Bounds, Is.EqualTo(new WidgetBounds(0, 85, 234, height)));
				Assert.That(template.Children, Is.Empty);
				Assert.That(row.Children.Count, Is.EqualTo(edges.Length / 2));
				var inset = height == 5 ? 1 : 3;
				for (var i = 0; i < row.Children.Count; i++)
				{
					var slot = (ImageWidget)row.Children[i];
					Assert.That(slot.GetImageCollection(), Is.EqualTo(texture));
					Assert.That(slot.GetImageName(), Is.EqualTo(name));
					Assert.That(slot.ClickThrough && slot.IgnoreMouseOver && slot.StretchToFit, Is.True);
					Assert.That(slot.Bounds, Is.EqualTo(new WidgetBounds(edges[2 * i], inset,
						edges[2 * i + 1] - edges[2 * i], height - 2 * inset)));
				}
			}
		}

		[TestCase("china", "classic-production-grid-china")]
		[TestCase("japan", "classic-production-grid-japan")]
		[TestCase("mongolia", null)]
		public void FullOrMissingProductionSheetsNeedNoInlay(string faction, string texture)
		{
			const string Frame = "classic-production-grid-soviets";
			var row = new ImageWidget { ImageName = "one-column", Bounds = new WidgetBounds(0, 0, 234, 94) };
			ClassicProductionLogic.ConfigureProductionRow(row, faction, Frame, texture);
			Assert.That(row.GetImageCollection(), Is.EqualTo(texture ?? Frame));
			Assert.That(row.Children, Is.Empty);
		}

		[TestCase(1564, 720, 0, -58)]
		[TestCase(1194, 834, 27, -30)]
		[TestCase(1024, 720, 10, -40)]
		public void ThemedFooterFillsOnlyOneFrameAndLeavesCompletePaletteRows(int width, int height, int parentX, int parentY)
		{
			var snapshot = new IosScreenSnapshot(new Size(width, height), new Size(width, height), default);
			var classic = IosIngameSidebarLayoutPolicy.Create(snapshot);
			var themed = IosIngameSidebarLayoutPolicy.Create(snapshot, true);
			Assert.That(classic.BottomCapHeight, Is.EqualTo(66));
			Assert.That(themed.BottomCapHeight, Is.EqualTo(42));
			Assert.That(themed.BottomCapY, Is.EqualTo(classic.BottomCapY + 24));
			var cancel = themed.CancelButtonLocalBounds(parentX, parentY);
			Assert.That(cancel.X + parentX, Is.Zero);
			Assert.That(cancel.Width, Is.EqualTo(themed.ProductionBounds.Width));
			Assert.That(cancel.Y + parentY, Is.EqualTo(themed.BottomCapY));
			Assert.That(cancel.Bottom + parentY + themed.ProductionBounds.Y, Is.EqualTo(height));
			foreach (var up in new[] { false, true })
			{
				var arrow = themed.ScrollButtonLocalBounds(parentY, up, parentX);
				Assert.That(cancel.ToRectangle().Contains(arrow.ToRectangle()), Is.True);
			}

			foreach (var mode in new[] { IosProductionPaletteMode.LargeSingleColumn,
				IosProductionPaletteMode.DoubleColumn, IosProductionPaletteMode.CompactThreeColumns })
			{
				var grid = IosProductionPaletteLayoutPolicy.Create(snapshot, themed, mode);
				var rows = IosProductionPaletteLayoutPolicy.BackgroundRowHeights(grid, themed.BottomCapY);
				Assert.That(rows.Sum(), Is.EqualTo(themed.BottomCapY));
				Assert.That(grid.PaletteY + grid.MaximumRows * grid.IconSize.Y +
					(grid.MaximumRows - 1) * grid.IconMargin.Y, Is.LessThanOrEqualTo(themed.BottomCapY));
			}
		}

		[TestCase(0, -58)]
		[TestCase(27, -30)]
		public void FooterMatchesAuthoredSlotRegardlessOfCategoryOrigin(int parentX, int parentY)
		{
			var snapshot = new IosScreenSnapshot(new Size(1564, 720), new Size(956, 440), default);
			var layout = IosIngameSidebarLayoutPolicy.Create(snapshot);
			foreach (var up in new[] { false, true })
			{
				var method = typeof(IosIngameSidebarLayout).GetMethod("ScrollButtonLocalBounds",
					new[] { typeof(int), typeof(bool), typeof(int) });
				Assert.That(method, Is.Not.Null, "Footer conversion must include the category container X offset.");
				var bounds = (WidgetBounds)method.Invoke(layout, new object[] { parentY, up, parentX });
				Assert.That(bounds.X + parentX, Is.EqualTo(up ? 116 : 39));
				Assert.That(bounds.Y + parentY, Is.EqualTo(layout.BottomCapY + 7));
				Assert.That(bounds.Width, Is.EqualTo(77));
				Assert.That(bounds.Height, Is.EqualTo(27));
			}
		}

		[Test]
		public void EnlargedCategoryDrawsOneBakedIconWithoutTilingOrOverlay()
		{
			var button = (ButtonWidget)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(ButtonWidget));
			typeof(Widget).GetField(nameof(Widget.Children)).SetValue(button, new System.Collections.Generic.List<Widget>());
			var icon = new ImageWidget { Id = "ICON" };
			button.AddChild(icon);
			var method = typeof(IosProductionCategoryPolicy).GetMethod("ApplySingleImageChrome");
			Assert.That(method, Is.Not.Null);
			method.Invoke(null, new object[] { button });
			Assert.That(button.StretchBackground, Is.True);
			Assert.That(icon.IsVisible(), Is.False);
		}

		[TestCase(234)]
		[TestCase(233)]
		public void FourCategoriesDivideWidthWithoutGapsOrOverlap(int width)
		{
			var bounds = IosProductionCategoryPolicy.ButtonBounds(width, true);
			Assert.That(bounds.Length, Is.EqualTo(4));
			Assert.That(bounds[0].X, Is.Zero);
			for (var i = 1; i < bounds.Length; i++)
				Assert.That(bounds[i].X, Is.EqualTo(bounds[i - 1].Right));
			Assert.That(bounds[3].Right, Is.EqualTo(width));
		}

		[Test]
		public void ClassicAndClassicHdUseFourWideCategoriesAndMergeVehicleQueues()
		{
			Assert.That(IosProductionCategoryPolicy.UsesConsolidatedCategories(InterfaceStyleMode.Classic), Is.True);
			Assert.That(IosProductionCategoryPolicy.UsesConsolidatedCategories(InterfaceStyleMode.ClassicHD), Is.True);
			Assert.That(IosProductionCategoryPolicy.VisibleGroups(false, true),
				Is.EqualTo(new[] { "Building", "Support", "Infantry", "Vehicle" }));
			Assert.That(IosProductionCategoryPolicy.SourceGroups("Vehicle", false, true),
				Is.EqualTo(new[] { "Vehicle", "Aircraft", "Ship" }));
			Assert.That(IosProductionCategoryPolicy.SourceGroups("Aircraft", false, true), Is.Empty);
			Assert.That(IosProductionCategoryPolicy.SourceGroups("Ship", false, true), Is.Empty);
			var bounds = IosProductionCategoryPolicy.ButtonBounds(180, false, true);
			Assert.That(bounds.Select(b => b.Width), Is.EqualTo(new[] { 45, 45, 45, 45 }));
		}

		[Test]
		public void TouchCategoriesUseAtLeastFortyFourPointTargets()
		{
			var bounds = IosProductionCategoryPolicy.TouchButtonBounds(234, false, true);
			Assert.That(bounds, Has.Length.EqualTo(4));
			Assert.That(bounds.All(b => b.Width >= 44 && b.Height >= 44), Is.True);
		}

		[Test]
		public void TabletCategoryVisualsFillIntegratedSlotsWhileTouchTargetsGrow()
		{
			var visuals = IosProductionCategoryPolicy.ButtonBounds(180, false, true);
			var targets = IosProductionCategoryPolicy.TouchButtonBounds(180, false, true);
			Assert.That(visuals.All(b => b.Height == 38), Is.True);
			Assert.That(targets.All(b => b.Height == 44), Is.True);
			Assert.That(targets.Select(b => b.Width), Is.EqualTo(visuals.Select(b => b.Width)));
		}

		[Test]
		public void TallerPhoneCategoriesDoNotCoverTheRepairAndSellRow()
		{
			var snapshot = new IosScreenSnapshot(new Size(1564, 720), new Size(956, 440), default);
			var layout = IosIngameSidebarLayoutPolicy.Create(snapshot);
			var tabs = IosProductionCategoryPolicy.ButtonBounds(layout.ProductionBounds.Width, true);
			Assert.That(layout.ProductionBounds.Top - tabs[0].Height, Is.EqualTo(245));
		}
	}
}

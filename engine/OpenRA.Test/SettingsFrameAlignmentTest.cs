using System;
using System.Collections.Generic;
using NUnit.Framework;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class SettingsFrameAlignmentTest
	{
		[TestCase(MenuThemeMode.SovietMetal, 1180, 830)]
		[TestCase(MenuThemeMode.TacticalRounded, 1180, 830)]
		[TestCase(MenuThemeMode.SovietMetal, 1440, 900)]
		[TestCase(MenuThemeMode.TacticalRounded, 1440, 900)]
		[TestCase(MenuThemeMode.SovietMetal, 1024, 768)]
		[TestCase(MenuThemeMode.TacticalRounded, 1024, 768)]
		public void FrameBaselinesMatchAndFooterButtonsStayInsideOpening(MenuThemeMode theme, int width, int height)
		{
			var window = new Rectangle(0, 0, width, height);
			var frame = new SettingsFrameLayout(window, theme);
			Assert.That(frame.NavigationFrame.Top, Is.EqualTo(frame.ContentFrame.Top));
			Assert.That(frame.NavigationFrame.Bottom, Is.EqualTo(frame.ContentFrame.Bottom));
			var top = frame.FooterButtonTop(48, height - 8);
			Assert.That(top, Is.GreaterThanOrEqualTo(frame.FooterOpening.Top));
			Assert.That(top + 48, Is.LessThanOrEqualTo(frame.FooterOpening.Bottom));
			Assert.That(Math.Abs(2 * top + 48 - frame.FooterOpening.Top - frame.FooterOpening.Bottom), Is.LessThanOrEqualTo(1));
			var layout = IosSettingsLayout.ForPreview("tablet", new Size(width, height), theme);
			Assert.That(layout.Tabs.Top, Is.EqualTo(layout.Content.Top));
			Assert.That(layout.Tabs.Bottom, Is.EqualTo(layout.Content.Bottom));
			Assert.That(layout.Reset.Top, Is.EqualTo(layout.Back.Top));
			Assert.That(layout.Reset.Bottom, Is.LessThanOrEqualTo(frame.FooterOpening.Bottom));
			Assert.That(layout.Reset.Top, Is.GreaterThanOrEqualTo(frame.FooterOpening.Top));
		}

		[TestCase(MenuThemeMode.SovietMetal, 844, 390)]
		[TestCase(MenuThemeMode.TacticalRounded, 844, 390)]
		[TestCase(MenuThemeMode.SovietMetal, 1133, 744)]
		[TestCase(MenuThemeMode.TacticalRounded, 1180, 820)]
		[TestCase(MenuThemeMode.SovietMetal, 1688, 780)]
		public void HotkeyFirstRowKeepsAnInteriorGutter(MenuThemeMode theme, int width, int height)
		{
			var native = width == 1688 ? new Size(844, 390) : new Size(width, height);
			var layout = IosSettingsLayout.ForScreen(true, new Size(width, height), native, default, theme);
			Assert.That(layout.HotkeyHeader.Top, Is.GreaterThanOrEqualTo(layout.Content.Top + layout.Scale(10)));
			Assert.That(layout.HotkeyHeader.Left, Is.GreaterThanOrEqualTo(layout.Content.Left + layout.Scale(10)));
			Assert.That(layout.HotkeyFooter.Bottom, Is.LessThanOrEqualTo(layout.Content.Bottom - layout.Scale(10)));
		}

		[TestCase(324)]
		[TestCase(346)]
		public void CompactSixRowPreferencesFitWithoutReducingTouchTargets(int height)
		{
#pragma warning disable SYSLIB0050
			var scroll = (ScrollPanelWidget)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(ScrollPanelWidget));
#pragma warning restore SYSLIB0050
			typeof(Widget).GetField(nameof(Widget.Children))!.SetValue(scroll, new List<Widget>());
			scroll.Bounds = new WidgetBounds(0, 0, 900, height);
			scroll.IsVisible = () => true;
			scroll.Layout = new ListLayout(scroll);
			for (var i = 0; i < 12; i++)
			{
				var cell = new ContainerWidget { Id = "CELL_" + i };
				cell.AddChild(new SliderWidget());
				scroll.AddChild(cell);
			}

			new ApprovedSettingsFormLayout(scroll, "DISPLAY_PANEL", 50, 8, "Regular", compactColumns: true).AdjustChildren();
			Assert.That(scroll.Children[0].Bounds.Top, Is.GreaterThanOrEqualTo(8), "Top padding must survive compact row packing.");
			Assert.That(scroll.ContentHeight, Is.LessThanOrEqualTo(height));
			foreach (var cell in scroll.Children)
			{
				Assert.That(cell.Bounds.Bottom, Is.LessThanOrEqualTo(height));
				Assert.That(cell.Children[0].Bounds.Height, Is.EqualTo(50));
			}
		}

		[TestCase(900, true)]
		[TestCase(672, true)]
		[TestCase(500, false)]
		public void DisplayPreferencesReflowWithoutLosingValues(int width, bool twoColumns)
		{
#pragma warning disable SYSLIB0050
			var scroll = (ScrollPanelWidget)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(ScrollPanelWidget));
#pragma warning restore SYSLIB0050
			typeof(Widget).GetField(nameof(Widget.Children))!.SetValue(scroll, new List<Widget>());
			scroll.Bounds = new WidgetBounds(0, 0, width, 600);
			scroll.IsVisible = () => true;
			scroll.Layout = new ListLayout(scroll);
			for (var i = 0; i < 5; i++)
			{
				var cell = new ContainerWidget { Id = "CELL_" + i };
				cell.AddChild(new SliderWidget { Value = .37f });
				scroll.AddChild(cell);
			}

			var layout = new ApprovedSettingsFormLayout(scroll, "DISPLAY_PANEL", 48, 8, "Regular");
			layout.AdjustChildren();
			Assert.That(scroll.Children[1].Bounds.Y == scroll.Children[0].Bounds.Y, Is.EqualTo(twoColumns));
			var first = scroll.Children[0].Bounds;
			layout.AdjustChildren();
			Assert.That(scroll.Children[0].Bounds, Is.EqualTo(first));
			foreach (var cell in scroll.Children)
			{
				Assert.That(cell.Bounds.Right, Is.LessThanOrEqualTo(width));
				Assert.That(cell.Children[0].Bounds.Right, Is.LessThanOrEqualTo(cell.Bounds.Width));
				Assert.That(((SliderWidget)cell.Children[0]).Value, Is.EqualTo(.37f));
			}
			scroll.Bounds.Width = 500;
			layout.AdjustChildren();
			Assert.That(scroll.Children[1].Bounds.Y, Is.GreaterThan(scroll.Children[0].Bounds.Y));
		}
	}
}

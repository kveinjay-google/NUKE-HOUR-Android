using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Test
{
	[TestFixture]
	public class AndroidSettingsGridLayoutTest
	{
		static T Bare<T>(string id) where T : Widget
		{
			var widget = (T)FormatterServices.GetUninitializedObject(typeof(T));
			typeof(Widget).GetField("Children").SetValue(widget, new List<Widget>());
			widget.Id = id;
			widget.IsVisible = () => true;
			return widget;
		}

		[TestCase(330, 1)]
		[TestCase(600, 2)]
		[TestCase(760, 3)]
		[TestCase(1000, 4)]
		public void ColumnsRespectReadableWidthInsteadOfRenderPixelCount(int points, int expected)
		{
			Assert.That(AndroidSettingsGridLayout.ColumnCount(points, 10, 210, 4), Is.EqualTo(expected));
			Assert.That(AndroidSettingsGridLayout.ColumnCount(points * 3, 30, 630, 4), Is.EqualTo(expected));
		}

		[Test]
		public void LabelsAndTouchTargetsFitAndRepeatedLayoutDoesNotAccumulateScale()
		{
			var metrics = IosSettingsLayout.ForScreen(true, new Size(2400, 1080), new Size(914, 411), default);
			var cell = Bare<ContainerWidget>("AI_WAVE_ROW");
			var label = Bare<LabelWidget>("AI_WAVE_LABEL");
			var value = Bare<LabelWidget>("AI_WAVE_VALUE");
			var slider = Bare<SliderWidget>("AI_WAVE");
			cell.AddChild(label); cell.AddChild(value); cell.AddChild(slider);
			var width = metrics.Scale(230);
			AndroidSettingsGridLayout.LayoutCell(cell, width, metrics);
			var height = cell.Bounds.Height;
			Assert.That(slider.Bounds.Y, Is.GreaterThanOrEqualTo(label.Bounds.Bottom));
			Assert.That(slider.Bounds.Height, Is.EqualTo(metrics.MinimumTarget));
			Assert.That(label.Bounds.Right, Is.LessThan(value.Bounds.X));
			Assert.That(slider.Bounds.Bottom, Is.LessThanOrEqualTo(height));
			AndroidSettingsGridLayout.LayoutCell(cell, width * 2, metrics);
			AndroidSettingsGridLayout.LayoutCell(cell, width, metrics);
			Assert.That(cell.Bounds.Height, Is.EqualTo(height));
			Assert.That(slider.Bounds.Width, Is.EqualTo(width));
		}

		[Test]
		public void HiddenLabelsDoNotReserveSpaceAndCheckboxHintsStayBelowHitTarget()
		{
			var metrics = IosSettingsLayout.ForViewport(true, 900, 400);
			var cell = Bare<ContainerWidget>("REPLAY_RECORDING_ROW");
			var check = Bare<CheckboxWidget>("RECORD_REPLAYS");
			var label = Bare<LabelWidget>("REPLAY_RECORDING_HINT");
			cell.AddChild(check); cell.AddChild(label);
			AndroidSettingsGridLayout.LayoutCell(cell, 280, metrics);
			Assert.That(label.Bounds.Y, Is.GreaterThanOrEqualTo(check.Bounds.Bottom));
			Assert.That(check.CompactWrappedLabel, Is.True);
			var previous = cell.Bounds.Height;
			label.IsVisible = () => false;
			AndroidSettingsGridLayout.LayoutCell(cell, 280, metrics);
			Assert.That(cell.Bounds.Height, Is.LessThan(previous));
			Assert.That(check.Bounds.Height, Is.EqualTo(metrics.MinimumTarget));
		}
		[Test]
		public void AiStateAndWidthChangesKeepAllBindingsAndPackThreeColumns()
		{
			var scroll = Bare<ScrollPanelWidget>("SETTINGS_SCROLLPANEL");
			scroll.Layout = new ListLayout(scroll);
			var editing = true;
			var clicks = 0;
			foreach (var id in new[] { "AI_PRESET_ROW", "AI_CREATE_ROW", "AI_INTERVAL_ROW", "AI_WAVE_ROW", "AI_EXPANSION_ROW", "AI_INCOME_ROW", "AI_SPEED_ROW" })
			{
				var row = Bare<ContainerWidget>(id);
				var selection = id == "AI_PRESET_ROW" || id == "AI_CREATE_ROW";
				row.IsVisible = () => selection ? !editing : editing;
				var button = Bare<ButtonWidget>(id + "_CONTROL");
				button.OnClick = () => clicks++;
				row.AddChild(button);
				scroll.AddChild(row);
			}
			var metrics = IosSettingsLayout.ForViewport(true, 900, 400);
			scroll.Bounds = new WidgetBounds(0, 0, 800, 280);
			AndroidSettingsGridLayout.Apply(scroll, "AI_PANEL", metrics);
			var first = scroll.Get("AI_INTERVAL_ROW");
			var third = scroll.Get("AI_EXPANSION_ROW");
			Assert.That(first.Bounds.Y, Is.EqualTo(third.Bounds.Y));
			Assert.That(first.Bounds.Right, Is.LessThan(third.Bounds.X));
			var initial = scroll.ContentHeight;
			editing = false;
			scroll.Layout.AdjustChildren();
			Assert.That(scroll.Get("AI_PRESET_ROW").Bounds.Y, Is.EqualTo(0));
			Assert.That(scroll.ContentHeight, Is.LessThan(initial));
			editing = true;
			scroll.Bounds.Width = 400;
			AndroidSettingsGridLayout.Apply(scroll, "AI_PANEL", metrics);
			Assert.That(third.Bounds.Y, Is.GreaterThan(first.Bounds.Y));
			scroll.Bounds.Width = 800;
			AndroidSettingsGridLayout.Apply(scroll, "AI_PANEL", metrics);
			Assert.That(scroll.ContentHeight, Is.EqualTo(initial));
			Assert.That(scroll.Children.Count, Is.EqualTo(7));
			scroll.Get<ButtonWidget>("AI_WAVE_ROW_CONTROL").OnClick();
			Assert.That(clicks, Is.EqualTo(1));
		}

		[TestCase(914, 411, true)]
		[TestCase(1180, 820, false)]
		public void AndroidUsesSharedApprovedFrameAndCompactSidebarAcrossDeviceSizes(int width, int height, bool phone)
		{
			var snapshot = new IosScreenSnapshot(new Size(width * 2, height * 2), new Size(width, height), default);
			var layout = IosSettingsLayout.ForSnapshot(true, snapshot, compactSidebar: true);
			Assert.That(layout.IsPhone, Is.EqualTo(phone));
			Assert.That(layout.Header.Height, Is.EqualTo(0), "The shared design omits a duplicate title row.");
			Assert.That(layout.CompactSidebar, Is.True);
			Assert.That(layout.TabsAreHorizontal, Is.False);
			Assert.That(layout.MinimumTarget, Is.EqualTo(72));
			Assert.That(layout.Content.Bottom, Is.LessThan(layout.Footer.Top));
			Assert.That(layout.Back.Right, Is.LessThanOrEqualTo(layout.Window.Right));
			Assert.That(layout.Content.Left, Is.GreaterThan(layout.Tabs.Right));
			Assert.That(layout.Content.Top, Is.EqualTo(layout.Tabs.Top));
			Assert.That(layout.Content.Bottom, Is.EqualTo(layout.Tabs.Bottom));
			Assert.That(layout.Reset.Bottom, Is.LessThanOrEqualTo(layout.Window.Bottom));
			Assert.That(layout.Back.Bottom, Is.LessThanOrEqualTo(layout.Window.Bottom));
			Assert.That(layout.TabBounds(5).Bottom, Is.LessThanOrEqualTo(layout.Window.Bottom));
		}

	}
}

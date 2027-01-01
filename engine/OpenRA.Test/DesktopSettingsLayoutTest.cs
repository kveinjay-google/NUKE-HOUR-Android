using System;
using System.Collections.Generic;
using System.Linq;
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
	public class DesktopSettingsLayoutTest
	{
		static Type GeometryType => typeof(SettingsLogic).Assembly.GetType("OpenRA.Mods.Common.Widgets.Logic.DesktopSettingsLayout");
		static T EmptyWidget<T>(string id) where T : Widget
		{
			var result = (T)FormatterServices.GetUninitializedObject(typeof(T));
			typeof(Widget).GetField("Children").SetValue(result, new List<Widget>());
			result.Id = id;
			result.IsVisible = () => true;
			return result;
		}

		[TestCase(800, 600)]
		[TestCase(1280, 800)]
		[TestCase(1920, 1080)]
		[TestCase(2560, 1440)]
		public void DesktopFrameFillsWindowAndKeepsSixTabsAndFooterSeparated(int width, int height)
		{
			Assert.That(GeometryType, Is.Not.Null);
			var layout = GeometryType.GetMethod("ForViewport").Invoke(null, new object[] { new Size(width, height), MenuThemeMode.SovietMetal });
			Rectangle Bounds(string property) => (Rectangle)GeometryType.GetProperty(property).GetValue(layout);
			Assert.That(Bounds("Window"), Is.EqualTo(new Rectangle(0, 0, width, height)));
			foreach (var region in new[] { "Header", "Tabs", "Content", "Reset", "Back" })
				Assert.That(Bounds("Window").Contains(Bounds(region)), Is.True, region);
			Assert.That(Bounds("Tabs").Right, Is.LessThan(Bounds("Content").Left));
			Assert.That(Bounds("Header").Bottom, Is.LessThanOrEqualTo(Bounds("Content").Top));
			Assert.That(Bounds("Content").Bottom, Is.LessThan(Bounds("Back").Top));
			var lastBottom = 0;
			for (var i = 0; i < 6; i++)
			{
				var tab = (Rectangle)GeometryType.GetMethod("TabBounds").Invoke(layout, new object[] { i, 6 });
				Assert.That(Bounds("Tabs").Contains(tab), Is.True);
				Assert.That(tab.Top, Is.GreaterThanOrEqualTo(lastBottom));
				Assert.That(tab.Height, Is.GreaterThanOrEqualTo(32));
				lastBottom = tab.Bottom;
			}
		}

		[Test]
		public void DesktopAiRowsStayCompactWhenShowingEditingAndResizing()
		{
			var type = typeof(SettingsLogic).Assembly.GetType("OpenRA.Mods.Common.Widgets.Logic.DesktopAiSettingsLayout");
			Assert.That(type, Is.Not.Null);
			var apply = type.GetMethod("Apply");
			var scroll = EmptyWidget<ScrollPanelWidget>("SETTINGS_SCROLLPANEL");
			scroll.Layout = new ListLayout(scroll);
			var editing = false;
			foreach (var id in new[] { "INTERVAL", "WAVE", "INCOME", "SPEED" })
			{
				var row = EmptyWidget<ContainerWidget>("AI_" + id + "_ROW");
				row.IsVisible = () => editing;
				row.AddChild(EmptyWidget<LabelWidget>("AI_" + id + "_LABEL"));
				row.AddChild(EmptyWidget<LabelWidget>("AI_" + id + "_VALUE"));
				row.AddChild(EmptyWidget<SliderWidget>("AI_" + id));
				scroll.AddChild(row);
			}
			foreach (var width in new[] { 900, 600, 1100, 900 })
			{
				scroll.Bounds = new WidgetBounds(0, 0, width, 500);
				apply.Invoke(null, new object[] { scroll });
				editing = true;
				scroll.Layout.AdjustChildren();
				var bottom = 0;
				foreach (var row in scroll.Children)
				{
					var label = row.Children.OfType<LabelWidget>().First();
					var slider = row.Children.OfType<SliderWidget>().Single();
					Assert.That(row.Bounds.Height, Is.InRange(36, 48));
					Assert.That(slider.Bounds.Height, Is.EqualTo(36));
					Assert.That(label.Bounds.X + label.Bounds.Width, Is.LessThanOrEqualTo(slider.Bounds.X));
					Assert.That(slider.Bounds.X + slider.Bounds.Width, Is.LessThanOrEqualTo(row.Bounds.Width));
					Assert.That(row.Bounds.Y + row.Bounds.Height, Is.GreaterThanOrEqualTo(bottom));
					bottom = row.Bounds.Y + row.Bounds.Height;
				}
				Assert.That(scroll.ContentHeight, Is.LessThan(220));
			}
		}
		[Test]
		public void DesktopAiUsesMouseSlidersAndGroupsPresetActionsHorizontally()
		{
			var scroll = EmptyWidget<ScrollPanelWidget>("SETTINGS_SCROLLPANEL");
			scroll.Bounds = new WidgetBounds(0, 0, 900, 520);
			scroll.Layout = new ListLayout(scroll);
			foreach (var id in new[] { "CREATE", "EDIT", "DELETE", "DEFAULT" })
			{
				var row = EmptyWidget<ContainerWidget>("AI_" + id + "_ROW");
				row.AddChild(EmptyWidget<ButtonWidget>("AI_" + id));
				scroll.AddChild(row);
			}
			var parameter = EmptyWidget<ContainerWidget>("AI_INTERVAL_ROW");
			parameter.AddChild(EmptyWidget<LabelWidget>("AI_INTERVAL_LABEL"));
			parameter.AddChild(EmptyWidget<LabelWidget>("AI_INTERVAL_VALUE"));
			var slider = EmptyWidget<SliderWidget>("AI_INTERVAL");
			slider.UseTouchStepControls = true;
			parameter.AddChild(slider);
			scroll.AddChild(parameter);
			DesktopAiSettingsLayout.Apply(scroll);
			Assert.That(slider.UseTouchStepControls, Is.False);
			var actions = scroll.Children.Take(4).ToArray();
			Assert.That(actions.Select(r => r.Bounds.Y).Distinct().Count(), Is.EqualTo(1));
			for (var i = 1; i < actions.Length; i++)
				Assert.That(actions[i].Bounds.X, Is.GreaterThanOrEqualTo(actions[i - 1].Bounds.X + actions[i - 1].Bounds.Width));
		}

		[Test]
		public void CompactAiMetadataSharesOneRowAcrossRelayouts()
		{
			var scroll = EmptyWidget<ScrollPanelWidget>("SETTINGS_SCROLLPANEL");
			scroll.Bounds = new WidgetBounds(0, 0, 900, 520);
			scroll.Layout = new ListLayout(scroll);
			foreach (var id in new[] { "AI_STATUS_ROW", "AI_BONUSES_ROW" })
			{
				var row = EmptyWidget<ContainerWidget>(id);
				row.AddChild(EmptyWidget<LabelWidget>(id + "_LABEL"));
				scroll.AddChild(row);
			}

			DesktopAiSettingsLayout.Configure(scroll, 40, "SettingsRegular", compactMetadata: true);
			scroll.Layout.AdjustChildren();
			var status = scroll.Children[0];
			var bonuses = scroll.Children[1];
			Assert.That(status.Bounds.Y, Is.EqualTo(bonuses.Bounds.Y));
			Assert.That(status.Bounds.Right, Is.LessThan(bonuses.Bounds.Left));
			Assert.That(bonuses.Bounds.Right, Is.LessThanOrEqualTo(scroll.Bounds.Width));
		}

		[Test]
		public void TabletAiUsesIntegerSteppersAndRestoresDesktopValueLabels()
		{
			var scroll = EmptyWidget<ScrollPanelWidget>("SETTINGS_SCROLLPANEL");
			scroll.Bounds = new WidgetBounds(0, 0, 800, 520);
			scroll.Layout = new ListLayout(scroll);
			var row = EmptyWidget<ContainerWidget>("AI_EXPANSION_ROW");
			row.AddChild(EmptyWidget<LabelWidget>("AI_EXPANSION_LABEL"));
			var value = EmptyWidget<LabelWidget>("AI_EXPANSION_VALUE");
			row.AddChild(value);
			var slider = EmptyWidget<SliderWidget>("AI_EXPANSION");
			slider.TouchStep = .3f;
			row.AddChild(slider);
			scroll.AddChild(row);

			DesktopAiSettingsLayout.Configure(scroll, 48, "SettingsRegular", touchControls: true);
			Assert.That(slider.UseTouchStepControls, Is.True);
			Assert.That(slider.TouchStep, Is.EqualTo(1));
			Assert.That(slider.Bounds.Height, Is.EqualTo(48));
			Assert.That(slider.Bounds.Width, Is.GreaterThan(slider.Bounds.Height * 3));
			Assert.That(slider.Bounds.Right, Is.EqualTo(row.Bounds.Width));
			Assert.That(value.IsVisible(), Is.False);
			slider.IsVisible = () => false;
			Assert.That(value.IsVisible(), Is.True);
			slider.IsVisible = () => true;
			scroll.Layout.AdjustChildren();
			Assert.That(slider.UseTouchStepControls, Is.True);

			DesktopAiSettingsLayout.Apply(scroll);
			Assert.That(slider.UseTouchStepControls, Is.False);
			Assert.That(value.IsVisible(), Is.True);
			Assert.That(slider.Bounds.Right, Is.LessThan(value.Bounds.Left));
		}

		[Test]
		public void GeneralDesktopRowsResizeFromOriginalAndReserveHiddenControlHeight()
		{
			Assert.That(GeometryType, Is.Not.Null);
			var method = GeometryType.GetMethod("ScaleRowFromOriginal");
			var row = EmptyWidget<ContainerWidget>("ROW");
			row.Bounds = new WidgetBounds(0, 0, 600, 50);
			var label = EmptyWidget<LabelWidget>("LABEL");
			label.Bounds = new WidgetBounds(10, 0, 280, 20);
			row.AddChild(label);
			var dropdown = EmptyWidget<DropDownButtonWidget>("SETTING");
			dropdown.Bounds = new WidgetBounds(10, 25, 280, 25);
			dropdown.IsVisible = () => false;
			row.AddChild(dropdown);
			var original = new Dictionary<Widget, WidgetBounds> { { row, row.Bounds }, { label, label.Bounds }, { dropdown, dropdown.Bounds } };
			foreach (var scale in new[] { 1d, 0.8, 1.5, 1d, 1d })
			{
				method.Invoke(null, new object[] { row, (Func<Widget, WidgetBounds>)(w => original[w]), scale });
				Assert.That(row.Bounds.Width, Is.EqualTo((int)Math.Round(600 * scale)));
				Assert.That(dropdown.Bounds.Width, Is.EqualTo((int)Math.Round(280 * scale)));
				Assert.That(dropdown.Bounds.Height, Is.EqualTo(36));
				Assert.That(row.Bounds.Height, Is.EqualTo(66));
				Assert.That(label.Bounds.Y + label.Bounds.Height, Is.LessThanOrEqualTo(dropdown.Bounds.Y));
			}
			dropdown.IsVisible = () => true;
			Assert.That(dropdown.Bounds.Y + dropdown.Bounds.Height, Is.LessThanOrEqualTo(row.Bounds.Height));
		}

	}
}

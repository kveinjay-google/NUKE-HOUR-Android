#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is
 * made available under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version.
 */
#endregion

using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class SettingsPresentationLayoutTest
	{
		[TestCase(568, 320, 1, 0, 0, 0)]
		[TestCase(812, 375, 1, 44, 0, 21)]
		[TestCase(844, 390, 2, 47, 0, 21)]
		[TestCase(956, 440, 2, 62, 0, 21)]
		[TestCase(1024, 768, 1, 0, 20, 20)]
		[TestCase(1180, 820, 1, 0, 0, 20)]
		[TestCase(1366, 1024, 2, 0, 24, 20)]
		public void SettingsBrandAndTitleClearAllSixTabsAndBothActions(int width, int height, int scale, int sides, int top, int bottom)
		{
			var frame = IosSettingsLayout.ForScreen(true, new Size(width * scale, height * scale),
				new Size(width, height), new IosSafeAreaInsets(sides, top, sides, bottom));
			var chrome = new SettingsLogic.ConsoleSettingsLayout(frame.Window, frame.SafeBounds, frame.Tabs, frame.Content,
				frame.Scale(frame.IsPhone ? 5 : 10));
			Assert.That(chrome.Brand.Left, Is.GreaterThanOrEqualTo(frame.SafeBounds.Left));
			Assert.That(chrome.Brand.Top, Is.GreaterThanOrEqualTo(frame.SafeBounds.Top));
			Assert.That(chrome.Title.Right, Is.LessThanOrEqualTo(frame.SafeBounds.Right));
			Assert.That(chrome.Title.Height, Is.GreaterThanOrEqualTo(20 * scale));
			if (frame.IsPhone)
				Assert.That(chrome.Brand.Right, Is.LessThan(chrome.Title.Left));
			else
				Assert.That(chrome.Brand.Right < chrome.Title.Left || chrome.Brand.Bottom < chrome.Title.Top, Is.True);
			Assert.That(chrome.Rail.Bottom, Is.LessThanOrEqualTo(chrome.Navigation.Top));
			Assert.That(chrome.Title.Bottom, Is.LessThanOrEqualTo(chrome.Navigation.Top));
			Assert.That(chrome.Navigation.Right, Is.LessThan(frame.Content.Left));
			Assert.That(chrome.Navigation.Bottom, Is.LessThan(frame.Reset.Top));
			Assert.That(frame.Content.Bottom, Is.LessThan(frame.Back.Top));
			for (var i = 0; i < 6; i++)
			{
				var tab = frame.TabBounds(i);
				Assert.That(tab.Top, Is.GreaterThanOrEqualTo(chrome.Navigation.Top));
				Assert.That(tab.Bottom, Is.LessThanOrEqualTo(chrome.Navigation.Bottom));
				Assert.That(tab.Left, Is.GreaterThanOrEqualTo(chrome.Navigation.Left));
				Assert.That(tab.Right, Is.LessThanOrEqualTo(chrome.Navigation.Right));
			}
		}

		[Test]
		public void SettingsFieldsUseLightweightChromeWhileActionsKeepTheirButtonSurface()
		{
			var root = new ContainerWidget();
			var field = BarePopupWidget<TextFieldWidget>();
			var dropdown = BarePopupWidget<DropDownButtonWidget>();
			var hotkey = BarePopupWidget<HotkeyEntryWidget>();
			var action = BarePopupWidget<ButtonWidget>();
			foreach (var widget in new Widget[] { field, dropdown, hotkey, action }) root.AddChild(widget);
			typeof(SettingsLogic).GetMethod("ApplySettingsVisualStyle", BindingFlags.Static | BindingFlags.NonPublic)!
				.Invoke(null, new object[] { root });
			Assert.That(field.Background, Is.EqualTo("settings-form-field"));
			Assert.That(dropdown.Background, Is.EqualTo("settings-form-field"));
			Assert.That(hotkey.Background, Is.EqualTo("settings-form-field"));
			Assert.That(dropdown.ShowSeparator, Is.False);
			Assert.That(action.Background, Is.EqualTo("settings-v2-control"));
		}

		[TestCase(48, 48)]
		[TestCase(40, 52)]
		[TestCase(72, 44)]
		public void PreferenceColorSwatchesStayCircularAndCentered(int width, int height)
		{
			var target = new Rectangle(12, 18, width, height);
			var circle = ColorSwatchButtonWidget.CircleBounds(target, 2);
			Assert.That(circle.Width, Is.EqualTo(circle.Height));
			Assert.That(circle.Width, Is.EqualTo(Math.Min(width, height) - 4));
			Assert.That(Math.Abs((circle.Left + circle.Right) - (target.Left + target.Right)), Is.LessThanOrEqualTo(1));
			Assert.That(Math.Abs((circle.Top + circle.Bottom) - (target.Top + target.Bottom)), Is.LessThanOrEqualTo(1));
		}

		[Test]
		public void StableIosScreenMetricsDoNotRequestASettingsRelayout()
		{
			var viewport = new Size(1558, 720);
			var snapshot = new IosScreenSnapshot(viewport, new Size(844, 390),
				new IosSafeAreaInsets(47, 0, 47, 21));
			Assert.That(SettingsLogic.NeedsIosRelayout(
				viewport, viewport, snapshot, snapshot.NativePointSize, snapshot.SafeBounds), Is.False);
			Assert.That(SettingsLogic.NeedsIosRelayout(
				new Size(1560, 720), viewport, snapshot, snapshot.NativePointSize, snapshot.SafeBounds), Is.True);
			var changedSafeArea = new IosScreenSnapshot(viewport, snapshot.NativePointSize,
				new IosSafeAreaInsets(59, 0, 59, 21));
			Assert.That(SettingsLogic.NeedsIosRelayout(
				viewport, viewport, changedSafeArea, snapshot.NativePointSize, snapshot.SafeBounds), Is.True);
		}

		[Test]
		public void PopupPreparationIsOptInAndSettingsTouchBoundsStayLocal()
		{
			var ordinary = BarePopupWidget<DropDownButtonWidget>();
			Assert.That(ordinary.PreparePanel, Is.Null);
			Assert.That(ordinary.GetPopupSafeBounds, Is.Null);
			var settings = BarePopupWidget<DropDownButtonWidget>();
			typeof(SettingsLogic).GetMethod("ApplyDesktopFont", BindingFlags.Static | BindingFlags.NonPublic)!
				.Invoke(null, new object[] { settings });
			Assert.That(settings.PreparePanel, Is.Not.Null);
			var phone = IosSettingsLayout.ForPreview("phone", new Size(844, 390));
			typeof(SettingsLogic).GetMethod("ConfigureIosTouchWidgets", BindingFlags.Static | BindingFlags.NonPublic)!
				.Invoke(null, new object[] { settings, phone });
			Assert.That(settings.GetPopupSafeBounds(), Is.EqualTo(phone.SafeBounds));
			Assert.That(ordinary.PreparePanel, Is.Null);
		}

		[TestCase(null, 1180, 820, 32, "SettingsRegular")]
		[TestCase("phone", 844, 390, 36, "SettingsRegular")]
		[TestCase("tablet", 1180, 820, 48, "IosRegular")]
		[TestCase("native", 1688, 780, 72, "SettingsRegular")]
		public void SettingsPopupUsesReadableFieldsAndRows(string preview, int width, int height, int target, string font)
		{
			var layout = preview == "native" ? IosSettingsLayout.ForScreen(true, new Size(width, height),
				new Size(844, 390), new IosSafeAreaInsets(47, 0, 47, 21)) :
				IosSettingsLayout.ForPreview(preview, new Size(width, height));
			var panel = BarePopupWidget<ScrollPanelWidget>();
			panel.Bounds = new WidgetBounds(0, 0, 300, 75);
			panel.Layout = new ListLayout(panel);
			for (var i = 0; i < 3; i++)
			{
				var item = BarePopupWidget<ScrollItemWidget>();
				item.Bounds = new WidgetBounds(0, 0, 270, 25);
				var label = BarePopupWidget<LabelWidget>();
				label.Bounds = new WidgetBounds(8, 0, 260, 25);
				item.AddChild(label);
				panel.AddChild(item);
			}

			var prepare = typeof(SettingsLogic).GetMethod("PrepareSettingsDropDownPanel", BindingFlags.Static | BindingFlags.NonPublic);
			Assert.That(prepare, Is.Not.Null, "Dynamically created settings popups need their own presentation pass.");
			prepare!.Invoke(null, new object[] { panel, layout });
			Assert.That(panel.Background, Is.EqualTo("settings-form-field"));
			Assert.That(panel.Button, Is.EqualTo("cc-mp-control"));
			Assert.That(panel.EnableContentDragging, Is.EqualTo(layout.Enabled));
			Assert.That(panel.Bounds.Height, Is.GreaterThanOrEqualTo(3 * target));
			foreach (ScrollItemWidget item in panel.Children)
			{
				Assert.That(item.Bounds.Height, Is.GreaterThanOrEqualTo(target));
				Assert.That(item.Background, Is.EqualTo("settings-form-field"));
				var label = (LabelWidget)item.Children[0];
				Assert.That(label.Font, Is.EqualTo(font));
				Assert.That(label.Bounds.Height, Is.EqualTo(item.Bounds.Height));
				Assert.That(label.Bounds.Right, Is.LessThanOrEqualTo(item.Bounds.Width));
			}
		}

		[TestCase(450, 40)]
		[TestCase(760, 40)]
		[TestCase(1080, 72)]
		public void DisplayQuickbarLabelClearsTheSwitchInBothColumnLayouts(int width, int target)
		{
			var scroll = BarePopupWidget<ScrollPanelWidget>();
			scroll.Bounds = new WidgetBounds(0, 0, width, 300);
			var cell = new ContainerWidget { Id = "QUICKBAR_ICONS_ONLY_CONTAINER" };
			var toggle = BarePopupWidget<CheckboxWidget>();
			toggle.ToggleSwitch = true;
			cell.AddChild(toggle);
			scroll.Children.Add(cell);
			new ApprovedSettingsFormLayout(scroll, "DISPLAY_PANEL", target, 8, "IosRegular").AdjustChildren();
			Assert.That(toggle.LabelOnLeft, Is.True);
			Assert.That(toggle.LabelWidth, Is.GreaterThan(120));
			Assert.That(toggle.LabelWidth + 64, Is.LessThanOrEqualTo(toggle.Bounds.Width));
			Assert.That(cell.Bounds.Right, Is.LessThanOrEqualTo(width));
			Assert.That(cell.Bounds.Bottom, Is.LessThanOrEqualTo(scroll.ContentHeight));
		}

		[TestCase(450, 48)]
		[TestCase(1000, 120)]
		public void DisplayFormResizesTheColorPreviewWithItsDropdown(int width, int target)
		{
			var scroll = BarePopupWidget<ScrollPanelWidget>();
			scroll.Bounds = new WidgetBounds(0, 0, width * 2 + 30, 800);
			var cell = new ContainerWidget { Id = "PLAYERCOLOR_CONTAINER" };
			var dropdown = BarePopupWidget<DropDownButtonWidget>();
			dropdown.Id = "PLAYERCOLOR";
			var preview = new ContainerWidget { Id = "COLORBLOCK", Bounds = new WidgetBounds(5, 6, 40, 13) };
			dropdown.AddChild(preview);
			cell.AddChild(dropdown);
			scroll.Children.Add(cell);
			new ApprovedSettingsFormLayout(scroll, "DISPLAY_PANEL", target, 8, "IosRegular").AdjustChildren();
			Assert.That(preview.Bounds.Height, Is.GreaterThanOrEqualTo(target / 2));
			Assert.That(preview.Bounds.Width, Is.GreaterThan(dropdown.Bounds.Width / 2));
			Assert.That(preview.Bounds.Right, Is.LessThan(dropdown.Bounds.Width));
			Assert.That(preview.Bounds.Bottom, Is.LessThan(dropdown.Bounds.Height));
		}

		[TestCase(440, 1)]
		[TestCase(950, 2)]
		public void MouseHelpSurvivesLiveModeChangesAndScrollingPastTheFirstPage(int width, int columns)
		{
			var scroll = BarePopupWidget<ScrollPanelWidget>();
			scroll.Bounds = new WidgetBounds(0, 0, width, 72);
			scroll.ScrollbarWidth = 24;
			var row = new ContainerWidget { Id = "ROW" };
			scroll.Children.Add(row);
			var control = new ContainerWidget { Id = "MOUSE_CONTROL_CONTAINER" };
			control.AddChild(BarePopupWidget<DropDownButtonWidget>());
			row.AddChild(control);
			var classic = false;
			var alternate = false;
			var modifier = false;
			var edges = false;
			var mouse = true;
			foreach (var id in new[] { "MOUSE_CONTROL_DESC_CLASSIC", "MOUSE_CONTROL_DESC_MODERN" })
			{
				var block = new ContainerWidget { Id = id, IsVisible = () => mouse && classic == (id == "MOUSE_CONTROL_DESC_CLASSIC") };
				row.AddChild(block);
				foreach (var suffix in new[] { "SELECTION", "COMMANDS", "CANCEL", "BUILDINGS", "SUPPORT",
					"ZOOM", "ZOOM_MODIFIER", "SCROLL_RIGHT", "SCROLL_MIDDLE", "EDGESCROLL" })
				{
					var label = BarePopupWidget<LabelWithHighlightWidget>();
					label.Id = "DESC_" + suffix;
					label.GetText = () => suffix;
					block.AddChild(label);
				}

				block.Get("DESC_ZOOM").IsVisible = () => !modifier;
				block.Get("DESC_ZOOM_MODIFIER").IsVisible = () => modifier;
				block.Get("DESC_SCROLL_RIGHT").IsVisible = () => classic ^ alternate;
				block.Get("DESC_SCROLL_MIDDLE").IsVisible = () => !classic ^ alternate;
				block.Get("DESC_EDGESCROLL").IsVisible = () => edges;
			}

			var layout = new ApprovedSettingsFormLayout(scroll, "INPUT_PANEL", 40, 10, "SettingsRegular");
			layout.AdjustChildren();
			var height = scroll.ContentHeight;
			Assert.That(height, Is.GreaterThan(2 * scroll.Bounds.Height));
			Assert.That(row.Bounds.Bottom, Is.GreaterThanOrEqualTo(height));
			var oldMode = row.Get("MOUSE_CONTROL_DESC_CLASSIC");
			var newMode = row.Get("MOUSE_CONTROL_DESC_MODERN");
			Assert.That(oldMode.Bounds.Top, Is.EqualTo(newMode.Bounds.Top));
			Assert.That(oldMode.Bounds.Top, Is.GreaterThan(control.Bounds.Bottom));
			for (var state = 0; state < 16; state++)
			{
				classic = (state & 1) != 0;
				alternate = (state & 2) != 0;
				modifier = (state & 4) != 0;
				edges = (state & 8) != 0;
				var block = classic ? oldMode : newMode;
				var lines = block.Children.Where(c => c.IsVisible()).ToArray();
				Assert.That(lines.Length, Is.EqualTo(edges ? 8 : 7));
				Assert.That(lines.Select(c => c.Bounds.Left).Distinct().Count(), Is.EqualTo(columns));
				Assert.That(block.Bounds.Bottom, Is.LessThanOrEqualTo(height));
				for (var i = 0; i < lines.Length; i++)
				{
					var bounds = lines[i].Bounds.ToRectangle();
					Assert.That(bounds.Height, Is.GreaterThan(0));
					Assert.That(bounds.Right, Is.LessThanOrEqualTo(block.Bounds.Width));
					Assert.That(bounds.Bottom, Is.LessThanOrEqualTo(block.Bounds.Height));
					for (var j = 0; j < i; j++)
						Assert.That(bounds.IntersectsWith(lines[j].Bounds.ToRectangle()), Is.False, $"{lines[i].Id} overlaps {lines[j].Id}");
				}
			}

			layout.AdjustChildren();
			Assert.That(scroll.ContentHeight, Is.EqualTo(height));
			mouse = false;
			layout.AdjustChildren();
			Assert.That(scroll.ContentHeight, Is.EqualTo(control.Bounds.Bottom + 10));
		}

		[Test]
		public void AiParameterColumnsKeepAGutterAndWrapTheLastUnpairedRow()
		{
			var scroll = BarePopupWidget<ScrollPanelWidget>();
			scroll.Bounds = new WidgetBounds(0, 0, 950, 300);
			foreach (var id in new[] { "AI_INTERVAL_ROW", "AI_WAVE_ROW", "AI_SPEED_ROW" })
			{
				var row = new ContainerWidget { Id = id };
				row.AddChild(new SliderWidget { Value = .4f });
				scroll.Children.Add(row);
			}

			DesktopAiSettingsLayout.Configure(scroll, 40, "SettingsRegular");
			var first = scroll.Children[0];
			var second = scroll.Children[1];
			var third = scroll.Children[2];
			Assert.That(second.Bounds.Top, Is.EqualTo(first.Bounds.Top));
			Assert.That(second.Bounds.Left - first.Bounds.Right, Is.GreaterThanOrEqualTo(30));
			Assert.That(third.Bounds.Top, Is.GreaterThan(second.Bounds.Bottom));
			Assert.That(third.Bounds.Bottom, Is.LessThanOrEqualTo(scroll.ContentHeight));
			scroll.Bounds.Width = 460;
			scroll.Layout.AdjustChildren();
			Assert.That(second.Bounds.Top, Is.GreaterThan(first.Bounds.Bottom));
			Assert.That(third.Bounds.Top, Is.GreaterThan(second.Bounds.Bottom));
			Assert.That(((SliderWidget)third.Children[0]).Value, Is.EqualTo(.4f));
		}

		static T BarePopupWidget<T>() where T : Widget
		{
			#pragma warning disable SYSLIB0050
			var widget = (T)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(T));
			#pragma warning restore SYSLIB0050
			typeof(Widget).GetField(nameof(Widget.Children))!.SetValue(widget, new System.Collections.Generic.List<Widget>());
			widget.IsVisible = () => true;
			return widget;
		}

		[Test]
		public void PhoneKeepsADirectControlBelowItsSiblingLabel()
		{
			var row = new ContainerWidget { Bounds = new WidgetBounds(0, 0, 650, 80) };
			var label = new ContainerWidget { Id = "LABEL", Bounds = new WidgetBounds(10, 0, 630, 20) };
			var control = new SliderWidget { Bounds = new WidgetBounds(10, 25, 630, 48) };
			row.AddChild(label);
			row.AddChild(control);
			var original = control.Bounds.ToRectangle();
			typeof(SettingsLogic).GetMethod("ReflowIosVisibleColumns", BindingFlags.Static | BindingFlags.NonPublic)!
				.Invoke(null, new object[] { row, IosSettingsLayout.ForViewport(true, 844, 390) });
			Assert.That(control.Bounds.ToRectangle(), Is.EqualTo(original));
			Assert.That(control.Bounds.Y, Is.GreaterThanOrEqualTo(label.Bounds.Bottom));
		}

		[TestCase(844, 390, 844, 390, 92)]
		[TestCase(812, 375, 812, 375, 80)]
		[TestCase(1558, 720, 844, 390, 92)]
		[TestCase(1559, 720, 812, 375, 80)]
		public void CompactPhonesReserveAFullHotkeyTouchRowAndRemapNotices(
			int effectiveWidth, int effectiveHeight, int nativeWidth, int nativeHeight, int minimumListHeight)
		{
			var layout = IosSettingsLayout.ForScreen(true, new Size(effectiveWidth, effectiveHeight),
				new Size(nativeWidth, nativeHeight), new IosSafeAreaInsets(47, 0, 47, 21));
			Assert.That(layout.HotkeyList.Height / layout.LogicalPerPoint, Is.GreaterThanOrEqualTo(minimumListHeight));
			Assert.That(layout.Reset.Height, Is.EqualTo(layout.MinimumTarget));
			Assert.That(layout.HotkeyFooter.Height / layout.LogicalPerPoint, Is.GreaterThanOrEqualTo(56));
			Assert.That(layout.SettingsScrollbarWidth, Is.Zero);
			Assert.That(layout.Tabs.Top - layout.Window.Top, Is.LessThanOrEqualTo(layout.Window.Height * .15));
		}

		[TestCase("跳转至最近的雷达事件:", 6, "跳转至最近的\n雷达事件:")]
		[TestCase("Select all units", 10, "Select all\nunits")]
		[TestCase("A😀B", 2, "A😀\nB")]
		public void SettingsLabelsWrapChineseAndWholeTextElements(string text, int width, string expected)
		{
			var method = typeof(SettingsLogic).GetMethod("WrapSettingsText", BindingFlags.Public | BindingFlags.Static);
			Assert.That(method, Is.Not.Null, "Settings wrapping must support labels without spaces.");
			Func<string, int> measure = value => new System.Globalization.StringInfo(value).LengthInTextElements;
			Assert.That(method!.Invoke(null, new object[] { text, width, measure }), Is.EqualTo(expected));
		}

		[TestCase(2)]
		[TestCase(3)]
		public void PhoneSettingsUseTwoReadableColumnsAndExpandOnlyWhenNeeded(int count)
		{
			var row = new ContainerWidget { Bounds = new WidgetBounds(0, 0, 650, 120) };
			for (var i = 0; i < count; i++)
			{
				var column = new ContainerWidget { Bounds = new WidgetBounds(i * 210, 0, 200, 0) };
				column.AddChild(new SliderWidget { Bounds = new WidgetBounds(0, 36, 200, 48) });
				row.AddChild(column);
			}

			var layout = IosSettingsLayout.ForViewport(true, 844, 390);
			typeof(SettingsLogic).GetMethod("ReflowIosVisibleColumns", BindingFlags.Static | BindingFlags.NonPublic)!
				.Invoke(null, new object[] { row, layout });
			var columns = row.Children;
			Assert.That(columns[0].Bounds.Width, Is.GreaterThanOrEqualTo(280));
			Assert.That(columns[1].Bounds.Width, Is.GreaterThanOrEqualTo(280));
			Assert.That(columns[0].Bounds.Y, Is.EqualTo(columns[1].Bounds.Y));
			Assert.That(columns[0].Bounds.Right, Is.LessThanOrEqualTo(columns[1].Bounds.X));
			if (count == 3)
				Assert.That(columns[2].Bounds.Y, Is.GreaterThan(columns[0].Bounds.Y));
			Assert.That(row.Bounds.Height, Is.GreaterThanOrEqualTo(
				columns[^1].Bounds.Y + columns[^1].Children[0].Bounds.Bottom));
		}

		[Test]
		public void DesktopRowsGrowToReadableTargetsWithoutChangingControlValues()
		{
			var row = new ContainerWidget { Bounds = new WidgetBounds(0, 0, 650, 50) };
			var slider = new SliderWidget { Bounds = new WidgetBounds(10, 25, 300, 20), Value = .37f };
			row.AddChild(slider);
			var original = new System.Collections.Generic.Dictionary<Widget, WidgetBounds>
			{
				{ row, row.Bounds }, { slider, slider.Bounds }
			};
			DesktopSettingsLayout.ScaleRowFromOriginal(row, widget => original[widget], 1.6);
			Assert.That(slider.Bounds.Height, Is.GreaterThanOrEqualTo(32));
			Assert.That(row.Bounds.Height, Is.GreaterThanOrEqualTo(slider.Bounds.Bottom));
			Assert.That(slider.Value, Is.EqualTo(.37f));
			Assert.That(slider.UseTouchStepControls, Is.False);
		}

		[Test]
		public void TabletNavigationFitsTheShellNavigationRail()
		{
			var layout = IosSettingsLayout.ForViewport(true, 1180, 820);
			Assert.That(layout.Tabs.Left, Is.GreaterThanOrEqualTo(layout.Window.Left + layout.Window.Width * .035));
			Assert.That(layout.Tabs.Right, Is.LessThanOrEqualTo(layout.Window.Left + layout.Window.Width * .19));
			Assert.That(layout.Content.Left, Is.GreaterThanOrEqualTo(layout.Window.Left + layout.Window.Width * .20));
			Assert.That(layout.Content.Right, Is.LessThanOrEqualTo(layout.Window.Left + layout.Window.Width * .96));
		}

		[TestCase(null, false, false)]
		[TestCase("", false, false)]
		[TestCase("yes", false, false)]
		[TestCase("phone", true, true)]
		[TestCase("tablet", true, false)]
		public void PreviewIsExplicitAndUsesTheRequestedNativeDevice(string value, bool enabled, bool phone)
		{
			var method = typeof(IosSettingsLayout).GetMethod("ForPreview", BindingFlags.Static | BindingFlags.Public);
			Assert.That(method, Is.Not.Null, "An opt-in settings-only preview policy is required.");
			var layout = (IosSettingsLayout)method!.Invoke(null, new object[] { value, new Size(1558, 720), MenuThemeMode.SovietMetal });
			Assert.That(layout.Enabled, Is.EqualTo(enabled));
			Assert.That(layout.IsPhone, Is.EqualTo(phone));
			if (enabled)
				Assert.That(layout.MinimumTarget / layout.LogicalPerPoint, Is.GreaterThanOrEqualTo(phone ? 36 : 48));
		}
	}
}

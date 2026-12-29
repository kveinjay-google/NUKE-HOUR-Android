using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	// Presentation only: keep the original widgets, preferences, callbacks and visibility predicates.
	public sealed class AndroidSettingsGridLayout : ILayout
	{
		readonly ScrollPanelWidget scroll;
		IosSettingsLayout metrics;
		readonly List<(Widget Header, Widget[] Cells, int MaxColumns)> groups = new();

		AndroidSettingsGridLayout(ScrollPanelWidget scroll, string panel, IosSettingsLayout metrics)
		{
			this.scroll = scroll;
			this.metrics = metrics;
			var originals = scroll.Children.ToArray();
			var labelTemplate = Descendants(scroll).OfType<LabelWidget>().FirstOrDefault();
			void Caption(string id, string zh, string en)
			{
				var cell = scroll.GetOrNull(id);
				if (cell == null || labelTemplate == null || cell.Children.OfType<LabelWidget>().Any()) return;
				var label = (LabelWidget)labelTemplate.Clone();
				label.Id = "ANDROID_CAPTION_" + id;
				label.GetText = () => FluentProvider.CurrentLanguage.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? zh : en;
				label.IsVisible = () => true;
				cell.AddChild(label);
			}
			Caption("UI_STYLE_CONTAINER", "界面风格", "Interface style");
			Caption("FRAME_LIMIT_SLIDER_CONTAINER", "帧率上限", "Maximum frame rate");

			void Group(string zh, string en, int maxColumns, params string[] ids)
			{
				var cells = ids.Select(id => scroll.GetOrNull(id)).Where(w => w != null).Distinct().ToArray();
				if (cells.Length == 0) return;
				Widget header = null;
				if (labelTemplate != null && zh != null)
				{
					var label = (LabelWidget)labelTemplate.Clone();
					label.Id = "ANDROID_GROUP_" + groups.Count;
					label.GetText = () => FluentProvider.CurrentLanguage.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? zh : en;
					label.Font = Platform.IsAndroid ? "AndroidSettingsBold" : "IosBold";
					label.Align = TextAlign.Left;
					label.IsVisible = () => cells.Any(c => c.IsVisible() && c.Children.Any(w => w.IsVisible()));
					var section = new AndroidSettingsSectionWidget();
					section.IsVisible = label.IsVisible;
					section.AddChild(label);
					header = section;
				}
				groups.Add((header, cells, maxColumns));
			}

			switch (panel)
			{
				case "DISPLAY_PANEL":
					Group("显示与视野", "View and interface", 4, "SCREEN_ORIENTATION_CONTAINER", "BATTLEFIELD_CAMERA_DROPDOWN_CONTAINER", "TARGET_LINES_DROPDOWN_CONTAINER", "UI_SCALE_DROPDOWN_CONTAINER", "STATUS_BAR_DROPDOWN_CONTAINER");
					Group("战场提示", "Battlefield indicators", 4, "CURSORDOUBLE_CHECKBOX_CONTAINER", "PLAYER_STANCE_COLORS_CHECKBOX_CONTAINER", "UI_FEEDBACK_CHECKBOX_CONTAINER", "TRANSIENTS_CHECKBOX_CONTAINER", "FOG_OVERLAY_CHECKBOX_CONTAINER", "PAUSE_SHELLMAP_CHECKBOX_CONTAINER", "HIDE_REPLAY_CHAT_CHECKBOX_CONTAINER");
					Group("语言与画面", "Language and graphics", 4, "LANGUAGE_DROPDOWN_CONTAINER", "UI_STYLE_CONTAINER", "FRAME_LIMIT_CHECKBOX_CONTAINER", "FRAME_LIMIT_SLIDER_CONTAINER", "VSYNC_CHECKBOX_CONTAINER", "FRAME_LIMIT_GAMESPEED_CHECKBOX_CONTAINER");
					Group("玩家资料", "Player profile", 2, "PLAYER_CONTAINER", "PLAYERCOLOR_CONTAINER");
					Group(null, null, 1, "RESTART_REQUIRED_CONTAINER");
					break;
				case "AUDIO_PANEL":
					Group(null, null, 1, "NO_AUDIO_DEVICE_CONTAINER");
					Group("音量", "Volume", 3, "SOUND_VOLUME_CONTAINER", "MUSIC_VOLUME_CONTAINER", "VIDEO_VOLUME_CONTAINER");
					Group("播放行为", "Playback", 3, "MUTE_SOUND_CONTAINER", "MUTE_BACKGROUND_MUSIC_CONTAINER", "CASH_TICKS_CONTAINER");
					Group("音频设备", "Audio device", 1, "AUDIO_DEVICE_CONTAINER");
					Group(null, null, 1, "RESTART_REQUIRED_CONTAINER");
					break;
				case "INPUT_PANEL":
					Group("触控布局", "Touch layout", 3, "TOUCH_JOYSTICK_SIZE_CONTAINER", "TOUCH_PRODUCTION_LAYOUT_CONTAINER", "TOUCH_PRODUCTION_CANCEL_CONTAINER");
					Group("操作速度", "Control speeds", 3, "SCROLLSPEED_SLIDER_CONTAINER", "ZOOMSPEED_SLIDER_CONTAINER", "UI_SCROLLSPEED_SLIDER_CONTAINER");
					break;
				case "ADVANCED_PANEL":
					Group("资源与录像", "Resources and replays", 3, "RESOURCE_ROW", "UPDATE_ROW", "REPLAY_RECORDING_ROW");
					Group("网络", "Network", 3, "NAT_DISCOVERY_CONTAINER");
					Group("诊断", "Diagnostics", 3, "PERFTEXT_CHECKBOX_CONTAINER");
					break;
				case "AI_PANEL":
					Group(null, null, 2, "AI_STATUS_ROW", "AI_BONUSES_ROW");
					Group("难度预设", "Difficulty presets", 2, "AI_PRESET_ROW", "AI_CREATE_ROW");
					Group(null, null, 3, "AI_EDIT_ROW", "AI_DEFAULT_ROW", "AI_DELETE_ROW");
					Group("自定义难度", "Custom difficulty", 2, "AI_NAME_ROW", "AI_STYLE_ROW");
					Group("作战参数", "Combat parameters", 3, "AI_INTERVAL_ROW", "AI_WAVE_ROW", "AI_EXPANSION_ROW", "AI_INCOME_ROW", "AI_SPEED_ROW");
					Group(null, null, 3, "AI_SAVE_ROW", "AI_CANCEL_ROW", "AI_RESET_ROW");
					Group(null, null, 1, "AI_NOTE_ROW");
					break;
			}

			var selected = groups.SelectMany(g => g.Cells).ToHashSet();
			foreach (var cell in selected) cell.Parent?.Children.Remove(cell);
			scroll.Children.Clear();
			foreach (var group in groups)
			{
				if (group.Header != null) scroll.AddChild(group.Header);
				foreach (var cell in group.Cells) scroll.AddChild(cell);
			}

			// Preserve future/unmapped options instead of silently dropping them.
			foreach (var row in originals.Where(r => !selected.Contains(r) && r is ContainerWidget && r.Children.Count > 0))
			{
				scroll.AddChild(row);
				groups.Add((null, new[] { row }, 1));
			}
		}

		public static void Apply(ScrollPanelWidget scroll, string panel, IosSettingsLayout metrics)
		{
			var grid = scroll.Layout as AndroidSettingsGridLayout ?? new AndroidSettingsGridLayout(scroll, panel, metrics);
			grid.metrics = metrics;
			scroll.Layout = grid;
			grid.AdjustChildren();
		}

		public static int ColumnCount(int width, int gap, int minimumWidth, int maximum) =>
			Math.Clamp((Math.Max(1, width) + Math.Max(0, gap)) / Math.Max(1, minimumWidth + Math.Max(0, gap)), 1, Math.Clamp(maximum, 1, 4));

		public void AdjustChild(Widget child) => AdjustChildren();

		public void AdjustChildren()
		{
			var inset = metrics.Scale(8);
			var gap = metrics.Scale(10);
			var width = Math.Max(1, scroll.Bounds.Width - scroll.ScrollbarWidth - 2 * inset);
			var y = scroll.TopBottomSpacing;
			foreach (var group in groups)
			{
				var cells = group.Cells.Where(c => c.IsVisible() && c.Children.Any(w => w.IsVisible())).ToArray();
				if (cells.Length == 0) continue;
				if (group.Header != null)
				{
					group.Header.Bounds = new WidgetBounds(inset, y, width, metrics.Scale(26));
					group.Header.Children[0].Bounds = new WidgetBounds(0, 0, width, metrics.Scale(22));
					y += group.Header.Bounds.Height + metrics.Scale(4);
				}
				var columns = ColumnCount(width, gap, metrics.Scale(190), group.MaxColumns);
				for (var first = 0; first < cells.Length; first += columns)
				{
					var count = Math.Min(columns, cells.Length - first);
					var height = 0;
					for (var i = 0; i < count; i++)
					{
						var cell = cells[first + i];
						var bounds = IosSettingsVisibilityPolicy.ColumnBounds(width, columns, i, 0, gap);
						LayoutCell(cell, bounds.Width, metrics);
						cell.Bounds.X = inset + bounds.X;
						cell.Bounds.Y = y;
						height = Math.Max(height, cell.Bounds.Height);
					}
					// Align a standalone action with the adjacent labelled picker, not its title.
					var batch = cells.Skip(first).Take(count).ToArray();
					if (batch.Any(c => c.Children.OfType<LabelWidget>().Any(l => l.IsVisible()) &&
						c.Children.Any(w => w is DropDownButtonWidget || w is TextFieldWidget)))
						foreach (var cell in batch.Where(c => c.Children.Count == 1 && c.Children[0] is ButtonWidget && c.Children[0] is not CheckboxWidget))
						{
							cell.Children[0].Bounds.Y = height - cell.Children[0].Bounds.Height;
							cell.Bounds.Height = height;
						}
					y += height + gap;
				}
				y += metrics.Scale(4);
			}
			scroll.ContentHeight = y + scroll.TopBottomSpacing;
		}

		public static void LayoutCell(Widget cell, int width, IosSettingsLayout metrics)
		{
			var labels = cell.Children.OfType<LabelWidget>().Where(c => c.IsVisible()).ToArray();
			var controls = cell.Children.Where(c => c.IsVisible() && (c is ButtonWidget || c is SliderWidget || c is TextFieldWidget)).ToArray();
			var gap = metrics.Scale(4);
			var value = labels.FirstOrDefault(l => l.Id?.EndsWith("_VALUE", StringComparison.Ordinal) == true);
			var checkbox = controls.OfType<CheckboxWidget>().FirstOrDefault();
			var labelY = checkbox == null ? 0 : metrics.MinimumTarget + gap;
			var labelHeight = 0;
			foreach (var label in labels)
			{
				label.Font = Platform.IsAndroid ? (label == value ? "AndroidSettingsBold" : "AndroidSettingsRegular") : label == value ? "IosBold" : "IosRegular";
				label.Align = label == value ? TextAlign.Right : TextAlign.Left;
				label.WordWrap = true;
				var valueWidth = Math.Min(width / 3, metrics.Scale(58));
				var labelWidth = label == value ? valueWidth : value == null ? width : width - valueWidth - gap;
				var height = metrics.Scale(24);
				if (Game.Renderer != null && label.GetText != null)
					height = Math.Max(height, Game.Renderer.Fonts[label.Font].Measure(WidgetUtils.WrapText(label.GetText(), labelWidth, Game.Renderer.Fonts[label.Font])).Y);
				label.Bounds = new WidgetBounds(label == value ? width - valueWidth : 0, labelY, labelWidth, height);
				labelHeight = Math.Max(labelHeight, height);
			}
			var y = checkbox != null ? 0 : labels.Length == 0 ? 0 : labelHeight + gap;
			foreach (var control in controls)
			{
				control.Bounds = new WidgetBounds(0, y, width, metrics.MinimumTarget);
				if (control is ButtonWidget button)
				{
					button.Font = Platform.IsAndroid ? "AndroidSettingsRegular" : "IosRegular";
					if (Platform.IsAndroid && button is not CheckboxWidget && Game.Renderer != null && button.GetText != null)
					{
						button.TextWrapPadding = metrics.Scale(16);
						control.Bounds.Height = Math.Max(metrics.MinimumTarget, Game.Renderer.Fonts[button.Font].Measure(button.GetDisplayText()).Y + metrics.Scale(8));
					}
				}
				if (control is CheckboxWidget check)
				{
					check.CompactWrappedLabel = true;
					check.CompactGlyphSize = metrics.Scale(24);
					if (Game.Renderer != null && check.GetText != null)
					{
						var font = Game.Renderer.Fonts[check.Font];
						var textWidth = Math.Max(1, width - metrics.Scale(32));
						control.Bounds.Height = Math.Max(metrics.MinimumTarget, font.Measure(WidgetUtils.WrapText(check.GetText(), textWidth, font)).Y + gap);
					}
				}
				if (control is TextFieldWidget field) field.Font = Platform.IsAndroid ? "AndroidSettingsRegular" : "IosRegular";
				if (control is SliderWidget slider) { slider.UseTouchStepControls = true; slider.TouchFont = Platform.IsAndroid ? "AndroidSettingsBold" : "IosBold"; }
				var swatch = control.GetOrNull("COLORBLOCK");
				if (swatch != null) swatch.Bounds = new WidgetBounds(metrics.Scale(5), metrics.Scale(6), Math.Max(1, width - metrics.Scale(35)), metrics.MinimumTarget - metrics.Scale(12));
				y += control.Bounds.Height + gap;
			}
			if (checkbox != null && labels.Length > 0)
			{
				foreach (var label in labels) label.Bounds.Y = y;
				y += labelHeight + gap;
			}
			// Unmapped composite controls retain all children and are stacked safely.
			foreach (var child in cell.Children.Where(c => c.IsVisible() && c is ContainerWidget))
			{
				LayoutCell(child, width, metrics);
				child.Bounds.Y = y;
				y += child.Bounds.Height + gap;
			}
			cell.Bounds = new WidgetBounds(0, 0, width, Math.Max(labelHeight, y == 0 ? 0 : y - gap));
		}

		static IEnumerable<Widget> Descendants(Widget widget)
		{
			foreach (var child in widget.Children)
			{
				yield return child;
				foreach (var descendant in Descendants(child)) yield return descendant;
			}
		}
	}
}

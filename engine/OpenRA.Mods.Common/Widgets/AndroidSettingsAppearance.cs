using System;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets
{
	// Clean metal controls complement the existing game navigation artwork without new raster allocations.
	public static class AndroidSettingsAppearance
	{
		public static bool TryDraw(string name, Rectangle bounds)
		{
			if (name == null || !name.StartsWith("nh-settings-", StringComparison.Ordinal)) return false;
			// Hidden/collapsed layout passes must not issue GPU commands.
			if (bounds.Width <= 0 || bounds.Height <= 0) return true;
			var surface = name.Contains("surface", StringComparison.Ordinal);
			var active = name.Contains("pressed", StringComparison.Ordinal) || name.Contains("highlighted", StringComparison.Ordinal);
			var disabled = name.Contains("disabled", StringComparison.Ordinal);
			var hover = name.Contains("hover", StringComparison.Ordinal);
			var fill = Color.FromArgb(255, 39, 45, 51);
			var edge = active || hover ? Color.FromArgb(255, 225, 182, 100) : disabled ? Color.FromArgb(255, 69, 75, 81) : Color.FromArgb(255, 132, 143, 151);
			WidgetUtils.FillRectWithColor(bounds, surface ? fill : edge);
			if (!surface && bounds.Width > 4 && bounds.Height > 4)
			{
				var inside = new Rectangle(bounds.X + 2, bounds.Y + 2, bounds.Width - 4, bounds.Height - 4);
				// Six broad tones give a restrained metal bevel without noisy weathering.
				for (var band = 0; band < 6; band++)
				{
					var top = inside.Y + inside.Height * band / 6;
					var bottom = inside.Y + inside.Height * (band + 1) / 6;
					var color = active ? Color.FromArgb(255, 135 - band * 5, 48 - band * 2, 43 - band * 2) :
						disabled ? Color.FromArgb(255, 51, 56, 61) : Color.FromArgb(255, 74 - band * 4, 83 - band * 4, 91 - band * 4);
					WidgetUtils.FillRectWithColor(new Rectangle(inside.X, top, inside.Width, bottom - top), color);
				}
				WidgetUtils.FillRectWithColor(new Rectangle(inside.X, inside.Y, inside.Width, 1), Color.FromArgb(255, 162, 172, 178));
			}
			return true;
		}

		public static void ApplyFont(Widget widget)
		{
			if (widget is LabelWidget label)
			{
				label.Font = label.Font?.Contains("Bold", StringComparison.Ordinal) == true ? "AndroidSettingsBold" : "AndroidSettingsRegular";
				label.Contrast = false; label.Shadow = false;
				label.GetColor = () => Color.FromArgb(255, 223, 231, 239);
			}
			else if (widget is ButtonWidget button)
			{
				button.Font = "AndroidSettingsRegular";
				button.Contrast = false; button.Shadow = false;
			}
			else if (widget is TextFieldWidget field) field.Font = "AndroidSettingsRegular";
			else if (widget is HotkeyEntryWidget hotkey) hotkey.Font = "AndroidSettingsRegular";
		}

		public static void Apply(Widget widget)
		{
			ApplyFont(widget);
			if (widget is CheckboxWidget check) check.Background = "nh-settings-control";
			else if (widget is ButtonWidget button)
			{
				button.Background = "nh-settings-control";
				button.StretchBackground = false;
				button.VisualHeight = 0;
				button.WrapTextToBounds = true;
				button.GetColor = () => Color.FromArgb(255, 243, 246, 249);
				button.GetColorDisabled = () => Color.FromArgb(255, 151, 169, 185);
			}
			else if (widget is TextFieldWidget field) field.Background = "nh-settings-control";
			else if (widget is HotkeyEntryWidget hotkey) hotkey.Background = "nh-settings-control";
			else if (widget is SliderWidget slider) { slider.TouchBackground = "nh-settings-control"; slider.TouchFont = "AndroidSettingsBold"; }
			else if (widget is ScrollPanelWidget scroll) { scroll.Background = "nh-settings-surface"; scroll.ScrollBarBackground = "nh-settings-surface"; }
			else if (widget is BackgroundWidget background) background.Background = "nh-settings-surface";
			foreach (var child in widget.Children) Apply(child);
		}
	}

	public sealed class AndroidSettingsSectionWidget : ContainerWidget
	{
		public override void Draw()
		{
			var rect = RenderBounds;
			WidgetUtils.FillRectWithColor(new Rectangle(rect.X, rect.Bottom - 2, rect.Width, 2), Color.FromArgb(255, 125, 115, 88));
		}
	}
}

using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.RA2.Widgets;
using OpenRA.Widgets;

namespace OpenRA.Test
{
	public partial class GuardianGiRuntimeTest
	{
		[Test]
		public void CustomKeyboardBindingsSurviveReloadAndResetThroughHotkeyManager()
		{
			var path = System.IO.Path.Combine(directory, "gi-test");
			System.IO.File.WriteAllText(System.IO.Path.Combine(path, "hotkeys.yaml"), "Deploy: D\nStop: S\n");
			System.IO.File.AppendAllText(System.IO.Path.Combine(path, "mod.yaml"), "Hotkeys:\n\ttest|hotkeys.yaml\n");
			using var manifest = new Manifest("gi-test", new OpenRA.FileSystem.Folder(path));
			var saved = new Dictionary<string, Hotkey>();
			var manager = new HotkeyManager(mod.DefaultFileSystem, saved, manifest);
			var live = manager["Deploy"];
			Assert.That(live.GetValue(), Is.EqualTo(new Hotkey(Keycode.D, Modifiers.None)));
			var custom = new Hotkey(Keycode.J, Modifiers.Ctrl);
			manager.Set("Deploy", custom);
			Assert.That(live.GetValue(), Is.EqualTo(custom));
			var reloaded = new HotkeyManager(mod.DefaultFileSystem, new Dictionary<string, Hotkey>(saved), manifest);
			Assert.That(reloaded["Deploy"].GetValue(), Is.EqualTo(custom));
			manager.Set("Deploy", Hotkey.Invalid);
			Assert.That(live.GetValue().IsValid(), Is.False);
			Assert.That(new HotkeyManager(mod.DefaultFileSystem, saved, manifest)["Deploy"].GetValue().IsValid(), Is.False);
			manager.Set("Deploy", new Hotkey(Keycode.D, Modifiers.None));
			Assert.That(saved.ContainsKey("Deploy"), Is.False);
			Assert.That(live.GetValue(), Is.EqualTo(new Hotkey(Keycode.D, Modifiers.None)));
		}

		[TestCase("DEPLOY", true, true)]
		[TestCase("DEPLOY", true, false)]
		[TestCase("DEPLOY", false, false)]
		[TestCase("ATTACK_MOVE", true, false)]
		[TestCase("ATTACK_MOVE", false, false)]
		[TestCase("FORCE_MOVE", false, false)]
		[TestCase("FORCE_ATTACK", false, false)]
		[TestCase("SCATTER", true, false)]
		[TestCase("SCATTER", false, false)]
		[TestCase("GUARD", false, false)]
		[TestCase("SELL", true, false)]
		[TestCase("SELL", false, false)]
		[TestCase("DEPLOY", false, false, false)]
		[TestCase("STOP", false, false, false)]
		[TestCase("SCATTER", false, false, false)]
		[TestCase("GUARD", false, false, false)]
		[TestCase("SELL", false, false, false)]
		[TestCase("ATTACK_MOVE", false, false, false)]
		public void CommandHotkeyWorksWithHiddenControls(string command, bool barVisible, bool buttonVisible, bool initialized = true)
		{
			System.IO.File.AppendAllText(System.IO.Path.Combine(directory, "gi-test", "metrics.yaml"),
				"\tButtonDepth: 0\n\tButtonFont: Regular\n\tButtonTextColor: FFFFFF\n\tButtonTextColorDisabled: 777777\n\tButtonTextContrast: false\n\tButtonTextShadow: false\n\tButtonTextContrastColorDark: 000000\n\tButtonTextContrastColorLight: FFFFFF\n\tButtonTextContrastRadius: 1\n\tButtonCursor: default\n\tClickSound:\n\tClickDisabledSound:\n");
			ChromeMetrics.Initialize(mod);
			var bar = new CustomCommandBarWidget(world) { IsVisible = () => barVisible };
			var slots = new ContainerWidget { Id = "COMMAND_SLOTS", IsVisible = () => buttonVisible };
			bar.AddChild(slots);
			var calls = 0;
			var key = command switch
			{
				"ATTACK_MOVE" => Keycode.U,
				"SCATTER" => Keycode.X,
				"GUARD" => Keycode.G,
				"SELL" => Keycode.L,
				"STOP" => Keycode.S,
				_ => Keycode.D
			};
			var binding = new Hotkey(key, Modifiers.None);
			var button = new ButtonWidget(mod)
			{
				Id = command, DisableKeySound = true, DisableKeyRepeat = true,
				Key = (HotkeyReference)System.Activator.CreateInstance(typeof(HotkeyReference),
					BindingFlags.Instance | BindingFlags.NonPublic, null,
					new object[] { (System.Func<Hotkey>)(() => binding) }, null),
				IsVisible = () => buttonVisible,
				OnKeyPress = _ => calls++
			};
			slots.AddChild(button);
			var buttons = (Dictionary<string, ButtonWidget>)typeof(CustomCommandBarWidget)
				.GetField("buttons", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(bar);
			if (initialized)
				buttons.Add(command, button);
			var input = new KeyInput { Key = key, Event = KeyInputEvent.Down };
			Assert.That(bar.HandleKeyPressOuter(input), Is.True);
			Assert.That(calls, Is.EqualTo(1), "Must route once, even when the visible button already handled it.");
			binding = new Hotkey(Keycode.J, Modifiers.Ctrl);
			Assert.That(bar.HandleKeyPressOuter(input), Is.False, "Old binding must stop immediately after remapping.");
			input.Key = Keycode.J;
			input.Modifiers = Modifiers.Ctrl;
			Assert.That(bar.HandleKeyPressOuter(input), Is.True);
			Assert.That(calls, Is.EqualTo(2));
			binding = Hotkey.Invalid;
			Assert.That(bar.HandleKeyPressOuter(input), Is.False, "Clearing a binding must disable it.");
			binding = new Hotkey(key, Modifiers.None);
			input.Key = key;
			input.Modifiers = Modifiers.None;
			input.IsRepeat = true;
			Assert.That(bar.HandleKeyPressOuter(input), Is.False);
			Assert.That(calls, Is.EqualTo(2));
			input.IsRepeat = false;
			button.IsDisabled = () => true;
			bar.HandleKeyPressOuter(input);
			Assert.That(calls, Is.EqualTo(2));
			button.IsDisabled = () => false;
			input.Key = Keycode.F;
			Assert.That(bar.HandleKeyPressOuter(input), Is.False);
			input.Key = key;
			input.Event = KeyInputEvent.Up;
			Assert.That(bar.HandleKeyPressOuter(input), Is.False);
		}
	}
}

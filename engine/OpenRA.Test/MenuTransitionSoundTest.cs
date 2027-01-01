using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using OpenRA.Widgets;

namespace OpenRA.Test
{
	[TestFixture, NonParallelizable]
	public sealed class MenuTransitionSoundTest
	{
		[TestCase("MenuOpen", "MenuClose")]
		[TestCase("MenuClose", "MenuClose")]
		[TestCase("MenuTab", null)]
		public void StartMenuUsesTheSecondTransitionSound(string notification, string expected)
		{
			var method = typeof(Ui).GetMethod("MenuSoundFollowUp", BindingFlags.Static | BindingFlags.NonPublic);
			Assert.That(method.Invoke(null, new object[] { notification }), Is.EqualTo(expected));
		}

		[TestCase("StartupPrompts", "Main", false)]
		[TestCase("None", "Main", false)]
		[TestCase("Main", "Singleplayer", true)]
		[TestCase("Singleplayer", "Main", true)]
		[TestCase("Main", "Main", false)]
		[TestCase("Main", "None", false)]
		public void InitialMenuDisplayIsSilent(string previous, string next, bool expected)
		{
			var logic = typeof(OpenRA.Mods.Common.Widgets.Logic.MainMenuLogic);
			var menuType = logic.GetNestedType("MenuType", BindingFlags.NonPublic);
			var method = logic.GetMethod("ShouldPlayMenuTransition", BindingFlags.Static | BindingFlags.NonPublic);
			Assert.That(method.Invoke(null, new[] { Enum.Parse(menuType, previous), Enum.Parse(menuType, next) }), Is.EqualTo(expected));
		}

		[TestCase("SETTINGS_PANEL", false, "MenuOpen")]
		[TestCase("SETTINGS_PANEL", true, "MenuClose")]
		[TestCase("MAPCHOOSER_PANEL", false, "MenuOpen")]
		[TestCase("LOAD_PROGRESS", false, null)]
		[TestCase("MAINMENU", false, null)]
		[TestCase(null, true, null)]
		public void OnlyConfiguredUserMenusPlayTransitionSounds(string id, bool closing, string expected)
		{
			var data = typeof(ChromeMetrics).GetField("data", BindingFlags.Static | BindingFlags.NonPublic);
			var original = data.GetValue(null);
			try
			{
				data.SetValue(null, new Dictionary<string, string>
				{
					["MenuTransitionWindows"] = "SETTINGS_PANEL, MAPCHOOSER_PANEL",
					["MenuOpenSound"] = "MenuOpen",
					["MenuCloseSound"] = "MenuClose"
				});
				var method = typeof(Ui).GetMethod("MenuSoundForWindow", BindingFlags.Static | BindingFlags.NonPublic);
				Assert.That(method, Is.Not.Null);
				Assert.That(method.Invoke(null, new object[] { id, closing }), Is.EqualTo(expected));
				data.SetValue(null, new Dictionary<string, string>());
				Assert.That(method.Invoke(null, new object[] { id, closing }), Is.Null,
					"Other mods and menus without configured sounds retain their existing behavior.");
			}
			finally { data.SetValue(null, original); }
		}
	}
}

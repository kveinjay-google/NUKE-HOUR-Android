#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is
 * made available under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System;
using System.IO;
using NUnit.Framework;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class IosMainMenuQuitPolicyTest
	{
		[Test]
		public void DesktopQuitRequiresConfirmationAndKeepsMobileRecommendations()
		{
			var root = Path.Combine(Ra2TestRules.SourceRoot(), "engine");
			var source = File.ReadAllText(Path.Combine(root,
				"OpenRA.Mods.Common", "Widgets", "Logic", "MainMenuLogic.cs"));
			StringAssert.Contains("title: \"dialog-quit-title\"", source);
			StringAssert.Contains("onConfirm: Game.Exit", source);
			StringAssert.Contains("quitButton.OnClick = OpenGameRecommendationsPanel", source);
			StringAssert.DoesNotContain("quitButton.OnClick = Game.Exit;", source);
		}

		[Test]
		public void IosShowsQuitAndKeepsTheAdaptiveLayoutEnabled()
		{
			var root = Path.Combine(Ra2TestRules.SourceRoot(), "engine");
			var mainMenu = File.ReadAllText(Path.Combine(
				root, "OpenRA.Mods.Common", "Widgets", "Logic", "MainMenuLogic.cs"));

			StringAssert.Contains("quitButton.Visible = true;", mainMenu);
			StringAssert.Contains("if (quitButton.Visible)", mainMenu);
			StringAssert.Contains("mainMenuControls.Length >= 4", mainMenu);
		}
	}
}

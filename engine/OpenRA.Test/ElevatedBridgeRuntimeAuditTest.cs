#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using NUnit.Framework;
using OpenRA.Mods.RA2.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class ElevatedBridgeRuntimeAuditTest
	{
		[TestCase(null, WorldType.Regular, false, false, false)]
		[TestCase("", WorldType.Regular, false, false, false)]
		[TestCase("0", WorldType.Regular, false, false, false)]
		[TestCase("true", WorldType.Regular, false, false, false)]
		[TestCase("1", WorldType.Regular, false, false, true)]
		[TestCase("1", WorldType.Regular, true, false, false)]
		[TestCase("1", WorldType.Regular, false, true, false)]
		[TestCase("1", WorldType.Shellmap, false, false, false)]
		[TestCase("1", WorldType.Editor, false, false, false)]
		public void RequiresExplicitIsolatedRegularWorld(string requested, WorldType type, bool multiplayer, bool replay, bool expected)
		{
			Assert.That(ElevatedBridgeRuntimeAudit.ShouldStart(requested, type, multiplayer, replay), Is.EqualTo(expected));
		}

		[TestCase(null, PlatformType.OSX, false)]
		[TestCase("1", PlatformType.OSX, true)]
		[TestCase("1", PlatformType.Windows, true)]
		[TestCase("1", PlatformType.Linux, true)]
		[TestCase("1", PlatformType.iOS, false)]
		[TestCase("1", PlatformType.Unknown, false)]
		[TestCase("true", PlatformType.OSX, false)]
		public void ExitRequiresExplicitDesktopFlag(string requested, PlatformType platform, bool expected)
		{
			Assert.That(ElevatedBridgeRuntimeAudit.ShouldExit(requested, platform), Is.EqualTo(expected));
		}
	}
}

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
using OpenRA.Support;

namespace OpenRA.Test
{
	[TestFixture]
	public class DisplayLinkRenderPolicyTest
	{
		[TestCase(960, 1000, false, true)]
		[TestCase(959, 999, false, true)]
		[TestCase(961, 999, false, false)]
		[TestCase(960, 1001, false, false)]
		[TestCase(960, 1000, true, false)]
		[TestCase(1000, 1000, false, false)]
		public void OnlyPairOverdueLogicWithAnAlreadyDueDraw(int previousLogic, int render, bool forced, bool expected)
		{
			Assert.That(DisplayLinkRenderPolicy.IsLateFrameDue(1000, previousLogic + 40, render, forced), Is.EqualTo(expected));
		}

		[TestCase(true, 100, 101, true)]
		[TestCase(false, 100, 101, false)]
		[TestCase(true, 100, 100, false)]
		[TestCase(true, 100, 102, false)]
		[TestCase(true, 100, 0, false)]
		[TestCase(true, int.MaxValue, int.MinValue, true)]
		public void RequireOneLiveWorldStepAndAnOutstandingDraw(bool pending, int before, int after, bool expected)
		{
			Assert.That(DisplayLinkRenderPolicy.CanPair(pending, before, after), Is.EqualTo(expected));
		}
		[TestCase(27.99, false)]
		[TestCase(28, true)]
		[TestCase(38, true)]
		[TestCase(58, true)]
		[TestCase(58.01, false)]
		[TestCase(double.NaN, false)]
		public void OnlyWakeAfterHeavyRefresh(double work, bool expected)
		{
			Assert.That(DisplayLinkRenderPolicy.IsHeavyRefresh(work), Is.EqualTo(expected));
		}

		[TestCase(1000, 1000, 1000, 40, false, true, true)]
		[TestCase(1000, 750, 950, 40, false, true, true)]
		[TestCase(1000, 749, 950, 40, false, true, false)]
		[TestCase(1000, 1001, 950, 40, false, true, false)]
		[TestCase(1000, 980, 1001, 40, false, true, false)]
		[TestCase(1000, 980, 950, 40, true, true, false)]
		[TestCase(1000, 980, 950, 40, false, false, false)]
		[TestCase(1000, 980, 950, 1, false, true, false)]
		[TestCase(1000, 980, 950, 80, false, true, false)]
		[TestCase(0, -1, 0, 40, false, true, false)]
		[TestCase(0, 0, -1, 40, false, true, false)]
		public void RequireDueLogicAndDraw(int now, int logic, int render, int timestep, bool pending, bool tickDue, bool expected)
		{
			Assert.That(DisplayLinkRenderPolicy.CanWake(now, logic, render, 250, timestep, pending, tickDue), Is.EqualTo(expected));
		}
	}
}

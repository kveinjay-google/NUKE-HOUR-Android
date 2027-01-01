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
using System.Collections.Generic;
using System.Globalization;
using NUnit.Framework;
using OpenRA.Mods.RA2.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class IosHighUnitBenchmarkConfigurationTest
	{
		[Test]
		public void MissingCountDisablesScenario()
		{
			var config = IosHighUnitBenchmarkConfiguration.Parse(_ => null);
			Assert.That(config.Enabled, Is.False);
		}

		[Test]
		public void ParsesSupportedScenarioWithoutLocaleDependencies()
		{
			var values = new Dictionary<string, string>
			{
				["OPENRA_IOS_PERF_COUNT"] = "600",
				["OPENRA_IOS_PERF_STATE"] = "combat",
				["OPENRA_IOS_PERF_CAMERA"] = "empty",
				["OPENRA_IOS_PERF_PAUSED"] = "true",
				["OPENRA_IOS_PERF_UNIT"] = "e1"
			};

			var config = IosHighUnitBenchmarkConfiguration.Parse(
				name => values.TryGetValue(name, out var value) ? value : null);

			Assert.That(config.Enabled, Is.True);
			Assert.That(config.Count, Is.EqualTo(600));
			Assert.That(config.State, Is.EqualTo(IosHighUnitBenchmarkState.Combat));
			Assert.That(config.Camera, Is.EqualTo(IosHighUnitBenchmarkCamera.Empty));
			Assert.That(config.Paused, Is.True);
			Assert.That(config.UnitType, Is.EqualTo("e1"));
		}

		[TestCase(100)]
		[TestCase(300)]
		[TestCase(600)]
		[TestCase(1000)]
		[TestCase(1200)]
		[TestCase(1600)]
		[TestCase(2000)]
		[TestCase(2400)]
		public void AcceptsOnlyExplicitBenchmarkTiers(int count)
		{
			var config = IosHighUnitBenchmarkConfiguration.Parse(
				name => name == "OPENRA_IOS_PERF_COUNT" ? count.ToString(CultureInfo.InvariantCulture) : null);
			Assert.That(config.Enabled, Is.True);
			Assert.That(config.Count, Is.EqualTo(count));
			Assert.That(config.UnitType, Is.EqualTo("e1"));
		}

		[TestCase(WorldType.Regular, false, false, false, true)]
		[TestCase(WorldType.Regular, true, false, false, false)]
		[TestCase(WorldType.Regular, false, true, false, false)]
		[TestCase(WorldType.Regular, false, false, true, false)]
		[TestCase(WorldType.Shellmap, false, false, false, false)]
		[TestCase(WorldType.Editor, false, false, false, false)]
		public void OnlyBenchmarksFreshOfflineGames(WorldType type, bool multiplayer, bool replay, bool loading, bool expected)
		{
			Assert.That(IosHighUnitBenchmarkConfiguration.ShouldStartInWorld(type, multiplayer, replay, loading),
				Is.EqualTo(expected));
		}

		[TestCase(2400)]
		[TestCase(7919)]
		[TestCase(15838)]
		[TestCase(16384)]
		public void HighestTierUsesDistinctCellsEvenWhenMapSizeMatchesStride(int cells)
		{
			var visited = new HashSet<int>();
			for (var i = 0; i < 2400; i++)
			{
				var index = IosHighUnitBenchmarkConfiguration.SpawnCellIndex(i, cells);
				Assert.That(index, Is.InRange(0, cells - 1));
				Assert.That(visited.Add(index), Is.True);
			}
		}

		[TestCase(-1, 2400)]
		[TestCase(0, 0)]
		[TestCase(2400, 2400)]
		public void RejectsOutOfBoundsCells(int index, int cells)
		{
			Assert.Throws<ArgumentOutOfRangeException>(() => IosHighUnitBenchmarkConfiguration.SpawnCellIndex(index, cells));
		}

		[TestCase("-1")]
		[TestCase("0")]
		[TestCase("99")]
		[TestCase("200")]
		[TestCase("1001")]
		[TestCase("1800")]
		[TestCase("2401")]
		[TestCase("2147483647")]
		[TestCase("2147483648")]
		[TestCase("invalid")]
		public void RejectsUnsupportedCounts(string count)
		{
			var config = IosHighUnitBenchmarkConfiguration.Parse(
				name => name == "OPENRA_IOS_PERF_COUNT" ? count : null);

			Assert.That(config.Enabled, Is.False);
		}
	}
}

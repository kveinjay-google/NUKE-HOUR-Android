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
using System.IO;
using System.Reflection;
using NUnit.Framework;
using OpenRA.Mods.RA2.Missions;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class Ra2MissionMapCoordinatesTest
	{
		static string RepositoryRoot()
		{
			var configuredRoot = Environment.GetEnvironmentVariable("NUKEHOUR_SOURCE_ROOT");
			if (!string.IsNullOrEmpty(configuredRoot) && Directory.Exists(Path.Combine(configuredRoot, "OpenRA.Mods.RA2")))
				return configuredRoot;
			var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
			while (directory != null && !Directory.Exists(Path.Combine(directory.FullName, "OpenRA.Mods.RA2")))
				directory = directory.Parent;
			return directory?.FullName ?? throw new InvalidOperationException("Could not locate repository root.");
		}

		[TestCase(71062, 62, 71)]
		[TestCase(14063, 63, 14)]
		[TestCase(58107, 107, 58)]
		public void PackedCoordinatesUseRowThousandsAndColumnRemainder(int encoded, int rx, int ry)
		{
			Assert.That(Ra2MissionMapCoordinates.DecodePacked(encoded), Is.EqualTo(new int2(rx, ry)));
		}

		[TestCase(42, 105, 53, 116)]
		[TestCase(100, 40, 115, 54)]
		[TestCase(54, 54, 102, 6)]
		[TestCase(65, 65, 113, 17)]
		[TestCase(68, 68, 85, 84)]
		public void ChemicalMissileUsesRetailLaunchBoundary(int targetX, int targetY, int launchX, int launchY)
		{
			var full = new Rectangle(0, 0, 100, 75);
			var local = new Rectangle(2, 4, 96, 69);
			Assert.That(Ra2MissionMapCoordinates.ChemicalMissileLaunchCell(new int2(targetX, targetY), full, local),
				Is.EqualTo(new int2(launchX, launchY)));
		}

		[TestCase(50, 36200, -36924)]
		[TestCase(97, 70228, -70952)]
		public void RetailWorldOriginUsesImportedMapWidth(int width, int x, int y)
		{
			Assert.That(Ra2MissionMapCoordinates.RetailWorldOrigin(width), Is.EqualTo(new WPos(x, y, 0)));
		}

		[Test]
		public void FirstMissionTanyaMapsToTheSouthStagingMargin()
		{
			Assert.That(Ra2MissionMapCoordinates.ToMapPosition(62, 108, new int2(50, 64)),
				Is.EqualTo(new MPos(1, 119)));
		}


		[Test]
		public void MayDayFourthOilDerrickRetainsItsAuthoredLocalSizeCell()
		{
			var cell = Ra2MissionMapCoordinates.ToMapPosition(14, 76, new int2(70, 83));
			var bounds = new Rectangle(2, 18, 66, 136);
			Assert.That(cell, Is.EqualTo(new MPos(3, 19)));
			Assert.That(bounds.Contains(cell.U, cell.V), Is.True);
			Assert.That(bounds.Contains(cell.U, cell.V - 2), Is.False,
				"The elevated anchor projects above LocalSize while its building remains partly visible.");
			var importer = File.ReadAllText(Path.Combine(
				RepositoryRoot(), "OpenRA.Mods.RA2", "UtilityCommands", "ImportRA2MapCommand.cs"));
			StringAssert.Contains("if (!mission && !Ra2MissionMapCoordinates.ContainsPlacedCell(map, cell))", importer);
		}


		[Test, NonParallelizable]
		public void ElevatedPlacedAnchorInsideLocalSizeSurvivesProjectedBoundsRejection()
		{
			var fixture = new Ra2CrateRewardTest();
			fixture.SetUp();
			try
			{
				var mod = (ModData)typeof(Ra2CrateRewardTest).GetField("mod", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(fixture);
				var world = (World)typeof(Ra2CrateRewardTest).GetField("world", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(fixture);
				var grid = mod.Manifest.Get<MapGrid>();
				typeof(MapGrid).GetField("MaximumTerrainHeight").SetValue(grid, (byte)2);
				using var map = new Map(mod, world.Map.Rules.TerrainInfo, 70, 166);
				map.SetBounds(new PPos(2, 18), new PPos(67, 153));
				var edge = new CPos(3, 19);
				map.Height[edge] = 2;
				Assert.That(map.Contains(edge), Is.False);
				Assert.That(Ra2MissionMapCoordinates.ContainsPlacedCell(map, edge), Is.True);
				Assert.That(Ra2MissionMapCoordinates.ContainsPlacedCell(map, new CPos(0, 0)), Is.False);
				Assert.That(Ra2MissionMapCoordinates.ContainsPlacedCell(map, new CPos(-1, -1)), Is.False);
				using var source = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(
					"[Structures]\n0=Neutral,COLLECTOR,256,14,76,0\n"));
				var ini = new OpenRA.Mods.Common.FileFormats.IniFile(source);
				var importer = typeof(Ra2MissionMapCoordinates).Assembly.GetType("OpenRA.Mods.RA2.UtilityCommands.ImportRA2MapCommand");
				importer.GetMethod("ReadActors", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null,
					new object[] { map, ini, "Structures", new int2(70, 83), false, null, null, true });
				Assert.That(map.ActorDefinitions, Has.Length.EqualTo(1),
					"The normal importer must retain an elevated edge actor, including strict custom-map imports.");
			}
			finally { fixture.TearDown(); }
		}

		[Test]
		public void MissionActorImportUsesFullTileStorageInsteadOfPlayableBounds()
		{
			var importer = File.ReadAllText(Path.Combine(
				RepositoryRoot(), "OpenRA.Mods.RA2", "UtilityCommands", "ImportRA2MapCommand.cs"));

			StringAssert.Contains("if (mission && !map.Tiles.Contains(cell))", importer);
			StringAssert.DoesNotContain("if (mission && !map.Contains(cell))", importer);
		}
	}
}

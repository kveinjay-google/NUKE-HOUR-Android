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

using System.IO;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.RA2.Content;
using OpenRA.Mods.RA2.Missions;
using OpenRA.Mods.RA2.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class RetailVeinOverlayMetadataTest
	{
		[TestCase(new[] { 0, 2 }, true)]
		[TestCase(new[] { 1, 2 }, false)]
		[TestCase(new[] { 0, 3 }, false)]
		[TestCase(new[] { 0 }, false)]
		public void ExpansionOverlayTailRequiresOnlyReferencedSharedOrdinalsToMatch(int[] indices, bool expected)
		{
			using var baseline = new MemoryStream(Encoding.UTF8.GetBytes("[OverlayTypes]\n10=ORE\n12=VEINS\n"));
			using var expansion = new MemoryStream(Encoding.UTF8.GetBytes("[OverlayTypes]\n10=ore\n12=DUMMYOLD\n19=YRTAIL\n"));
			Assert.That(LegacyMapOverlayCompatibility.UsesExpansionOverlayTail(new IniFile(baseline), new IniFile(expansion), indices),
				Is.EqualTo(expected));
		}

		[TestCase(1, 0, 0, null, true)]
		[TestCase(2, 0, 0, null, false)]
		[TestCase(1, 0, 2, null, false)]
		[TestCase(1, 5, 0, null, false)]
		[TestCase(1, 5, 0, true, true)]
		[TestCase(1, 0, 0, false, false)]
		public void RetailVeinExpansionChecksHeightAndAdjacentCells(int sourceHeight, int slope, int land, bool? isVeins, bool expected)
		{
			var candidate = new CPos(5, 5);
			Assert.That(LegacyMapOverlayCompatibility.AllowsVeinExpansion(sourceHeight, candidate, cell =>
				cell == new CPos(6, 5) ? (land, slope, 0, isVeins) : (0, 0, 0, null)), Is.EqualTo(expected));
		}

		[TestCase(2, 0, null, false)]
		[TestCase(3, 0, null, false)]
		[TestCase(6, 0, null, false)]
		[TestCase(8, 0, null, false)]
		[TestCase(0, 5, null, false)]
		[TestCase(0, 4, false, false)]
		[TestCase(0, 4, true, true)]
		[TestCase(0, 4, null, true)]
		public void RetailVeinCandidateChecksSlopeLandAndOverlay(int land, int slope, bool? isVeins, bool expected)
		{
			Assert.That(LegacyMapOverlayCompatibility.AllowsVeinCandidateCell(land, slope, isVeins), Is.EqualTo(expected));
		}

		[Test]
		public void Action85SetsGrowthFromTheLowByteOfItsSecondParameter()
		{
			var runtime = new RetailCampaignRuntime(new RetailCampaignRuntimeInfo());
			var execute = typeof(RetailCampaignRuntime).GetMethod("ExecuteAction", BindingFlags.Instance | BindingFlags.NonPublic);
			Assert.That(runtime.VeinGrowthEnabled, Is.True);
			foreach (var (parameter, expected) in new[] { ("0", false), ("1", true), ("256", false), ("257", true) })
			{
				var action = new Ra2MissionOperation(85, new[] { "0", parameter }, "");
				execute.Invoke(runtime, new object[] { null, action });
				Assert.That(runtime.VeinGrowthEnabled, Is.EqualTo(expected), parameter);
			}
		}

		[Test]
		public void PreservesVeinSourceAndOriginalStage()
		{
			using var stream = new MemoryStream(new byte[] { 1, 0, 0, 0, 2, 0, 0, 0, 2, 47, 2, 0, 0, 0, 2, 0, 0, 0, 4, 0 });
			var cells = LegacyMapOverlayCompatibility.ReadVeinOverlays(stream, _ => true);
			Assert.That(cells[new CPos(1, 2)], Is.EqualTo(((byte)2, (byte)47)));
			Assert.That(cells[new CPos(2, 2)], Is.EqualTo((LegacyMapOverlayCompatibility.VeinBlockingOverlay, (byte)0)));
		}

		[TestCase(0, 2, false)]
		[TestCase(1, 5, false)]
		[TestCase(4096, 2, false)]
		[TestCase(1, 2, true)]
		public void RejectsInvalidOrDuplicateRecords(int x, int kind, bool duplicate)
		{
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream);
			for (var i = 0; i < (duplicate ? 2 : 1); i++)
			{
				writer.Write(x);
				writer.Write(2);
				writer.Write((byte)kind);
				writer.Write((byte)47);
			}

			stream.Position = 0;
			Assert.Throws<InvalidDataException>(() =>
				LegacyMapOverlayCompatibility.ReadVeinOverlays(stream, cell => cell.X == 1));
		}

		[Test]
		public void RejectsTruncatedMetadata()
		{
			using var stream = new MemoryStream(new byte[9]);
			Assert.Throws<InvalidDataException>(() => LegacyMapOverlayCompatibility.ReadVeinOverlays(stream, _ => true));
		}

		[Test]
		public void RejectsMoreThanOneRetailOverlayPlane()
		{
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream);
			for (var index = 0; index <= 512 * 512; index++)
			{
				writer.Write(index % 512);
				writer.Write(index / 512);
				writer.Write((byte)1);
				writer.Write((byte)0);
			}

			stream.Position = 0;
			var error = Assert.Throws<InvalidDataException>(() =>
				LegacyMapOverlayCompatibility.ReadVeinOverlays(stream, _ => true));
			Assert.That(error.Message, Does.Contain("overlay plane size"));
		}
	}
}

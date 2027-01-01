#region Copyright & License Information
/* Copyright (c) The OpenRA Developers and Contributors. GPL version 3 or later. */
#endregion

using NUnit.Framework;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Network;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class NetworkLatencyLayoutTest
	{
		[TestCase(320, 40)]
		[TestCase(640, 44)]
		[TestCase(1024, 44)]
		public void FiveBrowserColumnsFitWithoutOverlapping(int width, int target)
		{
			var columns = IosMultiplayerBrowserLayout.ServerColumnBounds(width, target);
			Assert.That(columns.Length, Is.EqualTo(5));
			Assert.That(columns[0].X, Is.Zero);
			Assert.That(columns[4].Right, Is.EqualTo(width));
			for (var i = 0; i < columns.Length; i++)
			{
				Assert.That(columns[i].Width, Is.GreaterThanOrEqualTo(target));
				if (i > 0) Assert.That(columns[i].X, Is.EqualTo(columns[i - 1].Right));
			}
		}

		[TestCase(640)]
		[TestCase(1024)]
		public void ServerNameReceivesAtLeastFortyPercentOfReadableTable(int width)
		{
			var columns = IosMultiplayerBrowserLayout.ServerColumnBounds(width, 44);
			Assert.That(columns[0].Width, Is.GreaterThanOrEqualTo(width * 40 / 100));
		}

		[TestCase(240, 260)]
		[TestCase(360, 540)]
		public void OnlineDetailsFitInsidePanelWithSeparateMapRowsAndJoin(int width, int height)
		{
			var policy = IosMenuLayoutPolicy.Create(true, 1280, 720);
			var bounds = IosMultiplayerDetailsLayout.OnlineDetailBounds(width, height, policy);
			Assert.That(bounds[1].Height, Is.GreaterThanOrEqualTo(height / 3));
			for (var i = 0; i < bounds.Length; i++)
			{
				Assert.That(bounds[i].Right, Is.LessThanOrEqualTo(width));
				Assert.That(bounds[i].Bottom, Is.LessThanOrEqualTo(height));
				if (i > 0)
					Assert.That(bounds[i].Y, Is.GreaterThan(bounds[i - 1].Bottom));
			}
		}

		[Test]
		public void LatencyIncludesUnitsAndHiddenOfflineReadingHasNoText()
		{
			Assert.That(LatencyText.Format(new LatencyReading(LatencyState.Available, 73)), Is.EqualTo("73 ms"));
			Assert.That(LatencyText.Format(new LatencyReading(LatencyState.Hidden)), Is.Empty);
		}
	}
}

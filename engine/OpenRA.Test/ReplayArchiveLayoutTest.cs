using System;
using NUnit.Framework;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Primitives;
namespace OpenRA.Test
{
	[TestFixture]
	public class ReplayArchiveLayoutTest
	{
		[Test]
		public void PhoneAndTabletUseNativePointsInsteadOfRenderResolution()
		{
			var pixels = new Size(1688, 780);
			var phone = ReplayArchiveLayout.ForScreen(true, new IosScreenSnapshot(pixels, new Size(844, 390), new IosSafeAreaInsets(47, 0, 47, 21)));
			var tablet = ReplayArchiveLayout.ForScreen(true, new IosScreenSnapshot(pixels, new Size(1180, 820), default));
			Assert.That(phone.IsPhone, Is.True);
			Assert.That(tablet.IsPhone, Is.False);
			Assert.That(phone.Filters, Is.EqualTo(phone.List));
			Assert.That(tablet.Filters, Is.EqualTo(tablet.List));
			Assert.That(phone.Back.Left, Is.EqualTo(98));
			Assert.That(phone.Back.Bottom, Is.LessThanOrEqualTo(738));
			Assert.That(ReplayArchiveLayout.CreateTablet(new Rectangle(0, 0, 1180, 820), 1).RowHeight, Is.EqualTo(56));
		}
		[TestCase(568, 320, 0, 0, 1)]
		[TestCase(812, 375, 44, 21, 1)]
		[TestCase(844, 390, 47, 21, 2)]
		[TestCase(1180, 820, 0, 20, 2)]
		public void ConsoleReplaySearchAndRecordingUseWholeTouchRows(int width, int height, int side, int bottom, int scale)
		{
			var screen = new IosScreenSnapshot(new Size(width * scale, height * scale), new Size(width, height),
				new IosSafeAreaInsets(side, 0, side, bottom));
			var layout = ReplayArchiveLayout.ForConsole(true, screen);
			Assert.That(screen.SafeBounds.Contains(layout.Header), Is.True);
			Assert.That(layout.Header.Contains(layout.Search), Is.True);
			Assert.That(layout.Header.Contains(layout.Recording), Is.True);
			Assert.That(layout.Search.Height, Is.GreaterThanOrEqualTo(screen.LogicalPoints(48)));
			Assert.That(layout.Search.Top, Is.GreaterThan(layout.Back.Bottom));
			Assert.That(layout.Search.Right, Is.LessThan(layout.Recording.Left));
			Assert.That(layout.Recording.Bottom, Is.LessThan(layout.Details.Top));
			Assert.That(layout.List.Height, Is.GreaterThanOrEqualTo(screen.LogicalPoints(140)));
			Assert.That(layout.Details.Bottom, Is.LessThan(layout.Watch.Top));
			Assert.That(screen.SafeBounds.Contains(layout.Watch), Is.True);
		}

		[TestCase(1280, 800, false)]
		[TestCase(1024, 768, false)]
		[TestCase(1920, 1080, false)]
		[TestCase(844, 390, true)]
		[TestCase(932, 430, true)]
		public void RegionsStaySeparatedAndInsideViewport(int w, int h, bool phone)
		{
			var type = typeof(ReplayBrowserLogic).Assembly.GetType("OpenRA.Mods.Common.Widgets.Logic.ReplayArchiveLayout");
			Assert.That(type, Is.Not.Null);
			var layout = type.GetMethod("Create").Invoke(null, new object[] { new Rectangle(0, 0, w, h), phone, 1d });
			Rectangle R(string name) => (Rectangle)type.GetProperty(name).GetValue(layout);
			foreach (var n in new[] { "Header", "Filters", "List", "Details", "Back", "Watch" })
				Assert.That(new Rectangle(0, 0, w, h).Contains(R(n)), Is.True, n);
			Assert.That(R("List").Right, Is.LessThan(R("Details").Left));
			Assert.That(R("Header").Bottom, Is.LessThanOrEqualTo(R("List").Top));
			Assert.That(R("Header").Contains(R("Back")), Is.True, "Back belongs in the reference header");
			Assert.That(R("List").Bottom, Is.LessThan(R("Watch").Top));
			Assert.That(R("Back").Right, Is.LessThan(R("Watch").Left));
			Assert.That(R("Filters"), Is.EqualTo(R("List")));
		}
	}
}

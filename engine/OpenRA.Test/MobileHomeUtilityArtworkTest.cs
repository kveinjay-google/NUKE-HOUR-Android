using NUnit.Framework;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class MobileHomeUtilityArtworkTest
	{
		[TestCase("SETTINGS_BUTTON", 0)]
		[TestCase("THANKS_BUTTON", 1)]
		[TestCase("ABOUT_BUTTON", 2)]
		[TestCase("QUIT_BUTTON", 3)]
		public void PhoneUtilityHitTargetsRemainInsideViewport(string id, int slot)
		{
			var viewport = new Size(2400, 1080);
			foreach (var inset in new[] { 0, 50, 130 })
			{
				var policy = IosMenuLayoutPolicy.Create(true,
					new IosScreenSnapshot(viewport, new Size(1200, 540), new IosSafeAreaInsets(inset, 0, inset, 0)));
				var layout = IosMainMenuLayout.Create(policy);
				var hit = layout.Controls[slot + 3].ToRectangle();

				Assert.That(policy.IsPhone, Is.True);
				Assert.That(hit.Left, Is.GreaterThanOrEqualTo(0), id);
				Assert.That(hit.Top, Is.GreaterThanOrEqualTo(0), id);
				Assert.That(hit.Right, Is.LessThanOrEqualTo(viewport.Width), id);
				Assert.That(hit.Bottom, Is.LessThanOrEqualTo(viewport.Height), id);
				Assert.That(hit.Width, Is.GreaterThan(0), id);
				Assert.That(hit.Height, Is.GreaterThan(0), id);
			}
		}

		[TestCase(false, 1200, 540)]
		[TestCase(true, 1024, 768)]
		public void TabletAndDesktopRetainNonPhoneLayout(bool mobile, int nativeWidth, int nativeHeight)
		{
			var policy = IosMenuLayoutPolicy.Create(mobile,
				new IosScreenSnapshot(new Size(2400, 1080), new Size(nativeWidth, nativeHeight), default));
			Assert.That(policy.IsPhone, Is.False);
		}
	}
}

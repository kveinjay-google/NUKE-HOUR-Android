using NUnit.Framework;
using OpenRA.Mods.RA2.Widgets;
using OpenRA.Widgets;

namespace OpenRA.Test
{
	[TestFixture]
	public class MenuPageContinuityTest
	{
		[Test]
		public void VideoContinuesInSingleplayerAndStopsWhenLeavingMenus()
		{
			var root = new ContainerWidget();
			var home = new ContainerWidget { Id = "MAIN_MENU" };
			var single = new ContainerWidget { Id = "SINGLEPLAYER_MENU" };
			var video = new MenuVideoBackgroundWidget();
			root.AddChild(home); root.AddChild(single); root.AddChild(video);
			home.IsVisible = () => true; single.IsVisible = () => false;
			Assert.That(video.ShouldPlayVideo, Is.True);
			home.IsVisible = () => false; single.IsVisible = () => true;
			Assert.That(video.ShouldPlayVideo, Is.True, "Entering singleplayer must retain the decoder.");
			single.IsVisible = () => false;
			Assert.That(video.ShouldPlayVideo, Is.False, "Gameplay and unrelated dialogs still release video memory.");
		}
	}
}

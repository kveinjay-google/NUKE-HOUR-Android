using NUnit.Framework;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.Common.Widgets.Logic;
namespace OpenRA.Test
{
	[TestFixture]
	public class ReplayArchiveModalTest
	{
		[TestCase("NUKE HOUR 1.0 (155)", "nukehour-core-sha256-abc", "NUKE HOUR 1.0 (155)")]
		[TestCase(null, "nukehour-core-sha256-abc", null)]
		[TestCase(null, "release-20250330", "release-20250330")]
		public void CompatibilityDialogUsesReadableVersion(string product, string core, string expected) =>
			Assert.That(ReplayCompatibilityPresentation.ReadableVersion(product, core), Is.EqualTo(expected));
		[Test]
		public void InvalidReplayUsesInlineCallbackWithoutOpeningAnotherWindow()
		{
			string message = null;
			Assert.That(ReplayUtils.PromptConfirmReplayCompatibility(null, null,
				showInline: (key, arguments) => message = key), Is.False);
			Assert.That(message, Is.EqualTo("dialog-incompatible-replay.prompt"));
		}
		[Test]
		public void ModalConsumesBackgroundInputAndEscapeOnlyClosesModal()
		{
			var closed = 0;
			var modal = new ReplayArchiveModalWidget { OnDismiss = () => closed++ };
			Assert.That(modal.HandleMouseInput(default), Is.True);
			Assert.That(modal.HandleTextInput("text"), Is.True);
			Assert.That(modal.HandleKeyPress(new KeyInput { Event = KeyInputEvent.Down, Key = Keycode.DELETE }), Is.True);
			Assert.That(closed, Is.Zero);
			Assert.That(modal.HandleKeyPress(new KeyInput { Event = KeyInputEvent.Down, Key = Keycode.ESCAPE }), Is.True);
			Assert.That(closed, Is.EqualTo(1));
		}
	}
}

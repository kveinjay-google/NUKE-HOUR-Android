using NUnit.Framework;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture]
	public class ConnectionDialogLayoutTest
	{
		[TestCase(true, true, "label-local-session-background-expired")]
		[TestCase(true, false, "label-local-session-failed")]
		[TestCase(false, true, "label-connection-failed")]
		[TestCase(false, false, "label-connection-failed")]
		public void LocalFailureReasonRequiresOwnedSessionAndAnActualBackgroundInterruption(bool local, bool interrupted, string expected)
		{
			Assert.That(ConnectionFailedLogic.TransportErrorKey("Connection failed", local, interrupted), Is.EqualTo(expected));
		}

		[TestCase("Failed to connect", "label-connection-failed")]
		[TestCase("Connection failed", "label-connection-failed")]
		[TestCase("Reconnect synchronization failed", "notification-reconnect-synchronization-failed")]
		[TestCase("Specific diagnostic", "Specific diagnostic")]
		[TestCase(null, "label-unknown-error")]
		public void TransportFailuresHaveLocalizedKeysWithoutDiscardingDiagnostics(string message, string expected)
		{
			Assert.That(ConnectionFailedLogic.TransportErrorKey(message), Is.EqualTo(expected));
		}

		[Test]
		public void CompactPasswordDetailsFitErrorLabelAndInput()
		{
			var screen = new IosScreenSnapshot(new Size(568, 320), new Size(568, 320), default);
			var layout = new ConnectionDialogLayout(screen);
			Assert.That(layout.Details.Height, Is.GreaterThanOrEqualTo(28 + 28 + 48 + 2 * layout.Gap));
		}

		[TestCase(OpenRA.Network.ConnectionState.PreConnecting, 0)]
		[TestCase(OpenRA.Network.ConnectionState.Connecting, 0)]
		[TestCase(OpenRA.Network.ConnectionState.Connected, 1)]
		[TestCase(OpenRA.Network.ConnectionState.NotConnected, 0)]
		public void ConnectionProgressDoesNotClaimAdmissionBeforeLobby(OpenRA.Network.ConnectionState state, int expected)
		{
			Assert.That(ConnectionLogic.VisibleProgressStage(state), Is.EqualTo(expected));
		}

		[TestCase(667, 320)]
		[TestCase(812, 375)]
		[TestCase(390, 844)]
		[TestCase(1180, 820)]
		[TestCase(1440, 900)]
		public void FixedFooterStaysInsidePanel(int width, int height)
		{
			var size = new Size(width, height);
			var layout = new ConnectionDialogLayout(new IosScreenSnapshot(size, size, default));
			Assert.That(layout.Panel.X, Is.GreaterThanOrEqualTo(0));
			Assert.That(layout.Panel.Bottom, Is.LessThan(height));
			Assert.That(layout.Panel.Width, Is.LessThanOrEqualTo(680));
			Assert.That(layout.Title.Bottom, Is.LessThan(layout.Details.Y));
			Assert.That(layout.Details.Height, Is.GreaterThan(40));
			Assert.That(layout.Details.Bottom, Is.LessThan(layout.Actions.Y));
			Assert.That(layout.Actions.Height, Is.EqualTo(56));
			Assert.That(layout.Actions.Bottom, Is.LessThan(layout.Panel.Height));
			Assert.That(layout.Actions.Right, Is.LessThan(layout.Panel.Width));
		}

		[TestCase(1624, 750, 812, 375)]
		[TestCase(2360, 1640, 1180, 820)]
		[TestCase(1440, 900, 1440, 900)]
		public void ArtworkConnectionFillsSafeAreaWithoutCompactModal(int width, int height, int nativeWidth, int nativeHeight)
		{
			var screen = new IosScreenSnapshot(new Size(width, height), new Size(nativeWidth, nativeHeight), default);
			var layout = new ConnectionDialogLayout(screen, true, true);
			var border = screen.IsCompactPhone ? screen.LogicalPoints(2) : 0;
			Assert.That(layout.Panel.Width, Is.EqualTo(screen.SafeBounds.Width - 2 * border));
			Assert.That(layout.Panel.Height, Is.EqualTo(screen.SafeBounds.Height - 2 * border));
			Assert.That(layout.Details.X * 2 + layout.Details.Width, Is.EqualTo(layout.Panel.Width).Within(1));
			Assert.That(layout.Details.Bottom, Is.LessThan(layout.Actions.Y));
			Assert.That(layout.Actions.Bottom, Is.LessThan(layout.Panel.Height));
		}

		[Test]
		public void PosterConnectionCentersReadableDetailsBetweenTitleAndActions()
		{
			var screen = new IosScreenSnapshot(new Size(1624, 750), new Size(812, 375), new IosSafeAreaInsets(44, 0, 44, 21));
			var layout = new ConnectionDialogLayout(screen, true, true);
			Assert.That(layout.Details.X * 2 + layout.Details.Width, Is.EqualTo(layout.Panel.Width).Within(1));
			Assert.That(layout.Title.Bottom, Is.LessThan(layout.Details.Y));
			Assert.That(layout.Details.Bottom, Is.LessThan(layout.Actions.Y));
			Assert.That(layout.Details.Width, Is.GreaterThan(screen.LogicalPoints(350)));
		}

		[TestCase(852, 393)]
		[TestCase(1180, 820)]
		[TestCase(1440, 900)]
		public void ConnectingStatusIsCenteredAndCancelDoesNotSpanPage(int width, int height)
		{
			var screen = new IosScreenSnapshot(new Size(width, height), new Size(width, height), default);
			var layout = new ConnectionDialogLayout(screen, true, true);
			Assert.That(layout.Header.Width + 2 * layout.Gap, Is.EqualTo(layout.Panel.Width));
			Assert.That(layout.Title.Y, Is.GreaterThan(layout.Header.Bottom));
			Assert.That(layout.Actions.Width, Is.LessThanOrEqualTo(screen.LogicalPoints(240)));
			Assert.That(layout.Actions.Right, Is.EqualTo(layout.Details.Right));
			Assert.That(layout.Details.Height, Is.LessThanOrEqualTo(screen.LogicalPoints(screen.IsCompactPhone ? 180 : 300)));
			Assert.That(layout.Details.Y, Is.GreaterThanOrEqualTo(layout.Title.Bottom + layout.Gap));
		}

		[Test]
		public void ConnectingUsesCompactPanelWithSafeAreaAndRetinaTargets()
		{
			var screen = new IosScreenSnapshot(new Size(1624, 750), new Size(812, 375), new IosSafeAreaInsets(44, 0, 44, 21));
			var layout = new ConnectionDialogLayout(screen, true);
			Assert.That(layout.Panel.X, Is.GreaterThanOrEqualTo(screen.SafeBounds.Left));
			Assert.That(layout.Panel.Right, Is.LessThanOrEqualTo(screen.SafeBounds.Right));
			Assert.That(layout.Panel.Bottom, Is.LessThanOrEqualTo(screen.SafeBounds.Bottom));
			Assert.That(layout.Panel.Height, Is.EqualTo(screen.LogicalPoints(280)));
			Assert.That(layout.Actions.Height, Is.EqualTo(screen.LogicalPoints(56)));
		}
	}
}

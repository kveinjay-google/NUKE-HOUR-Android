using NUnit.Framework;
using OpenRA.Mods.Common.Server;
using OpenRA.Server;

namespace OpenRA.Test
{
	[TestFixture]
	public class RoomSpectatorPermissionTest
	{
		[TestCase("true", true)]
		[TestCase("false", false)]
		public void HostCanExplicitlySetPermission(string value, bool expected)
		{
			Assert.That(LobbyCommands.CanChangeSpectatorPermission(true, false, false, false, value, out var allowed), Is.True);
			Assert.That(allowed, Is.EqualTo(expected));
		}

		[TestCase(false, false, false, false, "true")]
		[TestCase(true, true, false, false, "true")]
		[TestCase(true, false, true, false, "true")]
		[TestCase(true, false, false, true, "true")]
		[TestCase(true, false, false, false, "")]
		[TestCase(true, false, false, false, "1")]
		[TestCase(true, false, false, false, "true false")]
		[TestCase(true, false, false, false, null)]
		public void InvalidPermissionChangesFailClosed(bool host, bool ranked, bool started, bool ready, string value)
		{
			Assert.That(LobbyCommands.CanChangeSpectatorPermission(host, ranked, started, ready, value, out var allowed), Is.False);
			Assert.That(allowed, Is.False);
		}

		[Test]
		public void RankedCommandGateRejectsOrdinarySpectatorPermission()
		{
			Assert.That(RankedServerPolicy.IsAllowedLobbyCommand("allow_spectators"), Is.False);
		}
	}
}

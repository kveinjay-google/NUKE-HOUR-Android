using NUnit.Framework;
namespace OpenRA.Test
{
	[TestFixture]
	public class ReplayRecordingPreferenceTest
	{
		[Test]
		public void ClientRecordingRequiresExplicitOptInAndAnAllowedConnection()
		{
			var settings = new GameSettings();
			var field = typeof(GameSettings).GetField("RecordReplays");
			Assert.That(field, Is.Not.Null);
			Assert.That(field.GetValue(settings), Is.False);
			var policy = typeof(GameSettings).GetMethod("ShouldRecordReplay");
			Assert.That(policy, Is.Not.Null);
			Assert.That(policy.Invoke(settings, new object[] { true }), Is.False);
			field.SetValue(settings, true);
			Assert.That(policy.Invoke(settings, new object[] { true }), Is.True);
			Assert.That(policy.Invoke(settings, new object[] { false }), Is.False);
		}
	}
}

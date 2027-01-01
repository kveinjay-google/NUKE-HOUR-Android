using NUnit.Framework;

namespace OpenRA.Test
{
	[TestFixture]
	public class LobbyPreferenceSettingsTest
	{
		[Test]
		public void ReadsPersistedValuesAndLastValueWins()
		{
			var values = LobbyPreferenceSettings.Read(new[] { "fog=True", "invalid", "fog=False", "cash=10000", "=invalid" });
			Assert.That(values.Count, Is.EqualTo(2));
			Assert.That(values["fog"], Is.EqualTo("False"));
			Assert.That(values["cash"], Is.EqualTo("10000"));
		}

		[Test]
		public void EmptyPreferencesAreValid()
			=> Assert.That(LobbyPreferenceSettings.Read(null), Is.Empty);
	}
}

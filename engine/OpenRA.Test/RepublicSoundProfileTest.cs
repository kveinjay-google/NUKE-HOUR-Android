using System.IO;
using System.Text;
using NUnit.Framework;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.RA2.Content;

namespace OpenRA.Test
{
	[TestFixture]
	public class RepublicSoundProfileTest
	{
		static IniFile Sounds(string text) => new(new MemoryStream(Encoding.UTF8.GetBytes(text)));
		[Test] public void SelectedSoundConfigurationResolvesOriginalSampleSyntax()
		{
			Assert.That(RepublicSoundProfile.Resolve(Sounds("[ChinaSelect]\nSounds=$newa,$newb\n"), "ChinaSelect"), Is.EqualTo(new[] { "newa.wav", "newb.wav" }));
			Assert.That(RepublicSoundProfile.Resolve(Sounds("[ChinaSelect]\nSounds=$old\n"), "ChinaSelect"), Is.EqualTo(new[] { "old.wav" }));
		}
		[Test] public void ExplicitSilenceAndUnavailableMetadataAreDistinct()
		{
			Assert.That(RepublicSoundProfile.Resolve(Sounds("[Silent]\nSounds=\n"), "Silent"), Is.Empty);
			Assert.That(RepublicSoundProfile.Resolve(Sounds(""), "Unavailable"), Is.Null);
		}
		[Test] public void UnitVoiceReadsSelectedConfigurationInsteadOfDonorVoice()
		{
			var config = Sounds("[CustomSelect]\nSounds=$china\n[PLA]\nVoiceSelect=CustomSelect\n");
			var voice = RepublicSoundProfile.VoiceDefinition(config, config.GetSection("PLA"));
			Assert.That(voice, Is.Not.Null);
			Assert.That(string.Join("\n", voice.ToLines("voice")), Does.Contain("china.wav").And.Contain("Select:"));
		}
		[Test] public void SourceWeaponReportReplacesDonorWithoutDuplicateFields()
		{
			var weapon = new MiniYaml(null, new[] { new MiniYamlNode("legacy-custom-gun", new MiniYaml(null, new[] { new MiniYamlNode("Report", "old.wav") })) });
			var result = RepublicSoundProfile.WeaponSounds(weapon, Sounds("[Gun]\nReport=NewGun\n"), Sounds("[NewGun]\nSounds=$newgun\n"));
			Assert.That(result.Nodes[0].Value.Nodes, Has.Length.EqualTo(1));
			Assert.That(result.Nodes[0].Value.Nodes[0].Value.Value, Is.EqualTo("newgun.wav"));
		}
		[Test] public void MissingSourceSamplesRetainDonorPhrasesWhileAvailablePhrasesOverride()
		{
			var source = Sounds("[Select]\nSounds=$missing\n[Move]\nSounds=$newmove\n[PLA]\nVoiceSelect=Select\nVoiceMove=Move\n");
			var fallback = new OpenRA.GameRules.SoundInfo(new MiniYaml(null, new[] { new MiniYamlNode("DefaultVariant", ".wav"), new MiniYamlNode("Voices", new MiniYaml(null, new[] { new MiniYamlNode("Select", "oldselect"), new MiniYamlNode("Move", "oldmove"), new MiniYamlNode("Die", "olddeath") })) }));
			var voice = new OpenRA.GameRules.SoundInfo(RepublicSoundProfile.VoiceDefinition(source, source.GetSection("PLA"), fallback, file => file == "newmove.wav"));
			Assert.That(voice.Voices["Select"], Is.EqualTo(new[] { "oldselect" }));
			Assert.That(voice.Voices["Move"], Is.EqualTo(new[] { "newmove.wav" }));
			Assert.That(voice.Voices["Die"], Is.EqualTo(new[] { "olddeath" }));
			Assert.That(voice.UseExplicitFilenames, Is.True);
			Assert.That(voice.DefaultVariant, Is.EqualTo(".wav"));
		}
		[Test] public void MissingWeaponSamplesKeepWorkingReport()
		{
			var weapons = new MiniYaml(null, new[] { new MiniYamlNode("legacy-custom-gun", new MiniYaml(null, new[] { new MiniYamlNode("Report", "old.wav") })) });
			var actual = RepublicSoundProfile.WeaponSounds(weapons, Sounds("[Gun]\nReport=NewGun\n"), Sounds("[NewGun]\nSounds=$missing\n"), _ => false);
			Assert.That(actual.Nodes[0].Value.Nodes[0].Value.Value, Is.EqualTo("old.wav"));
		}
		[Test] public void UnsafeSampleReferencesAreRejected()
		{
			Assert.Throws<InvalidDataException>(() => RepublicSoundProfile.Resolve(Sounds("[Bad]\nSounds=../secret\n"), "Bad"));
		}
	}
}

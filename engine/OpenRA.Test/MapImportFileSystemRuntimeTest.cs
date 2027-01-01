using NUnit.Framework;

namespace OpenRA.Test
{
	public partial class Ra2CrateRewardTest
	{
		[Test]
		public void ConversionMapSkipsRuntimeSpritesButKeepsTerrainAndPreview()
		{
			using var map = new Map(mod, mod.DefaultTerrainInfo["TEST"], 20, 12, initializeSequences: false);
			var sequences = (System.Lazy<OpenRA.Graphics.SequenceSet>)typeof(Map).GetField(
				"sequences", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(map);
			Assert.That(sequences.IsValueCreated, Is.False);
			Assert.That(map.Rules.TerrainInfo, Is.Not.Null);
			Assert.That(map.SavePreview().Length, Is.GreaterThan(0));
			Assert.That(sequences.IsValueCreated, Is.False);
			// Custom scenario conversion can explicitly request animation metadata.
			Assert.That(map.Sequences, Is.Not.Null);
			Assert.That(sequences.IsValueCreated, Is.True);
		}

		[Test]
		public void UnsavedImportedMapCanCheckBundledOptionalSpriteSources()
		{
			using var map = new Map(mod, mod.DefaultTerrainInfo["TEST"], 20, 12);
			Assert.That(map.Package, Is.Null);
			Assert.That(map.Exists("rules.yaml"), Is.True);
			Assert.That(map.Exists("missing-optional-sprite.png"), Is.False);
		}

		[Test]
		public void UnsavedImportedMapCanOpenBundledSourcesWithoutAMapPackage()
		{
			using var map = new Map(mod, mod.DefaultTerrainInfo["TEST"], 20, 12);
			Assert.That(map.TryOpen("rules.yaml", out var stream), Is.True);
			using (stream) Assert.That(stream.Length, Is.GreaterThan(0));
			Assert.That(map.TryOpen("missing-optional-sprite.png", out var missing), Is.False);
			Assert.That(missing, Is.Null);
			using var opened = map.Open("rules.yaml");
			Assert.That(opened.Length, Is.GreaterThan(0));
		}
	}
}

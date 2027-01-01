using NUnit.Framework;
using OpenRA.Mods.Common;
namespace OpenRA.Test
{
	[TestFixture]
	public class ReplayMapTitleCatalogTest
	{
		[TestCase("all01t", true, "mission-allied-01-title")]
		[TestCase("ALL01T.MAP", true, "mission-allied-01-title")]
		[TestCase("all01t", false, null)]
		[TestCase("custom-map", true, null)]
		public void OnlyVerifiedCampaignAliasesAreTranslated(string title, bool campaign, string expected)
		{
			var yaml = MiniYaml.FromString("Catalog:\n\tTitles:\n\t\tall01t: mission-allied-01-title\n", "test")[0].Value;
			Assert.That(new ReplayMapTitleCatalog(yaml).ResolveKey(title, campaign), Is.EqualTo(expected));
		}
		[Test]
		public void VerifiedRetailSkirmishAliasUsesOriginalTitleKey()
		{
			var yaml = MiniYaml.FromString("Catalog:\n\tSkirmishTitles:\n\t\txhills: map-title-xhills\n", "test")[0].Value;
			Assert.That(new ReplayMapTitleCatalog(yaml).ResolveKey("XHILLS.MAP", false), Is.EqualTo("map-title-xhills"));
		}

		[TestCase("xhills", "Westwood Studios", "zh-CN", "map-title-xhills")]
		[TestCase("XHILLS.MPR", "Westwood Studios", "zh-CN", "map-title-xhills")]
		[TestCase("xhills.yrm", "Westwood Studios", "zh-CN", "map-title-xhills")]
		[TestCase("xhills", "Westwood Studios", "en", null)]
		[TestCase("xhills", "Community Author", "zh-CN", null)]
		[TestCase("My custom hills", "Westwood Studios", "zh-CN", null)]
		[TestCase("xmp30s8", "Westwood Studios", "zh-CN", null)]
		public void DisplayAliasesPreserveEnglishCustomAndUnknownTitles(string title, string author, string language, string expected)
		{
			var yaml = MiniYaml.FromString("Catalog:\n\tSkirmishTitles:\n\t\txhills: map-title-xhills\n", "test")[0].Value;
			Assert.That(new ReplayMapTitleCatalog(yaml).ResolveDisplayKey(title, false, author, language), Is.EqualTo(expected));
		}

		[Test]
		public void FluentLintSeesDistinctCampaignAndSkirmishKeys()
		{
			var yaml = MiniYaml.FromString("Catalog:\n\tTitles:\n\t\tall01t: mission-allied-01-title\n\tSkirmishTitles:\n\t\txhills: map-title-xhills\n\t\thills: map-title-xhills\n", "test")[0].Value;
			Assert.That(new ReplayMapTitleCatalog(yaml).FluentKeys,
				Is.EquivalentTo(new[] { "mission-allied-01-title", "map-title-xhills" }));
		}

		[Test]
		public void MapListMergesVerifiedRetailAliasesButPreservesCustomMapsAndPlayerVariants()
		{
			var yaml = MiniYaml.FromString("Catalog:\n\tSkirmishTitles:\n\t\tmp08mw: same-map\n\t\txmp08mw: same-map\n", "test")[0].Value;
			var catalog = new ReplayMapTitleCatalog(yaml);
			var original = catalog.ListIdentity("a", "mp08mw", "Westwood Studios", "retail-multi-mp08mw-hash-v5.oramap", 2, "TEMPERATE", "bounds;spawns");
			Assert.That(catalog.ListIdentity("b", "xmp08mw", "Westwood Studios", "retail-multimd-xmp08mw-hash-v5.oramap", 2, "TEMPERATE", "bounds;spawns"), Is.EqualTo(original));
			Assert.That(catalog.ListIdentity("repeat", "mp08mw", "Westwood Studios", "retail-multi-mp08mw-newhash-v5.oramap", 2, "TEMPERATE", "bounds;spawns"), Is.EqualTo(original));
			Assert.That(catalog.ListIdentity("custom", "mp08mw", "Community Author", "retail-multi-mp08mw-hash-v5.oramap", 2, "TEMPERATE", "bounds;spawns"), Is.Not.EqualTo(original));
			Assert.That(catalog.ListIdentity("c", "xmp08mw", "Westwood Studios", "custom.oramap", 2, "TEMPERATE", "bounds;spawns"), Is.Not.EqualTo(original));
			Assert.That(catalog.ListIdentity("d", "xmp08mw", "Westwood Studios", "retail-multimd-xmp08mw-hash-v5.oramap", 4, "TEMPERATE", "bounds;spawns"), Is.Not.EqualTo(original));
			Assert.That(catalog.ListIdentity("e", "xmp08mw", "Westwood Studios", "retail-multimd-xmp08mw-hash-v5.oramap", 2, "TEMPERATE", "other-spawns"), Is.Not.EqualTo(original));
		}

	}
}

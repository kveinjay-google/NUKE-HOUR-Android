using System.Collections.Generic;
using System.IO;
using System.Reflection;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Primitives;
using OpenRA.Widgets;
using System.Linq;
using NUnit.Framework;
using OpenRA.Support;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	public class LobbyFactionCatalogTest
	{
		static FactionInfo Faction(string id, string name, string icon = null)
		{
			var info = new FactionInfo();
			FieldLoader.Load(info, new MiniYaml(null, new[] { new MiniYamlNode("InternalName", id), new MiniYamlNode("Name", name), new MiniYamlNode("Icon", icon) }));
			return info;
		}
		[TestCase("republic", true)]
		[TestCase(null, true)]
		[TestCase("legacy", true)]
		public void RandomFactionEntriesRemainAvailableAlongsideConcreteCountries(string mode, bool sovietsSelectable)
		{
			var world = new ActorInfo("world", Faction("russia", "苏俄", "russia"),
				Faction("random-soviets", "苏军"), Faction("Random", "随机"));
			var catalog = LobbyFactionCatalog.Create(world, world, mode);
			Assert.That(catalog["random-soviets"].Selectable, Is.EqualTo(sovietsSelectable));
			Assert.That(catalog["russia"].Selectable, Is.True);
			Assert.That(catalog["russia"].Icon, Is.EqualTo("russia"));
			Assert.That(catalog["Random"].Selectable, Is.True);
		}

		[Test] public void AnySelectedProfileUsesItsCountryMetadataAndIcon()
		{
			var baseline = new ActorInfo("world", Faction("cuba", "Cuba"));
			var selected = new ActorInfo("world", Faction("cuba", "Mod country", "china"));
			var catalog = LobbyFactionCatalog.Create(baseline, selected, "legacy");
			Assert.That(catalog["cuba"].Name, Is.EqualTo("Mod country"));
			Assert.That(LobbyFactionCatalog.FlagImage("cuba", "legacy", catalog["cuba"].Icon), Is.EqualTo("china"));
			Assert.That(LobbyFactionCatalog.FlagCollection("cuba", "legacy", true, catalog["cuba"].Icon), Is.EqualTo("flags-china-hd"));
			Assert.That(LobbyFactionCatalog.Create(baseline, selected, null)["cuba"].Name, Is.EqualTo("Mod country"));
		}
		[Test] public void BaseGameMapCountryListMatchesTheRulesUsedToStartTheGame()
		{
			var baseline = new ActorInfo("world", Faction("america", "America"), Faction("france", "France"));
			var map = new ActorInfo("world", Faction("russia", "Russia"));
			var catalog = LobbyFactionCatalog.Create(baseline, map, null);
			Assert.That(catalog.Keys, Is.EquivalentTo(new[] { "russia" }));
		}
		[Test] public void MissingMapRulesUseBaselineCountryList()
		{
			var baseline = new ActorInfo("world", Faction("america", "America"));
			Assert.That(LobbyFactionCatalog.Create(baseline, null, null).Keys, Is.EquivalentTo(new[] { "america" }));
		}
		[Test] public void EveryConcreteCountryRetainsItsIdentityForEveryStartSeed()
		{
			var root = new DirectoryInfo(System.Environment.GetEnvironmentVariable("RA2_SOURCE_ROOT")
				?? TestContext.CurrentContext.TestDirectory);
			while (root != null && !File.Exists(Path.Combine(root.FullName, "mods/ra2/mod.yaml")))
				root = root.Parent;
			Assert.That(root, Is.Not.Null, "Set RA2_SOURCE_ROOT when running tests outside the checkout.");

			var folder = Path.Combine(root.FullName, "mods/ra2");
			var manifest = MiniYaml.FromFile(Path.Combine(folder, "mod.yaml"));
			var sources = manifest.Single(n => n.Key == "Rules").Value.Nodes.Select(n =>
			{
				Assert.That(n.Key, Does.StartWith("ra2|"));
				return MiniYaml.FromFile(Path.Combine(folder, n.Key[4..]));
			});

			// Resolve the ^BaseWorld overlays and inheritance exactly as the registered rule set does.
			var world = MiniYaml.Merge(sources).Single(n => n.Key == "World");
			var factions = world.Value.Nodes.Where(n => n.Key.StartsWith("Faction@", System.StringComparison.Ordinal))
				.Select(n => FieldLoader.Load<FactionInfo>(n.Value)).ToArray();
			var concrete = factions.Where(f => f.Selectable && f.RandomFactionMembers.Count == 0).ToArray();
			Assert.That(concrete.Select(f => f.InternalName), Is.EquivalentTo(new[]
			{
				"america", "germany", "england", "france", "korea", "cuba", "libya", "iraq", "russia", "yuri",
				"china", "japan", "vietnam", "india", "mongolia", "turkey"
			}));

			foreach (var faction in concrete)
				for (var seed = 0; seed < 100; seed++)
					Assert.That(Player.ResolveFaction(faction.InternalName, factions, new MersenneTwister(seed)).InternalName,
						Is.EqualTo(faction.InternalName), faction.InternalName);
		}
		[TestCase("republic", "china", true, false)]
		[TestCase("republic", null, true, false)]
		[TestCase("republic", "russia", true, true)]
		[TestCase("republic", "china", false, true)]
		[TestCase(null, null, true, true)]
		public void RepublicHidesOnlyTheDuplicateChoice(string mode, string icon, bool cubaSelectable, bool chinaSelectable)
		{
			var cuba = Faction("cuba", "Cuba", icon);
			FieldLoader.Load(cuba, new MiniYaml(null, new[] { new MiniYamlNode("Selectable", cubaSelectable.ToString()) }));
			var world = new ActorInfo("world", cuba, Faction("china", "China"), Faction("japan", "Japan"), Faction("Random", "Random"));
			var catalog = LobbyFactionCatalog.Create(world, world, mode);
			Assert.That(catalog.Keys, Is.EquivalentTo(new[] { "cuba", "china", "japan", "Random" }));
			Assert.That(catalog["china"].Selectable, Is.EqualTo(chinaSelectable));
			Assert.That(catalog["cuba"].Selectable, Is.EqualTo(cubaSelectable));
			Assert.That(catalog["japan"].Selectable, Is.True);
			Assert.That(catalog["Random"].Selectable, Is.True);
			Assert.That(world.TraitInfos<FactionInfo>().Single(f => f.InternalName == "china").Selectable, Is.True);
		}

		[Test] public void ExplicitProfileFlagTakesPriorityOverCompatibilityFallback()
		{
			Assert.That(LobbyFactionCatalog.FlagImage("cuba", "republic", "russia"), Is.EqualTo("russia"));
		}
	}

	[TestFixture, NonParallelizable]
	public sealed class EastAsiaChromeTest
	{
		static ChromeProvider.Collection Atlas(params string[] regions)
		{
			var atlas = new ChromeProvider.Collection();
			typeof(ChromeProvider.Collection).GetField("Image").SetValue(atlas, "eastasia|test.png");
			foreach (var region in regions)
				atlas.Regions.Add(region, new Rectangle(0, 0, 64, 32));
			return atlas;
		}

		[TestCase("russia", "flags-russia-hd", "flags")]
		[TestCase("yuri", "flags-yuri-hd", "flags-hd")]
		public void WideClothUsesAvailableWidthAndFallsBackOnLegacyProfiles(string faction, string atlas, string fallback)
		{
			var collections = typeof(ChromeProvider).GetField("collections", BindingFlags.NonPublic | BindingFlags.Static);
			var previous = collections.GetValue(null);
			var oldMod = Game.ModData;
			try
			{
				Game.ModData = null;
				var chrome = new Dictionary<string, ChromeProvider.Collection>();
				collections.SetValue(null, chrome);
				Assert.That(LobbyPosterPolicy.Flag(faction, null, null), Is.EqualTo((fallback, faction)));
				Assert.That(FactionFlagPresentation.CollectionFor("ra2", faction), Is.EqualTo(fallback));
				chrome[atlas] = Atlas(faction);
				var picker = new LobbyRosterPickerLayout(new IosScreenSnapshot(new Size(844, 390), new Size(844, 390), default), 19, true);
				var bounds = picker.EmblemBounds(atlas, faction);
				Assert.That(bounds.Width, Is.EqualTo(2 * picker.EmblemSize));
				Assert.That(bounds.Height, Is.EqualTo(picker.EmblemSize));
				Assert.That(LobbyPosterPolicy.SelectionFlag(faction, null, null), Is.EqualTo((atlas, faction)));
				Assert.That(FactionFlagPresentation.CollectionFor("ra2", faction), Is.EqualTo(atlas));
				chrome[atlas].Regions[faction] = new Rectangle(0, 0, 1254, 1254);
				Assert.That(LobbyPosterPolicy.Flag(faction, null, null), Is.EqualTo((fallback, faction)));
			}
			finally
			{
				collections.SetValue(null, previous);
				Game.ModData = oldMod;
			}
		}

		[TestCase("china", "soviets", "flags-eastasia")]
		[TestCase("japan", "allies", "flags-eastasia")]
		[TestCase("vietnam", "soviets", "flags-frontiers")]
		[TestCase("india", "allies", "flags-frontiers")]
		[TestCase("mongolia", "soviets", "flags-frontiers")]
		[TestCase("turkey", "allies", "flags-frontiers")]
		public void OptionalArtworkTracksTheLoadedModWithoutOverwritingBaseFlags(string faction, string skin, string atlas)
		{
			const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
			var collections = typeof(ChromeProvider).GetField("collections", flags);
			var metrics = typeof(ChromeMetrics).GetField("data", flags);
			var previous = collections.GetValue(null);
			var oldMetrics = metrics.GetValue(null);
			var oldMod = Game.ModData;
			try
			{
				Game.ModData = null;
				var grid = "classic-production-grid-" + faction;
				var chrome = new Dictionary<string, ChromeProvider.Collection>();
				collections.SetValue(null, chrome);
				metrics.SetValue(null, new Dictionary<string, string>
				{
					{ "FactionSuffix-" + faction, skin },
					{ "RadarFactionSuffix-" + faction, faction },
				});
				var image = new ImageWidget { ImageName = "insignia" };
				IngameRadarDisplayLogic.ConfigureOfflineInsignia(image, faction);
				Assert.That(image.ImageCollection, Is.EqualTo("radar-" + skin));
				Assert.That(LobbyPosterPolicy.Flag(faction, null, null), Is.EqualTo(faction == "china" ?
					("flags-china-hd", "china") : ("flags", "Random")));
				Assert.That(LobbyPosterPolicy.Portrait(faction, "East Asia", null, null), Is.EqualTo(faction == "china" ? "country-china" : "allies"));
				Assert.That(TouchFactionSkin.Resolve(faction), Is.EqualTo(skin));

				var names = atlas == "flags-frontiers" ? new[] { "vietnam", "india", "mongolia", "turkey" } : new[] { "china", "japan" };
				chrome[atlas] = Atlas(names);
				chrome[atlas + "-hd"] = Atlas("other");
				chrome["lobby-poster-country-" + faction] = Atlas("portrait");
				chrome["radar-" + faction] = Atlas("insignia");
				chrome[grid] = Atlas("one-column", "two-column");
				Assert.That(EastAsiaChrome.HasProductionGrid(grid), Is.False);
				Assert.That(LobbyFactionCatalog.FlagCollection(faction, null, true), Is.EqualTo(atlas));
				chrome[grid] = Atlas("one-column", "two-column", "three-column");
				chrome[atlas + "-hd"] = Atlas(names);
				Assert.That(EastAsiaChrome.HasProductionGrid(grid), Is.True);
				Assert.That(LobbyFactionCatalog.FlagCollection(faction, null, true), Is.EqualTo(atlas + "-hd"));
				var screen = new IosScreenSnapshot(new Size(844, 390), new Size(844, 390), default);
				var picker = new LobbyRosterPickerLayout(screen, 19, true);
				var emblem = picker.EmblemBounds(atlas + "-hd", faction);
				Assert.That(emblem.Width, Is.EqualTo(2 * picker.EmblemSize));
				Assert.That(emblem.Height, Is.EqualTo(picker.EmblemSize));
				Assert.That(emblem.X * 2 + emblem.Width, Is.EqualTo(picker.CellWidth));
				Assert.That(emblem.Bottom, Is.EqualTo(picker.EmblemSize + picker.Gap / 2));
				Assert.That(picker.EmblemBounds(atlas, faction), Is.EqualTo(emblem));
				Assert.That(picker.EmblemBounds(atlas, "missing").Width, Is.EqualTo(picker.EmblemSize));
				Assert.That(picker.EmblemBounds("flags-hd", "Random").Width, Is.EqualTo(picker.EmblemSize));
				Assert.That(LobbyPosterPolicy.SelectionFlag(faction, null, null), Is.EqualTo((atlas, faction)));
				Assert.That(LobbyPosterPolicy.Flag(faction, null, null), Is.EqualTo((atlas, faction)));
				Assert.That(LobbyPosterPolicy.Flag(faction, "legacy", "america"), Is.EqualTo(("flags", "america")));
				Assert.That(LobbyPosterPolicy.Portrait(faction, "Allies", "legacy", "america"), Is.EqualTo("country-america"));
				Assert.That(FactionFlagPresentation.CollectionFor("other", faction), Is.EqualTo("flags"));
				Assert.That(LobbyPosterPolicy.Portrait(faction, "East Asia", null, null), Is.EqualTo("country-" + faction));
				Assert.That(FactionFlagPresentation.CollectionFor("ra2", faction), Is.EqualTo(atlas));
				Assert.That(LobbyPosterPolicy.Flag("cuba", "republic", "china"), Is.EqualTo(("flags-china-hd", "china")));
				Assert.That(LobbyPosterPolicy.Flag("Random", null, null), Is.EqualTo(("flags-hd", "Random")));
				Assert.That(FactionFlagPresentation.CollectionFor("ra2", "spectator"), Is.EqualTo("flags"));
				IngameRadarDisplayLogic.ConfigureOfflineInsignia(image, faction);
				Assert.That(image.ImageCollection, Is.EqualTo("radar-" + faction));
				Assert.That(TouchFactionSkin.Resolve(faction), Is.EqualTo(skin));
				using var sheet = new Sheet(SheetType.BGRA, new Size(128, 32));
				var flag = new ImageWidget { Bounds = new WidgetBounds(0, 0, 45, 21), ImageName = faction,
					GetSprite = () => new Sprite(sheet, new Rectangle(0, 0, 64, 32), TextureChannel.RGBA) };
				FactionFlagPresentation.Configure(flag, "ra2");
				Assert.That(flag.GetSprite().Size.X, Is.EqualTo(42));
				Assert.That(flag.GetSprite().Size.Y, Is.EqualTo(21));
				chrome.Remove(atlas);
				Assert.That(flag.GetImageCollection(), Is.EqualTo(atlas + "-hd"));
				chrome.Clear();
				Assert.That(flag.GetImageCollection(), Is.EqualTo(faction == "china" ? "flags-china-hd" : "flags"));
				if (atlas == "flags-frontiers")
				{
					chrome["flags"] = Atlas(faction);
					Assert.That(LobbyPosterPolicy.Flag(faction, "legacy", null), Is.EqualTo(("flags", faction)));
				}
			}
			finally
			{
				collections.SetValue(null, previous);
				metrics.SetValue(null, oldMetrics);
				Game.ModData = oldMod;
			}
		}
	}
}

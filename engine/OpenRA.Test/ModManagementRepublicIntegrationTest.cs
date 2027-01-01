using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using OpenRA.FileSystem;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Cnc.FileFormats;
using OpenRA.Mods.RA2.Content;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture, NonParallelizable]
	public class ModManagementRepublicIntegrationTest
	{
		[Test]
		public void PrivateRepublicArchiveWhitelistRunsChinaMatchWithBundledArtwork()
		{
			var root = Environment.GetEnvironmentVariable("RA2_MAP_ADMISSION_ROOT");
			var archive = Environment.GetEnvironmentVariable("RA2_REPUBLIC_ARCHIVE");
			if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(archive))
				Assert.Ignore("Set private runtime root and Republic archive.");
			Platform.OverrideEngineDir(Path.Combine(root, "engine"));
			Game.InitializeSettings(Arguments.Empty);
			Log.AddChannel("debug", null);
			Log.AddChannel("perf", null);
			var mods = new InstalledMods(new[] { Path.Combine(root, "engine", "mods"), Path.Combine(root, "mods") }, Array.Empty<string>());
			var loaded = (Dictionary<string, Assembly>)typeof(ObjectCreator).GetField("ResolvedAssemblies", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
			foreach (var assembly in new[] { typeof(MobileInfo).Assembly, typeof(LZOCompression).Assembly, typeof(ModManagement).Assembly })
			{
				using var stream = File.OpenRead(assembly.Location);
				loaded[CryptoUtil.SHA1Hash(stream)] = assembly;
			}
			using var mod = new ModData(mods["ra2"], mods);
			Game.ModData = mod;
			var privateRoot = Path.Combine(Path.GetTempPath(), "republic-zip-runtime-" + Guid.NewGuid().ToString("N"));
			var manager = new ModManagement(privateRoot);
			var imported = manager.ImportRepublic(archive);
			manager.Activate(imported.Id);
			var overlay = new LegacyModRuntimeOverlay();
			overlay.Initialize(mod, privateRoot);
			Assert.That(overlay.SelectedModId, Is.EqualTo(imported.Id));
			Assert.That(overlay.ModeId, Is.EqualTo("republic"));
			using var package = new Folder(Path.Combine(root, "mods/ra2/maps/south-pacific"));
			using var map = new Map(mod, package);
			overlay.Apply(map);
			foreach (var actor in new[] { "ghost", "ghost2" })
			{
				var sequences = map.SequenceDefinitions.Nodes.Single(n => n.Key == "republic-" + actor).Value.Nodes;
				foreach (var expected in new[] { ("die1", 134), ("die2", 149), ("swim-stand", 340), ("swim-run", 388), ("swim-shoot", 436), ("swim-die1", 514), ("swim-die2", 529) })
				{
					var fields = sequences.Single(n => n.Key == expected.Item1).Value.Nodes;
					Assert.That(fields.Single(n => n.Key == "Start").Value.Value, Is.EqualTo(expected.Item2.ToString()), actor + "/" + expected.Item1);
				}
			}
			using (var spriteStream = mod.ModFiles.Open("pla.shp"))
			{
				var frames = OpenRA.Graphics.FrameLoader.GetFrames(spriteStream, mod.SpriteLoaders, "pla.shp", out _);
				var sequences = map.SequenceDefinitions.Nodes.Single(n => n.Key == "republic-pla").Value.Nodes;
				foreach (var expected in new[] { ("deploy", 292, 1, 6), ("deployed", 292, 1, 6), ("shoot-deployed", 292, 6, 6), ("undeploy", 0, 1, 1) })
				{
					var sequence = sequences.Single(n => n.Key == expected.Item1).Value.Nodes.ToDictionary(n => n.Key, n => n.Value.Value);
					Assert.That(sequence["Start"], Is.EqualTo(expected.Item2.ToString()));
					Assert.That(sequence["Length"], Is.EqualTo(expected.Item3.ToString()));
					Assert.That(sequence["Facings"], Is.EqualTo("8"));
					Assert.That(sequence["Stride"], Is.EqualTo(expected.Item4.ToString()));
					for (var facing = 0; facing < 8; facing++)
						for (var frame = 0; frame < expected.Item3; frame++)
						{
							var sourceFrame = frames[expected.Item2 + facing * expected.Item4 + frame];
							Assert.That(sourceFrame.Data, Is.Not.Null, expected.Item1 + " facing " + facing);
							Assert.That(sourceFrame.Data.Any(pixel => pixel != 0), Is.True, expected.Item1 + " facing " + facing);
						}
				}
			}

			var rules = Ruleset.Load(mod, map, map.Tileset, map.RuleDefinitions, map.WeaponDefinitions, map.VoiceDefinitions, map.NotificationDefinitions, map.MusicDefinitions, map.ModelSequenceDefinitions);
			foreach (var actor in new[] { "republic-pla", "republic-caarmr" })
				Assert.That(typeof(BuildableInfo).GetField("IconCaption")?.GetValue(rules.Actors[actor].TraitInfo<BuildableInfo>()), Is.Not.Null.And.Not.Empty, actor + " must have a visible production caption.");
			foreach (var expected in new[] {
				("ltnk", "uibits/classic-remaster/soviets/htnk.png"),
				("caarmr", "uibits/production-cameos-additions/caarmr.png") })
				foreach (var style in new[] { "hd", "wide", "large" })
				{
					var icon = map.SequenceDefinitions.Nodes.Single(n => n.Key == style + "-production-republic-" + expected.Item1);
					var filename = icon.Value.Nodes.Single(n => n.Key == "icon").Value.Nodes.Single(n => n.Key == "Filename").Value.Value;
					Assert.That(filename, Is.EqualTo("ra2|" + expected.Item2));
					Assert.That(mod.ModFiles.Exists(filename), Is.True);
				}
			Assert.That(rules.Actors[SystemActors.World].TraitInfos<FactionInfo>().Any(f => f.InternalName == "cuba"), Is.True);
			Assert.That(OpenRA.Mods.Common.Widgets.Logic.LobbyFactionCatalog.FlagImage("cuba", overlay.ModeId), Is.EqualTo("china"));
			Assert.That(mod.ModFiles.Exists("ra2|uibits/cc-lobby-china-flag.png"), Is.True);
			Assert.That(mod.ModFiles.Exists("ra2|uibits/lobby-posters/country-china.png"), Is.True);
			using var rulesStream = File.OpenRead(manager.ResolveContentFile(imported.Id, imported.Rules.First()));
			var sourceRules = new OpenRA.Mods.Common.FileFormats.IniFile(rulesStream);
			MultiFactoryProductionRuntimeTest.VerifyRepublicInheritance(rules);
			RepublicWorldScenario.RunProductionAndDeployment(rules, sourceRules);
			RepublicAiScenario.Run(rules);
			RepublicCombatScenario.Run(rules);
			RepublicFullMatchScenario.Run(rules);
			Console.WriteLine("Original ZIP whitelist import, activation, China artwork resolution and match simulation passed.");
		}

		static string CsfHash(ModData data)
		{
			if (!data.ModFiles.TryOpen("ra2.csf", out var stream)) return null;
			using (stream) return CryptoUtil.SHA1Hash(stream);
		}

		[Test] public void OriginalRepublicRulesValidateWithInstalledAssetsAndCreatePlayableChinaTechTree() => Run(false);
		[Test] public void OriginalRepublicProductionCardsUseWideAliasesAndLoadActualResources() => Run(true);
		[Test] public void OriginalRepublicFactoryCountsPreserveCanonicalAcceleration() => Run(false, true);
		void Run(bool presentationOnly, bool factoryOnly = false)
		{
			var root = Environment.GetEnvironmentVariable("RA2_MAP_ADMISSION_ROOT");
			var source = Environment.GetEnvironmentVariable("RA2_REPUBLIC_SOURCE");
			if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(source)) Assert.Ignore("Set RA2_MAP_ADMISSION_ROOT and RA2_REPUBLIC_SOURCE for private user-owned integration assets.");
			Platform.OverrideEngineDir(Path.Combine(root, "engine")); Game.InitializeSettings(Arguments.Empty);
			Log.AddChannel("debug", Environment.GetEnvironmentVariable("RA2_REPUBLIC_DEBUG_LOG")); Log.AddChannel("perf", null);
			var mods = new InstalledMods(new[] { Path.Combine(root, "engine", "mods"), Path.Combine(root, "mods") }, Array.Empty<string>());
			var loaded = (Dictionary<string, Assembly>)typeof(ObjectCreator).GetField("ResolvedAssemblies", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
			foreach (var assembly in new[] { typeof(MobileInfo).Assembly, typeof(LZOCompression).Assembly, typeof(ModManagement).Assembly })
			{
				using var stream = File.OpenRead(assembly.Location); loaded[CryptoUtil.SHA1Hash(stream)] = assembly;
			}
			using var mod = new ModData(mods["ra2"], mods); Game.ModData = mod;

			var baseCsfHash = CsfHash(mod);
			var privateRoot = Path.Combine(Path.GetTempPath(), "republic-integration-" + Guid.NewGuid().ToString("N"));
			var fixture = Path.Combine(privateRoot, "fixture"); Directory.CreateDirectory(fixture);
			foreach (var file in Directory.EnumerateFiles(source)) File.Copy(file, Path.Combine(fixture, Path.GetFileName(file)));
			File.WriteAllBytes(Path.Combine(fixture, "audio.bag"), new byte[] { 0, 0, 0, 0 });
			using (var writer = new BinaryWriter(File.Create(Path.Combine(fixture, "audio.idx"))))
			{
				writer.Write(0x41424147); writer.Write(2); writer.Write(1);
				var name = new byte[16]; System.Text.Encoding.ASCII.GetBytes("codexsound").CopyTo(name, 0); writer.Write(name);
				writer.Write(0u); writer.Write(4u); writer.Write(22050u); writer.Write(2u); writer.Write(0u);
			}
			File.WriteAllText(Path.Combine(fixture, "sound.ini"), "[GISelect]\nSounds=$codexsound\n");

			var retail = mod.ModFiles.MountedPackages.First(p => RetailMapInstaller.IsMultiplayerArchive(p.Name));
			var entry = retail.Contents.First(p => new[] { ".map", ".mpr", ".yrm" }.Contains(Path.GetExtension(p).ToLowerInvariant()));
			using (var reader = new StreamReader(retail.GetStream(entry)))
				File.WriteAllText(Path.Combine(fixture, "republic-profile.mpr"), new Regex("^Name=.*$", RegexOptions.Multiline | RegexOptions.IgnoreCase).Replace(new Regex("^\\[(Events|Actions|Tags|Triggers|Terrain|Structures|Units|Infantry|Aircraft|Smudge)\\]\\r?\\n.*?(?=^\\[|\\z)", RegexOptions.Multiline | RegexOptions.Singleline | RegexOptions.IgnoreCase).Replace(reader.ReadToEnd(), ""), "Name=Republic isolated profile integration", 1));
			var manager = new ModManagement(privateRoot);

			var imported = manager.Import(fixture, "共和国之辉 experimental compatibility");
			Assert.That(imported.Rules, Is.Not.Empty);
			Assert.That(Directory.GetFiles(manager.ContentDirectory(imported.Id), "*.art.ini", SearchOption.AllDirectories), Is.Not.Empty, "Source presentation metadata must be imported alongside rules.");
			manager.Activate(imported.Id);
			var snapshot = new LegacyModRuntimeOverlay(); snapshot.Initialize(mod, privateRoot);
			Assert.That(mod.ModFiles.Exists("codexsound.wav"), Is.True, "Loose Mod audio.bag must mount its own validated index.");
			Assert.That(mod.ModFiles.Exists("pla.shp"), Is.True, "The selected private Republic artwork must enter the runtime filesystem.");
			using var package = new Folder(Path.Combine(root, "mods/ra2/maps/south-pacific"));
			using var map = new Map(mod, package);

			snapshot.Apply(map);

			foreach (var style in new[] { "wide", "large" })
			{
				Assert.That(map.SequenceDefinitions.Nodes.Any(n => n.Key == style + "-production-republic-pla"), Is.True, "Missing " + style + " cameo. Actual keys: " + string.Join(",", map.SequenceDefinitions.Nodes.Where(n => n.Key.Contains("production-republic-pla")).Select(n => n.Key)));
				var cameoNode = map.SequenceDefinitions.Nodes.Single(n => n.Key == style + "-production-republic-pla");
				var file = cameoNode.Value.Nodes.Single(n => n.Key == "icon").Value.Nodes.Single(n => n.Key == "Filename").Value.Value;
				Assert.That(file, Is.EqualTo($"ra2|uibits/production-cameos-additions/pla.png"));
				Assert.That(mod.ModFiles.Exists(file), Is.True);
			}
			var republicPlaCameo = map.SequenceDefinitions.Nodes.Single(n => n.Key == "hd-production-republic-pla");
			Assert.That(republicPlaCameo.Value.Nodes.Single(n => n.Key == "icon").Value.Nodes.Single(n => n.Key == "Filename").Value.Value,
				Is.EqualTo("ra2|uibits/production-cameos-additions/pla.png"), "Republic-specific production icons should reuse our HD artwork for their resolved donor actor.");
			var rules = Ruleset.Load(mod, map, map.Tileset, map.RuleDefinitions, map.WeaponDefinitions, map.VoiceDefinitions, map.NotificationDefinitions, map.MusicDefinitions, map.ModelSequenceDefinitions);
			if (factoryOnly)
			{
				MultiFactoryProductionRuntimeTest.VerifyRepublicInheritance(rules);
				return;
			}
			Assert.That(rules.Actors["republic-pla"].TraitInfo<VoicedInfo>().VoiceSet, Is.EqualTo("republic-pla-voice"), "Source unit voices must use active sound.ini rather than donor defaults.");
			Assert.That(rules.Actors["republic-cmcv"].TraitInfo<TransformsInfo>().IntoActor, Is.EqualTo("republic-cacnst"));
			Assert.That(rules.Actors["republic-cacnst"].TraitInfo<TransformsInfo>().IntoActor, Is.EqualTo("republic-cmcv"));
			Assert.That(rules.Actors["republic-capowr"].TraitInfo<PowerInfo>().Amount, Is.EqualTo(150));
			foreach (var name in new[] { "republic-char", "republic-howi" })
			{
				var healing = rules.Actors[name].TraitInfos<OpenRA.Traits.TraitInfo>().SingleOrDefault(t => t.GetType().Name == "ChangesHealthInfo" && t.InstanceName == "RepublicSource");
				Assert.That(healing, Is.Not.Null, name + " must preserve source unconditional SelfHealing.");
				Assert.That(healing.GetType().GetField("Step").GetValue(healing), Is.EqualTo(1));
				Assert.That(healing.GetType().GetField("Delay").GetValue(healing), Is.EqualTo(24));
			}
			Assert.That(rules.Actors["republic-ghost2"].TraitInfos<TargetableInfo>().SelectMany(t => t.TargetTypes.ToArray()),
				Does.Not.Contain("MindControl"), "Source China SEAL is immune to psionics.");
			Assert.That(rules.Actors["republic-char"].TraitInfos<TargetableInfo>().SelectMany(t => t.TargetTypes.ToArray()),
				Does.Contain("ImmuneToRadiation").And.Not.Contain("MindControl"));

			Assert.That(rules.Actors["republic-canrct"].TraitInfo<FireWarheadsOnDeathInfo>().GetType().GetField("DamageModifier")?.GetValue(
				rules.Actors["republic-canrct"].TraitInfo<FireWarheadsOnDeathInfo>()), Is.EqualTo(50), "China reactor must preserve source half-strength death blast.");
			Assert.That(rules.Actors["republic-char"].TraitInfo<MobileInfo>().Locomotor, Is.EqualTo("amphibious"), "China's source AmphibiousCrusher miner must cross water.");
			Assert.That(rules.Actors["republic-char"].HasTraitInfo<OpenRA.Mods.RA2.Traits.ChronoResourceDeliveryInfo>(), Is.False, "China miner must not inherit Allied teleport unloading.");
			Assert.That(rules.Actors["republic-j10"].TraitInfo<AmmoPoolInfo>().Ammo, Is.EqualTo(3));
			Assert.That(rules.Actors["republic-j10"].TraitInfos<ArmamentInfo>().Select(a => a.Weapon),
				Does.Contain("legacy-custom-maverick2").And.Contain("legacy-custom-maverick2e"),
				"China aircraft must retain distinct normal and elite weapons.");
			Assert.That(rules.Actors["republic-pla"].TraitInfo<TakeCoverInfo>().DamageModifiers,
				Does.ContainKey("LegacyProneDamage600"), "Source Fire warhead deals sixfold damage to prone infantry.");
			Assert.That(rules.Weapons["legacy-custom-fireballlauncher"].Warheads.OfType<OpenRA.Mods.Common.Warheads.DamageWarhead>()
				.SelectMany(w => w.DamageTypes.ToArray()), Does.Contain("LegacyProneDamage600"));
			Assert.That(rules.Actors["republic-bggy"].TraitInfos<ArmamentInfo>().Select(a => a.Weapon).Distinct(),
				Does.Contain("legacy-custom-crmindcontrol").And.Contain("legacy-custom-cowshot")
				.And.Contain("legacy-custom-crterrorbomb").And.Contain("legacy-custom-crnuke"),
				"All source passenger modes need executable distinct weapons.");
			var gunner = rules.Actors["republic-bggy"].TraitInfos<OpenRA.Traits.TraitInfo>().SingleOrDefault(t => t.GetType().Name == "RepublicGunnerInfo");
			Assert.That(gunner, Is.Not.Null, "Eight passengers must select one gunner rather than enabling several weapons at once.");
			Assert.That(rules.Actors["republic-bggy"].TraitInfo<CargoInfo>().PassengerConditions, Is.Empty,
				"The first passenger controls gunner conditions, not every passenger.");
			Assert.That(rules.Actors["republic-hornet"].TraitInfo<RearmableInfo>().RearmActors, Does.Contain("republic-carrier2"));
			Assert.That(rules.Actors["republic-asw"].TraitInfo<RearmableInfo>().RearmActors, Does.Contain("republic-dest2"));
			Assert.That(rules.Actors["republic-carrier2"].TraitInfo<OpenRA.Mods.RA2.Traits.CarrierParentInfo>().RearmTicks, Is.EqualTo(166));
			Assert.That(rules.Actors["republic-ghost2"].TraitInfo<BuildableInfo>().Prerequisites,
				Does.Contain("~republic-cahand").And.Contain("republic-catech").And.Not.Contain("republic-capile"));
			Assert.That(rules.Actors["republic-carrier2"].TraitInfo<OpenRA.Mods.RA2.Traits.CarrierParentInfo>().Actors, Has.Length.EqualTo(10));
			Assert.That(rules.Actors[SystemActors.Player].TraitInfos<BaseBuilderBotModuleInfo>().All(b => b.ConstructionYardTypes.Contains("republic-cacnst")), Is.True);
			Assert.That(rules.Actors[SystemActors.Player].TraitInfos<UnitBuilderBotModuleInfo>().All(b => b.UnitsToBuild.ContainsKey("republic-pla")), Is.True);
			Assert.That(rules.Actors["republic-carefn"].TraitInfo<FreeActorInfo>().Actor, Is.EqualTo("republic-char"));
			Assert.That(rules.Actors["republic-cmcv"].TraitInfo<TooltipInfo>().Name, Does.Not.Contain("\uffff").And.Not.Contain("\ufffe"), "Source text padding must not appear as missing glyphs in unit names.");
			Assert.That(rules.Actors["republic-caweap"].TraitInfo<BuildableInfo>().Prerequisites, Does.Contain("~republic-cahand").And.Contain("~republic-cacnst").And.Contain("~republic-owner-caweap"));
			foreach (var bot in rules.Actors[SystemActors.Player].TraitInfos<BaseBuilderBotModuleInfo>())
				Assert.That(bot.RequiresCondition.Expression, Does.Not.Contain("OpenRA.Support"));
			Assert.That(rules.Actors["republic-caradr"].TraitInfos<ParatroopersPowerInfo>().Single().DropItems, Is.EqualTo(Enumerable.Repeat("republic-e1", 6)));
			Assert.That(rules.Actors["republic-caairp"].TraitInfos<ParatroopersPowerInfo>().SelectMany(p => p.DropItems), Does.Not.Contain("e1").And.Not.Contain("e2"));
			var world = rules.Actors[SystemActors.World];
			Assert.That(world.TraitInfos<StartingUnitsInfo>().Single(s => s.Class == "none" && s.Factions.Contains("cuba")).BaseActor, Is.EqualTo("republic-cmcv"));
			Assert.That(world.TraitInfos<FactionInfo>().Single(f => f.InternalName == "cuba").Name, Does.Contain("中国").Or.Contain("中國").Or.Contain("China"));
			typeof(ModData).GetField(nameof(ModData.RuntimeMapOverlay)).SetValue(mod, snapshot);
			mod.MapCache.LoadPreviewImages = false;
			mod.MapCache.LoadMaps();
			var profiles = mod.MapCache.MapLocations.Where(p => p.Key.Name.StartsWith(privateRoot, StringComparison.Ordinal)).ToArray();
			Assert.That(profiles, Has.Length.EqualTo(1), "Selected Mod maps must enter the actual cache through their isolated profile.");
			Assert.That(profiles[0].Key.Name, Does.Contain(snapshot.Fingerprint));
			var admitted = profiles[0].Key.Contents.Single(p =>
			{
				if (!p.EndsWith(".oramap", StringComparison.OrdinalIgnoreCase)) return false;
				using var candidate = profiles[0].Key.OpenPackage(p, mod.ModFiles);
				using var reader = new StreamReader(candidate.GetStream("map.yaml"));
				return Regex.IsMatch(reader.ReadToEnd(), "^Title: (republic-profile|Republic isolated profile integration)\\r?$", RegexOptions.Multiline);
			});
			using var importedPackage = profiles[0].Key.OpenPackage(admitted, mod.ModFiles);
			using var importedMap = new Map(mod, importedPackage);
			Assert.That(importedMap.InvalidCustomRules, Is.False, importedMap.InvalidCustomRulesException?.ToString());
			var reservations = (Dictionary<string, List<int>>)typeof(OpenRA.Graphics.SpriteCache)
				.GetField("reservationsByFilename", BindingFlags.Instance | BindingFlags.NonPublic)
				.GetValue(importedMap.Sequences.SpriteCache);
			Assert.That(reservations.ContainsKey("cow.shp"), Is.True);
			Assert.DoesNotThrow(() => importedMap.Sequences.SpriteCache.ValidateReservationAssets(reservations.Values.SelectMany(v => v)),
				"Every active sprite reservation must fit its actual source asset, including cow animations and shadows.");
			if (presentationOnly)
			{
				foreach (var style in new[] { "hd", "wide", "large" })
					Assert.That(importedMap.Sequences.HasImage(style + "-production-republic-pla"), Is.True,
						"The frozen, admitted Mod map must retain each production presentation variant.");
				return;
			}
			var spriteType = typeof(OpenRA.Mods.Common.Graphics.DefaultSpriteSequence);
			foreach (var image in importedMap.Sequences.Images.Where(i => i.StartsWith("republic-", StringComparison.Ordinal)))
				foreach (var sequenceName in importedMap.Sequences.Sequences(image))
				{
					var sequence = importedMap.Sequences.GetSequence(image, sequenceName);
					object Field(string name) => spriteType.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(sequence);
					var sources = ((System.Collections.IEnumerable)Field("spritesToLoad")).Cast<object>().ToArray();
					var tables = sources.Select(r => (int[])r.GetType().GetField("Frames").GetValue(r)).ToArray();
					if (Field("length") == null || sources.Length != 1) continue;
					var start = (int)Field("start"); var length = (int)Field("length"); var shadowStart = (int)Field("shadowStart");
					var indices = (List<int>)spriteType.GetMethod("CalculateFrameIndices", BindingFlags.Static | BindingFlags.NonPublic)
						.Invoke(null, new object[] { start, length, Field("stride") ?? length, Field("facings"), null, Field("transpose"), Field("reverseFacings"), -1 });
					var tableLength = tables.Sum(t => t?.Length ?? 0);
					var runtimeIndices = indices.Concat(shadowStart >= 0 ? indices.Select(i => i - start + shadowStart) : Enumerable.Empty<int>()).ToArray();
					if (tables[0] != null)
						Assert.That(runtimeIndices.All(i => i >= 0 && i < tableLength), Is.True, image + "/" + sequenceName + " compacted frame indices");
					var token = (int)sources[0].GetType().GetField("Token").GetValue(sources[0]);
					var cacheReservations = (System.Collections.IDictionary)typeof(OpenRA.Graphics.SpriteCache)
						.GetField("spriteReservations", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(importedMap.Sequences.SpriteCache);
					var reservation = cacheReservations[token];
					var reserved = (int[])reservation.GetType().GetField("Item1").GetValue(reservation);
					if (reserved != null)
						Assert.That(runtimeIndices.Select(i => tables[0] == null ? i : tables[0][i]).All(reserved.Contains), Is.True,
							image + "/" + sequenceName + " every runtime body/shadow frame must have been reserved");
				}
			var preview = mod.MapCache[importedMap.Uid];
			Assert.That(preview.WorldActorInfo.TraitInfos<FactionInfo>().Single(f => f.InternalName == "cuba").Name, Does.Contain("中国").Or.Contain("中國").Or.Contain("China"));
			Assert.That(preview.WorldActorInfo.TraitInfos<StartingUnitsInfo>().Single(s => s.Class == "none" && s.Factions.Contains("cuba")).BaseActor, Is.EqualTo("republic-cmcv"));
			Assert.That(preview.LoadRuleset().Actors.ContainsKey("republic-cmcv"), Is.True);
			var lobbyFactions = OpenRA.Mods.Common.Widgets.Logic.LobbyFactionCatalog.Create(mod.DefaultRules.Actors[SystemActors.World], preview.WorldActorInfo, "republic");
			Assert.That(lobbyFactions["cuba"].Name, Is.EqualTo(preview.WorldActorInfo.TraitInfos<FactionInfo>().Single(f => f.InternalName == "cuba").Name), "The actual lobby catalog must show China after selecting Republic.");
			Assert.That(lobbyFactions.ContainsKey("yuri"), Is.False, "Republic cannot offer an unsupported Yuri faction.");
			Assert.That(OpenRA.Mods.Common.Widgets.Logic.LobbyFactionCatalog.FlagImage("cuba", "republic"), Is.EqualTo("china"));
			Assert.That(OpenRA.Mods.Common.Widgets.Logic.LobbyFactionCatalog.FlagImage("cuba", null), Is.EqualTo("cuba"));
			Assert.That(OpenRA.Mods.Common.Widgets.Logic.LobbyFactionCatalog.Create(mod.DefaultRules.Actors[SystemActors.World], preview.WorldActorInfo, null).ContainsKey("yuri"), Is.False, "The selected map roster remains authoritative when no mode hint is supplied.");

			Assert.That(manager.List().Single().Reports.Any(r => r.Contains("Republic mode")), Is.True, "Actual conversion reports must be visible through the catalog.");
			var rulesPath = imported.Rules.Select(p => manager.ResolveContentFile(imported.Id, p)).First();
			using var rulesStream = File.OpenRead(rulesPath);
			var sourceRulesIni = new OpenRA.Mods.Common.FileFormats.IniFile(rulesStream);
			RepublicSpecialMechanicsTest.VerifyTransportConfiguration(rules, sourceRulesIni);
			RepublicSpecialMechanicsTest.VerifyPrismSupport(rules, sourceRulesIni);
			RepublicSpecialMechanicsTest.VerifyWeatherControl(rules, sourceRulesIni);
			RepublicSpecialMechanicsTest.VerifySupportBuildings(rules, sourceRulesIni);
			RepublicSpecialMechanicsTest.VerifyMissilePayloads(rules, sourceRulesIni);
			RepublicSpecialMechanicsTest.VerifyFlameLauncher(rules, sourceRulesIni);
			RepublicSpecialMechanicsTest.VerifyTrainingArmory(rules, sourceRulesIni);
			RepublicSpecialMechanicsTest.VerifyChronoConfiguration(rules, sourceRulesIni);
			MultiFactoryProductionRuntimeTest.VerifyRepublicInheritance(rules);
			RepublicWorldScenario.RunProductionAndDeployment(rules, sourceRulesIni);
			RepublicAiScenario.Run(rules);
			RepublicCombatScenario.Run(rules);
			RepublicFullMatchScenario.Run(rules);
			var republicCsfHash = CsfHash(mod);
			manager.SwitchVersion(null, () =>
			{
				using var restored = new ModData(mods["ra2"], mods);
				try
				{
					var restoredProfile = new LegacyModRuntimeOverlay(); restoredProfile.Initialize(restored, privateRoot);
					Assert.That(restored.ModFiles.Exists("codexsound.wav"), Is.False, "Mod audio must not leak back into base mode.");
					Assert.That(restoredProfile.SelectedModId, Is.Null);
					Assert.That(restoredProfile.ModeId, Is.Null);
					Assert.That(restoredProfile.PreviewRules, Is.Null);
					Assert.That(restored.DefaultRules.Actors[SystemActors.World].TraitInfos<FactionInfo>().Any(f => f.InternalName == "yuri"), Is.True);
					Assert.That(restored.DefaultRules.Actors.ContainsKey("republic-pla"), Is.False);
					Assert.That(CsfHash(restored), Is.EqualTo(baseCsfHash), "Returning to base must restore its resource bytes, not keep Mod text in a cache.");
				}
				finally { restored.ModFiles.UnmountAll(); }
			});
			Assert.That(snapshot.SelectedModId, Is.EqualTo(imported.Id), "A running immutable snapshot must not mutate when persisted selection changes.");
			manager.SwitchVersion(imported.Id, () =>
			{
				using var reselected = new ModData(mods["ra2"], mods);
				try
				{
					var selectedProfile = new LegacyModRuntimeOverlay(); selectedProfile.Initialize(reselected, privateRoot);
					Assert.That(selectedProfile.Fingerprint, Is.EqualTo(snapshot.Fingerprint));
					Assert.That(CsfHash(reselected), Is.EqualTo(republicCsfHash));
					using var replayed = new Map(reselected, package); selectedProfile.Apply(replayed);
					var replayedRules = Ruleset.Load(reselected, replayed, replayed.Tileset, replayed.RuleDefinitions, replayed.WeaponDefinitions, replayed.VoiceDefinitions, replayed.NotificationDefinitions, replayed.MusicDefinitions, replayed.ModelSequenceDefinitions);
					Assert.That(replayedRules.Actors["republic-pla"].TraitInfo<VoicedInfo>().VoiceSet, Is.EqualTo("republic-pla-voice"));
					Assert.That(replayedRules.Actors[SystemActors.World].TraitInfos<FactionInfo>().Any(f => f.InternalName == "yuri"), Is.False);
				}
				finally { reselected.ModFiles.UnmountAll(); }
			});
			Console.WriteLine("Republic → base → Republic verified: source text bytes, faction roster, private units and sound profile restored without cross-profile leakage.");
			File.WriteAllLines(Path.Combine(privateRoot, "validated-rules.yaml"), map.RuleDefinitions.ToLines("Rules"));
			Console.WriteLine("Validated private Republic overlay: " + privateRoot + "; fingerprint " + snapshot.Fingerprint);
		}
	}
}

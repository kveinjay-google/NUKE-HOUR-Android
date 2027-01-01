using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using OpenRA.Mods.Cnc.FileSystem;
using OpenRA.Mods.Common.FileFormats;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using OpenRA.Mods.RA2.Missions;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class RetailCampaignGuidanceTest
	{
		static string Root([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file), "../.."));

		[Test]
		public void CampaignCreationActionIsAvailableBeyondMapScenarios()
		{
			Assert.That(Ra2MissionRuntimeSemantics.CampaignActionOpcodes, Does.Contain(125));
		}

		[Test]
		public void RetailTypeIndicesDeduplicateBeforeAppendingMapTypes()
		{
			var types = Ra2MissionTypeRegistry.Build(new[] { "GAPOWR", "NAPSYA", "napsya", "NAPSYB" },
				new[] { "CAPOWR01", "gapowr", "CAPOWR02" });
			Assert.That(types, Is.EqualTo(new[] { "gapowr", "napsis", "napsis", "capowr01", "capowr02" }));
			var retail = Enumerable.Range(0, 402).Select(i => "B" + i).Concat(new[] { "B20" });
			Assert.That(Ra2MissionTypeRegistry.Build(retail, new[] { "CAPOWR01" })[402], Is.EqualTo("capowr01"));
		}

		[Test]
		public void BaseGameSharedTypeIndicesFollowLayerAndCategoryRegistrationOrder()
		{
			static IniFile Ini(string text) => new(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text)));
			var rules = Ini("[General]\nLargeVisceroid=VISC_LRG\nSmallVisceroid=VISC_SML\n" +
				"[InfantryTypes]\n1=E1\n[AircraftTypes]\n1=ORCA\n[VehicleTypes]\n1=VISC_SML\n2=HTNK\n" +
				"[BuildingTypes]\n9=GAPOWR\n1=NAPSYA\n4=napsya\n6=NAPSYB\n7=<none>\n");
			var language = Ini("[BuildingTypes]\n9=GAREFN\n");
			var map = Ini("[BuildingTypes]\n9=GAPOWR\n1=CAMAP\n[VehicleTypes]\n1=CAMAP\n");

			Assert.That(Ra2MissionTypeRegistry.BuildBaseGameShared(rules, language, map), Is.EqualTo(new[]
			{
				"VISC_LRG", "VISC_SML", "GAPOWR", "NAPSYA", "NAPSYB", "HTNK", "ORCA", "E1", "GAREFN", "CAMAP", "CAMAP"
			}));
		}

		[Test]
		public void CampaignLongChineseLinesWrapWithoutLosingUnicodeText()
		{
			Assert.That(RetailCampaignTextLayout.WrapLongLines("\n\na\n", 2, s => s.Length), Is.EqualTo("\n\na\n"));
			var text = "当前任务：保护工程师并占领发电厂。";
			var wrapped = RetailCampaignTextLayout.WrapLongLines(text, 6, s => s.Length);
			Assert.That(wrapped.Split('\n').All(l => l.Length <= 6), Is.True);
			Assert.That(wrapped.Replace("\n", ""), Is.EqualTo(text));
			Assert.That(RetailCampaignTextLayout.WrapLongLines("A😀B", 2, s => s.Length), Is.EqualTo("A\n😀\nB"));
			Assert.That(RetailCampaignTextLayout.WrapLongLines("a\nb", 2, s => s.Length), Is.EqualTo("a\nb"));
			Assert.That(RetailCampaignTextLayout.WrapLongLines("abc", 0, s => s.Length), Is.EqualTo("abc"));
		}

		[Test]
		public void ReinforcementHandoffsBatchAndDoNotStealAnActiveCamera()
		{
			var policy = new RetailCampaignHandoffPolicy();
			Assert.That(policy.Observe(0, true, false, false), Is.EqualTo(0));
			Assert.That(policy.Observe(25, true, false, false), Is.EqualTo(0));
			Assert.That(policy.Observe(50, true, false, false), Is.EqualTo(2), "One grouped notice with camera focus.");
			Assert.That(policy.Observe(75, true, false, false), Is.EqualTo(0), "Staggered arrivals must not immediately steal the camera again.");
			Assert.That(policy.Observe(299, true, true, false), Is.EqualTo(0));
			Assert.That(policy.Observe(300, true, false, false), Is.EqualTo(1), "A recent camera movement must preserve the player's view while still notifying.");
			Assert.That(policy.Observe(350, true, false, true), Is.EqualTo(0));
			Assert.That(policy.Observe(550, true, false, true), Is.EqualTo(1), "Do not pull the camera away from selected units.");
		}

		[Test]
		public void EmptyHandoffQueueResetsBatchWindowWithoutDelayingForever()
		{
			var policy = new RetailCampaignHandoffPolicy();
			Assert.That(policy.Observe(0, true, false, false), Is.EqualTo(0));
			Assert.That(policy.Observe(25, false, false, false), Is.EqualTo(0));
			Assert.That(policy.Observe(50, true, false, false), Is.EqualTo(0));
			Assert.That(policy.Observe(75, true, false, false), Is.EqualTo(0));
			Assert.That(policy.Observe(100, true, false, false), Is.EqualTo(2));
		}

		[Test]
		public void ExpansionPowerObjectiveExplainsLoadedEngineerAndNormalUnloadControl()
		{
			var chinese = File.ReadAllLines(Path.Combine(Root(), "mods/ra2/fluent/zh-CN/chrome.ftl"))
				.Single(line => line.StartsWith("mission-yr-allied-01-initial-task =", StringComparison.Ordinal));
			var english = File.ReadAllLines(Path.Combine(Root(), "mods/ra2/fluent/chrome.ftl"))
				.Single(line => line.StartsWith("mission-yr-allied-01-initial-task =", StringComparison.Ordinal));
			Assert.That(chinese, Does.Contain("多功能步兵车").And.Contain("部署").And.Contain("卸下").And.Contain("占领"));
			Assert.That(english, Does.Contain("IFV").And.Contain("Deploy").And.Contain("unload").And.Contain("capture"));
		}

		[Test]
		public void CampaignGridSupportsRetailTimeMachineSightWithoutClampingVisibility()
		{
			var manifest = MiniYaml.FromFile(Path.Combine(Root(), "mods/ra2/mod.yaml"));
			var grid = new MapGrid(manifest.Single(node => node.Key == "MapGrid").Value);
			// all01umd's time machine has Sight=100. Shroud includes an extra
			// half-cell for terrain height, requiring a 101-cell lookup.
			Assert.That(grid.MaximumTileSearchRange, Is.GreaterThanOrEqualTo(101));
		}

		[Test]
		public void InspectUserOwnedExpansionCampaignArchive()
		{
			var path = Environment.GetEnvironmentVariable("NUKE_HOUR_YR_CAMPAIGN_ARCHIVE");
			if (string.IsNullOrEmpty(path)) Assert.Ignore("Optional local retail archive audit.");
			var output = Environment.GetEnvironmentVariable("NUKE_HOUR_YR_CAMPAIGN_AUDIT_OUTPUT");
			Assert.That(output, Is.Not.Null.And.Not.Empty);
			Directory.CreateDirectory(output);
			var names = (from prefix in new[] { "all", "sov" }
				from number in Enumerable.Range(1, 12)
				from suffix in Enumerable.Range(97, 26).Select(c => ((char)c) + "md").Append("md")
				select $"{prefix}{number:00}{suffix}.map").ToArray();
			using var package = new MixLoader.MixFile(File.OpenRead(path), path, names);
			var maps = package.Contents.Where(n => n.EndsWith(".map", StringComparison.OrdinalIgnoreCase)).OrderBy(n => n).ToArray();
			Assert.That(maps.Length, Is.GreaterThan(0));
			foreach (var name in maps)
			{
				using var input = package.GetStream(name);
				using var data = new MemoryStream();
				input.CopyTo(data);
				File.WriteAllBytes(Path.Combine(output, Path.GetFileName(name)), data.ToArray());
			}
			File.WriteAllLines(Path.Combine(output, "archive-identity.txt"),
				new[] { path, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))) }.Concat(maps));
		}

		[Test]
		public void ExpansionVictoryReferencesResolveToTheActualPlayerInAllFourteenRetailMaps()
		{
			var input = Environment.GetEnvironmentVariable("NUKE_HOUR_YR_CAMPAIGN_AUDIT_OUTPUT");
			var output = Environment.GetEnvironmentVariable("NUKE_HOUR_YR_HOUSE_AUDIT_OUTPUT");
			if (string.IsNullOrEmpty(input) || string.IsNullOrEmpty(output)) Assert.Ignore("Optional private retail house audit.");
			Directory.CreateDirectory(output);
			var records = Directory.GetFiles(input, "*.map").OrderBy(path => path).Select(path =>
			{
				var bytes = File.ReadAllBytes(path);
				var ini = new OpenRA.Mods.Common.FileFormats.IniFile(new MemoryStream(bytes));
				var source = Ra2MissionSource.Parse(new MemoryStream(bytes));
				var player = ini.GetSection("Basic", true).GetValue("Player", "");
				var winners = source.Actions.Values.SelectMany(actions => actions.Operations).Where(action => action.Opcode == 1)
					.Select(action => Ra2MissionHouseReference.Resolve(ini, action.Parameters[1], retailExpansion: true)).ToArray();
				return new { Map = Path.GetFileName(path), Sha256 = Convert.ToHexString(SHA256.HashData(bytes)), Player = player, Winners = winners };
			}).ToArray();
			File.WriteAllText(Path.Combine(output, "victory-house-references.json"), System.Text.Json.JsonSerializer.Serialize(records,
				new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
			Assert.That(records.Length, Is.EqualTo(14));
			foreach (var record in records)
			{
				Assert.That(record.Winners, Is.Not.Empty, record.Map);
				Assert.That(record.Winners, Does.Not.Contain(null), record.Map);
				Assert.That(record.Winners, Does.Contain(record.Player), record.Map);
			}
		}

		[Test]
		public void InspectUserOwnedGoldenGateBridgeFramesWithoutGraphics()
		{
			var root = Environment.GetEnvironmentVariable("OPENRA_RA2_RETAIL_ROOT");
			var output = Environment.GetEnvironmentVariable("NUKE_HOUR_YR_BRIDGE_ART_AUDIT_OUTPUT");
			if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(output)) Assert.Ignore("Optional private bridge artwork audit.");
			Directory.CreateDirectory(output);
			var results = new System.Collections.Generic.List<object>();
			var names = new[] { "ctsanf04.shp", "casanf04.shp", "cusanf04.shp", "cgsanf04.shp", "cnsanf04.shp", "clsanf04.shp" };
			using var database = new OpenRA.Mods.Cnc.FileFormats.XccGlobalDatabase(
				File.OpenRead(Path.Combine(Root(), "engine", "global mix database.dat")));
			foreach (var archiveName in new[] { "ra2.mix", "ra2md.mix" })
			{
				using var archive = new MixLoader.MixFile(File.OpenRead(Path.Combine(root, archiveName)), archiveName,
					database.Entries);
				var packages = archive.Contents.Where(n => n.EndsWith(".mix", StringComparison.OrdinalIgnoreCase)).OrderBy(n => n, StringComparer.Ordinal).ToArray();
				Assert.That(packages.Length, Is.InRange(1, 64), archiveName);
				foreach (var nested in packages)
				{
					using var childStream = archive.GetStream(nested);
					using var child = new MixLoader.MixFile(childStream, nested, names);
					foreach (var name in child.Contents.OrderBy(n => n, StringComparer.Ordinal))
					{
						using var sprite = child.GetStream(name);
						Assert.That(sprite.Length, Is.LessThan(16 * 1024 * 1024), name);
						using var hasher = SHA256.Create();
						var sha = Convert.ToHexString(hasher.ComputeHash(sprite));
						sprite.Position = 0;
						var loader = new OpenRA.Mods.Common.SpriteLoaders.ShpTSLoader();
						Assert.That(loader.TryParseSprite(sprite, name, out var frames, out _), Is.True, name);
						results.Add(new { Archive = archiveName, Nested = nested, Name = name, Sha256 = sha,
							FrameCount = frames.Length, Frames = frames.Select((f, i) => new { Index = i,
								Width = f.Size.Width, Height = f.Size.Height, CanvasWidth = f.FrameSize.Width,
								CanvasHeight = f.FrameSize.Height, Nonzero = f.Data?.Count(b => b != 0) ?? 0 }).ToArray() });
					}
				}
			}
			File.WriteAllText(Path.Combine(output, "bridge-art-frames.json"), System.Text.Json.JsonSerializer.Serialize(results,
				new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
			Assert.That(results, Is.Not.Empty, "User-owned bridge art must actually decode; no GPU or placeholder pixels are used.");
		}

		[Test]
		public void InspectUserOwnedExpansionTypeRegistry()
		{
			var root = Environment.GetEnvironmentVariable("OPENRA_RA2_RETAIL_ROOT");
			var output = Environment.GetEnvironmentVariable("NUKE_HOUR_YR_RULES_AUDIT_OUTPUT");
			if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(output)) Assert.Ignore("Optional private retail rules audit.");
			Directory.CreateDirectory(output);
			using var archive = new MixLoader.MixFile(File.OpenRead(Path.Combine(root, "ra2md.mix")),
				"ra2md.mix", new[] { "localmd.mix" });
			using var localStream = archive.GetStream("localmd.mix");
			Assert.That(localStream, Is.Not.Null);
			using var local = new MixLoader.MixFile(localStream, "localmd.mix", new[] { "rulesmd.ini" });
			using var stream = local.GetStream("rulesmd.ini");
			Assert.That(stream, Is.Not.Null);
			using var data = new MemoryStream();
			stream.CopyTo(data);
			var bytes = data.ToArray();
			File.WriteAllBytes(Path.Combine(output, "rulesmd.ini"), bytes);
			File.WriteAllText(Path.Combine(output, "rulesmd.sha256"), Convert.ToHexString(SHA256.HashData(bytes)));
			var ini = new OpenRA.Mods.Common.FileFormats.IniFile(new MemoryStream(bytes, writable: false));
			var registry = ini.GetSection("BuildingTypes", true).Select((entry, index) =>
				new { Index = index, Key = entry.Key, Type = entry.Value }).ToArray();
			File.WriteAllText(Path.Combine(output, "building-types.json"), System.Text.Json.JsonSerializer.Serialize(registry,
				new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
			Assert.That(registry.Length, Is.GreaterThan(300));
		}

		[Test]
		public void InspectUserOwnedExpansionMissionText()
		{
			var root = Environment.GetEnvironmentVariable("OPENRA_RA2_RETAIL_ROOT");
			var output = Environment.GetEnvironmentVariable("NUKE_HOUR_YR_CAMPAIGN_AUDIT_OUTPUT");
			if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(output)) Assert.Ignore("Optional private retail text audit.");
			using var archive = new MixLoader.MixFile(File.OpenRead(Path.Combine(root, "langmd.mix")), "langmd.mix", new[] { "ra2md.csf" });
			Assert.That(archive.Contains("ra2md.csf"), Is.True);
			using var stream = archive.GetStream("ra2md.csf");
			var table = Ra2CsfTable.Parse(stream);
			var texts = Directory.GetFiles(output, "*.map").ToDictionary(Path.GetFileName,
				path => System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(path), @"(?i)MISSION:[a-z0-9]+")
					.Select(m => m.Value).Distinct(StringComparer.OrdinalIgnoreCase)
					.ToDictionary(key => key, key => table.TryResolve(key, out var value) ? value : "MISSING"));
			File.WriteAllText(Path.Combine(output, "mission-text.json"), System.Text.Json.JsonSerializer.Serialize(texts,
				new System.Text.Json.JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
			Assert.That(texts.Count, Is.EqualTo(14));
		}

		[Test]
		public void ExpansionReinforcementAnnouncementHasLocalizedSubtitleWithoutReplacingObjective()
		{
			const string cue = "EVA_ReinforcementsHaveArrived";
			foreach (var mission in new[] { "yr-allied-01", "yr-allied-02", "yr-soviet-01", "yr-soviet-05" })
			{
				Assert.That(RetailCampaignSpeechText.MessageId(mission, cue), Is.EqualTo("campaign-reinforcements-arrived"));
				Assert.That(RetailCampaignSpeechText.CurrentTaskAfterSpeech(mission, cue, "current goal", "reinforcements"), Is.EqualTo("current goal"));
			}
			Assert.That(RetailCampaignSpeechText.MessageId("soviet-02", cue), Is.Null);
			foreach (var language in new[] { "", "zh-CN" })
				Assert.That(File.ReadLines(Path.Combine(Root(), "mods/ra2/fluent", language, "chrome.ftl"))
					.Any(line => line.StartsWith("campaign-reinforcements-arrived =", StringComparison.Ordinal)), Is.True, language);
		}

		[Test]
		public void RetailExpansionReinforcementTriggersUseTheLocalizedAnnouncement()
		{
			var input = Environment.GetEnvironmentVariable("NUKE_HOUR_YR_CAMPAIGN_AUDIT_OUTPUT");
			if (string.IsNullOrEmpty(input)) Assert.Ignore("Optional private retail speech-trigger audit.");
			const string cue = "EVA_ReinforcementsHaveArrived";
			var matches = 0;
			foreach (var mission in OpenRA.Mods.RA2.Content.RetailCampaignCatalog.Missions.Where(m => m.IsExpansion))
			{
				using var stream = File.OpenRead(Path.Combine(input, mission.SourceNames[0]));
				var source = Ra2MissionSource.Parse(stream);
				if (!source.Actions.Values.SelectMany(a => a.Operations).Any(a => a.Opcode == 21 &&
					string.Equals(a.Parameters[1], cue, StringComparison.OrdinalIgnoreCase))) continue;
				matches++;
				Assert.That(RetailCampaignSpeechText.MessageId(mission.Id, cue), Is.EqualTo("campaign-reinforcements-arrived"), mission.Id);
				Assert.That(RetailCampaignSpeechText.CurrentTaskAfterSpeech(mission.Id, cue, "current goal", "reinforcements"), Is.EqualTo("current goal"), mission.Id);
			}
			Assert.That(matches, Is.EqualTo(9), "Check the actual retail maps rather than synthetic cues.");
		}

		[Test]
		public void AllFourteenRetailExpansionMapsActuallyContainLocalizedSpokenGuidanceCues()
		{
			var input = Environment.GetEnvironmentVariable("NUKE_HOUR_YR_CAMPAIGN_AUDIT_OUTPUT");
			if (string.IsNullOrEmpty(input)) Assert.Ignore("Optional private retail speech-trigger audit.");
			var missions = OpenRA.Mods.RA2.Content.RetailCampaignCatalog.Missions.Where(m => m.IsExpansion).ToArray();
			Assert.That(missions.Length, Is.EqualTo(14));
			foreach (var mission in missions)
			{
				using var stream = File.OpenRead(Path.Combine(input, mission.SourceNames[0]));
				var source = Ra2MissionSource.Parse(stream);
				var cues = source.Actions.Values.SelectMany(a => a.Operations).Where(a => a.Opcode == 21)
					.Select(a => a.Parameters[1]).ToArray();
				Assert.That(cues.Any(cue => RetailCampaignSpeechText.MessageId(mission.Id, cue) != null), Is.True,
					mission.Id + ": a fabricated or misspelled cue must not count as runtime guidance coverage.");
			}
		}

		[TestCase("yr-allied-01", "Mis_xA1_EvaMorePower", "retail-mission-getpower")]
		[TestCase("yr-allied-02", "Mis_xA2_EvaGrindersGone", "retail-mission-yuribase")]
		[TestCase("yr-allied-03", "Mis_xA3_EvaDestroyNuke", "retail-mission-killnuke")]
		[TestCase("yr-allied-04", "Mis_xA4_EvaRescueEinstein", "retail-mission-rescueeinstein")]
		[TestCase("yr-allied-05", "Mis_xA5_EvaGarrison", "campaign-guidance-garrison")]
		[TestCase("yr-allied-06", "Mis_xA6_CarvilleProtectParl", "retail-mission-all6obj1")]
		[TestCase("yr-allied-07", "Mis_xA7_EvaBuildUpQuickly", "mission-yr-allied-07-initial-task")]
		[TestCase("yr-soviet-01", "Mis_xS1_ZofiaEngineersForPower", "retail-mission-hintpowr")]
		[TestCase("yr-soviet-02", "Mis_xS2_ZofiaBriefing01", "mission-yr-soviet-02-initial-task")]
		[TestCase("yr-soviet-03", "Mis_xS3_ZofiaBriefing01", "mission-yr-soviet-03-initial-task")]
		[TestCase("yr-soviet-04", "Mis_xS4_ZofiaGetRomanovToAirport", "retail-mission-takeromanov")]
		[TestCase("yr-soviet-05", "Mis_xS5_ZofiaBriefing01", "mission-yr-soviet-05-initial-task")]
		[TestCase("yr-soviet-06", "Mis_xS6_ZofiaGoToTheEast", "campaign-guidance-lunar-east")]
		[TestCase("yr-soviet-07", "Mis_xS7_ZofiaAllianceWarning", "retail-mission-combowarn02")]
		[TestCase("yr-soviet-07", "Mis_xS7_ZofiaBackDoorNotice", "retail-mission-yrfortressbackdoor")]
		[TestCase("yr-allied-01", "Mis_xA1_TanyaSwimHint", "retail-mission-alcatraz")]
		[TestCase("yr-allied-03", "Mis_xA3_EvaNeedPower", "campaign-guidance-restore-power")]
		[TestCase("yr-allied-03", "Mis_xA3_EvaSnipersComing", "retail-mission-warnsnpe")]
		[TestCase("yr-allied-04", "Mis_xA4_EvaDestroyYuriBase", "retail-mission-destroyyuri04a")]
		[TestCase("yr-allied-04", "Mis_xA4_EvaCaptureDerricks", "retail-mission-derrickhint")]
		[TestCase("yr-allied-05", "Mis_xA5_EvaAirportHint", "retail-mission-lax")]
		[TestCase("yr-allied-06", "Mis_xA6_CarvilleBuildDefense", "retail-mission-all6obj1")]
		[TestCase("yr-soviet-01", "Mis_xS1_ZofiaNavalAttack", "retail-mission-sov1obj1")]
		[TestCase("yr-soviet-01", "Mis_xS1_ZofiaCapTimeMachine", "retail-mission-sov1obj2")]
		[TestCase("yr-soviet-01", "Mis_xS1_ZofiaSaveTimeMach", "retail-mission-sov1obj5")]
		[TestCase("yr-soviet-01", "Mis_xS1_ZofiaDoNotKillPower", "retail-mission-attack3")]
		[TestCase("yr-soviet-01", "Mis_xS1_ZofiaSovietBase", "retail-mission-sov1obj6")]
		[TestCase("yr-soviet-02", "Mis_xS2_ZofiaChronosphere", "retail-mission-sov2obj2")]
		[TestCase("yr-soviet-03", "Mis_xS3_ZofiaAmbushBeReady", "retail-mission-wrnambsh")]
		[TestCase("yr-soviet-03", "Mis_xS3_ZofiaLookOutForSniper", "retail-mission-warnsnpe")]
		[TestCase("yr-soviet-04", "Mis_xS4_ZofiaRomanovCaptured", "retail-mission-recoverromanov")]
		[TestCase("yr-soviet-04", "Mis_xS4_ZofiaSafeToEvac", "retail-mission-takeromanov")]
		public void ExpansionSpokenGuidanceUsesMissionScopedLocalizedInstructions(string mission, string cue, string expected)
		{
			var input = Environment.GetEnvironmentVariable("NUKE_HOUR_YR_CAMPAIGN_AUDIT_OUTPUT");
			if (!string.IsNullOrEmpty(input))
			{
				var definition = OpenRA.Mods.RA2.Content.RetailCampaignCatalog.Missions.Single(m => m.Id == mission);
				using var stream = File.OpenRead(Path.Combine(input, definition.SourceNames[0]));
				var source = Ra2MissionSource.Parse(stream);
				Assert.That(source.Actions.Values.SelectMany(a => a.Operations).Where(a => a.Opcode == 21)
					.Select(a => a.Parameters[1]), Does.Contain(cue), "Guidance must be attached to an actual retail trigger.");
			}
			Assert.That(RetailCampaignSpeechText.MessageId(mission, cue), Is.EqualTo(expected));
			Assert.That(RetailCampaignSpeechText.MessageId("allied-02", cue), Is.Null);
			Assert.That(RetailCampaignSpeechText.MessageId("yr-unknown-01", cue), Is.Null);
			Assert.That(TaskAfterSpeech(mission, cue, "Later objective", "Spoken reminder"), Is.EqualTo("Later objective"),
				"Spoken reminders must not rewind objectives already advanced by a real map trigger.");
			foreach (var language in new[] { "", "zh-CN" })
				Assert.That(File.ReadLines(Path.Combine(Root(), "mods/ra2/fluent", language, "chrome.ftl"))
					.Any(line => line.StartsWith(expected + " =", StringComparison.Ordinal)), Is.True, language + ": " + expected);
		}

		[TestCase("Mis_S1_SofiaRepairBridge", "retail-mission-sov1b")]
		[TestCase("Mis_S1_SofiaUrbanHint", "retail-mission-sov1c")]
		[TestCase("Mis_S1_SofiaBuildPower", "retail-mission-sov1e")]
		[TestCase("Mis_S1_SofiaDestroyPentagon", "retail-mission-sov01a")]
		public void SovietOpeningInstructionsHaveLocalizedSubtitles(string cue, string expected)
		{
			Assert.That(RetailCampaignSpeechText.MessageId("soviet-01", cue), Is.EqualTo(expected));
			Assert.That(RetailCampaignSpeechText.MessageId("allied-02", cue), Is.Null);
		}

		[TestCase("allied-01", "Mis_A1_EvaUrbanWarning", "Repair the bridge")]
		[TestCase("allied-01", "EVA_ReinforcementsHaveArrived", "Repair the bridge")]
		[TestCase("allied-01", "EVA_NewObjectiveReceived", "Repair the bridge")]
		[TestCase("allied-01", "EVA_BattlefieldControlOnline", "Repair the bridge")]
		[TestCase("soviet-01", "Mis_S1_SofiaReinforcements", "Build power")]
		[TestCase("allied-02", "Mis_A1_EvaRepairBridge", "Current objective")]
		public void TransientSpeechPreservesCurrentObjective(string mission, string cue, string current)
		{
			Assert.That(TaskAfterSpeech(mission, cue, current, "Temporary subtitle"), Is.EqualTo(current));
		}

		[TestCase("allied-01", "Mis_A1_EvaRepairBridge")]
		[TestCase("allied-01", "Mis_A1_EvaReachFort")]
		[TestCase("soviet-01", "Mis_S1_SofiaBuildPower")]
		[TestCase("soviet-01", "Mis_S1_SofiaDestroyPentagon")]
		public void ExplicitSpokenInstructionsUpdateCurrentObjective(string mission, string cue)
		{
			Assert.That(TaskAfterSpeech(mission, cue, "Previous objective", "New instruction"), Is.EqualTo("New instruction"));
		}

		static string TaskAfterSpeech(string mission, string cue, string current, string subtitle)
		{
			var method = typeof(RetailCampaignSpeechText).GetMethod("CurrentTaskAfterSpeech");
			Assert.That(method, Is.Not.Null, "Speech must distinguish transient subtitles from persistent objectives.");
			return (string)method.Invoke(null, new object[] { mission, cue, current, subtitle });
		}

		[TestCase("MISSION:OBJECTIVE1")]
		[TestCase("MISSION:ALL05G")]
		[TestCase("MISSION:ALL05K")]
		[TestCase("MISSION:SOV11E")]
		[TestCase("MISSION:SOV11G")]
		[TestCase("MISSION:ALL01I")]
		[TestCase("MISSION:ALL01Q")]
		[TestCase("MISSION:ALL01T")]
		public void ScriptedHintsDoNotOverwritePersistentObjective(string key)
		{
			var method = typeof(RetailMissionText).GetMethod("CurrentTaskAfterText");
			Assert.That(method, Is.Not.Null, "Scripted text must also separate hints from objectives.");
			Assert.That(method.Invoke(null, new object[] { "allied-01", key, "Destroy the supply base", "Temporary hint" }),
				Is.EqualTo("Destroy the supply base"));
		}

		[TestCase("allied-01", "MISSION:ALL01A")]
		[TestCase("allied-01", "MISSION:ALL01B")]
		[TestCase("allied-01", "MISSION:ALL01H")]
		[TestCase("allied-01", "MISSION:ALL01F")]
		[TestCase("allied-01", "CUSTOM:Instruction")]
		[TestCase("soviet-01", "MISSION:ALL01I")]
		public void MissionObjectivesAndCustomTextStillUpdateTask(string mission, string key)
		{
			Assert.That(RetailMissionText.CurrentTaskAfterText(mission, key, "Old task", "New task"), Is.EqualTo("New task"));
		}

		[TestCase("MISSION:BoomerAttack")]
		[TestCase("MISSION:Obj1Comp")]
		[TestCase("MISSION:ParlHint")]
		[TestCase("MISSION:MoreEngn")]
		public void ExpansionWarningsAndCompletionSubtitlesPreserveActiveTask(string key)
		{
			Assert.That(RetailMissionText.CurrentTaskAfterText("yr-soviet-01", key, "Capture four power plants", "Warning"), Is.EqualTo("Capture four power plants"));
		}

		[TestCase("MISSION:GetPower")]
		[TestCase("MISSION:Sov1Obj5")]
		[TestCase("MISSION:TakeRomanov")]
		public void ExpansionStageInstructionsUpdatePersistentTask(string key)
		{
			Assert.That(RetailMissionText.CurrentTaskAfterText("yr-soviet-01", key, "Old", "Next task"), Is.EqualTo("Next task"));
		}

		[Test]
		public void ActualEarlyCompletionAndFortHandoffAdvanceWithoutLateObjectiveRegression()
		{
			var progress = new RetailCampaignGuidanceProgress();
			Assert.That(progress.Observe("allied-01", "MISSION:ALL01A"), Is.EqualTo("MISSION:ALL01A"));
			Assert.That(progress.Observe("allied-01", "MISSION:Objective1"), Is.EqualTo("MISSION:ALL01B"));
			Assert.That(progress.Observe("allied-01", "MISSION:ALL01Q"), Is.Null);
			Assert.That(progress.Observe("allied-01", "Mis_A1_EvaControlFort"), Is.EqualTo("MISSION:ALL01H"));
			Assert.That(progress.Observe("allied-01", "MISSION:ALL01A"), Is.Empty);
			Assert.That(progress.Observe("allied-01", "MISSION:ALL01B"), Is.Empty);
			Assert.That(progress.Observe("allied-01", "MISSION:ALL01H"), Is.Empty);
		}

		[Test]
		public void ExpansionTimeTravelExplainsDefenseAndDoesNotRegressToPowerTask()
		{
			var progress = new RetailCampaignGuidanceProgress();
			Assert.That(progress.Observe("yr-allied-01", "MISSION:Objective1"), Is.EqualTo("MISSION:YRTimeTravel"));
			Assert.That(progress.Observe("yr-allied-01", "TRIGGER:0A8E0E9C"), Is.EqualTo("MISSION:YRDefendTimeMachine"));
			Assert.That(progress.Observe("yr-allied-01", "Mis_xA1_EvaMorePower"), Is.Empty);
			Assert.That(progress.Observe("yr-allied-01", "Mis_xA1_TanyaSwimHint"), Is.EqualTo("MISSION:Alcatraz"));
			Assert.That(progress.Observe("yr-allied-01", "TRIGGER:0A8E0E9C"), Is.Empty);
		}

		[TestCase("087C0D5C")]
		[TestCase("087C0E4C")]
		[TestCase("087C0F3C")]
		public void ExpansionArmorWaveUpdatesDefenseTask(string trigger)
		{
			var progress = new RetailCampaignGuidanceProgress();
			Assert.That(progress.Observe("yr-allied-01", "TRIGGER:0A8E0E9C"), Is.EqualTo("MISSION:YRDefendTimeMachine"));
			Assert.That(progress.Observe("yr-allied-01", "TRIGGER:" + trigger), Is.EqualTo("MISSION:YRDefendTimeMachineArmor"));
			Assert.That(progress.Observe("yr-allied-01", "TRIGGER:0A8E0E9C"), Is.Empty);
			Assert.That(progress.Observe("yr-allied-01", "Mis_xA1_TanyaSwimHint"), Is.EqualTo("MISSION:Alcatraz"));
			Assert.That(progress.Observe("yr-allied-01", "TRIGGER:" + trigger), Is.Empty);
		}

		[Test]
		public void ExpansionTanyaLossExplainsCarrierBackupWithoutRevertingToTanya()
		{
			var progress = new RetailCampaignGuidanceProgress();
			Assert.That(progress.Observe("yr-allied-01", "Mis_xA1_TanyaSwimHint"), Is.EqualTo("MISSION:Alcatraz"));
			Assert.That(progress.Observe("yr-allied-01", "TRIGGER:089B82BC"), Is.EqualTo("MISSION:YRCarrierBackup"));
			Assert.That(progress.Observe("yr-allied-01", "MISSION:Alcatraz"), Is.Empty);
			Assert.That(new RetailCampaignGuidanceProgress().Observe("yr-allied-02", "TRIGGER:089B82BC"), Is.Null);
			foreach (var language in new[] { "", "zh-CN" })
				Assert.That(File.ReadLines(Path.Combine(Root(), "mods/ra2/fluent", language, "chrome.ftl"))
					.Any(line => line.StartsWith("retail-mission-yrcarrierbackup =", StringComparison.Ordinal)), Is.True);
		}

		[Test]
		public void ExpansionSovietOpeningKeepsCurrentTaskWhenOlderCuesArrive()
		{
			var progress = new RetailCampaignGuidanceProgress();
			const string mission = "yr-soviet-01";
			Assert.That(progress.Observe(mission, "MISSION:Sov1Obj1"), Is.EqualTo("MISSION:Sov1Obj1"));
			Assert.That(progress.Observe(mission, "TRIGGER:0B752F3C"), Is.EqualTo("MISSION:Sov1Obj2"));
			Assert.That(progress.Observe(mission, "MISSION:Sov1Obj1"), Is.Empty);
			Assert.That(progress.Observe(mission, "MISSION:Sov1Obj2a"), Is.Empty);
			Assert.That(progress.Observe(mission, "Mis_xS1_ZofiaEngineersForPower"), Is.EqualTo("MISSION:Sov1Obj3"));
			Assert.That(progress.Observe(mission, "MISSION:Sov1Obj2"), Is.Empty);
			Assert.That(progress.Observe(mission, "Mis_xS1_ZofiaSaveTimeMach"), Is.Null);
			Assert.That(progress.Observe(mission, "TRIGGER:0BDE024C"), Is.EqualTo("MISSION:Sov1Obj5"));
			Assert.That(progress.Observe(mission, "MISSION:Sov1Obj3"), Is.Empty);
			Assert.That(progress.Observe(mission, "MISSION:Sov1Obj5"), Is.Empty);
			Assert.That(progress.Observe(mission, "Mis_xS1_ZofiaSovietBase"), Is.EqualTo("MISSION:Sov1Obj4"));
			Assert.That(progress.Observe(mission, "MISSION:Sov1Obj6"), Is.Empty);
			Assert.That(progress.Observe(mission, "MISSION:Sov1Obj7"), Is.EqualTo("MISSION:Sov1Obj7"));
			Assert.That(progress.Observe(mission, "MISSION:Sov1Obj4"), Is.Empty);
			Assert.That(progress.Observe(mission, "Mis_xS1_ZofiaDoNotKillPower"), Is.Null);
		}

		[Test]
		public void ExpansionSovietSecondMissionKeepsTheFinalObjectiveAfterBriefing()
		{
			const string mission = "yr-soviet-02";
			var progress = new RetailCampaignGuidanceProgress();
			Assert.That(progress.Observe(mission, "MISSION:Sov2Obj1"), Is.EqualTo("MISSION:Sov2Obj1"));
			Assert.That(progress.Observe(mission, "MISSION:Sov2Obj2"), Is.EqualTo("MISSION:Sov2Obj2"));
			Assert.That(progress.Observe(mission, "MISSION:Sov2Obj1"), Is.Empty);
			Assert.That(progress.Observe(mission, "MISSION:Sov2Obj2"), Is.Empty);
			Assert.That(progress.Observe(mission, "Mis_xS2_ZofiaChronosphere"), Is.Null);
			Assert.That(new RetailCampaignGuidanceProgress().Observe("yr-soviet-03", "MISSION:Sov2Obj2"), Is.Null);
		}

		[Test]
		public void ExpansionBrainWashKeepsCurrentObjectiveThroughRepeatsAndWarnings()
		{
			const string mission = "yr-soviet-03";
			var progress = new RetailCampaignGuidanceProgress();
			Assert.That(progress.Observe(mission, "MISSION:Sov3Obj1"), Is.EqualTo("MISSION:Sov3Obj1"));
			Assert.That(progress.Observe(mission, "MISSION:Sov3Obj2"), Is.EqualTo("MISSION:Sov3Obj2"));
			Assert.That(progress.Observe(mission, "MISSION:Sov3Obj1"), Is.Empty);
			Assert.That(progress.Observe(mission, "MISSION:WarnSnpe"), Is.Null);
			Assert.That(progress.Observe(mission, "MISSION:Sov3Obj3"), Is.EqualTo("MISSION:Sov3Obj3"));
			Assert.That(progress.Observe(mission, "MISSION:Sov3Obj2"), Is.Empty);
			Assert.That(progress.Observe(mission, "MISSION:Obj3Comp"), Is.Null);
		}

		[Test]
		public void ExpansionRomanovReturnsToAirportDefensesAfterRescue()
		{
			const string mission = "yr-soviet-04";
			var progress = new RetailCampaignGuidanceProgress();
			Assert.That(progress.Observe(mission, "MISSION:FindRomanov"), Is.EqualTo("MISSION:FindRomanov"));
			Assert.That(progress.Observe(mission, "MISSION:DestroyYuri04S"), Is.EqualTo("MISSION:DestroyYuri04S"));
			Assert.That(progress.Observe(mission, "TRIGGER:09135C9C"), Is.EqualTo("MISSION:RecoverRomanov"));
			Assert.That(progress.Observe(mission, "MISSION:DestroyYuri04S"), Is.Empty);
			Assert.That(progress.Observe(mission, "TRIGGER:091357DC"), Is.EqualTo("MISSION:DestroyYuri04S"));
			Assert.That(progress.Observe(mission, "MISSION:RecoverRomanov"), Is.Empty);
			Assert.That(progress.Observe(mission, "TRIGGER:0682762C"), Is.EqualTo("MISSION:TakeRomanov"));
			Assert.That(progress.Observe(mission, "MISSION:TakeRomanov"), Is.Empty);
			Assert.That(progress.Observe(mission, "MISSION:FindRomanov"), Is.Empty);
		}

		[TestCase("Mis_xA3_EvaDestroyNuke", "MISSION:KillNuke")]
		[TestCase("MISSION:KillNuke", "Mis_xA3_EvaDestroyNuke")]
		public void ExpansionPowerPlayUnifiesSpeechAndTextObjective(string first, string second)
		{
			const string mission = "yr-allied-03";
			var progress = new RetailCampaignGuidanceProgress();
			Assert.That(progress.Observe(mission, first), Is.EqualTo("MISSION:KillNuke"));
			Assert.That(progress.Observe(mission, "Mis_xA3_EvaNeedPower"), Is.Null);
			Assert.That(progress.Observe(mission, "Mis_xA3_EvaSnipersComing"), Is.Null);
			Assert.That(progress.Observe(mission, second), Is.Empty);
		}

		[TestCase("TRIGGER:08A2A46C")]
		[TestCase("TRIGGER:09EFDF3C")]
		public void ExpansionTombRaidedAdvancesAfterEitherEinsteinRescue(string rescue)
		{
			const string mission = "yr-allied-04";
			var progress = new RetailCampaignGuidanceProgress();
			Assert.That(progress.Observe(mission, "MISSION:RescueEinstein"), Is.EqualTo("MISSION:RescueEinstein"));
			Assert.That(progress.Observe(mission, "MISSION:PsychicTowers"), Is.Null);
			Assert.That(progress.Observe(mission, rescue), Is.EqualTo("MISSION:DestroyYuri04A"));
			Assert.That(progress.Observe(mission, rescue), Is.Empty);
			Assert.That(progress.Observe(mission, "MISSION:DestroyYuri04A"), Is.Empty);
			Assert.That(progress.Observe(mission, "MISSION:RescueEinstein"), Is.Empty);
			Assert.That(progress.Observe(mission, "MISSION:DominatorSelfDestruct"), Is.Null);
		}

		[Test]
		public void ExpansionCloningFacilityKeepsCleanupObjectiveWhileWarningAboutSubmarines()
		{
			const string mission = "yr-allied-05";
			var progress = new RetailCampaignGuidanceProgress();
			Assert.That(progress.Observe(mission, "MISSION:DestroyCloning"), Is.EqualTo("MISSION:DestroyCloning"));
			Assert.That(progress.Observe(mission, "MISSION:DestroyYuri05A"), Is.EqualTo("MISSION:DestroyYuri05A"));
			Assert.That(progress.Observe(mission, "MISSION:BoomerAttack"), Is.Null);
			Assert.That(progress.Observe(mission, "MISSION:DestroyCloning"), Is.Empty);
		}

		[Test]
		public void ExpansionAntarcticaKeepsCleanupObjectiveAfterDominatorDestruction()
		{
			const string mission = "yr-allied-07";
			var progress = new RetailCampaignGuidanceProgress();
			Assert.That(progress.Observe(mission, "MISSION:Radar"), Is.EqualTo("MISSION:Radar"));
			Assert.That(progress.Observe(mission, "MISSION:KillPD"), Is.EqualTo("MISSION:KillPD"));
			Assert.That(progress.Observe(mission, "MISSION:Radar"), Is.Empty);
			Assert.That(progress.Observe(mission, "MISSION:StopYuri"), Is.EqualTo("MISSION:StopYuri"));
			Assert.That(progress.Observe(mission, "MISSION:KillPD"), Is.Empty);
			Assert.That(new RetailCampaignGuidanceProgress().Observe("yr-allied-05", "MISSION:StopYuri"), Is.Null);
		}

		[Test]
		public void ExpansionParliamentCounterattackKeepsTheFinalObjective()
		{
			const string mission = "yr-allied-06";
			var progress = new RetailCampaignGuidanceProgress();
			Assert.That(progress.Observe(mission, "MISSION:All6Obj1"), Is.EqualTo("MISSION:All6Obj1"));
			Assert.That(progress.Observe(mission, "MISSION:All6Obj2"), Is.EqualTo("MISSION:YRParliamentCounterattack"));
			Assert.That(progress.Observe(mission, "MISSION:KillYuri"), Is.Empty);
			Assert.That(progress.Observe(mission, "MISSION:All6Obj1"), Is.Empty);
			Assert.That(progress.Observe(mission, "Mis_xA6_CarvilleProtectParl"), Is.Null);
			Assert.That(progress.Observe(mission, "MISSION:ParlHint"), Is.Null);
		}

		[Test]
		public void ExpansionHollywoodGivesGrinderObjectiveAtControlHandoff()
		{
			const string mission = "yr-allied-02";
			var progress = new RetailCampaignGuidanceProgress();
			Assert.That(progress.ShowsHollywoodGrinderProgress(mission), Is.False);
			Assert.That(progress.Observe(mission, "TRIGGER:043842DC"), Is.EqualTo("MISSION:Grinders"));
			Assert.That(progress.ShowsHollywoodGrinderProgress(mission), Is.True);
			Assert.That(progress.ShowsHollywoodGrinderProgress("yr-allied-03"), Is.False);
			Assert.That(progress.Observe(mission, "MISSION:Grinders"), Is.Empty);
			Assert.That(new RetailCampaignGuidanceProgress().Observe("yr-allied-03", "TRIGGER:043842DC"), Is.Null);
		}

		[Test]
		public void ExpansionHollywoodGrinderCompletionAdvancesAndKeepsTheFinalObjective()
		{
			var progress = new RetailCampaignGuidanceProgress();
			const string mission = "yr-allied-02";
			Assert.That(progress.Observe(mission, "MISSION:Grinders"), Is.EqualTo("MISSION:Grinders"));
			Assert.That(progress.Observe(mission, "MISSION:LAX"), Is.Null);
			Assert.That(RetailMissionText.CurrentTaskAfterText(mission, "MISSION:LAX", "Destroy the Grinders", "Optional airport support"),
				Is.EqualTo("Destroy the Grinders"));
			Assert.That(progress.Observe(mission, "Mis_xA2_EvaGrindersGone"), Is.EqualTo("MISSION:YuriBase"));
			Assert.That(progress.ShowsHollywoodGrinderProgress(mission), Is.False);
			Assert.That(progress.Observe(mission, "MISSION:Grinders"), Is.Empty);
			Assert.That(progress.ShowsHollywoodGrinderProgress(mission), Is.False);
			Assert.That(progress.Observe(mission, "MISSION:YuriBase"), Is.Empty);
			Assert.That(new RetailCampaignGuidanceProgress().Observe("yr-allied-03", "Mis_xA2_EvaGrindersGone"), Is.Null);
		}

		[Test]
		public void ExpansionEscapeVelocityKeepsCurrentObjectiveDuringOptionalResearch()
		{
			const string mission = "yr-soviet-05";
			var progress = new RetailCampaignGuidanceProgress();
			Assert.That(progress.Observe(mission, "MISSION:Sov5Obj1"), Is.EqualTo("MISSION:Sov5Obj1"));
			Assert.That(progress.Observe(mission, "MISSION:Sov5Obj2"), Is.EqualTo("MISSION:Sov5Obj2"));
			Assert.That(progress.Observe(mission, "MISSION:SecrtLab"), Is.Null);
			Assert.That(progress.Observe(mission, "MISSION:ScrtTech"), Is.Null);
			Assert.That(progress.Observe(mission, "MISSION:Sov5Obj1"), Is.Empty);
			Assert.That(progress.Observe(mission, "MISSION:Obj2Comp"), Is.Null);
			Assert.That(progress.Observe(mission, "MISSION:Sov5Obj3"), Is.EqualTo("MISSION:Sov5Obj3"));
			Assert.That(progress.Observe(mission, "MISSION:Sov5Obj2"), Is.Empty);
		}

		[Test]
		public void ExpansionLunarLandingKeepsTheEasternApproachUntilTheNextObjective()
		{
			var progress = new RetailCampaignGuidanceProgress();
			const string mission = "yr-soviet-06";
			Assert.That(progress.Observe(mission, "MISSION:BuildBase"), Is.EqualTo("MISSION:BuildBase"));
			Assert.That(progress.Observe(mission, "Mis_xS6_ZofiaGoToTheEast"), Is.EqualTo("MISSION:YRLunarEast"));
			Assert.That(progress.Observe(mission, "MISSION:BuildBase"), Is.Empty);
			Assert.That(progress.Observe(mission, "MISSION:DestroyLunarCommand"), Is.EqualTo("MISSION:DestroyLunarCommand"));
			Assert.That(progress.Observe(mission, "Mis_xS6_ZofiaGoToTheEast"), Is.Empty);
			Assert.That(progress.Observe(mission, "MISSION:DestroyYuri06S"), Is.EqualTo("MISSION:DestroyYuri06S"));
			Assert.That(progress.Observe(mission, "MISSION:DestroyLunarCommand"), Is.Empty);
			Assert.That(new RetailCampaignGuidanceProgress().Observe("yr-soviet-05", "Mis_xS6_ZofiaGoToTheEast"), Is.Null);
		}

		[Test]
		public void GuidanceProgressDoesNotInferOtherCampaignStages()
		{
			var progress = new RetailCampaignGuidanceProgress();
			Assert.That(progress.Observe("allied-02", "MISSION:Objective1"), Is.Null);
			Assert.That(progress.Observe("soviet-01", "Mis_A1_EvaControlFort"), Is.Null);
		}

		[Test]
		public void ObjectivesAndCurrentTaskPersistBeyondTransientSubtitleLifetime()
		{
			var chrome = File.ReadAllText(Path.Combine(Root(), "mods/ra2/chrome/ingame-player.yaml"));
			StringAssert.Contains("Label@CAMPAIGN_OVERALL_OBJECTIVE:", chrome);
			StringAssert.Contains("Label@CAMPAIGN_CURRENT_TASK:", chrome);
		}

		[Test]
		public void EveryCampaignGetsAnInitialObjective()
		{
			var runtime = File.ReadAllText(Path.Combine(Root(), "OpenRA.Mods.RA2/Traits/RetailCampaignRuntime.cs"));
			var start = runtime.IndexOf("void ShowInitialMissionObjective()");
			var end = runtime.IndexOf("void PlayRetailSpeech", start);
			StringAssert.Contains("mission-{info.Mission}-objectives", runtime.Substring(start, end - start));
		}
	}
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.RA2.Content;
using OpenRA.Mods.RA2.Missions;

namespace OpenRA.Test
{
	[TestFixture, NonParallelizable]
	public sealed class RetailCampaignBotPolicyTest
	{
		ModData mod;
		ModData previousMod;
		Settings previousSettings;

		[OneTimeSetUp]
		public void LoadRealModContext()
		{
			var root = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
			while (root != null && !File.Exists(Path.Combine(root.FullName, "OpenRA.Mods.RA2", "OpenRA.Mods.RA2.csproj")))
				root = root.Parent;
			Assert.That(root, Is.Not.Null);
			previousMod = Game.ModData;
			previousSettings = Game.Settings;
			Platform.OverrideEngineDir(Path.Combine(root.FullName, "engine"));
			Game.InitializeSettings(Arguments.Empty);
			Log.AddChannel("debug", null);
			Log.AddChannel("perf", null);
			var mods = new InstalledMods(new[] { Path.Combine(root.FullName, "engine", "mods"),
				Path.Combine(root.FullName, "mods") }, Array.Empty<string>());
			var loaded = (Dictionary<string, Assembly>)typeof(ObjectCreator).GetField(
				"ResolvedAssemblies", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
			foreach (var assembly in new[] { typeof(OpenRA.Mods.Common.Traits.MobileInfo).Assembly,
				typeof(OpenRA.Mods.Cnc.FileFormats.LZOCompression).Assembly, typeof(RetailCampaignInstaller).Assembly })
			{
				using var input = File.OpenRead(assembly.Location);
				loaded[CryptoUtil.SHA1Hash(input)] = assembly;
			}
			mod = new ModData(mods["ra2"], mods);
			Game.ModData = mod;
		}

		[OneTimeTearDown]
		public void RestoreModContext()
		{
			mod?.Dispose();
			Game.ModData = previousMod;
			Game.Settings = previousSettings;
		}

		[Test]
		public void ExplicitExpansionPlayerOverridesHeuristicPlayerHouse()
		{
			using var stream = new MemoryStream(Encoding.UTF8.GetBytes(
				"[Basic]\nPlayer=Americans\n[Houses]\n0=PlayerHouse\n1=Americans\n[PlayerHouse]\nCountry=Russians\n[Americans]\nCountry=Americans\n"));
			var importer = typeof(RetailCampaignInstaller).Assembly.GetType("OpenRA.Mods.RA2.UtilityCommands.ImportRA2MapCommand", true);
			var args = new object[] { new IniFile(stream), RetailCampaignCatalog.Missions.First(m => m.IsExpansion), new Dictionary<string, List<CPos>>(), null };
			var players = ((MapPlayers)importer.GetMethod("ReadMissionPlayers", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, args)).Players;
			Assert.That(args[3], Is.EqualTo("Americans"));
			Assert.That(players["Americans"].Playable, Is.True);
			Assert.That(players["PlayerHouse"].Playable, Is.False);
		}

		[Test]
		public void ExpansionPowerVariantsKeepDistinctMissionIdentitiesAndImportedValues()
		{
			using var map = new Map(mod, mod.DefaultTerrainInfo["TEMPERATE"], 32, 32);
			using var stream = new MemoryStream(Encoding.UTF8.GetBytes(
				"[BuildingTypes]\n0=CAPOWR01\n1=GAPOWRA\n[CAPOWR01]\nImage=CAPOWR\nStrength=800\nPower=200\nTechLevel=-1\n" +
				"[GAPOWRA]\nImage=CAPOWR\nStrength=5000\nPower=200\nTechLevel=-1\n"));
			var importer = typeof(RetailCampaignInstaller).Assembly.GetType("OpenRA.Mods.RA2.UtilityCommands.ImportRA2MapCommand", true);
			// Use the real conversion preparation path, before mission actors are read.
			var prepare = importer.GetMethod("PrepareMissionActorVariants", BindingFlags.NonPublic | BindingFlags.Static);
			Assert.That(prepare, Is.Not.Null, "Mission-specific power plants must not be dropped.");
			prepare.Invoke(null, new object[] { map, new IniFile(stream) });
			Assert.That(map.Rules.Actors.ContainsKey("capowr01"), Is.True);
			Assert.That(map.Rules.Actors.ContainsKey("gapowra"), Is.True);
			Assert.That(map.Rules.Actors["gapowra"].TraitInfo<OpenRA.Mods.Common.Traits.HealthInfo>().HP, Is.EqualTo(5000));
			Assert.That(map.Rules.Actors["capowr01"].TraitInfo<OpenRA.Mods.Common.Traits.PowerInfo>().Amount, Is.EqualTo(200));
			Assert.That(map.Rules.Actors["gapowra"].HasTraitInfo<OpenRA.Mods.Common.Traits.BuildableInfo>(), Is.False);
		}

		[Test]
		public void ExpansionRussianBuildingVariantsPreserveIdentityShapeAndRadarPolicy()
		{
			using var map = new Map(mod, mod.DefaultTerrainInfo["TEMPERATE"], 32, 32);
			var text = "[BuildingTypes]\n0=CARUS08A\n1=CARUS09A\n2=CARUS10A\n3=CARUS11A\n4=UNKNOWNVARIANT\n";
			foreach (var image in new[] { "CARUS08", "CARUS09", "CARUS10", "CARUS11" })
				text += $"[{image}A]\nImage={image}\nStrength=1000\nArmor=steel\nSight=6\nRadarInvisible=yes\nMaxNumberOccupants=5\n";
			text += "[UNKNOWNVARIANT]\nImage=GAPOWR\n";
			using var stream = new MemoryStream(Encoding.UTF8.GetBytes(text));
			var importer = typeof(RetailCampaignInstaller).Assembly.GetType("OpenRA.Mods.RA2.UtilityCommands.ImportRA2MapCommand", true);
			importer.GetMethod("PrepareMissionActorVariants", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { map, new IniFile(stream) });
			foreach (var image in new[] { "carus08", "carus09", "carus10", "carus11" })
			{
				Assert.That(map.Rules.Actors.ContainsKey(image + "a"), Is.True, image);
				var original = map.Rules.Actors[image];
				var variant = map.Rules.Actors[image + "a"];
				Assert.That(variant.TraitInfo<OpenRA.Mods.Common.Traits.Render.RenderSpritesInfo>().Image, Is.EqualTo(image));
				Assert.That(variant.TraitInfo<OpenRA.Mods.Common.Traits.BuildingInfo>().Dimensions,
					Is.EqualTo(original.TraitInfo<OpenRA.Mods.Common.Traits.BuildingInfo>().Dimensions));
				Assert.That(variant.TraitInfo<OpenRA.Mods.Common.Traits.BuildingInfo>().Footprint,
					Is.EqualTo(original.TraitInfo<OpenRA.Mods.Common.Traits.BuildingInfo>().Footprint));
				Assert.That(variant.TraitInfo<OpenRA.Mods.Common.Traits.HealthInfo>().HP, Is.EqualTo(1000));
				Assert.That(variant.TraitInfo<OpenRA.Mods.RA2.Traits.GarrisonableInfo>().MaxWeight, Is.EqualTo(5));
				Assert.That(variant.TraitInfo<OpenRA.Mods.Common.Traits.SpawnActorOnDeathInfo>().Actor, Is.EqualTo(image + ".rubble"));
				Assert.That(variant.HasTraitInfo<OpenRA.Mods.Common.Traits.Radar.AppearsOnRadarInfo>(), Is.False);
				Assert.That(original.HasTraitInfo<OpenRA.Mods.Common.Traits.Radar.AppearsOnRadarInfo>(), Is.True);
			}
			Assert.That(map.Rules.Actors.ContainsKey("unknownvariant"), Is.False);
		}

		[Test]
		public void ExpansionGoldenGateBridgeRetainsItsDestructibleMissionIdentity()
		{
			using var map = new Map(mod, mod.DefaultTerrainInfo["NEWURBAN"], 32, 32);
			Assert.That(map.Rules.Actors.ContainsKey("casanf04"), Is.True,
				"Both retail expansion first missions reference this exact actor in type-existence events.");
			var actor = map.Rules.Actors["casanf04"];
			Assert.DoesNotThrow(() => actor.TraitsInConstructOrder().ToArray(),
				"Bridge must construct in the real World, including inherited trait dependencies.");
			Assert.That(actor.TraitInfo<OpenRA.Mods.Common.Traits.HealthInfo>().HP, Is.EqualTo(1000));
			Assert.That(actor.TraitInfo<OpenRA.Mods.Common.Traits.ArmorInfo>().Type, Is.EqualTo("Wood"));
			var building = actor.TraitInfo<OpenRA.Mods.Common.Traits.BuildingInfo>();
			Assert.That(building.Dimensions, Is.EqualTo(new CVec(3, 5)));
			Assert.That(building.OccupiedTiles(CPos.Zero).Count(), Is.EqualTo(15));
			Assert.That(building.TerrainTypes, Does.Contain("Water"));
			Assert.That(actor.TraitInfo<OpenRA.Mods.Common.Traits.Render.RenderSpritesInfo>().Image, Is.EqualTo("casanf04"));
			Assert.That(actor.HasTraitInfo<OpenRA.Mods.RA2.Traits.GarrisonableInfo>(), Is.False);
			Assert.That(actor.HasTraitInfo<OpenRA.Mods.Common.Traits.CapturableInfo>(), Is.False);
			Assert.That(actor.HasTraitInfo<OpenRA.Mods.Common.Traits.RepairableBuildingInfo>(), Is.False);
			Assert.That(actor.HasTraitInfo<OpenRA.Mods.Common.Traits.InstantlyRepairableInfo>(), Is.False);
			Assert.That(actor.HasTraitInfo<OpenRA.Mods.Common.Traits.MustBeDestroyedInfo>(), Is.False);
		}

		[Test]
		public void ExpansionDinosaurKeepsMissionIdentityAndExplicitOverrides()
		{
			using var map = new Map(mod, mod.DefaultTerrainInfo["TEMPERATE"], 32, 32);
			using var stream = new MemoryStream(Encoding.UTF8.GetBytes(
				"[InfantryTypes]\n1=DNOAA\n2=UNKNOWNSAUR\n[DNOAA]\nImage=DNOA\nSize=1\nStrength=3500\nSpeed=10\nArmor=Plate\nSight=5\nCost=2700\nPoints=20\nROT=40\n" +
				"[UNKNOWNSAUR]\nImage=DNOA\nStrength=9000\n"));
			var importer = typeof(RetailCampaignInstaller).Assembly.GetType("OpenRA.Mods.RA2.UtilityCommands.ImportRA2MapCommand", true);
			importer.GetMethod("PrepareMissionActorVariants", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { map, new IniFile(stream) });
			Assert.That(map.Rules.Actors.ContainsKey("dnoaa"), Is.True);
			var actor = map.Rules.Actors["dnoaa"];
			Assert.That(actor.TraitInfo<OpenRA.Mods.Common.Traits.HealthInfo>().HP, Is.EqualTo(3500));
			Assert.That(map.Rules.Actors["dnoa"].TraitInfo<OpenRA.Mods.Common.Traits.HealthInfo>().HP, Is.EqualTo(300));
			Assert.That(actor.TraitInfo<OpenRA.Mods.Common.Traits.MobileInfo>().Speed, Is.EqualTo(120));
			Assert.That(actor.TraitInfo<OpenRA.Mods.Common.Traits.MobileInfo>().TurnSpeed, Is.EqualTo(new WAngle(160)));
			Assert.That(actor.TraitInfo<OpenRA.Mods.Common.Traits.PassengerInfo>().Weight, Is.EqualTo(1));
			Assert.That(actor.TraitInfo<OpenRA.Mods.Common.Traits.Render.RenderSpritesInfo>().Image, Is.EqualTo("dnoa"));
			Assert.That(actor.TraitInfo<OpenRA.Mods.Common.Traits.ValuedInfo>().Cost, Is.EqualTo(2700));
			Assert.That(actor.TraitInfos<OpenRA.Mods.Common.Traits.ArmamentInfo>().Select(a => a.Weapon),
				Is.EquivalentTo(map.Rules.Actors["dnoa"].TraitInfos<OpenRA.Mods.Common.Traits.ArmamentInfo>().Select(a => a.Weapon)));
			Assert.That(map.Rules.Actors.ContainsKey("unknownsaur"), Is.False);
		}

		[TestCase("0")]
		[TestCase("-1")]
		[TestCase("65")]
		[TestCase("2147483647")]
		public void ExpansionDinosaurRejectsInvalidTransportWeightBeforePublishing(string size)
		{
			using var map = new Map(mod, mod.DefaultTerrainInfo["TEMPERATE"], 32, 32);
			using var stream = new MemoryStream(Encoding.UTF8.GetBytes(
				$"[InfantryTypes]\n1=DNOAA\n[DNOAA]\nImage=DNOA\nSize={size}\n"));
			var importer = typeof(RetailCampaignInstaller).Assembly.GetType("OpenRA.Mods.RA2.UtilityCommands.ImportRA2MapCommand", true);
			var error = Assert.Throws<TargetInvocationException>(() => importer.GetMethod("PrepareMissionActorVariants", BindingFlags.NonPublic | BindingFlags.Static)
				.Invoke(null, new object[] { map, new IniFile(stream) }));
			Assert.That(error.InnerException, Is.TypeOf<InvalidDataException>());
			Assert.That(map.Rules.Actors.ContainsKey("dnoaa"), Is.False);
		}

		[Test]
		public void ConvertPrivateExpansionMapsAndRecordCompatibilitySeparately()
		{
			var source = Environment.GetEnvironmentVariable("NUKE_HOUR_YR_CAMPAIGN_AUDIT_OUTPUT");
			var output = Environment.GetEnvironmentVariable("NUKE_HOUR_YR_CONVERSION_OUTPUT");
			if (string.IsNullOrEmpty(source) || string.IsNullOrEmpty(output)) Assert.Ignore("Optional private expansion conversion audit.");
			Directory.CreateDirectory(output);
			var importer = typeof(RetailCampaignInstaller).Assembly.GetType("OpenRA.Mods.RA2.UtilityCommands.ImportRA2MapCommand", true);
			var method = importer.GetMethod("ConvertMissionMap", BindingFlags.Public | BindingFlags.Static);
			var audit = new List<object>();
			foreach (var mission in RetailCampaignCatalog.Missions.Where(m => m.IsExpansion))
			{
				using var input = File.OpenRead(Path.Combine(source, mission.SourceNames[0]));
				var destination = Path.Combine(output, mission.Id + ".oramap");
				Assert.That(File.Exists(destination), Is.False, "Do not overwrite prior evidence.");
				using (var conversionLog = new StringWriter())
				{
					var previousOutput = Console.Out;
					try
					{
						Console.SetOut(conversionLog);
						method.Invoke(null, new object[] { mod, input, mission.SourceNames[0], destination, mission });
					}
					finally { Console.SetOut(previousOutput); }
					File.WriteAllText(Path.Combine(output, mission.Id + ".conversion.log"), conversionLog.ToString());
				}
				using var control = File.OpenRead(Path.Combine(source, mission.SourceNames[0]));
				var scenario = Ra2MissionSource.Parse(control);
				audit.Add(new
				{
					mission = mission.Id,
					source = mission.SourceNames[0],
					sourceSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(control.Name))),
					packageSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(destination))),
					unsupportedActions = scenario.Actions.Values.SelectMany(a => a.Operations).Select(o => o.Opcode).Where(o => o != 0).Distinct().Except(Ra2MissionRuntimeSemantics.CampaignActionOpcodes).OrderBy(o => o).ToArray(),
					unsupportedEvents = scenario.Events.Values.SelectMany(a => a.Operations).Select(o => o.Opcode).Distinct().Except(Ra2MissionEventSemantics.SupportedOpcodes).OrderBy(o => o).ToArray(),
					unsupportedScripts = scenario.ScriptTypes.Values.SelectMany(a => a.Steps).Select(o => o.Opcode).Distinct().Except(Ra2MissionRuntimeSemantics.CampaignScriptOpcodes).OrderBy(o => o).ToArray(),
					conversion = "PASS",
					playthrough = "UNVERIFIED"
				});
				using var archive = System.IO.Compression.ZipFile.OpenRead(destination);
				using var reader = new StreamReader(archive.GetEntry("map.yaml").Open());
				var yaml = reader.ReadToEnd();
				StringAssert.Contains("RetailExpansion: True", yaml, mission.Id);
				StringAssert.Contains("Mission: " + mission.Id, yaml, mission.Id);
			}
			File.WriteAllText(Path.Combine(output, "compatibility-audit.json"), System.Text.Json.JsonSerializer.Serialize(audit, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
		}

		[TestCase("Special", "")]
		[TestCase("Soviet2 Country", "[Soviet2 Country]\nParentCountry=Neutral\nSide=Nod\nMultiplayPassive=true\n")]
		public void CampaignSpecialHouseRetainsHostilityWhileCivilianRemainsNeutral(string country, string countryDefinition)
		{
			var source = "[Houses]\n0=Americans\n1=Special\n2=Russians\n3=Civilian\n" +
				"[Americans]\nPlayerControl=yes\nCountry=Americans\nAllies=Americans,Civilian\n" +
				$"[Special]\nCountry={country}\nPlayerControl=no\nAllies=Special,Russians,Civilian\n" +
				"[Russians]\nCountry=Russians\nAllies=Russians,Special\n" +
				"[Civilian]\nCountry=Civilian\n" + countryDefinition;
			using var stream = new MemoryStream(Encoding.UTF8.GetBytes(source));
			var importer = typeof(RetailCampaignInstaller).Assembly.GetType(
				"OpenRA.Mods.RA2.UtilityCommands.ImportRA2MapCommand", true);
			var method = importer.GetMethod("ReadMissionPlayers", BindingFlags.NonPublic | BindingFlags.Static);
			var args = new object[] { new IniFile(stream), RetailCampaignCatalog.Missions.First(),
				new Dictionary<string, List<CPos>>(), null };
			var players = ((MapPlayers)method.Invoke(null, args)).Players;
			Assert.Multiple(() =>
			{
				Assert.That(players["Special"].NonCombatant, Is.False);
				Assert.That(players["Special"].Enemies, Does.Contain("Americans"));
				Assert.That(players["Americans"].Enemies, Does.Contain("Special"));
				Assert.That(players["Special"].Allies, Does.Contain("Russians"));
				Assert.That(players["Special"].Enemies, Does.Not.Contain("Russians"));
				Assert.That(players["Civilian"].NonCombatant, Is.True);
				Assert.That(players["Americans"].Enemies, Does.Not.Contain("Civilian"));
			});
		}

		[Test]
		public void CampaignHousesKeepScriptedBotIdentityWithoutSkirmishRushProduction()
		{
			const string source = "[Houses]\n0=Player House\n1=BadGuy\n2=Friendly\n3=Civilian\n" +
				"[Player House]\nPlayerControl=yes\nCountry=Americans\nAllies=Player House,Friendly\n" +
				"[BadGuy]\nCountry=Russians\nIQ=1\nAllies=BadGuy\n" +
				"[Friendly]\nCountry=Americans\nIQ=1\nAllies=Friendly,Player House\n" +
				"[Civilian]\nCountry=Civilian\n";
			using var stream = new MemoryStream(Encoding.UTF8.GetBytes(source));
			var importer = typeof(RetailCampaignInstaller).Assembly.GetType(
				"OpenRA.Mods.RA2.UtilityCommands.ImportRA2MapCommand", true);
			var method = importer.GetMethod("ReadMissionPlayers", BindingFlags.NonPublic | BindingFlags.Static);
			var args = new object[]
			{
				new IniFile(stream), RetailCampaignCatalog.Missions.First(),
				new Dictionary<string, List<CPos>>(), null,
			};
			var players = ((MapPlayers)method.Invoke(null, args)).Players;

			Assert.Multiple(() =>
			{
				Assert.That(args[3], Is.EqualTo("Player House"));
				Assert.That(players["Player House"].Bot, Is.Null);
				Assert.That(players["Civilian"].Bot, Is.Null);
				Assert.That(players["BadGuy"].Bot, Is.EqualTo("campaign"));
				Assert.That(players["Friendly"].Bot, Is.EqualTo("campaign"));
				Assert.That(players["BadGuy"].Enemies, Does.Contain("Player House"));
				Assert.That(players["Friendly"].Allies, Does.Contain("Player House"));
			});
		}
	}
}

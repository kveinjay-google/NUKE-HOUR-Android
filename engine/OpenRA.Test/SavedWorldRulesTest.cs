using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.Mods.Common.Terrain;
using OpenRA.Primitives;
using OpenRA.Saves;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class SavedWorldRulesTest
	{
		static T Empty<T>() => (T)FormatterServices.GetUninitializedObject(typeof(T));
		static void Set(object instance, string name, object value) => instance.GetType()
			.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).SetValue(instance, value);

		internal static SavedWorldRules Create(IReadOnlyDictionary<string, string> sections) =>
			(SavedWorldRules)Activator.CreateInstance(typeof(SavedWorldRules),
				BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { sections }, null);

		static T Call<T>(object instance, string name, params object[] args)
		{
			try
			{
				return (T)instance.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(instance, args);
			}
			catch (TargetInvocationException error) when (error.InnerException != null)
			{
				ExceptionDispatchInfo.Capture(error.InnerException).Throw();
				throw;
			}
		}

		internal static Dictionary<string, string> Sections() => new(StringComparer.Ordinal)
		{
			["Rules"] = "world:\n\tScreenMap@second:\n\t\tBinSize: 301\n\tScreenMap@first:\n\t\tBinSize: 207\nplayer:\n",
			["Weapons"] = "test:\n\tReloadDelay: 81\n",
			["Voices"] = "", ["Notifications"] = "", ["Music"] = "", ["ModelSequences"] = "",
			["Sequences"] = "test:\n\tidle:\n\t\tLength: 7\n",
			["Terrain"] = "General:\n\tId: TEST\nTerrain:\n\tTerrainType@0:\n\t\tType: Clear\nTemplates:\n",
			["Grid"] = "Type: RectangularIsometric\nTileSize: 60,30\nMaximumTileSearchRange: 2\nSubCellOffsets: 0,0,0, 24,24,0\n",
			["Players"] = "PlayerReference@Neutral:\n\tName: Neutral\n\tOwnsWorld: True\nPlayerReference@Multi0:\n\tName: Multi0\n\tPlayable: True\n",
			["MapActors"] = "Actor0: mpspawn\n\tLocation: 3,7\n",
			["Speed"] = "Name: Saved speed\nTimestep: 40\nOrderLatency: 3\n",
			["OrderGenerator"] = "UnitOrderGenerator", ["Tileset"] = "TEST"
		};

		[Test]
		public void RoundTripRetainsDeclarationsAndOwnsItsInput()
		{
			var sections = Sections();
			var saved = Create(sections);
			var bytes = saved.ToBytes();
			sections["Speed"] = "Timestep: 999\n";
			var restored = SavedWorldRules.FromBytes(bytes);
			Assert.That(restored.ToBytes(), Is.EqualTo(bytes));
			Assert.That(restored.ByteLength, Is.EqualTo(bytes.Length));
			Assert.That(restored.CreateGameSpeed().Timestep, Is.EqualTo(40));
			Assert.That(restored.CreateGameSpeed().OrderLatency, Is.EqualTo(3));
			Assert.That(Call<MapGrid>(restored, "CreateGrid").Type, Is.EqualTo(MapGridType.RectangularIsometric));
			Assert.That(Call<MapGrid>(restored, "CreateGrid").SubCellOffsets.Length, Is.EqualTo(2));
		}

		[Test]
		public void CapturedGridRoundTripsEveryLoadableField()
		{
			var source = new MapGrid(new MiniYaml(null, MiniYaml.FromString(
				"Type: RectangularIsometric\nTileSize: 60,30\nMaximumTerrainHeight: 14\n" +
				"MaximumTileSearchRange: 2\nEnableDepthBuffer: True\nDefaultSubCell: 1\n" +
				"SubCellOffsets: 0,0,0, -256,256,32\n", "grid-roundtrip")));
			var sections = Sections();
			var capture = typeof(SavedWorldRules).GetMethod("CaptureGrid", BindingFlags.Static | BindingFlags.NonPublic);
			sections["Grid"] = (string)capture.Invoke(null, new object[] { source });
			var restored = Call<MapGrid>(SavedWorldRules.FromBytes(Create(sections).ToBytes()), "CreateGrid");
			foreach (var field in typeof(MapGrid).GetFields(BindingFlags.Instance | BindingFlags.Public))
				Assert.That(field.GetValue(restored), Is.EqualTo(field.GetValue(source)), field.Name);
			Assert.That(restored.TileScale, Is.EqualTo(source.TileScale));
		}

		[Test]
		public void ArchivedRulesAndServerPlayersIgnoreChangedDefaults()
		{
			var manifest = Empty<Manifest>();
			Set(manifest, nameof(Manifest.Assemblies), Array.Empty<string>());
			var modules = new TypeDictionary();
			modules.Add(new DefaultPlayer());
			Set(manifest, "modules", modules);
			Set(manifest, "customDataLoaded", true);
			using var creator = new ObjectCreator(manifest, null);
			var mod = Empty<ModData>();
			Set(mod, nameof(ModData.Manifest), manifest);
			Set(mod, nameof(ModData.ObjectCreator), creator);
			Set(mod, nameof(ModData.TerrainLoader), new DefaultTerrainLoader(mod));
			Set(mod, "defaultRules", new Lazy<Ruleset>(() => throw new InvalidOperationException("Current defaults must not be merged.")));
			var saved = Create(Sections());
			var rules = Call<Ruleset>(saved, "CreateRules", mod);
			Assert.That(rules.Actors["world"].TraitInfos<ScreenMapInfo>().Select(info => info.BinSize), Is.EqualTo(new[] { 301, 207 }));
			Assert.That(rules.Weapons["test"].ReloadDelay, Is.EqualTo(81));
			Assert.That(rules.TerrainInfo.Id, Is.EqualTo("TEST"));
			var previousMod = Game.ModData;
			try
			{
				Game.ModData = mod;
				var original = new MapPreview(mod, "saved-map", MapGridType.Rectangular, null);
				var preview = Call<MapPreview>(original, "WithSavedRules", saved);
				Assert.That(preview.Uid, Is.EqualTo(original.Uid));
				Assert.That(preview.Players.Players.Keys, Is.EqualTo(new[] { "Neutral", "Multi0" }));
				Assert.That(preview.PlayerCount, Is.EqualTo(1));
				Assert.That(preview.SpawnPoints, Is.EqualTo(new[] { new CPos(3, 7) }));
				Assert.That(preview.WorldActorInfo.TraitInfos<ScreenMapInfo>().Select(info => info.BinSize), Is.EqualTo(new[] { 301, 207 }));
				Assert.That(original.Players, Is.Null);
				Assert.That(original.GridType, Is.EqualTo(MapGridType.Rectangular));
			}
			finally
			{
				Game.ModData = previousMod;
			}
		}

		[TestCase("MaximumTileSearchRange: -1")]
		[TestCase("MaximumTileSearchRange: 2147483647")]
		[TestCase("SubCellOffsets:")]
		[TestCase("TileSize: 0,30")]
		[TestCase("TileSize: 60,4097")]
		public void RejectsInvalidGridBeforeUnboundedAllocation(string grid)
		{
			var sections = Sections();
			sections["Grid"] = grid + "\n";
			Assert.Throws<InvalidDataException>(() => Call<MapGrid>(Create(sections), "CreateGrid"));
		}

		[TestCase("Timestep: 0")]
		[TestCase("Timestep: 10001")]
		[TestCase("OrderLatency: -1")]
		[TestCase("OrderLatency: 1025")]
		public void RejectsInvalidSavedClock(string speed)
		{
			var sections = Sections();
			var field = speed.Split(':')[0] + ":";
			sections["Speed"] = string.Join("\n", sections["Speed"].Split('\n')
				.Select(line => line.StartsWith(field, StringComparison.Ordinal) ? speed : line));
			Assert.Throws<InvalidDataException>(() => Create(sections).CreateGameSpeed());
		}

		[TestCase("truncated")]
		[TestCase("trailing")]
		[TestCase("version")]
		[TestCase("length")]
		[TestCase("utf8")]
		public void RejectsMalformedSerializedRules(string mutation)
		{
			var bytes = Create(Sections()).ToBytes();
			if (mutation == "truncated")
				bytes = bytes.Take(bytes.Length - 1).ToArray();
			else if (mutation == "trailing")
				bytes = bytes.Append((byte)0).ToArray();
			else if (mutation == "version")
				BitConverter.GetBytes(99).CopyTo(bytes, 0);
			else if (mutation == "length")
				BitConverter.GetBytes(int.MaxValue).CopyTo(bytes, 4);
			else
				bytes[8] = 0xFF;
			Assert.Throws<InvalidDataException>(() => SavedWorldRules.FromBytes(bytes));
		}
	}
}

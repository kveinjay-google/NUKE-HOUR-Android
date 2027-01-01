using System;
using System.IO;
using System.Text;
using NUnit.Framework;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.RA2.Content;

namespace OpenRA.Test
{
	[TestFixture]
	public class LegacyMapScenarioCompatibilityTest
	{
		static IniFile Ini(string value) => new(new MemoryStream(Encoding.UTF8.GetBytes(value)));
		const string Ambient = "[Triggers]\nT=GDI,<none>,Birds,0,1,1,1,0\n[Tags]\nTAG=0,Birds,T\n[Events]\nT=1,8,0,0\n[Actions]\nT=1,99,7,_Amb_BirdsTemperate1,0,0,0,0,A\n[Waypoints]\n0=57058\n";
		[Test] public void OrdinaryAmbientMapTriggersAreValidatedInsteadOfRejected()
		{
			Assert.That(LegacyMapScenarioCompatibility.NeedsRuntime(Ini(Ambient)), Is.True);
			Assert.DoesNotThrow(() => LegacyMapScenarioCompatibility.Validate(Ini(Ambient)));
			Assert.That(LegacyMapTriggerCompatibility.Analyze(Ini(Ambient)), Is.Empty);
		}
		[TestCase("A", true)]
		[TestCase("0", true)]
		[TestCase("B", false)]
		public void DropZoneFlareUsesTheSeventhParameterAsWaypoint(string waypoint, bool admitted)
		{
			var ini = Ini(Ambient.Replace("1,99,7,_Amb_BirdsTemperate1,0,0,0,0,A", $"1,8,0,0,0,0,0,0,{waypoint}"));
			if (admitted)
				Assert.DoesNotThrow(() => LegacyMapScenarioCompatibility.Validate(ini));
			else
				Assert.Throws<InvalidDataException>(() => LegacyMapScenarioCompatibility.Validate(ini));
		}

		[TestCase(0)]
		[TestCase(1)]
		[TestCase(12)]
		public void WaypointEmptyParticleSystemIsAdmitted(int system)
		{
			var ini = Ini(Ambient.Replace("1,99,7,_Amb_BirdsTemperate1,0,0,0,0,A", $"1,88,0,{system},0,0,0,0,A"));
			var source = LegacyMapScenarioCompatibility.Validate(ini);
			Assert.That(LegacyMapTriggerCompatibility.Analyze(ini), Is.Empty);
			Assert.That(OpenRA.Mods.RA2.Missions.Ra2MissionRuntimeSemantics.HasUnsupportedOperations(source), Is.False);
		}

		[TestCase("Z", "A", true)]
		[TestCase("A", "Z", false)]
		public void RemoveParticleUsesTheSeventhParameterAsWaypoint(string unused, string waypoint, bool admitted)
		{
			var map = Ambient.Replace("1,99,7,_Amb_BirdsTemperate1,0,0,0,0,A", $"1,89,0,{unused},0,0,0,0,{waypoint}");
			if (admitted)
				Assert.DoesNotThrow(() => LegacyMapScenarioCompatibility.Validate(Ini(map)));
			else
				Assert.Throws<InvalidDataException>(() => LegacyMapScenarioCompatibility.Validate(Ini(map)));
		}

		[TestCase(33)]
		[TestCase(34)]
		public void ChronoWarpGrantIsAdmittedWithTheRetailOperand(int opcode)
		{
			var map = Ambient.Replace("1,99,7,_Amb_BirdsTemperate1,0,0,0,0,A", $"1,{opcode},11,4,0,0,0,0,A");
			var source = LegacyMapScenarioCompatibility.Validate(Ini(map));
			var operation = source.Actions["T"].Operations[0];
			Assert.That(operation.Opcode, Is.EqualTo(opcode));
			Assert.That(operation.Parameters[1], Is.EqualTo("4"));
			Assert.That(LegacyMapTriggerCompatibility.Analyze(Ini(map)), Is.Empty);
			Assert.That(OpenRA.Mods.RA2.Missions.Ra2MissionRuntimeSemantics.HasUnsupportedOperations(source), Is.False);
		}

		[TestCase("yes", true)]
		[TestCase("no", false)]
		[TestCase("YES", true)]
		public void TrainCargoSettingCanRequireRuntimeWithoutTriggers(string value, bool expected)
			=> Assert.That(LegacyMapScenarioCompatibility.NeedsRuntime(Ini($"[Basic]\nTrainCrate={value}\n")), Is.EqualTo(expected));

		[TestCase("yes", true)]
		[TestCase("no", false)]
		public void TruckCargoSettingCanRequireRuntimeWithoutTriggers(string value, bool expected)
			=> Assert.That(LegacyMapScenarioCompatibility.NeedsRuntime(Ini($"[Basic]\nTruckCrate={value}\n")), Is.EqualTo(expected));

		[Test]
		public void TrainCargoToggleIsAdmittedInExecutableTriggers()
		{
			var map = Ambient.Replace("1,99,7,_Amb_BirdsTemperate1,0,0,0,0,A", "1,97,0,0,0,0,0,0,A");
			var source = LegacyMapScenarioCompatibility.Validate(Ini(map));
			Assert.That(source.Actions["T"].Operations[0].Opcode, Is.EqualTo(97));
			Assert.That(OpenRA.Mods.RA2.Missions.Ra2MissionRuntimeSemantics.HasUnsupportedOperations(source), Is.False);
		}

		[Test]
		public void PermanentBerserkActionIsAdmittedInExecutableTriggers()
		{
			var map = Ambient.Replace("1,99,7,_Amb_BirdsTemperate1,0,0,0,0,A", "1,91,0,0,0,0,0,0,A");
			var source = LegacyMapScenarioCompatibility.Validate(Ini(map));
			Assert.That(source.Actions["T"].Operations[0].Opcode, Is.EqualTo(91));
			Assert.That(OpenRA.Mods.RA2.Missions.Ra2MissionRuntimeSemantics.HasUnsupportedOperations(source), Is.False);
		}

		[TestCase(39)]
		[TestCase(77)]
		[TestCase(78)]
		[TestCase(79)]
		[TestCase(87)]
		[TestCase(92)]
		[TestCase(93)]
		public void RetailNoEffectActionsAreAdmitted(int opcode)
		{
			var map = Ambient.Replace("1,99,7,_Amb_BirdsTemperate1,0,0,0,0,A", $"1,{opcode},0,0,0,0,0,0,A");
			var source = LegacyMapScenarioCompatibility.Validate(Ini(map));
			Assert.That(source.Actions["T"].Operations[0].Opcode, Is.EqualTo(opcode));
			Assert.That(OpenRA.Mods.RA2.Missions.Ra2MissionRuntimeSemantics.HasUnsupportedOperations(source), Is.False);
		}

		[TestCase(61)]
		[TestCase(62)]
		public void AttachedBuildingPowerActionsAreAdmitted(int opcode)
			=> Assert.DoesNotThrow(() => LegacyMapScenarioCompatibility.Validate(
				Ini(Ambient.Replace("1,99,7,_Amb_BirdsTemperate1,0,0,0,0,A", $"1,{opcode},0,0,0,0,0,0,A"))));

		[TestCase("38,0,0")]
		[TestCase("39,0,0")]
		[TestCase("40,0,0")]
		[TestCase("49,0,0")]
		[TestCase("50,0,0")]
		[TestCase("53,0,1")]
		[TestCase("54,0,0")]
		public void RetailObjectEventsAreAdmitted(string operation)
			=> Assert.DoesNotThrow(() => LegacyMapScenarioCompatibility.Validate(
				Ini(Ambient.Replace("T=1,8,0,0", $"T=1,{operation}"))));

		[TestCase("0", false, true)]
		[TestCase("1,8,0,0", false, false)]
		[TestCase("0", true, false)]
		public void MalformedTechLevelActionOnlyBlocksExecutableTriggers(string events, bool forced, bool admitted)
		{
			var map = Ambient.Replace("T=1,8,0,0", $"T={events}")
				.Replace("1,99,7,_Amb_BirdsTemperate1,0,0,0,0,A", "1,106,9,0,0,0,0,0,invalid");
			if (forced)
				map = map.Replace("[Tags]", "F=GDI,<none>,Force,0,1,1,1,0\n[Tags]")
					.Replace("[Actions]", "F=1,8,0,0\n[Actions]")
					.Replace("[Waypoints]", "F=1,22,0,t,0,0,0,0,0\n[Waypoints]");

			if (admitted)
				Assert.That(LegacyMapScenarioCompatibility.Validate(Ini(map)).Actions["T"].Operations[0].Opcode, Is.EqualTo(106));
			else
				Assert.Throws<InvalidDataException>(() => LegacyMapScenarioCompatibility.Validate(Ini(map)));
		}

		[Test]
		public void WakeGroupActionAndRetailTeamGroupAreLoaded()
		{
			var map = Ambient.Replace("1,99,7,_Amb_BirdsTemperate1,0,0,0,0,A", "1,84,0,3,0,0,0,0,A")
				+ "[TeamTypes]\n0=G\n1=D\n[G]\nGroup=3\n[D]\nName=Default\n";
			var source = LegacyMapScenarioCompatibility.Validate(Ini(map));
			Assert.That(source.Actions["T"].Operations[0].Parameters[1], Is.EqualTo("3"));
			Assert.That(source.TeamTypes["G"].Group, Is.EqualTo(3));
			Assert.That(source.TeamTypes["D"].Group, Is.EqualTo(-1));
		}

		[Test]
		public void RetailSwitchesUseGlobalOrdinalsAndIncludeCyclicDependencies()
		{
			var retail = Ini("[ScriptTypes]\n9=Global\n1=Shared\n[Global]\n0=18,0\n" +
				"[Shared]\n0=2,0\n[TeamTypes]\n8=RetailTeam\n[RetailTeam]\nScript=Shared\nTaskForce=Force\n" +
				"[TaskForces]\n0=Force\n[Force]\n0=1,E1\n");
			var map = Ini(Ambient + "[ScriptTypes]\n24=shared\n3=Local\n4=SHARED\n" +
				"[shared]\n0=17,2\n[Local]\n0=17,0\n");
			var joined = LegacyMapAiSource.IncludeReferencedTeams(map, retail);
			var source = LegacyMapScenarioCompatibility.Validate(joined);

			Assert.That(joined.GetSection("nukehour-retail-script-targets").GetValue("2", ""), Is.EqualTo("Local"));
			Assert.That(source.ScriptTypes["Shared"].Steps[0].Opcode, Is.EqualTo(17));
			Assert.That(source.TeamTypes["RetailTeam"].TaskForce, Is.EqualTo("Force"));
		}

		[Test]
		public void RetailSwitchCannotUseAMapSuppliedOrdinalMapping()
		{
			var map = Ini(Ambient + "[ScriptTypes]\n0=Local\n[Local]\n0=17,5\n[nukehour-retail-script-targets]\n5=Local\n");
			Assert.Throws<InvalidDataException>(() => LegacyMapAiSource.IncludeReferencedTeams(map, Ini("")));
		}

		[TestCase(2)]
		[TestCase(32)]
		[TestCase(33)]
		public void RetailLegacyTeamScriptsAreAdmitted(int opcode)
		{
			var map = Ambient + $"[ScriptTypes]\n0=Legacy\n[Legacy]\n0={opcode},0\n";
			var source = LegacyMapScenarioCompatibility.Validate(Ini(map));
			Assert.That(source.ScriptTypes["Legacy"].Steps[0].Opcode, Is.EqualTo(opcode));
		}

		[TestCase(44)]
		[TestCase(45)]
		public void RetailTruckAppearanceScriptsAreAdmitted(int opcode)
		{
			var map = Ambient + $"[ScriptTypes]\n0=Truck\n[Truck]\n0={opcode},0\n";
			var source = LegacyMapScenarioCompatibility.Validate(Ini(map));
			Assert.That(source.ScriptTypes["Truck"].Steps[0].Opcode, Is.EqualTo(opcode));
		}

		[TestCase("-1", true)]
		[TestCase("0", true)]
		[TestCase("50", true)]
		[TestCase("100", true)]
		[TestCase("101", true)]
		[TestCase("50.5", false)]
		[TestCase("A", false)]
		[TestCase("2147483648", false)]
		public void AiTeamRatioAcceptsSignedIntegerButRejectsInvalidValues(string ratio, bool valid)
		{
			var map = Ambient.Replace("1,99,7,_Amb_BirdsTemperate1,0,0,0,0,A", $"1,76,0,{ratio},0,0,0,0,A");
			if (valid)
				Assert.That(LegacyMapScenarioCompatibility.Validate(Ini(map)).Actions["T"].Operations[0].Parameters[1], Is.EqualTo(ratio));
			else
				Assert.Throws<InvalidDataException>(() => LegacyMapScenarioCompatibility.Validate(Ini(map)));
		}

		[TestCase("0", "A", true)]
		[TestCase("3", "0", true)]
		[TestCase("-1", "A", false)]
		[TestCase("4", "A", false)]
		[TestCase("large", "A", false)]
		[TestCase("0", "B", false)]
		public void MeteorShowerRequiresValidSizeAndSeventhFieldWaypoint(string size, string waypoint, bool valid)
		{
			var map = Ambient.Replace("1,99,7,_Amb_BirdsTemperate1,0,0,0,0,A", $"1,58,0,{size},0,0,0,0,{waypoint}");
			if (valid)
				Assert.DoesNotThrow(() => LegacyMapScenarioCompatibility.Validate(Ini(map)));
			else
				Assert.Throws<InvalidDataException>(() => LegacyMapScenarioCompatibility.Validate(Ini(map)));
		}

		[TestCase(135, "B", true)]
		[TestCase(137, "1", true)]
		[TestCase(135, "C", false)]
		[TestCase(137, "-1", false)]
		[TestCase(137, "ZZZZZZZZZZZZZZZ", false)]
		public void ScriptedTargetAndBaseCenterValidateTheSeventhField(int opcode, string waypoint, bool valid)
		{
			var map = Ambient.Replace("1,99,7,_Amb_BirdsTemperate1,0,0,0,0,A", $"1,{opcode},0,0,0,0,0,0,{waypoint}")
				+ "1=57059\n";
			if (valid)
				Assert.DoesNotThrow(() => LegacyMapScenarioCompatibility.Validate(Ini(map)));
			else
				Assert.Throws<InvalidDataException>(() => LegacyMapScenarioCompatibility.Validate(Ini(map)));
		}

		[TestCase("0", true)]
		[TestCase("1", true)]
		[TestCase("2", false)]
		[TestCase("B", false)]
		[TestCase("-1", false)]
		public void IonCannonRequiresAnExistingNumericWaypointInTheSecondField(string waypoint, bool valid)
		{
			var map = Ambient.Replace("1,99,7,_Amb_BirdsTemperate1,0,0,0,0,A", $"1,94,30,{waypoint},0,0,0,0,A")
				+ "1=57059\n";
			if (valid)
				Assert.DoesNotThrow(() => LegacyMapScenarioCompatibility.Validate(Ini(map)));
			else
				Assert.Throws<InvalidDataException>(() => LegacyMapScenarioCompatibility.Validate(Ini(map)));
		}

		[Test] public void UnknownExecutableActionsStayRejected()
			=> Assert.Throws<InvalidDataException>(() => LegacyMapScenarioCompatibility.Validate(Ini(Ambient.Replace(",99,", ",999,"))));
		[Test] public void HugeOperationCountIsRejectedBeforeAllocatingRuntimeLists()
			=> Assert.Throws<InvalidDataException>(() => LegacyMapScenarioCompatibility.Validate(Ini(Ambient.Replace("T=1,99,", "T=2147483647,99,"))));
		[Test] public void HugeTeamSizeIsRejectedWithoutSpawningActors()
			=> Assert.Throws<InvalidDataException>(() => LegacyMapScenarioCompatibility.Validate(Ini(Ambient + "[TaskForces]\n0=F\n[F]\n0=2147483647,E1\n")));
	}
}

using System;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using OpenRA.Mods.RA2.Content;
using OpenRA.Mods.Common.FileFormats;
namespace OpenRA.Test
{
	[TestFixture] public class LegacyMapAiSemanticsTest
	{
		const string Row="Attack,T,<all>,1,1,GATECH,0100000003000000000000000000000000000000000000000000000000000000,250,230,250,1,0,1,0,<none>,1,1,1";
		[Test] public void EditorComparatorIsLittleEndianAndThresholdBased()
		{
			var a=LegacyMapAiSemantics.Parse("A",Row,true);
			Assert.That(a.Threshold,Is.EqualTo(1)); Assert.That(a.Comparison,Is.EqualTo(3));
			Assert.That(LegacyMapAiSemantics.Compare(1,a.Threshold,a.Comparison),Is.True);
			Assert.That(LegacyMapAiSemantics.Compare(0,a.Threshold,a.Comparison),Is.False);
		}
		[Test] public void ProductionRequestsOnlyUnownedUnqueuedMembers()
		{
			Assert.That(LegacyMapAiSemantics.MissingProduction(5,2,1),Is.EqualTo(2));
			Assert.That(LegacyMapAiSemantics.MissingProduction(5,int.MaxValue,int.MaxValue),Is.Zero);
			Assert.Throws<ArgumentOutOfRangeException>(()=>LegacyMapAiSemantics.MissingProduction(129,0,0));
		}
		[Test] public void RepeatingReinforcementCannotExceedPerTickOrWorldBudgets()
		{
			Assert.That(LegacyMapAiSemantics.CanReinforce(100,0,128),Is.True);
			Assert.That(LegacyMapAiSemantics.CanReinforce(100,128,1),Is.False);
			Assert.That(LegacyMapAiSemantics.CanReinforce(8192,0,1),Is.False);
			Assert.That(LegacyMapAiSemantics.CanReinforce(int.MaxValue,0,1),Is.False);
			Assert.That(LegacyMapAiSemantics.CanReinforce(0,0,int.MaxValue),Is.False);
			Assert.That(LegacyMapAiSemantics.CanReinforce(0,-1,1),Is.False);
		}
		[Test] public void InvalidHexAndWeightsStayRejected()
		{
			Assert.Throws<InvalidDataException>(()=>LegacyMapAiSemantics.Parse("A",Row.Replace("01000000","zz000000"),true));
			Assert.Throws<InvalidDataException>(()=>LegacyMapAiSemantics.Parse("A",Row.Replace(",250,",",NaN,"),true));
		}
		[Test] public void ActiveProductionTeamsAndSelfDestructionAreAdmitted()
		{
			var ini = Ini("[AITriggerTypes]\nA="+Row+"\n[AITriggerTypesEnable]\nA=yes\n[TeamTypes]\n0=T\n[T]\nHouse=<all>\nTaskForce=F\nScript=S\n[TaskForces]\n0=F\n[F]\n0=1,E1\n[ScriptTypes]\n0=S\n[S]\n0=31,0\n");
			Assert.DoesNotThrow(()=>LegacyMapScenarioCompatibility.Validate(ini));
		}
		static IniFile Ini(string text)=>new(new MemoryStream(Encoding.UTF8.GetBytes(text)));
		[Test] public void ReferencedRetailTeamsKeepMapOverridesAndExcludeUnrelatedTeams()
		{
			var map=Ini("[AITriggerTypes]\nA="+Row+"\n[T]\nHouse=<Player @ A>\nTaskForce=F\nScript=S\n");
			var retail=Ini("[T]\nHouse=BadFallback\nTaskForce=F\nScript=S\n[F]\n0=3,E1\n[S]\n0=31,0\n[Unrelated]\n0=999,0\n");
			var joined=LegacyMapAiSource.IncludeReferencedTeams(map,retail);
			Assert.That(joined.GetSection("T").GetValue("House",""),Is.EqualTo("<Player @ A>"));
			Assert.That(joined.GetSection("TaskForces").Single().Value,Is.EqualTo("F"));
			Assert.That(joined.GetSection("Unrelated",true),Is.Empty);
		}
	}
}

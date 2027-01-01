using System.IO;
using System.Text;
using NUnit.Framework;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.RA2.Content;
namespace OpenRA.Test
{
	[TestFixture] public class LegacyMapTriggerCompatibilityTest
	{
		static IniFile Ini(string value) => new(new MemoryStream(Encoding.UTF8.GetBytes(value)));
		const string Trigger = "[Triggers]\n01000000=Neutral,<none>,Oil,0,1,1,1,0\n[Tags]\n01000001=2,Oil,01000000\n[Events]\n01000000=1,13,0,20\n[Actions]\n01000000=1,125,10,CAOILD,0,0,0,0,K\n[Waypoints]\n10=57058\n";
		[Test] public void OilTriggerPreservesDelayWaypointAndRepeat()
		{
			var tasks = LegacyMapTriggerCompatibility.Analyze(Ini(Trigger));
			Assert.That(tasks.Count, Is.EqualTo(1));
			Assert.That(tasks[0].Actor, Is.EqualTo("caoild"));
			Assert.That(tasks[0].DelayTicks, Is.EqualTo(500));
			Assert.That(tasks[0].Waypoint, Is.EqualTo(10));
			Assert.That(tasks[0].Repeat, Is.True);
		}
		[Test] public void UnknownActionsRemainRejected()
			=> Assert.Throws<InvalidDataException>(() => LegacyMapTriggerCompatibility.Analyze(Ini(Trigger.Replace(",125,", ",999,"))));
		[Test] public void MissingWaypointRemainsRejected()
			=> Assert.Throws<InvalidDataException>(() => LegacyMapTriggerCompatibility.Analyze(Ini(Trigger.Replace("10=57058", "11=57058"))));
		[Test] public void OverflowTimeRemainsRejected()
			=> Assert.Throws<InvalidDataException>(() => LegacyMapTriggerCompatibility.Analyze(Ini(Trigger.Replace(",20", ",2147483647"))));
	}
}

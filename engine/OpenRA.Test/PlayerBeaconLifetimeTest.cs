using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.Mods.Common.Effects;

namespace OpenRA.Test
{
	[TestFixture]
	public class PlayerBeaconLifetimeTest
	{
		[TestCase(750, 0, false)]
		[TestCase(750, 750, false)]
		[TestCase(750, 751, true)]
		[TestCase(-1, 1000, false)]
		public void ExpiredBeaconsCannotRemainClickable(int duration, int tick, bool expired)
		{
			var beacon = (Beacon)FormatterServices.GetUninitializedObject(typeof(Beacon));
			const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;
			typeof(Beacon).GetField("duration", Fields).SetValue(beacon, duration);
			typeof(Beacon).GetField("tick", Fields).SetValue(beacon, tick);
			Assert.That(beacon.IsExpired, Is.EqualTo(expired));
		}
	}
}

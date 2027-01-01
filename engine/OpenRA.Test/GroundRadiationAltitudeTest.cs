using System.Reflection;
using NUnit.Framework;
using OpenRA.Mods.RA2.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	public class GroundRadiationAltitudeTest
	{
		[TestCase(true, 3072, true)]
		[TestCase(false, 1, false)]
		[TestCase(false, 0, true)]
		[TestCase(false, -1, true)]
		[TestCase(false, 3072, false)]
		[TestCase(false, 1024, false)]
		public void RadiationUsesLobbyOptionForAircraftAboveTerrain(bool affectsAirborne, int altitude, bool expected)
		{
			var type = typeof(ChronoshiftableWithSpriteEffectInfo).Assembly.GetType("OpenRA.Mods.RA2.Traits.DamagedByTintedCells");
			var method = type.GetMethod("CanReceiveAircraftRadiation", BindingFlags.Static | BindingFlags.NonPublic);
			Assert.That(method, Is.Not.Null);
			Assert.That(method.Invoke(null, new object[] { altitude, affectsAirborne }), Is.EqualTo(expected));
		}
	}
}

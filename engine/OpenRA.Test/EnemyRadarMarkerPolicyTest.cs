using System.Reflection;
using NUnit.Framework;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	public class EnemyRadarMarkerPolicyTest
	{
		[TestCase(true, true, true, false, PlayerRelationship.Enemy, true)]
		[TestCase(false, true, true, false, PlayerRelationship.Enemy, false)]
		[TestCase(true, false, true, false, PlayerRelationship.Enemy, false)]
		[TestCase(true, true, false, false, PlayerRelationship.Enemy, false)]
		[TestCase(true, true, true, true, PlayerRelationship.Enemy, false)]
		[TestCase(true, true, true, false, PlayerRelationship.Ally, false)]
		[TestCase(true, true, true, false, PlayerRelationship.Neutral, false)]
		public void MarksOnlyLiveHostilesWithExplicitPermission(bool enabled, bool permitted, bool inWorld,
			bool dead, PlayerRelationship relationship, bool expected)
		{
			var method = typeof(RadarWidget).GetMethod("ShouldMarkEnemy", BindingFlags.Public | BindingFlags.Static);
			Assert.That(method, Is.Not.Null);
			Assert.That(method.Invoke(null, new object[] { enabled, permitted, inWorld, dead, relationship }), Is.EqualTo(expected));
		}
	}
}

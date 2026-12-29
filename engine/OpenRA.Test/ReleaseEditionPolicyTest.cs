using NUnit.Framework;

namespace OpenRA.Test
{
	[TestFixture]
	public class ReleaseEditionPolicyTest
	{
		[TestCase("com.openra.ipad.personal", true, true)]
		[TestCase("com.openra.ipad.personal", false, false)]
		[TestCase("com.openra.android.personal", true, true)]
		[TestCase("com.openra.android.personal", false, false)]
		[TestCase("com.nukehour.android.vip", true, false)]
		[TestCase("com.nukehour.android.vip", false, false)]
		[TestCase("com.nukehour.ra2.beta", true, false)]
		[TestCase("", true, false)]
		public void RestrictionsRequireOriginalIdentityAndSignedOptIn(string bundle, bool flag, bool expected)
		{
			Assert.That(ReleaseEditionPolicy.ShouldRestrict(bundle, flag), Is.EqualTo(expected));
		}
	}
}

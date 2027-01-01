using System;
using System.Reflection;
using NUnit.Framework;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class AndroidStartupPolicyTest
	{
		[TestCase(PlatformType.Unknown, false)]
		[TestCase(PlatformType.Windows, false)]
		[TestCase(PlatformType.Linux, false)]
		[TestCase(PlatformType.OSX, false)]
		[TestCase(PlatformType.iOS, true)]
#if NUKEHOUR_STARTUP_TIMING_ONLY
		[TestCase(PlatformType.Android, false)]
#else
		[TestCase(PlatformType.Android, true)]
#endif
		public void OnlySupportedHostsDeferMenuAssets(PlatformType platform, bool expected)
		{
			var policy = typeof(Platform).Assembly.GetType("OpenRA.Support.MobileStartup", true);
			var method = policy.GetMethod("CanDefer", BindingFlags.Static | BindingFlags.NonPublic);
			Assert.That(method.Invoke(null, new object[] { platform }), Is.EqualTo(expected));
		}
	}
}

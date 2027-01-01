using System.IO;
using NUnit.Framework;

namespace OpenRA.Test
{
	[TestFixture]
	public class DesktopLocalizationAuditTest
	{
		static string Root()
		{
			var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
			while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, ".git"))) dir = dir.Parent;
			Assert.That(dir, Is.Not.Null);
			return dir.FullName;
		}

		[TestCase("en", "Default Output", "Undefined", "Space")]
		[TestCase("zh-CN", "默认输出设备", "未绑定", "空格")]
		public void DynamicDesktopSettingsLabelsHaveBothLanguages(string language, string output, string unknown, string space)
		{
			var path = Path.Combine(Root(), "engine/mods/common/fluent", language == "en" ? "" : language, "common.ftl");
			var bundle = new FluentBundle(language, File.ReadAllText(path), error => Assert.Fail(error.Message));
			Assert.That(bundle.GetMessage("label-audio-default-output"), Is.EqualTo(output));
			Assert.That(bundle.GetMessage("keycode.unknown"), Is.EqualTo(unknown));
			Assert.That(bundle.GetMessage("keycode.space"), Is.EqualTo(space));
			Assert.That(bundle.GetMessage("keycode.kp_5"), Does.Contain("5"));
		}
	}
}

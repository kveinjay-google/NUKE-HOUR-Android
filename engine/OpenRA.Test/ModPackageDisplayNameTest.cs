using System.Collections.Generic;
using NUnit.Framework;
using OpenRA.Mods;

namespace OpenRA.Test
{
 [TestFixture]
 public class ModPackageDisplayNameTest
 {
  [TestCase("en", "East Asia Storm")]
  [TestCase("en-US", "East Asia Storm")]
  [TestCase("zh-CN", "东亚风暴")]
  [TestCase("zh-Hans", "东亚风暴")]
  [TestCase("fr-FR", "East Asia Storm")]
  public void UsesCurrentLanguageInsteadOfAlwaysChinese(string language,string expected)
  {
   var names=new Dictionary<string,string> { ["zh-Hans"]="东亚风暴",["en"]="East Asia Storm" };
   Assert.That(ModPackageDisplayName.Resolve(names,language),Is.EqualTo(expected));
  }
  [Test] public void ExactRegionalNameTakesPriority()
  {
   var names=new Dictionary<string,string> { ["en"]="Storm",["en-GB"]="Regional Storm" };
   Assert.That(ModPackageDisplayName.Resolve(names,"en-GB"),Is.EqualTo("Regional Storm"));
  }
 }
}

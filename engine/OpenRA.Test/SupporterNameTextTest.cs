using NUnit.Framework;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using OpenRA.Mods.RA2.Widgets;
namespace OpenRA.Test
{
    [TestFixture]
    public sealed class SupporterNameTextTest
    {
        [Test]
        public void EveryPublishedEmojiHasABundledColorGlyph()
        {
            var root = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (root != null && !File.Exists(Path.Combine(root.FullName, "mods/ra2/chrome/mainmenu.yaml"))) root = root.Parent;
            Assert.That(root, Is.Not.Null, "Run within the project tree to verify the actual supporter list.");
            var menu = File.ReadAllText(Path.Combine(root.FullName, "mods/ra2/chrome/mainmenu.yaml"));
            var chrome = File.ReadAllText(Path.Combine(root.FullName, "mods/ra2/chrome.yaml"));
            var names = menu.Split("SpecialThanksRoll@SUPPORTER_ROLL:")[1].Split("Label@PRIVACY_NOTE:")[0];
            foreach (Match match in Regex.Matches(names, @"Text: ([^\r\n]+)"))
                foreach (var key in SupporterNameText.Elements(match.Groups[1].Value).Select(SupporterNameText.EmojiKey).Where(k => k != null))
                    Assert.That(chrome, Does.Contain("\t\t" + key + ":"), "Missing color emoji " + key);
        }
        [TestCase("滑雪侯🏂🏻", 4)]
        [TestCase("💰峰轻云淡", 5)]
        [TestCase("A👨‍👩‍👧‍👦B", 3)]
        [TestCase("🇨🇳", 1)]
        [TestCase("1️⃣", 1)]
        public void ClustersNeverSplitSurrogatesModifiersOrJoiners(string name, int count)
            => Assert.That(SupporterNameText.Elements(name).Length, Is.EqualTo(count));
        [TestCase("🏂🏻", "1f3c2-1f3fb")]
        [TestCase("💰", "1f4b0")]
        [TestCase("❤️", "2764")]
        [TestCase("🇨🇳", "1f1e8-1f1f3")]
        [TestCase("1️⃣", "31-20e3")]
        [TestCase("我", null)]
        public void ColorGlyphKeysPreserveCompleteUnicodeSequences(string element, string key)
            => Assert.That(SupporterNameText.EmojiKey(element), Is.EqualTo(key));
    }
}

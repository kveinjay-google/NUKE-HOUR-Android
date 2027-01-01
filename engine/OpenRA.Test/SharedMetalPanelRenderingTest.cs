using System.Reflection;
using System.Runtime.Serialization;
using OpenRA.Primitives;
using NUnit.Framework;
using OpenRA.Mods.Common.Widgets;

namespace OpenRA.Test
{
    [TestFixture]
    public class SharedMetalPanelRenderingTest
    {
        [TestCase(null)]
        [TestCase("")]
        public void TransparentPosterPanelsDoNotAccessThemeOrRenderer(string collection)
        {
            Assert.DoesNotThrow(() => LobbyPosterArt.DrawPanel(collection, new Rectangle(0, 0, 40, 40)));
        }

        [TestCase(null)]
        [TestCase("")]
        public void TransparentPosterButtonsSkipChromeInEveryState(string background)
        {
            var button = (LobbyPosterButtonWidget)FormatterServices.GetUninitializedObject(typeof(LobbyPosterButtonWidget));
            button.Background = background;
            foreach (var disabled in new[] { false, true })
                foreach (var pressed in new[] { false, true })
                    foreach (var hover in new[] { false, true })
                        foreach (var highlighted in new[] { false, true })
                            Assert.DoesNotThrow(() => button.DrawBackground(new Rectangle(0, 0, 40, 40), disabled, pressed, hover, highlighted));
        }

        [TestCase("settings-v3-navigation")]
        [TestCase("settings-v2-control")]
        [TestCase("settings-tab")]
        public void SettingsMaterialsStretchAcrossTheWholeInteriorInEveryState(string collection)
        {
            var method = typeof(WidgetUtils).GetMethod("UsesStretchedSettingsPanel", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null);
            foreach (var theme in new[] { "", "tactical-theme-" })
                foreach (var state in new[] { "", "-hover", "-pressed", "-disabled", "-highlighted", "-highlighted-hover", "-highlighted-pressed", "-highlighted-disabled" })
                    Assert.That(method.Invoke(null, new object[] { theme + collection + state }), Is.True);
        }

        [TestCase("settings-v3-background")]
        [TestCase("settings-v2-scrollpanel")]
        [TestCase("lobby-metal-control")]
        [TestCase("button")]
        [TestCase(null)]
        public void SettingsMaterialPolicyPreservesOtherPanelRendering(string collection)
        {
            var method = typeof(WidgetUtils).GetMethod("UsesStretchedSettingsPanel", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(method.Invoke(null, new object[] { collection }), Is.False);
        }

        [TestCase("lobby-metal-control", true)]
        [TestCase("lobby-metal-control-disabled", true)]
        [TestCase("lobby-metal-primary", true)]
        [TestCase("lobby-metal-panel", true)]
        [TestCase("cc-gamesave-control-hover", true)]
        [TestCase("cc-mp-control", false)]
        [TestCase("nh-settings-control", false)]
        [TestCase("", false)]
        [TestCase(null, false)]
        public void SharedMetalControlsUseScaledSlices(string collection, bool expected)
        {
            var method = typeof(WidgetUtils).GetMethod("UsesStretchedMetalPanel", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null, "Generated 160px borders must bypass the fixed-size legacy panel renderer.");
            Assert.That(method.Invoke(null, new object[] { collection }), Is.EqualTo(expected));
        }
    }
}

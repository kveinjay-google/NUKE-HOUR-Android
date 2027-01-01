using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Widgets;

namespace OpenRA.Test
{
    [TestFixture]
    public class QuickbarNativeLongPressTest
    {
        [TestCase("allies")]
        [TestCase("soviets")]
        [TestCase("yuri")]
        public void RuntimeChromeApplicationKeepsFactionToggle(string skin)
        {
            var bar = new OpenRA.Mods.RA2.Widgets.CustomCommandBarWidget();
            var icon = (ImageWidget)FormatterServices.GetUninitializedObject(typeof(ImageWidget));
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            typeof(OpenRA.Mods.RA2.Widgets.CustomCommandBarWidget).GetField("collapseIcon", flags).SetValue(bar, icon);
            TouchFactionSkin.SetActive(skin);
            try
            {
                typeof(OpenRA.Mods.RA2.Widgets.CustomCommandBarWidget).GetMethod("ApplyTouchChrome", flags).Invoke(bar, null);
                Assert.That(icon.ImageCollection, Is.EqualTo("mobile-quickbar-actions-" + skin + "-v6"));
            }
            finally { TouchFactionSkin.ResetActive(); }
        }

        [Test]
        public void DisabledQuickbarButtonReceivesNativeHeldTouchWithoutClick()
        {
            var button = (ButtonWidget)FormatterServices.GetUninitializedObject(typeof(ButtonWidget));
            button.Bounds = new WidgetBounds(0, 0, 100, 100);
            button.IsVisible = () => true;
            button.IsDisabled = () => true;
            var holds = 0;
            button.OnLongPress = () => holds++;
            var capture = new WidgetTouchGestureCapture();
            var point = new int2(50, 50);
            capture.Begin(button, point);
            Assert.That(capture.OwnsSequence, Is.True);
            button.HandleTouchLongPress(point, point);
            Assert.That(holds, Is.EqualTo(1));
            button.HandleTouchLongPress(point, new int2(70, 50));
            Assert.That(holds, Is.EqualTo(1), "Dragging must not enter edit mode");
            button.OnLongPress = null;
            Assert.That(button.AcceptsTouch(point), Is.False, "Ordinary buttons must not capture gestures");
        }
    }
}

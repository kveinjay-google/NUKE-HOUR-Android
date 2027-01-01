using NUnit.Framework;
using OpenRA.Mods.Common.Widgets;

namespace OpenRA.Test
{
	[TestFixture]
	public class TouchPanSpeedTest
	{
		[TestCase(0.5f, 5f)]
		[TestCase(1f, 10f)]
		[TestCase(2f, 20f)]
		[TestCase(-1f, 5f)]
		[TestCase(100f, 30f)]
		[TestCase(float.NaN, 10f)]
		[TestCase(float.PositiveInfinity, 10f)]
		public void TouchPanScalesBothAxesAndBoundsInvalidPreferences(float speed, float expected)
		{
			Assert.That(ViewportControllerWidget.ScaleTouchPan(new int2(10, -10), true, speed),
				Is.EqualTo(new float2(expected, -expected)));
		}

		[Test]
		public void SpeedControlIsShownOnTouchDevicesOnly()
		{
			Assert.That(OpenRA.Mods.Common.Widgets.Logic.IosSettingsVisibilityPolicy.ShouldShowContainer(true, "TOUCH_PAN_SPEED_CONTAINER"), Is.True);
			Assert.That(OpenRA.Mods.Common.Widgets.Logic.IosSettingsVisibilityPolicy.ShouldShowContainer(false, "TOUCH_PAN_SPEED_CONTAINER"), Is.False);
			Assert.That(new GameSettings().TouchPanSpeed, Is.EqualTo(1f));
		}

		[TestCase(0.5f, 0.5f)]
		[TestCase(1f, 1f)]
		[TestCase(3f, 3f)]
		[TestCase(-1f, 0.5f)]
		[TestCase(100f, 3f)]
		[TestCase(float.NaN, 1f)]
		[TestCase(float.PositiveInfinity, 1f)]
		public void JoystickSpeedIsBoundedAndIndependent(float value, float expected)
		{
			Assert.That(VirtualViewportJoystickWidget.SpeedMultiplier(value), Is.EqualTo(expected));
			var settings = new GameSettings { TouchJoystickSpeed = value };
			Assert.That(settings.TouchPanSpeed, Is.EqualTo(1f));
			Assert.That(new GameSettings().TouchJoystickSpeed, Is.EqualTo(1f));
			Assert.That(OpenRA.Mods.Common.Widgets.Logic.IosSettingsVisibilityPolicy.ShouldShowContainer(true, "TOUCH_JOYSTICK_SPEED_CONTAINER"), Is.True);
			Assert.That(OpenRA.Mods.Common.Widgets.Logic.IosSettingsVisibilityPolicy.ShouldShowContainer(false, "TOUCH_JOYSTICK_SPEED_CONTAINER"), Is.False);
		}

		[TestCase(false, false, 10f, -20f)]
		[TestCase(true, false, -10f, -20f)]
		[TestCase(false, true, 10f, 20f)]
		[TestCase(true, true, -10f, 20f)]
		public void TouchAxesReverseIndependently(bool x, bool y, float expectedX, float expectedY)
		{
			Assert.That(ViewportControllerWidget.ScaleTouchPan(new int2(10, -20), true, 1f, x, y), Is.EqualTo(new float2(expectedX, expectedY)));
			Assert.That(ViewportControllerWidget.ScaleTouchPan(new int2(10, -20), false, 1f, x, y), Is.EqualTo(new float2(10, -20)));
		}

		[Test]
		public void MousePanRemainsUnchanged()
		{
			Assert.That(ViewportControllerWidget.ScaleTouchPan(new int2(10, -10), false, 3f),
				Is.EqualTo(new float2(10, -10)));
		}
	}
}

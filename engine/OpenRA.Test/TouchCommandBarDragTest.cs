using NUnit.Framework;
using OpenRA.Primitives;
using OpenRA.Mods.RA2.Widgets;

namespace OpenRA.Test
{
	[TestFixture]
	public class TouchCommandBarDragTest
	{
		[Test]
		public void CommandBarReceivesContinuousIndependentTouch()
		{
			Assert.That(new CustomCommandBarWidget(), Is.InstanceOf<IIndependentTouchInput>(),
				"A release-only OnLongPress callback cannot drag a bar while the finger is down.");
		}
		[Test]
		public void HoldThenMoveDragsBeforeReleaseWithoutClick()
		{
			var drag = new TouchCommandBarDrag();
			drag.Begin(new int2(100, 100), 1000, 8);
			drag.Move(new int2(102, 101), 1449);
			Assert.That(drag.Dragging, Is.False);
			drag.Move(new int2(110, 160), 1450);
			Assert.That(drag.Dragging, Is.True);
			Assert.That(drag.Delta, Is.EqualTo(new int2(10, 60)));
			Assert.That(drag.End(new int2(120, 180), 1500), Is.EqualTo(TouchCommandBarRelease.Drag));
			Assert.That(drag.Active, Is.False);
		}

		[Test]
		public void EarlySwipeCannotBecomeDragOrClickAfterWaiting()
		{
			var drag = new TouchCommandBarDrag();
			drag.Begin(int2.Zero, 0, 8);
			drag.Move(new int2(9, 0), 100);
			drag.Move(new int2(80, 0), 600);
			Assert.That(drag.Dragging, Is.False);
			Assert.That(drag.End(int2.Zero, 700), Is.EqualTo(TouchCommandBarRelease.None));
		}

		[TestCase(449, TouchCommandBarRelease.Tap)]
		[TestCase(450, TouchCommandBarRelease.Edit)]
		public void StationaryTapAndHoldRetainExpandAndEdit(int duration, TouchCommandBarRelease expected)
		{
			var drag = new TouchCommandBarDrag();
			drag.Begin(int2.Zero, 0, 8);
			Assert.That(drag.End(int2.Zero, duration), Is.EqualTo(expected));
		}

		[Test]
		public void CancelCannotActivateOrLeaveDraggingState()
		{
			var drag = new TouchCommandBarDrag();
			drag.Begin(int2.Zero, 0, 8);
			drag.Move(new int2(80, 0), 600);
			drag.Cancel();
			Assert.That(drag.Active || drag.Dragging, Is.False);
			Assert.That(drag.End(int2.Zero, 700), Is.EqualTo(TouchCommandBarRelease.None));
			drag.Begin(int2.Zero, 1000, 8);
			Assert.That(drag.End(int2.Zero, 1100), Is.EqualTo(TouchCommandBarRelease.Tap));
		}

		[TestCase(844, 390, 844, 390)]
		[TestCase(1558, 720, 844, 390)]
		[TestCase(1180, 820, 1180, 820)]
		[TestCase(2360, 1640, 1180, 820)]
		public void DragCanReachBottomAndCannotOverlapBuildColumn(int width, int height, int pointWidth, int pointHeight)
		{
			var snapshot = new IosScreenSnapshot(new Size(width, height), new Size(pointWidth, pointHeight), new IosSafeAreaInsets(20, 0, 0, 12));
			var sidebar = OpenRA.Mods.Common.Widgets.Logic.IosIngameSidebarLayoutPolicy.Create(snapshot);
			var safe = snapshot.SafeBounds;
			var available = Rectangle.FromLTRB(safe.Left, safe.Top, sidebar.TopBounds.Left, safe.Bottom);
			var size = new Size(available.Width - 20, snapshot.LogicalPoints(58));
			var position = TouchCommandBarPosition.Clamp(new int2(int.MaxValue, int.MaxValue), size, available);
			var rect = new Rectangle(position.X, position.Y, size.Width, size.Height);
			Assert.That(rect.Bottom, Is.EqualTo(safe.Bottom));
			Assert.That(rect.IntersectsWith(sidebar.TopBounds) || rect.IntersectsWith(sidebar.ProductionBounds), Is.False);
			Assert.That(safe.Contains(rect), Is.True);
			Assert.That(TouchCommandBarPosition.Clamp(new int2(int.MinValue, int.MinValue), size, available), Is.EqualTo(new int2(safe.Left, safe.Top)));
			Assert.That(TouchCommandBarPosition.Restore(TouchCommandBarPosition.Normalize(position, size, available), size, available), Is.EqualTo(position));
		}

		[Test]
		public void NormalizedBottomPositionSurvivesResolutionAndBarSizeChanges()
		{
			var first = new Rectangle(20, 0, 600, 378);
			var normalized = TouchCommandBarPosition.Normalize(new int2(220, 320), new Size(400, 58), first);
			Assert.That(normalized, Is.EqualTo(new int2(10000, 10000)));
			var resized = new Rectangle(40, 0, 1200, 756);
			var restored = TouchCommandBarPosition.Restore(normalized, new Size(100, 116), resized);
			Assert.That(restored, Is.EqualTo(new int2(1140, 640)));
		}

	}
}

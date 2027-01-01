using OpenRA.Widgets;
using NUnit.Framework;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture]
	public class AiDifficultyPickerTest
	{
		[TestCase(844, 390, 1)]
		[TestCase(1688, 780, 2)]
		[TestCase(1133, 744, 1)]
		[TestCase(1180, 820, 1)]
		[TestCase(1920, 1080, 1)]
		[TestCase(320, 568, 1)]
		public void FullscreenPickerKeepsAllContentInsideTheOuterRail(int width, int height, int scale)
		{
			var screen = new IosScreenSnapshot(new Size(width, height), new Size(width / scale, height / scale),
				new IosSafeAreaInsets(12, 0, 12, 10));
			var layout = new AiDifficultyPickerLayout(screen);
			var safe = screen.SafeBounds;
			Assert.That(layout.Panel, Is.EqualTo(new WidgetBounds(0, 0, width, height)));
			Assert.That(layout.Title.X + layout.Title.Width / 2, Is.EqualTo(width / 2).Within(1));
			Assert.That(layout.Choices.Right + layout.Gap, Is.EqualTo(layout.Details.X));
			Assert.That(layout.Choices.Y, Is.EqualTo(layout.Details.Y));
			Assert.That(layout.Choices.Height, Is.EqualTo(layout.Details.Height));
			Assert.That(layout.Choices.Bottom + layout.Gap, Is.LessThanOrEqualTo(layout.Cancel.Y));
			Assert.That(layout.Title.Y, Is.GreaterThanOrEqualTo(safe.Y));
			Assert.That(layout.Cancel.Bottom, Is.LessThanOrEqualTo(safe.Bottom));
			Assert.That(layout.Confirm.Bottom, Is.LessThan(layout.Panel.Height));
		}

		[TestCase(844, 390)]
		[TestCase(1180, 820)]
		[TestCase(1920, 1080)]
		public void EightChoicesFitInTwoColumnsWithSmallerInsignias(int width, int height)
		{
			var screen = new IosScreenSnapshot(new Size(width, height), new Size(width, height),
				new IosSafeAreaInsets(47, 0, 47, 21));
			var layout = new AiDifficultyPickerLayout(screen);
			for (var i = 0; i < 8; i++)
			{
				var cell = layout.Choice(i);
				Assert.That(cell.X, Is.GreaterThanOrEqualTo(0));
				Assert.That(cell.Right, Is.LessThanOrEqualTo(layout.Choices.Width));
				Assert.That(cell.Bottom, Is.LessThanOrEqualTo(layout.Choices.Height));
				Assert.That(cell.Height, Is.GreaterThanOrEqualTo(44));
				var icon = AiDifficultyPickerLayout.IconBox(cell);
				Assert.That(icon.Width, Is.LessThanOrEqualTo(cell.Width * .32));
				Assert.That(icon.Height, Is.LessThanOrEqualTo(cell.Height * .64));
				Assert.That(icon.Right, Is.LessThan(cell.Width * .42));
				Assert.That(icon.Y, Is.GreaterThan(0));
			}
		}

		[TestCase(8, 1)]
		[TestCase(9, 2)]
		[TestCase(40, 5)]
		[TestCase(42, 6)]
		public void ExtraMapAndCustomChoicesRemainAccessibleByPaging(int count, int expected)
		{
			Assert.That(AiDifficultyPickerLayout.PageCount(count), Is.EqualTo(expected));
		}

		[Test]
		public void ChoiceSnapshotsProfilesAndAppliesOnlyOnConfirmation()
		{
			var profile = AiDifficultyCatalog.CreateCustom("nightmare");
			var applied = false;
			var choice = new AiDifficultyChoice("Test", profile, true, () => applied = true);
			profile.WaveSize = 3;
			Assert.That(choice.Profile.WaveSize, Is.EqualTo(30));
			Assert.That(AiDifficultyRuntime.DamagePercent(choice.Profile), Is.EqualTo(150));
			Assert.That(AiDifficultyRuntime.PassiveIncome(choice.Profile), Is.EqualTo(50));
			Assert.That(applied, Is.False);
			choice.Apply();
			Assert.That(applied, Is.True);
		}
	}
}

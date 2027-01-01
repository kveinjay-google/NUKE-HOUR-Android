using NUnit.Framework;
using OpenRA.Mods.RA2.Widgets;

namespace OpenRA.Test
{
	[TestFixture]
	public class QuickbarEditorPresentationTest
	{
		[TestCase(false, false, true)]
		[TestCase(true, false, false)]
		[TestCase(false, true, true)]
		[TestCase(true, true, true)]
		public void IconsOnlyHidesTheRailButNeverTheEditor(bool iconsOnly, bool editing, bool visible)
		{
			Assert.That(CustomCommandBarWidget.ShowTouchPanel(iconsOnly, editing), Is.EqualTo(visible));
		}

		[TestCase("allies")]
		[TestCase("soviets")]
		[TestCase("yuri")]
		public void TouchCandidateIconsUseFactionSpecificCompleteAtlas(string faction)
		{
			Assert.That(CustomCommandBarWidget.TouchIconCollectionFor("ATTACK_MOVE", faction),
				Is.EqualTo("ios-quickbar-candidates-" + faction + "-v2"));
			Assert.That(CustomCommandBarWidget.TouchIconCollectionFor("CANCEL_BUILD", faction),
				Is.EqualTo("ios-quickbar-candidates-" + faction + "-v2"));
			Assert.That(CustomCommandBarWidget.TouchIconCollectionFor("ESCAPE", faction),
				Is.EqualTo("ios-quickbar-candidates-" + faction + "-v2"));
		}


        [TestCase("allies")]
        [TestCase("soviets")]
        [TestCase("yuri")]
        public void DefaultRailAndJoystickButtonsRetainOriginalArtwork(string faction)
        {
            foreach (var id in new[] { "CTRL_TOGGLE", "GROUP_01", "GROUP_02", "GROUP_03", "GROUP_04", "GROUP_05",
                "PRODUCTION_X5", "QUEUE_ORDERS", "STOP", "CYCLE_BASE",
                "DEPLOY", "SELECT_TYPE", "FORCE_ATTACK" })
            {
                Assert.That(CustomCommandBarWidget.UsesRecreatedTouchCandidateIcon(id), Is.False, id);
                var expected = id == "CTRL_TOGGLE" ? "ios-touch-ctrl-" + faction :
                    id is "STOP" or "CYCLE_BASE" ? "mobile-quickbar-actions-" + faction + "-v6" :
                    id is "DEPLOY" or "SELECT_TYPE" or "FORCE_ATTACK" ? "ios-touch-actions-" + faction :
                    "ios-commandbar-glyphs-" + faction;
                Assert.That(CustomCommandBarWidget.TouchIconCollectionFor(id, faction), Is.EqualTo(expected), id);
            }
        }

		[TestCase("allies"), TestCase("soviets"), TestCase("yuri")]
		public void OnlyNonCircularCommandsUseNewFactionRoundFrames(string faction)
		{
			foreach (var id in new[] { "SELL", "BEACON", "AUTO_REPAIR", "BUY_CRATE" })
				Assert.That(CustomCommandBarWidget.TouchIconCollectionFor(id, faction), Is.EqualTo("commandbar-round-" + faction));
		}

		[Test]
		public void SelectByTypeCandidateUsesItsRegisteredAtlasName()
		{
			Assert.That(CustomCommandBarWidget.TouchIconNameFor("SELECT_BY_TYPE", "select-by-type"), Is.EqualTo("select-type"));
		}

		[Test]
		public void EditCandidateSlotsShowTheirLocalizedLabels()
		{
			var snapshot = IosScreenMetrics.SnapshotFor(new OpenRA.Primitives.Size(2360, 1640));
			var candidate = TouchCommandBarSlotPolicy.CreateCandidate(snapshot, "ATTACK_MOVE");

			Assert.That(candidate.ShowLabel, Is.True);
			Assert.That(candidate.LabelBounds.Width, Is.GreaterThan(0));
			Assert.That(candidate.IconBounds.Bottom, Is.LessThanOrEqualTo(candidate.LabelBounds.Top));
			Assert.That(candidate.ButtonSize.Height, Is.GreaterThan(TouchCommandBarSlotPolicy.Create(snapshot, "STOP", true).ButtonSize.Height));
		}

		[Test]
		public void CancelAndEscapeUseDifferentMeaningSpecificIcons()
		{
			Assert.That(CustomCommandBarWidget.TouchIconNameFor("CANCEL_BUILD", "stop"), Is.EqualTo("cancel-build"));
			Assert.That(CustomCommandBarWidget.TouchIconNameFor("ESCAPE", "stop"), Is.EqualTo("escape"));
			Assert.That(CustomCommandBarWidget.TouchIconNameFor("STOP", "stop"), Is.EqualTo("stop"));
		}

		[TestCase("allies")]
		[TestCase("soviets")]
		[TestCase("yuri")]
		public void EditingUsesOneFactionSkinnedCandidatePanel(string faction)
		{
			Assert.That(CustomCommandBarWidget.EditorPanelBackgroundFor(true, true, true, faction),
				Is.EqualTo("ios-quickbar-editor-panel-" + faction + "-v1"));
			Assert.That(CustomCommandBarWidget.EditorPanelBackgroundFor(true, false, true, faction),
				Is.EqualTo(CustomCommandBarWidget.PanelBackgroundFor(true, true, faction)));
			Assert.That(CustomCommandBarWidget.EditorPanelBackgroundFor(false, true, true, faction),
				Is.EqualTo(CustomCommandBarWidget.PanelBackgroundFor(false, true, faction)));
		}
	}
}

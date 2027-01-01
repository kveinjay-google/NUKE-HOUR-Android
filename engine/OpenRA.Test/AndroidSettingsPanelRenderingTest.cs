using System;
using System.Runtime.Serialization;
using System.Reflection;
using OpenRA.Graphics;
using NUnit.Framework;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Widgets;

namespace OpenRA.Test
{
	[TestFixture, NonParallelizable]
	public class AndroidSettingsPanelRenderingTest
	{
		object previousCollections, previousPanels;
		static readonly FieldInfo Collections = typeof(ChromeProvider).GetField("collections", BindingFlags.Static | BindingFlags.NonPublic);
		static readonly FieldInfo Panels = typeof(ChromeProvider).GetField("cachedPanelSprites", BindingFlags.Static | BindingFlags.NonPublic);

		[SetUp]
		public void EmptySpriteCatalog()
		{
			previousCollections = Collections.GetValue(null);
			previousPanels = Panels.GetValue(null);
			Collections.SetValue(null, Activator.CreateInstance(Collections.FieldType));
			Panels.SetValue(null, Activator.CreateInstance(Panels.FieldType));
		}

		[TearDown]
		public void RestoreCatalog()
		{
			Collections.SetValue(null, previousCollections);
			Panels.SetValue(null, previousPanels);
		}

		[Test]
		public void UnknownSpritePanelsAllowTheSharedBlackFallback()
		{
			var panel = WidgetUtils.GetCachedStatefulPanelImages("missing-real-panel").Update((false, false, false, false, false));
			Assert.That(panel, Has.Length.EqualTo(9));
			Assert.That(panel[4], Is.SameAs(ChromeProvider.MissingArtSprite));
		}

		[Test, Combinatorial]
		public void ProceduralDropdownStatesNeverRequireSpriteAssets(
			[Values(false, true)] bool disabled, [Values(false, true)] bool pressed,
			[Values(false, true)] bool hover, [Values(false, true)] bool selected,
			[Values(false, true)] bool highlighted)
		{
			// Zero-size layout pass: no GPU needed, but the actual widget Draw route executes.
			var item = (ScrollItemWidget)FormatterServices.GetUninitializedObject(typeof(ScrollItemWidget));
			item.IgnoreChildMouseOver = true;
			item.IsDisabled = () => disabled;
			item.IsSelected = () => selected;
			item.IsHighlighted = () => highlighted;
			item.Depressed = pressed;
			item.SetBackground("nh-settings-control");
			var previousHover = Ui.MouseOverWidget;
			try
			{
				Ui.MouseOverWidget = hover ? item : null;
				Assert.DoesNotThrow(() => item.Draw());
			}
			finally { Ui.MouseOverWidget = previousHover; }
		}
	}
}

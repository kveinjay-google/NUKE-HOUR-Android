using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Test
{
	[TestFixture]
	public class MobileInputSettingsLayoutTest
	{
		static T Bare<T>() where T : Widget
		{
#pragma warning disable SYSLIB0050
			var w = (T)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(T));
#pragma warning restore SYSLIB0050
			typeof(Widget).GetField("Children").SetValue(w, new List<Widget>());
			w.IsVisible = () => true;
			return w;
		}

		[TestCase(844, 390)]
		[TestCase(667, 375)]
		public void TouchFunctionsUseThreeColumnsWithUnchangedControls(int width, int height)
		{
			var layout = IosSettingsLayout.ForScreen(true, new Size(width, height), new Size(width, height), default);
			var scroll = Bare<ScrollPanelWidget>();
			scroll.Layout = new ListLayout(scroll);
			scroll.Bounds = new WidgetBounds(0, 0, layout.Content.Width, layout.Content.Height);
			var ids = new[] { "PAN_SPEED", "JOYSTICK_SPEED", "JOYSTICK_SIZE", "PAN_AXES", "JOYSTICK_AXES", "PRODUCTION_LAYOUT", "TRAILS", "PRODUCTION_CANCEL" };
			foreach (var id in ids)
			{
				var cell = new ContainerWidget { Id = "TOUCH_" + id + "_CONTAINER" };
				var count = id.EndsWith("AXES", StringComparison.Ordinal) ? 2 : 1;
				for (var n = 0; n < count; n++) cell.AddChild(Bare<CheckboxWidget>());
				scroll.AddChild(cell);
			}
			var controls = scroll.Children.SelectMany(c => c.Children).ToArray();
			MobileInputSettingsLayout.Apply(scroll, layout);
			MobileInputSettingsLayout.Apply(scroll, layout);
			Assert.That(scroll.Children.Take(3).Select(c => c.Bounds.Y).Distinct().Count(), Is.EqualTo(1));
			Assert.That(scroll.Children.Take(3).Select(c => c.Bounds.X).Distinct().Count(), Is.EqualTo(3));
			Assert.That(scroll.ContentHeight, Is.LessThanOrEqualTo(scroll.Bounds.Height));
			Assert.That(scroll.Children.SelectMany(c => c.Children), Is.EquivalentTo(controls));
			foreach (var control in controls) Assert.That(control.Bounds.Height, Is.GreaterThanOrEqualTo(layout.MinimumTarget));
			for (var i = 0; i < scroll.Children.Count; i++)
				for (var j = 0; j < i; j++)
					Assert.That(scroll.Children[i].Bounds.ToRectangle().IntersectsWith(scroll.Children[j].Bounds.ToRectangle()), Is.False);
		}

		[Test]
		public void PublishedCameraInsetsDoNotShrinkFullScreenLayout()
		{
			try
			{
				IosScreenMetrics.Publish(new Size(844, 390), new IosSafeAreaInsets(59, 0, 59, 21));
				var screen = IosScreenMetrics.SnapshotFor(new Size(1688, 780));
				Assert.That(screen.IsCompactPhone, Is.True);
				Assert.That(screen.SafeBounds, Is.EqualTo(new Rectangle(0, 0, 1688, 780)));
			}
			finally { IosScreenMetrics.Publish(default, default); }
		}

		[TestCase(MapClassification.User, "Westwood Studios", "maps/third-party-abc.oramap", MapClassification.User)]
		[TestCase(MapClassification.User, null, "user-custom.oramap", MapClassification.User)]
		[TestCase(MapClassification.User, "Westwood Studios", "retail-multimd-abc.oramap", MapClassification.System)]
		[TestCase(MapClassification.Remote, "Westwood Studios", "third-party-abc.oramap", MapClassification.Remote)]
		public void MapTabsRespectImportSource(MapClassification storage, string author, string package, MapClassification expected)
		{
			Assert.That(MapChooserLogic.DisplayClassification(storage, author, package), Is.EqualTo(expected));
		}

		[Test]
		public void ImportedMapMatchesOriginalTitleAndChineseFilename()
		{
			var root = System.IO.Path.Combine(TestContext.CurrentContext.WorkDirectory, Guid.NewGuid().ToString("N"));
			var dir = System.IO.Directory.CreateDirectory(System.IO.Path.Combine(root, "Content", "ra2-third-party-maps-v1", "accepted"));
			var hash = new string('a', 64);
			var file = System.IO.Path.Combine(dir.FullName, hash + ".json");
			Assert.That(MapChooserLogic.ReadImportedTitle(root, hash), Is.Null);
			System.IO.File.WriteAllText(file, System.Text.Json.JsonSerializer.Serialize(new { SourceName = "包/单人防守爽图9-兼容版.yrm", Changes = new string('x', 20000) }));
			var title = MapChooserLogic.ReadImportedTitle(root, hash);
			Assert.That(title, Is.EqualTo("单人防守爽图9-兼容版"));
			Assert.That(MapSearch.Matches(title, "防守"), Is.True);
			Assert.That(MapSearch.Matches("FS-W1-YG-D2-9", "fs"), Is.True);
		}

		[TestCase(MapClassification.User, "Westwood", MapClassification.System)]
		[TestCase(MapClassification.System, "NUKE HOUR", MapClassification.User)]
		[TestCase(MapClassification.User, "Nuke Hour", MapClassification.User)]
		[TestCase(MapClassification.Remote, "Nuke Hour", MapClassification.Remote)]
		public void MapTabsSeparateProjectMapsFromOfficialImports(MapClassification storage, string author, MapClassification expected)
		{
			Assert.That(MapChooserLogic.DisplayClassification(storage, author), Is.EqualTo(expected));
		}
	}
}

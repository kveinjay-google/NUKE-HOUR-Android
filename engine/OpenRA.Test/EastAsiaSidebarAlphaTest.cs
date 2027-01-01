using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRA.Graphics;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture, NonParallelizable]
	public sealed class EastAsiaSidebarAlphaTest
	{
		Renderer renderer;

		[SetUp]
		public void SetUp()
		{
			renderer = Game.Renderer;
			Game.Renderer = null;
		}

		[TearDown]
		public void TearDown() => Game.Renderer = renderer;

		static string ModRoot([System.Runtime.CompilerServices.CallerFilePath] string file = "")
		{
			var root = Environment.GetEnvironmentVariable("NUKEHOUR_SOURCE_ROOT") ??
				Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file), "..", ".."));
			return Path.Combine(root, "mods", "ra2");
		}

		[Test]
		public void ConsoleAtlasRevealsBackdropBeyondAllEightBevels()
		{
			var path = Path.Combine(ModRoot(), "uibits", "soviet-console.png");
			var yaml = MiniYaml.FromFile(Path.Combine(ModRoot(), "chrome.yaml"));
			var panels = yaml.Where(n => n.Key.StartsWith("soviet-console-", StringComparison.Ordinal)
				&& n.Value.Nodes.Any(c => c.Key == "Image") && n.Key != "soviet-console-fill")
				.Select(n => FieldLoader.Load<ChromeProvider.Collection>(n.Value)).ToArray();
			Assert.That(panels.Length, Is.EqualTo(8));
			using var stream = File.OpenRead(path);
			using var sheet = panels[0].LoadSheet(panels[0].Image, stream);
			var data = sheet.GetData();
			byte A(int x, int y) => data[4 * (y * sheet.Size.Width + x) + 3];
			foreach (var panel in panels)
			{
				var p = panel.PanelRegion;
				var x = p[0];
				var y = p[1];
				var r = x + p[2] + p[4] + p[6] - 1;
				var b = y + p[3] + p[5] + p[7] - 1;
				foreach (var cx in new[] { x + 7, r - 7 })
					foreach (var cy in new[] { y + 7, b - 7 })
						Assert.That(A(cx, cy), Is.Zero, $"Opaque exterior {cx},{cy}");

				Assert.That(A(x + 22, y + 22), Is.EqualTo(255));
				Assert.That(A((x + r) / 2, (y + b) / 2), Is.EqualTo(255));
				Assert.That(A(x + 5, (y + b) / 2), Is.EqualTo(255));
			}
		}


		static ChromeProvider.Collection Sidebar(string faction)
		{
			var yaml = MiniYaml.FromFile(Path.Combine(ModRoot(), "bits", "eastasia-pack", "eastasia", "chrome.yaml"));
			return FieldLoader.Load<ChromeProvider.Collection>(yaml.Single(n => n.Key == "hud-sidebar-" + faction).Value);
		}

		[TestCase("china")]
		[TestCase("japan")]
		public void RealSidebarSheetsClearOnlyTheOuterMatteBeforeUpload(string faction)
		{
			var sidebar = Sidebar(faction);
			using var stream = File.OpenRead(Path.Combine(ModRoot(), sidebar.Image[4..]));
			using var sheet = sidebar.LoadSheet(sidebar.Image, stream);
			var data = sheet.GetData();
			int Index(int x, int y) => 4 * (y * sheet.Size.Width + x);
			byte Alpha(int x, int y) => data[Index(x, y) + 3];

			foreach (var name in new[] { "frame", "panel", "panel-active", "cancel", "up", "down", "background-bottom" })
			{
				var r = sidebar.Regions[name];
				Assert.That(Alpha(r.Left, r.Bottom - 1), Is.Zero, name + " lower left");
				Assert.That(Alpha(r.Right - 1, r.Bottom - 1), Is.Zero, name + " lower right");
				Assert.That(Alpha(r.Left + r.Width / 2, r.Top + r.Height / 2), Is.EqualTo(255), name + " interior");
			}

			Assert.That(Alpha(234, 411), Is.EqualTo(255), "Open bottom of the radar well");
			Assert.That(Alpha(4, 1010), Is.Zero, "Cancel button slope");
			Assert.That(Alpha(675, 1010), Is.Zero, "Cancel button slope");
			var softened = 0;
			for (var i = 0; i < data.Length; i += 4)
			{
				var alpha = data[i + 3];
				if (alpha == 255)
					continue;
				if (alpha > 0)
					softened++;
				if (data[i] > alpha || data[i + 1] > alpha || data[i + 2] > alpha)
					Assert.Fail($"Invalid premultiplied color at pixel {i / 4}");
			}

			Assert.That(softened, Is.GreaterThan(0), "Retain the antialiased rim");
		}

		[Test]
		public void AReplacementSliceInsideTheRadarIsNeverChromaKeyed()
		{
			var sidebar = Sidebar("japan");
			sidebar.Regions["frame"] = new Rectangle(100, 110, 220, 100);
			using var stream = File.OpenRead(Path.Combine(ModRoot(), sidebar.Image[4..]));
			using var sheet = sidebar.LoadSheet(sidebar.Image, stream);
			Assert.That(sheet.GetData()[4 * (110 * sheet.Size.Width + 100) + 3], Is.EqualTo(255));
		}

		[TestCase("custom|uibits/eastasia/hud-sidebar-japan.png")]
		[TestCase("ra2|uibits/eastasia/hud-sidebar-china.png")]
		public void CustomPathsAndSamePathReplacementPixelsAreUntouched(string image)
		{
			var sidebar = Sidebar("japan");
			using var stream = File.OpenRead(Path.Combine(ModRoot(), sidebar.Image[4..]));
			using var ordinary = new Sheet(SheetType.BGRA, stream);
			stream.Position = 0;
			using var replacement = sidebar.LoadSheet(image, stream);
			Assert.That(replacement.GetData().AsSpan().SequenceEqual(ordinary.GetData()), Is.True);
		}
	}
}

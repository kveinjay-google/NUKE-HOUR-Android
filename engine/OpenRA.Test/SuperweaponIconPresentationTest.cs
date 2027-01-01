using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Platforms.Default;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture]
	public class SuperweaponIconPresentationTest
	{
		static readonly string[] Actors = { "gaweat", "gacsph", "nairon", "namisl", "yagntc", "yappet" };
		static readonly string[] Rules = { "allied", "allied", "soviet", "soviet", "yuri", "yuri" };
		static readonly string[] English = { "Lightning", "Chronoshift", "Iron Curtain", "Nuke", "Mutator", "Psychic" };
		static readonly string[] Chinese = { "闪电风暴", "超时空传送", "铁幕", "核弹", "基因突变", "心灵控制" };

		static string Root()
		{
			var root = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
			while (root != null && !Directory.Exists(Path.Combine(root.FullName, "OpenRA.Mods.RA2"))) root = root.Parent;
			Assert.That(root, Is.Not.Null);
			return root.FullName;
		}

		[TestCase("en", 1f)]
		[TestCase("zh-CN", 1f)]
		[TestCase("en", 2f)]
		[TestCase("zh-CN", 2f)]
		[TestCase("en", 3f)]
		[TestCase("zh-CN", 3f)]
		public void AllSixActualRulesResolveOneLanguageAndFitTheTinyNameBand(string language, float scale)
		{
			var root = Root();
			var text = File.ReadAllText(Path.Combine(root, "mods", "ra2", "fluent", language == "en" ? "" : language, "chrome.ftl"));
			var bundle = new FluentBundle(language, text, error => Assert.Fail(error.Message));
			Log.AddChannel("perf", null);
			using var sheets = new SheetBuilder(SheetType.BGRA, 512);
			var fontRules = MiniYaml.FromFile(Path.Combine(root, "mods", "ra2", "mod.yaml"))
				.Single(n => n.Key == "Fonts").Value.NodeWithKey("SupportPowerName").Value;
			var fontSize = int.Parse(fontRules.NodeWithKey("Size").Value.Value);
			var ascender = int.Parse(fontRules.NodeWithKey("Ascender").Value.Value);
			using var font = new SpriteFont(new DefaultPlatform(), "SupportPowerName", File.ReadAllBytes(Path.Combine(root,
				"mods", "ra2", "fonts", "NotoSansCJKsc-Bold.otf")), fontSize, ascender, scale, sheets);
			for (var i = 0; i < Actors.Length; i++)
			{
				var rules = MiniYaml.FromFile(Path.Combine(root, "mods", "ra2", "rules", Rules[i] + "-structures.yaml"));
				var actor = Actors[i] == "gacsph" ? rules.Single(n => n.Key == "^ChronospherePower") : rules.Single(n => n.Key == (Actors[i] == "gacsph" ? "^ChronospherePower" : Actors[i]));
				var power = actor.Value.Nodes.Single(n => n.Value.Nodes.Any(f => f.Key == "Icon"));
				var key = power.Value.NodeWithKeyOrDefault("IconLabel")?.Value.Value;
				Assert.That(key, Is.Not.Null, Actors[i] + " needs an always-visible localized label.");
				var info = new NukePowerInfo();
				FieldLoader.LoadField(info, "IconLabel", key);
				Assert.That(typeof(SupportPowerInfo).GetField("IconLabel").GetValue(info), Is.EqualTo(key));
				var name = bundle.GetMessage(key);
				Assert.That(name, Is.EqualTo((language == "en" ? English : Chinese)[i]));
				var size = font.Measure(name);
				Assert.That(size.Y, Is.LessThanOrEqualTo(11));
				var glyphs = font.MeasureGlyphBounds(name);
				var origin = SupportPowerIconTextLayout.CenterText(new Rectangle(0, 0, 60, 11), glyphs);
				Assert.That(origin.X + glyphs.Left, Is.GreaterThanOrEqualTo(0), name + " left glyph edge");
				Assert.That(origin.X + glyphs.Right, Is.LessThanOrEqualTo(60), name + " right glyph edge");
				Assert.That(origin.Y + glyphs.Top, Is.GreaterThanOrEqualTo(0), name + " top glyph edge");
				Assert.That(origin.Y + glyphs.Bottom, Is.LessThanOrEqualTo(11), name + " bottom glyph edge");
				TestContext.WriteLine($"{language}: {Actors[i]} / {name}: {size.X}×{size.Y}");
			}
		}

		[TestCase(60, 48, 27, 10)]
		[TestCase(60, 48, 58, 10)]
		[TestCase(60, 48, 200, 30)]
		[TestCase(64, 48, 27, 10)]
		public void NameAndStatusRemainInsideTheOriginalCellAndNeverOverlap(int width, int height, int textWidth, int textHeight)
		{
			var icon = new Rectangle(13, 29, width, height);
			var label = SupportPowerIconTextLayout.LabelBounds(icon);
			var status = SupportPowerIconTextLayout.StatusBounds(icon, new int2(textWidth, textHeight));
			Assert.That(label.Height, Is.EqualTo(11));
			Assert.That(label.Bottom, Is.EqualTo(icon.Bottom));
			Assert.That(status.Bottom, Is.LessThanOrEqualTo(label.Top));
			Assert.That(status.Right, Is.LessThanOrEqualTo(icon.Right));
			Assert.That(label.Right, Is.EqualTo(icon.Right));
		}

		[Test]
		public void ExistingSupportPowersWithoutNamesKeepTheOriginalOverlay()
		{
			Assert.That(new ParatroopersPowerInfo().IconLabel, Is.Null);
		}

		[Test]
		public void ClassicAndHdUseTheSameSixDistinctCompactAssetsWithoutChangingBuildingCameos()
		{
			var root = Root();
			var misc = MiniYaml.FromFile(Path.Combine(root, "mods", "ra2", "sequences", "misc.yaml"));
			var icons = misc.Single(n => n.Key == "icon").Value;
			var hd = MiniYaml.FromFile(Path.Combine(root, "mods", "ra2", "sequences", "production-cameos-hd.yaml"));
			var paths = new System.Collections.Generic.HashSet<string>();
			for (var i = 0; i < Actors.Length; i++)
			{
				var actor = MiniYaml.FromFile(Path.Combine(root, "mods", "ra2", "rules", Rules[i] + "-structures.yaml"))
					.Single(n => n.Key == (Actors[i] == "gacsph" ? "^ChronospherePower" : Actors[i]));
				var power = actor.Value.Nodes.Single(n => n.Value.Nodes.Any(f => f.Key == "Icon"));
				var icon = power.Value.NodeWithKey("Icon").Value.Value;
				var path = icons.NodeWithKey(icon).Value.NodeWithKey("Filename").Value.Value;
				Assert.That(path, Does.StartWith("uibits/superweapons-v1/"));
				Assert.That(paths.Add(path), Is.True, "Every ability needs a distinct silhouette.");
				var hdIcon = hd.Single(n => n.Key.StartsWith("hd-support-" + Actors[i] + "-", StringComparison.Ordinal));
				Assert.That(hdIcon.Value.NodeWithKey("icon").Value.NodeWithKey("Filename").Value.Value, Is.EqualTo(path));
				using var stream = File.OpenRead(Path.Combine(root, "mods", "ra2", path));
				var png = new OpenRA.FileFormats.Png(stream);
				Assert.That(png.Width, Is.EqualTo(240));
				Assert.That(png.Height, Is.EqualTo(192));
				Assert.That(hd.Single(n => n.Key == "hd-production-" + Actors[i]).Value.NodeWithKey("icon")
					.Value.NodeWithKey("Filename").Value.Value, Does.Not.Contain("superweapons-v1"));
			}
		}
	}
}

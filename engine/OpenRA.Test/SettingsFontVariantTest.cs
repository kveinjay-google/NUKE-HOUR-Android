using System;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.Graphics;

namespace OpenRA.Test
{
	[TestFixture]
	public class SettingsFontVariantTest
	{
		[TestCase(true, "IosRegular", 24, 2.5, 60)]
		[TestCase(true, "SettingsBold", 18, 2.5, 45)]
		[TestCase(true, "Regular", 14, 2.5, 14)]
		[TestCase(false, "IosRegular", 24, 2.5, 24)]
		[TestCase(true, "IosRegular", 24, 1, 24)]
		[TestCase(true, "IosRegular", 24, double.NaN, 24)]
		[TestCase(true, "IosRegular", 24, double.MaxValue, 512)]
		public void SharedMobileFontsFollowTheSamePointScaleAsControls(bool android, string name, int metric, double scale, int expected)
		{
			var method = typeof(Renderer).GetMethod("ScaleMobileFontMetric", BindingFlags.Public | BindingFlags.Static);
			Assert.That(method, Is.Not.Null);
			Assert.That(method.Invoke(null, new object[] { android, name, metric, scale }), Is.EqualTo(expected));
		}

		sealed class CountingFont : IFont
		{
			public int Disposals;
			public FontGlyph CreateGlyph(char c, int size, float scale) => throw new NotSupportedException();
			public void Dispose() => Disposals++;
		}

		static SpriteFont Source(CountingFont face)
		{
			var source = (SpriteFont)FormatterServices.GetUninitializedObject(typeof(SpriteFont));
			const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
			typeof(SpriteFont).GetField("font", flags).SetValue(source, face);
			typeof(SpriteFont).GetField("ownsFont", flags).SetValue(source, true);
			return source;
		}

		[Test]
		public void SettingsVariantsShareFaceWithoutDisposingTheOriginal()
		{
			var face = new CountingFont();
			var source = Source(face);
			var variant = source.CreateSizeVariant(48, 37);
			Assert.That(variant.TopOffset, Is.EqualTo(11));
			variant.Dispose();
			variant.Dispose();
			Assert.That(face.Disposals, Is.Zero);
			source.Dispose();
			Assert.That(face.Disposals, Is.EqualTo(1));
		}

		[TestCase(-1, 0)]
		[TestCase(0, 0)]
		[TestCase(513, 400)]
		[TestCase(int.MaxValue, 400)]
		[TestCase(18, -1)]
		[TestCase(18, 19)]
		public void InvalidSettingsFontSizesAreRejectedBeforeAllocation(int size, int ascender)
		{
			var face = new CountingFont();
			var source = Source(face);
			Assert.Throws<ArgumentOutOfRangeException>(() => source.CreateSizeVariant(size, ascender));
			Assert.That(face.Disposals, Is.Zero);
			source.Dispose();
		}
	}
}

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.Graphics;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	public class PaletteUploadPerformanceTest
	{
		sealed class Texture : ITexture
		{
			public int Uploads;
			public bool Fail;
			public int Height;
			public byte[] Bytes;
			public float[] Floats;
			public Size Size => new(2, Height);
			public TextureScaleFilter ScaleFilter { get; set; }
			public void Dispose() { }
			public byte[] GetData() => Array.Empty<byte>();
			public void SetData(byte[] colors, int width, int height)
			{
				if (Fail) throw new InvalidOperationException("Injected upload failure");
				Uploads++;
				Height = height;
				if (Bytes == null || Bytes.Length != colors.Length)
					Bytes = new byte[colors.Length];
				Array.Copy(colors, Bytes, colors.Length);
			}
			public void SetFloatData(float[] data, int width, int height)
			{
				if (Fail) throw new InvalidOperationException("Injected upload failure");
				Uploads++;
				Height = height;
				Floats = (float[])data.Clone();
			}
			public void SetDataFromReadBuffer(Rectangle rect) { }
		}

		static void Set(object target, string field, object value) => typeof(HardwarePalette)
			.GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);

		static HardwarePalette Create(out Texture colors, out Texture shifts)
		{
			var palette = (HardwarePalette)FormatterServices.GetUninitializedObject(typeof(HardwarePalette));
			colors = new Texture();
			shifts = new Texture();
			Set(palette, "<Texture>k__BackingField", colors);
			Set(palette, "<ColorShifts>k__BackingField", shifts);
			Set(palette, "palettes", new Dictionary<string, ImmutablePalette>());
			Set(palette, "mutablePalettes", new Dictionary<string, MutablePalette>());
			Set(palette, "indices", new Dictionary<string, int>());
			Set(palette, "buffer", Array.Empty<byte>());
			Set(palette, "colorShiftBuffer", Array.Empty<float>());
			palette.AddPalette("test", new ImmutablePalette(new uint[256]), true);
			palette.Initialize();
			return palette;
		}

		[Test]
		public void UnchangedColorsAndShiftsUploadOnceAcrossSixHundredFrames()
		{
			using var palette = Create(out var colors, out var shifts);
			for (var i = 0; i < 600; i++) palette.ApplyModifiers(Array.Empty<IPaletteModifier>());
			Assert.That(shifts.Uploads, Is.EqualTo(1));
			TestContext.WriteLine($"unchangedFrames=600, colorUploads={colors.Uploads}, shiftUploads={shifts.Uploads}");
			Assert.That(colors.Uploads, Is.EqualTo(1));
		}

		[Test]
		public void ChangedValuesUploadOnceAndIdenticalAssignmentsDoNotUpload()
		{
			using var palette = Create(out _, out var shifts);
			for (var i = 0; i < 20; i++)
			{
				palette.SetColorShift("test", .2f, .3f, .4f, .5f, .6f);
				palette.ApplyModifiers(Array.Empty<IPaletteModifier>());
			}
			Assert.That(shifts.Uploads, Is.EqualTo(2));
			Assert.That(shifts.Floats[8], Is.EqualTo(.5f));
			Assert.That(shifts.Floats[9], Is.EqualTo(.6f));
			Assert.That(shifts.Floats[12], Is.EqualTo(.2f));
			Assert.That(shifts.Floats[13], Is.EqualTo(.3f));
			Assert.That(shifts.Floats[14], Is.EqualTo(.4f));
		}

		[Test]
		public void GrowingTextureUploadsNewSizeAndPreservesPreviousValues()
		{
			using var palette = Create(out _, out var shifts);
			palette.SetColorShift("test", .2f, 0, 1, .1f, .8f);
			palette.ApplyModifiers(Array.Empty<IPaletteModifier>());
			palette.AddPalette("second", new ImmutablePalette(new uint[256]), false);
			palette.ApplyModifiers(Array.Empty<IPaletteModifier>());
			Assert.That(shifts.Uploads, Is.EqualTo(3));
			Assert.That(shifts.Height, Is.EqualTo(4));
			Assert.That(shifts.Floats[12], Is.EqualTo(.2f));
		}

		[Test]
		public void FailedUploadDoesNotMarkPendingChangesClean()
		{
			using var palette = Create(out _, out var shifts);
			palette.SetColorShift("test", .2f, 0, 1, 0, 1);
			shifts.Fail = true;
			Assert.Throws<InvalidOperationException>(() => palette.ApplyModifiers(Array.Empty<IPaletteModifier>()));
			shifts.Fail = false;
			palette.ApplyModifiers(Array.Empty<IPaletteModifier>());
			palette.ApplyModifiers(Array.Empty<IPaletteModifier>());
			Assert.That(shifts.Uploads, Is.EqualTo(2));
			Assert.That(shifts.Floats[12], Is.EqualTo(.2f));
		}

		[Test]
		public void ExplicitInitializationRefreshesTexture()
		{
			using var palette = Create(out var colors, out var shifts);
			palette.Initialize();
			Assert.That(colors.Uploads, Is.EqualTo(2));
			Assert.That(shifts.Uploads, Is.EqualTo(2));
		}

		sealed class ColorModifier : IPaletteModifier
		{
			public uint Value;
			public bool AddToOriginal;
			public void AdjustPalette(IReadOnlyDictionary<string, MutablePalette> palettes)
			{
				var palette = palettes["test"];
				palette[7] = AddToOriginal ? palette[7] + Value : Value;
			}
		}

		static uint UploadedColor(Texture texture, int row = 1) => BitConverter.ToUInt32(texture.Bytes, (row * Palette.Size + 7) * 4);

		static ImmutablePalette WithColor(uint value)
		{
			var values = new uint[Palette.Size];
			values[7] = value;
			return new ImmutablePalette(values);
		}

		[Test]
		public void DynamicModifiersUploadEveryChangedFrameAndResetToOriginal()
		{
			using var palette = Create(out var colors, out var shifts);
			var modifier = new ColorModifier { AddToOriginal = true };
			var modifiers = new IPaletteModifier[] { modifier };
			for (uint i = 1; i <= 600; i++)
			{
				modifier.Value = i;
				palette.ApplyModifiers(modifiers);
				Assert.That(UploadedColor(colors), Is.EqualTo(i), "Each frame starts from the original palette.");
				Assert.That(palette.GetPalette("test")[7], Is.Zero, "Mutable palette is reset after upload.");
			}
			Assert.That(colors.Uploads, Is.EqualTo(601));
			Assert.That(shifts.Uploads, Is.EqualTo(1));
			palette.ApplyModifiers(Array.Empty<IPaletteModifier>());
			Assert.That(UploadedColor(colors), Is.Zero);
			Assert.That(colors.Uploads, Is.EqualTo(602), "Returning to original colors must upload.");
			palette.ApplyModifiers(Array.Empty<IPaletteModifier>());
			Assert.That(colors.Uploads, Is.EqualTo(602));
		}

		[Test]
		public void IdenticalModifierOutputSkipsUploadsWithoutSkippingPaletteReset()
		{
			using var palette = Create(out var colors, out _);
			var modifiers = new IPaletteModifier[] { new ColorModifier { Value = 0xff123456, AddToOriginal = true } };
			for (var i = 0; i < 600; i++)
			{
				palette.ApplyModifiers(modifiers);
				Assert.That(palette.GetPalette("test")[7], Is.Zero);
			}
			Assert.That(colors.Uploads, Is.EqualTo(2));
			Assert.That(UploadedColor(colors), Is.EqualTo(0xff123456u));
		}

		[TestCase(true)]
		[TestCase(false)]
		public void ReplacementUploadsChangedBytesAndPreservesMutableBaseline(bool mutable)
		{
			using var palette = Create(out var colors, out _);
			if (!mutable)
				palette.AddPalette("immutable", WithColor(0), false);
			var name = mutable ? "test" : "immutable";
			palette.ReplacePalette(name, WithColor(0xff102030));
			var uploads = colors.Uploads;
			Assert.That(UploadedColor(colors, palette.GetPaletteIndex(name)), Is.EqualTo(0xff102030u));
			palette.ReplacePalette(name, WithColor(0xff102030));
			palette.ApplyModifiers(Array.Empty<IPaletteModifier>());
			Assert.That(colors.Uploads, Is.EqualTo(uploads));
			if (mutable)
			{
				palette.ApplyModifiers(new IPaletteModifier[] { new ColorModifier { Value = 1, AddToOriginal = true } });
				Assert.That(UploadedColor(colors), Is.EqualTo(0xff102031u));
				Assert.That(palette.GetPalette(name)[7], Is.EqualTo(0xff102030u));
			}
			palette.ReplacePalette(name, WithColor(0));
			Assert.That(UploadedColor(colors, palette.GetPaletteIndex(name)), Is.Zero);
		}

		[Test]
		public void ColorTextureGrowthUploadsEvenWhenAllAddedBytesAreZero()
		{
			using var palette = Create(out var colors, out _);
			palette.ReplacePalette("test", WithColor(0xffabcdef));
			palette.AddPalette("second", WithColor(0), false);
			palette.ApplyModifiers(Array.Empty<IPaletteModifier>());
			Assert.That(colors.Uploads, Is.EqualTo(3));
			Assert.That(colors.Height, Is.EqualTo(4));
			Assert.That(colors.Bytes.Length, Is.EqualTo(4 * Palette.Size * 4));
			Assert.That(UploadedColor(colors), Is.EqualTo(0xffabcdefu));
			palette.ApplyModifiers(Array.Empty<IPaletteModifier>());
			Assert.That(colors.Uploads, Is.EqualTo(3));
		}

		[Test]
		public void FailedColorUploadRetriesTheSameBytes()
		{
			using var palette = Create(out var colors, out _);
			var modifiers = new IPaletteModifier[] { new ColorModifier { Value = 0xff123456 } };
			colors.Fail = true;
			Assert.Throws<InvalidOperationException>(() => palette.ApplyModifiers(modifiers));
			Assert.That(UploadedColor(colors), Is.Zero);
			colors.Fail = false;
			palette.ApplyModifiers(modifiers);
			Assert.That(UploadedColor(colors), Is.EqualTo(0xff123456u));
			Assert.That(colors.Uploads, Is.EqualTo(2));
			palette.ApplyModifiers(modifiers);
			Assert.That(colors.Uploads, Is.EqualTo(2));
		}

		[Test]
		public void FailedInitializationStillForcesAnUploadOnRetry()
		{
			using var palette = Create(out var colors, out _);
			colors.Fail = true;
			Assert.Throws<InvalidOperationException>(() => palette.Initialize());
			colors.Fail = false;
			palette.ApplyModifiers(Array.Empty<IPaletteModifier>());
			Assert.That(colors.Uploads, Is.EqualTo(2), "The invalidated texture must upload despite matching bytes.");
			palette.ApplyModifiers(Array.Empty<IPaletteModifier>());
			Assert.That(colors.Uploads, Is.EqualTo(2));
		}

		[Test]
		public void ShiftUploadFailureDoesNotRepeatAnAlreadySuccessfulColorUpload()
		{
			using var palette = Create(out var colors, out var shifts);
			var modifiers = new IPaletteModifier[] { new ColorModifier { Value = 0xff123456 } };
			palette.SetColorShift("test", .2f, 0, 1, 0, 1);
			shifts.Fail = true;
			Assert.Throws<InvalidOperationException>(() => palette.ApplyModifiers(modifiers));
			shifts.Fail = false;
			palette.ApplyModifiers(modifiers);
			Assert.That(colors.Uploads, Is.EqualTo(2));
			Assert.That(shifts.Uploads, Is.EqualTo(2));
			Assert.That(UploadedColor(colors), Is.EqualTo(0xff123456u));
		}

		[Test]
		public void UnchangedPaletteComparisonHasNoPerFrameAllocations()
		{
			using var palette = Create(out var colors, out _);
			var modifiers = Array.Empty<IPaletteModifier>();
			for (var i = 0; i < 1000; i++) palette.ApplyModifiers(modifiers);
			var before = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < 10000; i++) palette.ApplyModifiers(modifiers);
			var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
			TestContext.WriteLine($"unchangedFrames=10000, allocatedBytes={allocated}, colorUploads={colors.Uploads}");
			Assert.That(allocated, Is.Zero);
			Assert.That(colors.Uploads, Is.EqualTo(1));
		}
	}
}

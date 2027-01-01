using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.FileSystem;
using OpenRA.Graphics;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture, NonParallelizable]
	public sealed class ChromeTextureLifetimeTest
	{
		sealed class Texture : ITexture
		{
			public int Disposals;
			public Size Size { get; private set; }
			public TextureScaleFilter ScaleFilter { get; set; }
			public void Dispose() => Disposals++;
			public void SetData(byte[] data, int width, int height) => Size = new Size(width, height);
			public void SetFloatData(float[] data, int width, int height) => throw new NotSupportedException();
			public void SetDataFromReadBuffer(Rectangle rect) => throw new NotSupportedException();
			public byte[] GetData() => throw new NotSupportedException();
		}

		public class GraphicsProxy : DispatchProxy
		{
			public readonly List<ITexture> Created = new();
			public Exception Error;
			protected override object Invoke(MethodInfo method, object[] args)
			{
				if (method.Name != nameof(IGraphicsContext.CreateTexture))
					throw new NotSupportedException(method.Name);
				if (Error != null)
					throw Error;
				var texture = new Texture();
				Created.Add(texture);
				return texture;
			}
		}

		public class FilesProxy : DispatchProxy
		{
			public string Source;
			public int Opens;
			protected override object Invoke(MethodInfo method, object[] args)
			{
				if (method.Name != nameof(IReadOnlyFileSystem.Open))
					throw new NotSupportedException(method.Name);
				Opens++;
				return File.OpenRead(Source);
			}
		}

		const BindingFlags Static = BindingFlags.NonPublic | BindingFlags.Static;
		readonly Dictionary<FieldInfo, object> saved = new();
		Dictionary<string, (Sheet Sheet, int Density)> cache;
		Renderer renderer;
		int frame;
		Func<Stream, (byte[] Pixels, Size Size)> decoder;
		GraphicsProxy graphics;
		FilesProxy files;
		string root;
		int decodes;

		static string Root([CallerFilePath] string file = "") => Environment.GetEnvironmentVariable("NUKEHOUR_SOURCE_ROOT") ??
			Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file), "..", ".."));

		void Override(Type owner, string name, object value)
		{
			var field = owner.GetField(name, Static);
			saved.Add(field, field.GetValue(null));
			field.SetValue(null, value);
		}

		[SetUp]
		public void SetUp()
		{
			renderer = Game.Renderer;
			frame = Game.RenderFrame;
			decoder = Sheet.PlatformBgraDecoder;
			root = Root();
			Override(typeof(Platform), "hostPlatformOverride", PlatformType.Android);
			Override(typeof(Platform), "supportDirInitialized", true);
			Override(typeof(Platform), "userSupportPath", root);
			var context = DispatchProxy.Create<IGraphicsContext, GraphicsProxy>();
			graphics = (GraphicsProxy)context;
#pragma warning disable SYSLIB0050
			Game.Renderer = (Renderer)FormatterServices.GetUninitializedObject(typeof(Renderer));
#pragma warning restore SYSLIB0050
			typeof(Renderer).GetField("<Context>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
				.SetValue(Game.Renderer, context);
			var fs = DispatchProxy.Create<IReadOnlyFileSystem, FilesProxy>();
			files = (FilesProxy)fs;
			files.Source = Path.Combine(root, "mods", "ra2", "uibits", "chrome.png");
			decodes = 0;
			Sheet.PlatformBgraDecoder = stream =>
			{
				decodes++;
				return (new byte[24], new Size(3, 2));
			};

			var collections = new Dictionary<string, ChromeProvider.Collection>();
			foreach (var name in new[] { "lifetime", "alias" })
			{
				var c = new ChromeProvider.Collection();
				typeof(ChromeProvider.Collection).GetField("Image").SetValue(c, "test-lifetime.png");
				c.Regions.Add("icon", new Rectangle(0, 0, 3, 2));
				collections.Add(name, c);
			}

			cache = new Dictionary<string, (Sheet, int)>();
			Override(typeof(ChromeProvider), "collections", collections);
			Override(typeof(ChromeProvider), "fileSystem", fs);
			Override(typeof(ChromeProvider), "cachedSheets", cache);
			Override(typeof(ChromeProvider), "cachedCollectionSheets", new Dictionary<ChromeProvider.Collection, (Sheet, int)>());
			Override(typeof(ChromeProvider), "cachedSprites", new Dictionary<string, Dictionary<string, Sprite>>());
			Override(typeof(ChromeProvider), "cachedPanelSprites", new Dictionary<string, Sprite[]>());
			Override(typeof(ChromeProvider), "missingArtSheet", null);
			Override(typeof(ChromeProvider), "missingArtSprite", null);
		}

		[TearDown]
		public void TearDown()
		{
			foreach (var entry in cache.Values)
				entry.Sheet?.Dispose();
			var fallback = typeof(ChromeProvider).GetField("missingArtSheet", Static);
			(fallback.GetValue(null) as Sheet)?.Dispose();
			foreach (var pair in saved)
				pair.Key.SetValue(null, pair.Value);
			saved.Clear();
			Game.Renderer = renderer;
			Game.RenderFrame = frame;
			Sheet.PlatformBgraDecoder = decoder;
		}

		[Test]
		public void ResumeProtectsLiveArtAndReloadKeepsExistingSpritesAndBudget()
		{
			var sprite = ChromeProvider.GetImage("lifetime", "icon");
			var alias = ChromeProvider.GetImage("alias", "icon");
			Assert.That(alias.Sheet, Is.SameAs(sprite.Sheet));
			var original = (Texture)sprite.Sheet.GetTexture();
			Assert.That(ChromeProvider.GetCacheSnapshot().ColorPixelEstimateBytes, Is.EqualTo(24));
			Assert.That(ChromeProvider.TrimUnusedTextures(long.MaxValue), Is.Zero, "Time passed while paused.");
			Game.RenderFrame++;
			Assert.That(ChromeProvider.TrimUnusedTextures(long.MaxValue), Is.Zero, "Hide interrupted a frame.");
			Game.RenderFrame++;
			Assert.That(ChromeProvider.TrimUnusedTextures(-1), Is.Zero);
			Assert.That(ChromeProvider.TrimUnusedTextures(long.MaxValue), Is.EqualTo(24));
			Assert.That(ChromeProvider.TrimUnusedTextures(long.MaxValue), Is.Zero);
			Assert.That(ChromeProvider.GetCacheSnapshot().ColorPixelEstimateBytes, Is.Zero);
			Assert.That(original.Disposals, Is.EqualTo(1));
			Assert.That(sprite.Sheet.Buffered, Is.False);
			files.Source = null; // An overlay cannot redirect the pinned APK image.
			var replacement = (Texture)alias.Sheet.GetTexture();
			Assert.That(replacement, Is.Not.SameAs(original));
			Assert.That(replacement.Disposals, Is.Zero);
			Assert.That(replacement.ScaleFilter, Is.EqualTo(TextureScaleFilter.Linear));
			Assert.That(sprite.Sheet.GetTexture(), Is.SameAs(replacement));
			Assert.That(ChromeProvider.GetImage("lifetime", "icon"), Is.SameAs(sprite));
			Assert.That(ChromeProvider.GetCacheSnapshot().ColorPixelEstimateBytes, Is.EqualTo(24));
			Assert.That((files.Opens, decodes), Is.EqualTo((1, 2)));
			Game.RenderFrame++;
			Assert.That(ChromeProvider.TrimUnusedTextures(long.MaxValue), Is.Zero);
			sprite.Sheet.Dispose();
			Assert.That(replacement.Disposals, Is.EqualTo(1));
		}

		[TestCase(PlatformType.Android, true)]
		[TestCase(PlatformType.iOS, false)]
		[TestCase(PlatformType.OSX, false)]
		public void ExternalFilesAndOtherHostsRemainResident(PlatformType platform, bool external)
		{
			Platform.OverrideHostPlatform(platform);
			if (external)
				files.Source = Path.Combine(root, "mods", "ra2", "icon.png");
			var sprite = ChromeProvider.GetImage("lifetime", "icon");
			Game.RenderFrame += 4;
			Assert.That(ChromeProvider.TrimUnusedTextures(long.MaxValue), Is.Zero);
			Assert.That(sprite.Sheet.HasResidentTexture, Is.True);
		}

		[TestCase(false)]
		[TestCase(true)]
		public void ChangedOrCorruptArtFallsBackOnceWithoutOwningTheBlackPixel(bool resize)
		{
			var sprite = ChromeProvider.GetImage("lifetime", "icon");
			Game.RenderFrame += 4;
			Assert.That(ChromeProvider.TrimUnusedTextures(long.MaxValue), Is.EqualTo(24));
			var retries = 0;
			Sheet.PlatformBgraDecoder = stream =>
			{
				retries++;
				if (!resize)
					throw new InvalidDataException();
				return (new byte[16], new Size(2, 2));
			};
			var pixel = (Texture)sprite.Sheet.GetTexture();
			Assert.That(sprite.Sheet.GetTexture(), Is.SameAs(pixel));
			Assert.That(pixel, Is.SameAs(ChromeProvider.MissingArtSprite.Sheet.GetTexture()));
			Assert.That(ChromeProvider.GetCacheSnapshot().ColorPixelEstimateBytes, Is.Zero);
			Assert.That(retries, Is.EqualTo(1));
			if (resize)
				Assert.That(((Texture)graphics.Created[1]).Disposals, Is.EqualTo(1));
			Assert.That(sprite.Sheet.GetData(), Is.EqualTo(new byte[] { 0, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0, 255,
				0, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0, 255 }));
			sprite.Sheet.Dispose();
			Assert.That(pixel.Disposals, Is.Zero);
		}

		[Test]
		public void GpuFailureAndAllocationFailurePropagate()
		{
			var sprite = ChromeProvider.GetImage("lifetime", "icon");
			Game.RenderFrame += 4;
			Assert.That(ChromeProvider.TrimUnusedTextures(long.MaxValue), Is.EqualTo(24));
			graphics.Error = new InvalidOperationException("GPU");
			Assert.Throws<InvalidOperationException>(() => sprite.Sheet.GetTexture());
			graphics.Error = new OutOfMemoryException();
			Assert.Throws<OutOfMemoryException>(() => sprite.Sheet.GetTexture());
		}
	}
}

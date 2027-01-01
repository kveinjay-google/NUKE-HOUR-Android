using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using OpenRA.FileSystem;
using OpenRA.Graphics;
using OpenRA.Primitives;

namespace OpenRA.Test
{
    [TestFixture, NonParallelizable]
    public class ChromeResourceFallbackTest
    {
        static FieldInfo Field(string name) => typeof(ChromeProvider).GetField(name, BindingFlags.Static | BindingFlags.NonPublic);

        [TestCase(null)]
        [TestCase("")]
        [TestCase("none")]
        [TestCase("none-hover")]
        [TestCase("\"\"")]
        [TestCase("\"\"-pressed")]
        [TestCase("\"\"-hover")]
        public void TransparentPanelsNeverCoverUnderlyingArtwork(string name)
        {
            Assert.That(ChromeProvider.TryGetPanelImages(name), Is.Empty);
            Assert.That(ChromeProvider.GetPanelImages(name), Is.Empty);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void MissingOrCorruptUiImageAndPanelUseCachedOpaqueBlack(bool corrupt)
        {
            var names = new[] { "collections", "cachedSheets", "cachedSprites", "cachedPanelSprites", "cachedCollectionSheets", "fileSystem", "dpiScale" };
            var fields = names.Select(Field).ToArray();
            var saved = fields.Select(f => f.GetValue(null)).ToArray();
            var files = new BrokenFiles(corrupt);
            var collection = new ChromeProvider.Collection();
            typeof(ChromeProvider.Collection).GetField("Image").SetValue(collection, "missing-ui.png");
            typeof(ChromeProvider.Collection).GetField("PanelRegion").SetValue(collection, new[] { 0, 0, 2, 2, 4, 4, 2, 2 });
            collection.Regions.Add("icon", new Rectangle(0, 0, 8, 8));
            try
            {
                fields[0].SetValue(null, new Dictionary<string, ChromeProvider.Collection> { { "test-broken-art", collection } });
                fields[1].SetValue(null, new Dictionary<string, (Sheet, int)>());
                fields[2].SetValue(null, new Dictionary<string, Dictionary<string, Sprite>>());
                fields[3].SetValue(null, new Dictionary<string, Sprite[]>());
                fields[4].SetValue(null, new Dictionary<ChromeProvider.Collection, (Sheet, int)>());
                fields[5].SetValue(null, files);
                fields[6].SetValue(null, 1f);
                var image = ChromeProvider.GetImage("test-broken-art", "icon");
                Assert.That(image, Is.SameAs(ChromeProvider.MissingArtSprite));
                Assert.That(image.Sheet.GetData(), Is.EqualTo(new byte[] { 0, 0, 0, 255 }));
                Assert.That(ChromeProvider.GetPanelImages("test-broken-art")[4], Is.SameAs(image));
                Assert.That(ChromeProvider.GetImage("unknown-art", "icon"), Is.SameAs(image));
                Assert.That(ChromeProvider.GetPanelImages("unknown-art")[4], Is.SameAs(image));
                Assert.That(ChromeProvider.GetImage("test-broken-art", "unknown-icon"), Is.SameAs(image));
                Assert.That(ChromeProvider.GetImage("test-broken-art", null), Is.SameAs(image));
                Assert.That(ChromeProvider.GetImage("test-broken-art", "icon"), Is.SameAs(image));
                Assert.That(files.OpenCount, Is.EqualTo(1), "A broken file must not be decoded on every frame.");
                Assert.DoesNotThrow(() => ChromeProvider.GetCacheSnapshot());
            }
            finally
            {
                for (var i = 0; i < fields.Length; i++) fields[i].SetValue(null, saved[i]);
            }
        }

        sealed class BrokenFiles : IReadOnlyFileSystem
        {
            readonly bool corrupt;
            public int OpenCount;
            public BrokenFiles(bool corrupt) { this.corrupt = corrupt; }
            public Stream Open(string filename)
            {
                OpenCount++;
                if (!corrupt) throw new FileNotFoundException(filename);
                return new MemoryStream(new byte[32], writable: false);
            }
            public bool TryOpen(string filename, out Stream stream) { stream = null; return false; }
            public bool Exists(string filename) => false;
            public bool IsExternalFile(string filename) => false;
            public bool TryGetPackageContaining(string path, out IReadOnlyPackage package, out string filename)
            { package = null; filename = null; return false; }
        }
    }
}

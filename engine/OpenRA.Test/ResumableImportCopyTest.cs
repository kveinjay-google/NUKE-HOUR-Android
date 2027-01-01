using System;
using System.IO;
using System.Threading;
using NUnit.Framework;
using OpenRA.Mods.RA2.Content;
namespace OpenRA.Test
{
    public class ResumableImportCopyTest
    {
        sealed class NonSeekableSource : MemoryStream
        {
            public NonSeekableSource(byte[] bytes) : base(bytes) { }
            public override bool CanSeek => false;
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        }
        [Test]
        public void NonSeekableSourceResumesAfterTransientOpenFailure()
        {
            var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var target = Path.Combine(root, "data.mix");
                var bytes = new byte[150000]; Array.Fill(bytes, (byte)17);
                File.WriteAllBytes(target + ".partial", bytes.AsSpan(0, 70000).ToArray());
                var opens = 0;
                ResumableImportCopy.Copy(() =>
                {
                    if (++opens == 1) throw new IOException("Transient provider failure");
                    return new NonSeekableSource(bytes);
                }, target, bytes.Length, default);
                Assert.That(opens, Is.EqualTo(2));
                Assert.That(File.ReadAllBytes(target), Is.EqualTo(bytes));
                Assert.That(File.Exists(target + ".partial"), Is.False);
            }
            finally { Directory.Delete(root, true); }
        }
        [Test]
        public void CancellationPreservesPartialAndChangedPrefixIsRepairedOnResume()
        {
            var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var target = Path.Combine(root, "data.mix");
                var bytes = new byte[150000]; Array.Fill(bytes, (byte)42);
                using var cancel = new CancellationTokenSource();
                Assert.Throws<OperationCanceledException>(() => ResumableImportCopy.Copy(
                    () => new MemoryStream(bytes), target, bytes.Length, cancel.Token, _ => cancel.Cancel()));
                Assert.That(File.Exists(target), Is.False);
                Assert.That(new FileInfo(target + ".partial").Length, Is.GreaterThan(0));
                bytes[0] = 99;
                ResumableImportCopy.Copy(() => new MemoryStream(bytes), target, bytes.Length, default);
                Assert.That(File.ReadAllBytes(target), Is.EqualTo(bytes));
                Assert.That(File.Exists(target + ".partial"), Is.False);
            }
            finally { Directory.Delete(root, true); }
        }
        [Test]
        public void TruncatedSourceNeverPublishesAndRetriesAreBounded()
        {
            var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var target = Path.Combine(root, "data.mix"); var opens = 0;
                Assert.Throws<EndOfStreamException>(() => ResumableImportCopy.Copy(
                    () => { opens++; return new MemoryStream(new byte[5]); }, target, 10, default));
                Assert.That(opens, Is.EqualTo(3));
                Assert.That(File.Exists(target), Is.False);
            }
            finally { Directory.Delete(root, true); }
        }
    }
}

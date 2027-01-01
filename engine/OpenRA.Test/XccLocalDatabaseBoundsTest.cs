using System;
using System.IO;
using NUnit.Framework;
using OpenRA.Mods.Cnc.FileFormats;
namespace OpenRA.Test
{
 [TestFixture] public class XccLocalDatabaseBoundsTest
 {
  [TestCase(-1)] [TestCase(int.MaxValue)] [TestCase(100)]
  public void CountsAreRejectedBeforeAllocating(int count)
  {
   using var stream = new MemoryStream(new byte[52]); stream.Position=48;
   using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true); writer.Write(count);
   Assert.Throws<InvalidDataException>(() => new XccLocalDatabase(stream));
  }
  [Test] public void TrustedFilenameDatabaseRoundTrips()
  {
   var source = new XccLocalDatabase(new[] { "rules.ini", "art.ini" });
   using var stream = new MemoryStream(source.Data());
   Assert.That(new XccLocalDatabase(stream).Entries, Is.EqualTo(source.Entries));
  }
  [Test] public void OversizedFilenameIsRejected()
  {
   using var stream = new MemoryStream(new XccLocalDatabase(new[] {new string('a',1025)}).Data());
   Assert.Throws<InvalidDataException>(() => new XccLocalDatabase(stream));
  }
 }
}

// Copyright 2026 Nuke Hour contributors. GPL-3.0-or-later.
using NUnit.Framework;
using OpenRA.Mods.Common.Widgets.Logic;
namespace OpenRA.Test
{
 [TestFixture]
 public class LobbyModPreviewsTest
 {
  [TestCase(1,1,true)] [TestCase(2048,2048,true)]
  [TestCase(0,128,false)] [TestCase(128,0,false)]
  [TestCase(2049,128,false)] [TestCase(128,2049,false)]
  [TestCase(int.MaxValue,128,false)] [TestCase(-1,128,false)]
  public void PreviewDimensionsAreBoundedBeforeDecoding(int width,int height,bool valid)
  {
   var header=new byte[]{137,80,78,71,13,10,26,10,0,0,0,13,73,72,68,82,0,0,0,0,0,0,0,0};
   for(var i=0;i<4;i++) { header[16+i]=(byte)(width>>(24-8*i));header[20+i]=(byte)(height>>(24-8*i)); }
   Assert.That(LobbyModPreviews.TryReadDimensions(header,out var w,out var h),Is.EqualTo(valid));
   if(valid) { Assert.That(w,Is.EqualTo(width));Assert.That(h,Is.EqualTo(height)); }
  }
  [Test]
  public void MissingAndTruncatedArtworkDoesNotRequireRenderer()
  {
   Assert.That(LobbyModPreviews.TryReadDimensions(null,out _,out _),Is.False);
   Assert.That(LobbyModPreviews.TryReadDimensions(new byte[24],out _,out _),Is.False);
   using var previews=new LobbyModPreviews();
   Assert.That(previews.Load(null),Is.Null);
   Assert.That(previews.Load("/missing-nukehour-test-preview/preview.png"),Is.Null);
  }
 }
}

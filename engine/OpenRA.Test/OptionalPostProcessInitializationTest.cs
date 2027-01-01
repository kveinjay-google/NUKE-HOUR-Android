using System;
using NUnit.Framework;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;
namespace OpenRA.Test
{
 [TestFixture]
 public class OptionalPostProcessInitializationTest
 {
  sealed class Pass : RenderPostProcessPassBase
  {
   public Pass(Func<IShader> factory) : base(default, factory) { }
   protected override bool Enabled => true;
   protected override void PrepareRender(WorldRenderer wr, IShader shader) => throw new Exception("Disabled effect must never render");
  }
  [Test]
  public void RejectedOptionalShaderDisablesEffectAndAllowsSafeDrawAndDispose()
  {
   var calls=0;
   var pass=new Pass(()=> {calls++;throw new InvalidProgramException("Unable to create shader object postprocess. shader=16; glError=0x0502");});
   Assert.That(((IRenderPostProcessPass)pass).Enabled,Is.False);
   ((IRenderPostProcessPass)pass).Draw(null);
   ((IRenderPostProcessPass)pass).Draw(null);
   ((INotifyActorDisposing)pass).Disposing(null);
   Assert.That(calls,Is.EqualTo(1));
  }
  [Test]
  public void UnrelatedProgrammingAndMemoryFailuresAreNotSwallowed()
  {
   Assert.Throws<ArgumentException>(()=>new Pass(()=>throw new ArgumentException()));
   Assert.Throws<OutOfMemoryException>(()=>new Pass(()=>throw new OutOfMemoryException()));
  }
 }
}

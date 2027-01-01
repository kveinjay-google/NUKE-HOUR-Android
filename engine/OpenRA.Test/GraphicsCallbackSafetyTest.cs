using System;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using OpenRA.Platforms.Default;
namespace OpenRA.Test
{
 [TestFixture, NonParallelizable]
 public class GraphicsCallbackSafetyTest
 {
  static readonly Type GL = typeof(Sdl2PlatformWindow).Assembly.GetType("OpenRA.Platforms.Default.OpenGL");
  static FieldInfo Field(string name) => GL.GetField(name, BindingFlags.Static | BindingFlags.NonPublic);
  [SetUp, TearDown] public void Reset()
  {
   Field("pendingDebugError")?.SetValue(null, null);
   Field("pendingUndefinedBehavior")?.SetValue(null, false);
   Field("advisoryCount")?.SetValue(null, 0);
  }
  static void Send(int type, string message)
   => GL.GetMethod("DebugMessageHandler", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null,
    new object[] { 0x8246, type, (uint)1, 0x9146, message.Length, new StringBuilder(message), IntPtr.Zero });
  [TestCase(0x8250)] [TestCase(0x824D)] [TestCase(0x824F)] [TestCase(0x8251)]
  public void HighSeverityAdvisoryNeverUnwindsIntoDriver(int type)
  {
   Assert.DoesNotThrow(() => Send(type, "Texture is allocated as non-AFBC"));
   Assert.That(Field("pendingDebugError")?.GetValue(null), Is.Null);
  }
  [Test] public void RealErrorIsDeferredAndFirstEvidenceIsPreserved()
  {
   Assert.DoesNotThrow(() => Send(0x824C, "first error"));
   Assert.DoesNotThrow(() => Send(0x824C, "second error"));
   Assert.That(Field("pendingDebugError")?.GetValue(null) as string, Does.Contain("first error").And.Not.Contain("second error"));
  }
  [Test] public void RepeatedAdvisoryStorageIsBounded()
  {
   for (var i=0; i<1000; i++) Assert.DoesNotThrow(() => Send(0x8250, "performance"));
   Assert.That(Field("advisoryCount")?.GetValue(null), Is.EqualTo(16));
  }
  [Test] public void UndefinedBehaviorIsNeverDowngradedToAdvisory()
  {
   Assert.DoesNotThrow(() => Send(0x824E, "undefined behavior"));
   Assert.That(Field("pendingUndefinedBehavior")?.GetValue(null), Is.EqualTo(true));
  }
  [TestCase(0x0502, typeof(InvalidOperationException))]
  [TestCase(0x0505, typeof(OutOfMemoryException))]
  public void ActualErrorsStillStopAtManagedCheckpoint(int error, Type expected)
  {
   var property = GL.GetProperty("glGetError", BindingFlags.Public | BindingFlags.Static);
   var original = property.GetValue(null);
   var calls = 0;
   Func<int> read = () => calls++ == 0 ? error : 0;
   property.SetValue(null, Delegate.CreateDelegate(property.PropertyType, read.Target, read.Method));
   try
   {
    var method = GL.GetMethod("CheckGLError", BindingFlags.Public | BindingFlags.Static);
    var e = Assert.Throws<TargetInvocationException>(() => method.Invoke(null, method.GetParameters().Length == 0 ? null : new object[] { false }));
    Assert.That(e.InnerException, Is.TypeOf(expected));
   }
   finally { property.SetValue(null, original); }
  }
  [Test] public void BrokenDriverErrorQueueHasFiniteDrainBudget()
  {
   var property = GL.GetProperty("glGetError", BindingFlags.Public | BindingFlags.Static);
   var original = property.GetValue(null);
   var calls = 0;
   Func<int> read = () => { calls++; return 0x0502; };
   property.SetValue(null, Delegate.CreateDelegate(property.PropertyType, read.Target, read.Method));
   try
   {
    var method = GL.GetMethod("CheckGLError", BindingFlags.Public | BindingFlags.Static);
    Assert.Throws<TargetInvocationException>(() => method.Invoke(null, method.GetParameters().Length == 0 ? null : new object[] { false }));
    Assert.That(calls, Is.LessThanOrEqualTo(33));
   }
   finally { property.SetValue(null, original); }
  }

 }
}

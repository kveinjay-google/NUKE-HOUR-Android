using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using OpenRA.Network;

namespace OpenRA.Test
{
 [TestFixture]
 public class ReconnectReplayPrivacyTest
 {
  [TestCase("HandshakeRequest")]
  [TestCase("HandshakeResponse")]
  [TestCase("ReconnectTicket")]
  [TestCase("ResumeBegin")]
  [TestCase("ResumeBarrier")]
  [TestCase("ReconnectProof")]
  [TestCase("ResumeActivated")]
  [TestCase("ReconnectLeave")]
  public void PrivateAdmissionDataIsNeverSavedToExportableReplay(string name)
  {
   var recorder=new ReplayRecorder(()=>throw new InvalidOperationException("No gameplay start in this test."));
   try
   {
   recorder.Receive(1,new OrderPacket(new[]{Order.FromTargetString(name,"private-capability",true)}).Serialize(0));
   var buffer=(MemoryStream)typeof(ReplayRecorder).GetField("preStartBuffer",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(recorder);
   Assert.That(buffer.Length,Is.Zero);
   }
   finally { recorder.Dispose(); }
  }
 }
 public partial class ChronoInfantryTemporalRuntimeTest
 {
  [Test]
  public void ReconnectionReplaySanitizationPreservesPublicActorOrderBytes()
  {
   var actor=Create("victim",new CPos(4,4));
   var command=new Order("Surrender",actor,false){IsImmediate=true};
   var chat=Order.FromTargetString("Chat","public-message",true);
   var recorder=new ReplayRecorder(()=>throw new InvalidOperationException("No gameplay start in this test."));
   try
   {
   recorder.Receive(1,new OrderPacket(new[]{Order.FromTargetString("ReconnectTicket","private-capability",true),command,chat}).Serialize(0));
   var buffer=(MemoryStream)typeof(ReplayRecorder).GetField("preStartBuffer",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(recorder);
   buffer.Position=0;
   using var reader=new BinaryReader(buffer,System.Text.Encoding.UTF8,true);
   Assert.That(reader.ReadInt32(),Is.EqualTo(1));
   var length=reader.ReadInt32();
   Assert.That(reader.ReadBytes(length),Is.EqualTo(new OrderPacket(new[]{command,chat}).Serialize(0)));
   }
   finally { recorder.Dispose(); }
  }
 }
}

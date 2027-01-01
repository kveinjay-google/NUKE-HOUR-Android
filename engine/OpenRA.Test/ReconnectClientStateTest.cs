using NUnit.Framework;
using System;
using System.Security.Cryptography;
using OpenRA.Server;
using OpenRA.Network;
namespace OpenRA.Test
{
 [TestFixture] public class ReconnectClientStateTest
 {
  string Ticket=>"{\"playerId\":2,\"token\":\""+new string('A',64)+"\",\"epoch\":\"epoch\",\"core\":\"core\",\"map\":\"map\",\"graceSeconds\":180}";
  [Test] public void CatchupCannotSendGameplayUntilProofAndActivationFrame()
  {
   var state=new ReconnectClientState();Assert.That(state.AcceptTicket(Ticket,"core"),Is.True);
   Assert.That(state.Begin("{\"playerId\":2,\"epoch\":\"epoch\"}"),Is.True);
   Assert.That(state.CanSend(1),Is.False);
   Assert.That(state.Barrier("{\"frame\":30,\"hash\":123}"),Is.True);
   Assert.That(state.TryProof(29,123,out _),Is.False);Assert.That(state.TryProof(30,124,out _),Is.False);
   Assert.That(state.TryProof(30,123,out var proof),Is.True);Assert.That(proof,Is.EqualTo("30 123"));
   Assert.That(state.Activate("{\"frame\":40,\"token\":\""+new string('B',64)+"\"}"),Is.True);
   Assert.That(state.CanSend(39),Is.False);Assert.That(state.CanSend(40),Is.True);
   Assert.That(state.Ticket.Token,Is.EqualTo(new string('B',64)));
  }
  [Test] public void UnavailableHistoryRemovesCapabilityWithoutDisablingAnActivatedLiveStream()
  {
   var state=new ReconnectClientState();state.AcceptTicket(Ticket,"core");state.Begin("{\"playerId\":2,\"epoch\":\"epoch\"}");state.Barrier("{\"frame\":30,\"hash\":123}");state.TryProof(30,123,out _);state.Activate("{\"frame\":40,\"token\":\""+new string('B',64)+"\"}");state.Finish();
   state.ForgetTicket();Assert.That(state.Ticket,Is.Null);Assert.That(state.CanSend(41),Is.True);Assert.That(state.Activated,Is.True);
  }
  [Test] public void PemProofAndResumeFieldsSurviveActualWireSerialization()
  {
   using var key=RSA.Create(2048);var parameters=key.ExportParameters(false);const string challenge="fresh-challenge";
   var original=new HandshakeResponse{Client=new Session.Client(),ReconnectProtocolVersion=1,ResumeToken=new string('A',64),ResumeEpoch="epoch",ClientKeyPublicKey=CryptoUtil.EncodePEMPublicKey(parameters),ClientKeyFingerprint=CryptoUtil.PublicKeyFingerprintSha256(parameters),ClientKeySignature=CryptoUtil.Sign(key.ExportParameters(true),challenge)};
   var parsed=HandshakeResponse.Deserialize(original.Serialize(),"pem-resume");
   Assert.That(parsed.ClientKeyPublicKey,Is.EqualTo(original.ClientKeyPublicKey));
   Assert.That(parsed.ResumeToken,Is.EqualTo(original.ResumeToken));
   Assert.That(parsed.ResumeEpoch,Is.EqualTo(original.ResumeEpoch));
   Assert.That(ClientKeyAdmissionPolicy.VerifyProof(parsed.ClientKeyPublicKey,parsed.ClientKeyFingerprint,challenge,parsed.ClientKeySignature,out _),Is.True);
  }
  [Test] public void ResumeCapabilitySurvivesTheActualHandshakeWireSerializer()
  {
   var original=new HandshakeResponse{Client=new Session.Client(),ReconnectProtocolVersion=1,ResumeToken=new string('A',64),ResumeEpoch="epoch"};
   var parsed=HandshakeResponse.Deserialize(original.Serialize(),"resume");
   Assert.That(parsed.ReconnectProtocolVersion,Is.EqualTo(1));
   Assert.That(parsed.ResumeToken,Is.EqualTo(original.ResumeToken));
   Assert.That(parsed.ResumeEpoch,Is.EqualTo(original.ResumeEpoch));
  }
  [Test] public void SavedCapabilityIsValidatedAndCopiedWithoutReflectionSerialization()
  {
   var first=new ReconnectClientState();Assert.That(first.AcceptTicket(Ticket,"core"),Is.True);
   var resumed=new ReconnectClientState();Assert.That(resumed.AcceptSavedTicket(first.Ticket),Is.True);
   first.Ticket.Token="short";
   Assert.That(resumed.Ticket.Token,Is.EqualTo(new string('A',64)));
   Assert.That(new ReconnectClientState().AcceptSavedTicket(first.Ticket),Is.False);
   Assert.That(new ReconnectClientState().AcceptSavedTicket(null),Is.False);
  }
  [Test] public void WrongScopeAndMalformedOrUnsolicitedControlFailClosed()
  {
   var state=new ReconnectClientState();Assert.That(state.AcceptTicket(Ticket,"other"),Is.False);
   Assert.That(state.Begin("{}"),Is.False);Assert.That(state.Barrier("{\"frame\":30,\"hash\":123}"),Is.False);
   Assert.That(state.AcceptTicket(Ticket,"core"),Is.True);
   Assert.That(state.Begin("{\"playerId\":3,\"epoch\":\"epoch\"}"),Is.False);
   Assert.That(state.Begin("{\"playerId\":2,\"epoch\":\"wrong\"}"),Is.False);
   Assert.That(state.Activate("{\"frame\":1,\"token\":\"short\"}"),Is.False);
   Assert.That(state.AcceptTicket(new string('x',100000),"core"),Is.False);
  }
 }
}

using NUnit.Framework;
using OpenRA.Network;
namespace OpenRA.Test
{
 [TestFixture]
 public class MultiplayerProductionSpeedTest
 {
  [TestCase(1000,400)] [TestCase(101,40)] [TestCase(1,1)] [TestCase(0,0)] [TestCase(int.MaxValue,858993458)]
  public void NetworkProductionTakesFortyPercentOfExistingTime(int ticks,int expected)
   => Assert.That(MultiplayerProductionSpeedPolicy.Duration(ticks,new Session.Global{Multiplayer=true}),Is.EqualTo(expected));
  [TestCase(0)] [TestCase(1)] [TestCase(101)] [TestCase(int.MaxValue)]
  public void LocalSkirmishRetainsItsExistingTime(int ticks)
   => Assert.That(MultiplayerProductionSpeedPolicy.Duration(ticks,new Session.Global{Skirmish=true,Multiplayer=false}),Is.EqualTo(ticks));
  [Test] public void DedicatedRoomRemainsFastEvenIfOnlyOneHumanIsPresent()
   => Assert.That(MultiplayerProductionSpeedPolicy.Duration(1000,new Session.Global{Dedicated=true}),Is.EqualTo(400));
 }
}

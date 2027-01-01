using System;
using System.Reflection;
using NUnit.Framework;
using OpenRA.Graphics;
using OpenRA.Network;
using OpenRA.Mods.Common.Widgets.Logic;

namespace OpenRA.Test
{
 [TestFixture, NonParallelizable]
 public class LobbyPosterLoadingLifecycleTest
 {
  [Test]
  public void ActiveLoadingScreenWaitsWhileChromeIsUnavailable()
  {
   var field = typeof(LobbyPosterLoadingPresentation).GetField("players", BindingFlags.Static | BindingFlags.NonPublic);
   var saved = field.GetValue(null);
   try
   {
    ChromeProvider.Deinitialize();
    field.SetValue(null, Array.Empty<Session.Client>());
    Assert.That(LobbyPosterLoadingPresentation.Active, Is.True);
    Assert.DoesNotThrow(() => LobbyPosterLoadingPresentation.Draw(null));
   }
   finally { field.SetValue(null, saved); }
  }
 }
}

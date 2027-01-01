using System;
using NUnit.Framework;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Network;
using OpenRA.Widgets;

namespace OpenRA.Test
{
 [TestFixture, NonParallelizable]
 public class LobbyDeploymentTokenTest
 {
  LobbyDeploymentTokenWidget token;
  Session.Client client;
  bool disabled, visible;
  int activations, drops;
  int2? drag;

  [SetUp]
  public void SetUp()
  {
   client = new Session.Client { Index = 1, Slot = "Multi0" };
   disabled = false;
   visible = true;
   activations = drops = 0;
   drag = null;
   token = new LobbyDeploymentTokenWidget
   {
    Client = () => client, IsDisabled = () => disabled, IsVisible = () => visible,
    OnClick = () => activations++, DragChanged = point => drag = point, Drop = _ => drops++
   };
  }

  [TearDown]
  public void TearDown() => token.YieldMouseFocus(default);

  void Input(MouseInputEvent phase, int x, int y) => token.HandleMouseInput(
   new MouseInput(phase, MouseButton.Left, new int2(x, y), int2.Zero, Modifiers.None, 1, true));

  [Test]
  public void DragCapturesAcrossWidgetsAndSubmitsOnceOnRelease()
  {
   Input(MouseInputEvent.Down, 10, 10);
   Input(MouseInputEvent.Move, 300, 150);
   Assert.That(token.HasMouseFocus, Is.True);
   Assert.That(drag, Is.EqualTo(new int2(300, 150)));
   Input(MouseInputEvent.Up, 300, 150);
   Assert.That(drops, Is.EqualTo(1));
   Assert.That(activations, Is.EqualTo(1));
   Assert.That(token.HasMouseFocus, Is.False);
   Assert.That(drag, Is.Null);
   Input(MouseInputEvent.Up, 300, 150);
   Assert.That(drops, Is.EqualTo(1));
  }

  [Test]
  public void TapSelectsTokenWithoutSubmittingADrop()
  {
   Input(MouseInputEvent.Down, 10, 10);
   Input(MouseInputEvent.Move, 13, 14);
   Input(MouseInputEvent.Up, 13, 14);
   Assert.That(activations, Is.EqualTo(1));
   Assert.That(drops, Is.Zero);
   Assert.That(drag, Is.Null);
  }

  [Test]
  public void CancelAndExternalFocusLossDiscardDrag()
  {
   foreach (var cancel in new[] { true, false })
   {
    Input(MouseInputEvent.Down, 10, 10);
    Input(MouseInputEvent.Move, 300, 150);
    if (cancel) Input(MouseInputEvent.Cancel, 300, 150);
    else token.YieldMouseFocus(default);
    Input(MouseInputEvent.Up, 300, 150);
    Assert.That(drops, Is.Zero);
    Assert.That(token.HasMouseFocus, Is.False);
    Assert.That(drag, Is.Null);
   }
  }

  [Test]
  public void DisabledTokenCannotCaptureOrSelect()
  {
   disabled = true;
   Input(MouseInputEvent.Down, 10, 10);
   Input(MouseInputEvent.Move, 300, 150);
   Input(MouseInputEvent.Up, 300, 150);
   Assert.That(activations, Is.Zero);
   Assert.That(drops, Is.Zero);
   Assert.That(token.HasMouseFocus, Is.False);
  }

  [TestCase("disabled")] [TestCase("hidden")] [TestCase("departed")] [TestCase("replaced")]
  public void LiveLobbyChangesCancelCapturedGesture(string change)
  {
   Input(MouseInputEvent.Down, 10, 10);
   Input(MouseInputEvent.Move, 300, 150);
   switch (change)
   {
    case "disabled": disabled = true; break;
    case "hidden": visible = false; break;
    case "departed": client = null; break;
    case "replaced": client = new Session.Client { Index = 2, Slot = "Multi0" }; break;
   }
   token.TickOuter();
   Assert.That(token.HasMouseFocus, Is.False);
   Assert.That(drag, Is.Null);
   Input(MouseInputEvent.Up, 300, 150);
   Assert.That(drops, Is.Zero);
  }
 }
}

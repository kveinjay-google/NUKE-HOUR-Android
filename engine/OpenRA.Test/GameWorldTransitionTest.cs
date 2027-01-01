using System;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.Graphics;

namespace OpenRA.Test
{
	[TestFixture]
	[NonParallelizable]
	public sealed class GameWorldTransitionTest
	{
		[TestCase(WorldType.Regular)]
		[TestCase(WorldType.Shellmap)]
		[TestCase(WorldType.Editor)]
		public void MenuCallbacksRunBeforeThePreviousWorldIsDisposed(WorldType nextType)
		{
			const BindingFlags fields = BindingFlags.Static | BindingFlags.NonPublic;
			var rendererField = typeof(Game).GetField("worldRenderer", fields);
			var previousRenderer = rendererField.GetValue(null);
			var world = (World)FormatterServices.GetUninitializedObject(typeof(World));
			var renderer = (WorldRenderer)FormatterServices.GetUninitializedObject(typeof(WorldRenderer));
			typeof(WorldRenderer).GetField("World").SetValue(renderer, world);
			var stop = new OperationCanceledException("Stop before allocating the replacement world.");
			var invoked = false;
			void CloseOldMenu()
			{
				invoked = true;
				Assert.That(world.Disposing, Is.False, "Menu cleanup can query old player traits and synthesize mouse input.");
				Assert.That(rendererField.GetValue(null), Is.SameAs(renderer));
				throw stop;
			}

			rendererField.SetValue(null, renderer);
			Game.BeforeGameStart += CloseOldMenu;
			try
			{
				var start = typeof(Game).GetMethod("StartGame", fields);
				var error = Assert.Throws<TargetInvocationException>(() => start.Invoke(null, new object[] { "unused", nextType }));
				Assert.That(error.InnerException, Is.SameAs(stop));
				Assert.That(invoked, Is.True);
			}
			finally
			{
				Game.BeforeGameStart -= CloseOldMenu;
				rendererField.SetValue(null, previousRenderer);
			}
		}
	}
}

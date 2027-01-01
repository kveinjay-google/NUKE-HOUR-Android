using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.Graphics;
using OpenRA.Mods.Cnc.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class ModelFrameCleanupTest
	{
		[Test]
		public void FailedDeferredDrawReleasesAllCallbacksAndDoesNotReplayThem()
		{
			var model = (ModelRenderer)FormatterServices.GetUninitializedObject(typeof(ModelRenderer));
			var calls = 0;
			var queue = new List<(Sheet, Action)>
			{
				(null, () => { calls++; throw new InvalidOperationException("draw fixture"); }),
				(null, () => calls++)
			};
			Set(model, "doRender", queue);
			Set(model, "isInFrame", true);
			Assert.That(Assert.Throws<InvalidOperationException>(() => model.EndFrame()).Message, Is.EqualTo("draw fixture"));
			Assert.That(calls, Is.EqualTo(1));
			Assert.That(queue, Is.Empty, "Failed render delegates must not retain the old world or run next frame.");
			Set(model, "isInFrame", true);
			model.EndFrame();
			Assert.That(calls, Is.EqualTo(1));
		}

		[Test]
		public void NormalDeferredDrawClearsTheQueueAndRejectsDoubleEnd()
		{
			var model = (ModelRenderer)FormatterServices.GetUninitializedObject(typeof(ModelRenderer));
			var calls = 0;
			var queue = new List<(Sheet, Action)> { (null, () => calls++) };
			Set(model, "doRender", queue); Set(model, "isInFrame", true);
			model.EndFrame();
			Assert.That(calls, Is.EqualTo(1)); Assert.That(queue, Is.Empty);
			Assert.Throws<InvalidOperationException>(() => model.EndFrame());
		}

		static void Set(object target, string name, object value) => typeof(ModelRenderer)
			.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);
	}
}

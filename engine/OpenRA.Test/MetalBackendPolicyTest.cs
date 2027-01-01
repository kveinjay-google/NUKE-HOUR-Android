using System;
using NUnit.Framework;
using OpenRA.Platforms.Default;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class MetalBackendPolicyTest
	{
		[Test]
		public void DefaultSettingAndAutomaticOverrideRetainOpenGLWithoutProbingMetal()
		{
			foreach (var value in new string[] { null, "", "Automatic", " OpenGL " })
			{
				var result = MetalBackendPolicy.Initialize(GraphicsBackend.Automatic, value,
					() => throw new Exception("Automatic must not probe Metal before acceptance."),
					() => throw new Exception("Automatic must not initialize Metal before acceptance."), () => "GL");
				Assert.That(result, Is.EqualTo("GL"));
			}
		}

		[Test]
		public void ExplicitPreferenceUsesMetalWhenAvailable()
		{
			Assert.That(MetalBackendPolicy.Initialize(GraphicsBackend.Metal, null,
				() => true, () => "Metal", () => throw new Exception("Unexpected GL fallback.")), Is.EqualTo("Metal"));
		}

		[Test]
		public void UnsupportedPreferenceFallsBackExactlyOnce()
		{
			var glAttempts = 0;
			Assert.That(MetalBackendPolicy.Initialize(GraphicsBackend.Metal, null,
				() => false, () => throw new Exception("Unsupported Metal initialized."), () => ++glAttempts), Is.EqualTo(1));
			Assert.That(glAttempts, Is.EqualTo(1));
		}

		[Test]
		public void InitializationFailureFallsBackOnceAndReportsCause()
		{
			var metalAttempts = 0;
			var glAttempts = 0;
			var error = new InvalidOperationException("device queue creation");
			Exception reported = null;
			var result = MetalBackendPolicy.Initialize(GraphicsBackend.Metal, null, () => true,
				() => { metalAttempts++; throw error; }, () => ++glAttempts, e => reported = e);
			Assert.That(result, Is.EqualTo(1));
			Assert.That(metalAttempts, Is.EqualTo(1));
			Assert.That(glAttempts, Is.EqualTo(1));
			Assert.That(reported, Is.SameAs(error));
		}

		[Test]
		public void MissingBridgeFallsBackForPreference()
		{
			Assert.That(MetalBackendPolicy.Initialize(GraphicsBackend.Metal, null,
				() => throw new DllNotFoundException("native bridge"), () => "Metal", () => "GL"), Is.EqualTo("GL"));
		}

		[Test]
		public void ForcedMetalReportsUnavailableAndNeverFallsBack()
		{
			var glAttempts = 0;
			Assert.Throws<InvalidOperationException>(() => MetalBackendPolicy.Initialize(GraphicsBackend.Automatic, "metal",
				() => false, () => "Metal", () => { glAttempts++; return "GL"; }));
			Assert.That(glAttempts, Is.Zero);
		}

		[Test]
		public void ForcedMetalPreservesInitializationError()
		{
			var error = new InvalidOperationException("pipeline creation");
			Assert.That(Assert.Throws<InvalidOperationException>(() => MetalBackendPolicy.Initialize<string>(
				GraphicsBackend.OpenGL, "Metal", () => true, () => throw error,
				() => throw new Exception("Forced Metal may not fall back."))), Is.SameAs(error));
		}

		[Test]
		public void FallbackFailureDoesNotRetryEitherBackend()
		{
			var glAttempts = 0;
			var error = new InvalidOperationException("GL failed too");
			Assert.That(Assert.Throws<InvalidOperationException>(() => MetalBackendPolicy.Initialize<string>(GraphicsBackend.Metal, null,
				() => true, () => throw new InvalidOperationException("Metal failed"),
				() => { glAttempts++; throw error; })), Is.SameAs(error));
			Assert.That(glAttempts, Is.EqualTo(1));
		}

		[Test]
		public void InvalidOverridesAndSettingsFailBeforeCreatingResources()
		{
			foreach (var value in new[] { "unknown", "2", "-1", "Metal,OpenGL" })
				Assert.Throws<ArgumentException>(() => MetalBackendPolicy.Initialize(GraphicsBackend.Automatic, value,
					() => throw new Exception("Probed invalid selection"), () => "Metal", () => "GL"));
			Assert.Throws<ArgumentOutOfRangeException>(() => MetalBackendPolicy.Initialize((GraphicsBackend)999, null,
				() => true, () => "Metal", () => "GL"));
		}

		[Test]
		public void UnrecoverableProgrammingErrorsDoNotTriggerFallback()
		{
			Assert.Throws<ArgumentException>(() => MetalBackendPolicy.Initialize<string>(GraphicsBackend.Metal, null,
				() => true, () => throw new ArgumentException("invalid layout"),
				() => throw new Exception("Programming error was hidden by fallback")));
		}
	}
}

#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software under the GNU General Public License.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using NUnit.Framework;
using OpenRA.Graphics;
using OpenRA.Platforms.Default;
using OpenRA.Support;

namespace OpenRA.Test
{
	[TestFixture, NonParallelizable]
	public sealed class GraphicsFailureDiagnosticsTest
	{
		static readonly List<IntPtr> Strings = new();
		static bool failVendor;
		Delegate oldGetString;
		Delegate oldGetStringi;
		OpenGL.GetIntegerv oldGetIntegerv;
		readonly Dictionary<PropertyInfo, object> oldProperties = new();

		[SetUp]
		public void SetUp()
		{
			GraphicsFailureDiagnostics.Reset();
			failVendor = false;
			oldGetString = ReplaceBinding("glGetStringInternal", nameof(GetString));
			oldGetStringi = ReplaceBinding("glGetStringiInternal", nameof(GetStringi));
			oldGetIntegerv = OpenGL.glGetIntegerv;
			typeof(OpenGL).GetProperty(nameof(OpenGL.glGetIntegerv)).SetValue(null, (OpenGL.GetIntegerv)GetIntegerv);
		}

		[TearDown]
		public void TearDown()
		{
			typeof(OpenGL).GetField("glGetStringInternal", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, oldGetString);
			typeof(OpenGL).GetField("glGetStringiInternal", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, oldGetStringi);
			typeof(OpenGL).GetProperty(nameof(OpenGL.glGetIntegerv)).SetValue(null, oldGetIntegerv);
			foreach (var value in Strings)
				Marshal.FreeHGlobal(value);
			Strings.Clear();
			foreach (var previous in oldProperties)
				previous.Key.SetValue(null, previous.Value);
			oldProperties.Clear();
			GraphicsFailureDiagnostics.EndFloatTextureUpload();
			GraphicsFailureDiagnostics.Reset();
		}

		[Test]
		public void DriverErrorAndCapabilitiesAreAvailableWithoutWaitingForDiskFlush()
		{
			OpenGL.WriteGraphicsLog("GL_INVALID_OPERATION on glTexImage2D");
			var snapshot = GraphicsFailureDiagnostics.GetSnapshot();
			foreach (var expected in new[] { "GL_INVALID_OPERATION on glTexImage2D", "Vendor: test vendor", "Renderer: test GPU",
				"GL Version: OpenGL ES 3.2", "Shader Version: GLSL ES 3.20", "GL_TEST_EXTENSION_199", "captured before disk flush" })
				StringAssert.Contains(expected, snapshot);
			Assert.That(snapshot.Length, Is.LessThanOrEqualTo(GraphicsFailureDiagnostics.MaximumSnapshotCharacters));
		}

		[Test]
		public void DirectShaderCompilerLogsAreCapturedWithoutAGlDebugCallback()
		{
			Log.TryWrite("graphics", "GL Info Log: shader compiler detail sentinel");
			var snapshot = GraphicsFailureDiagnostics.GetSnapshot();
			Assert.That(snapshot, Is.Not.Null, "Direct graphics.log errors are missing from diagnostic capture.");
			StringAssert.Contains("shader compiler detail sentinel", snapshot);
			Log.TryWrite("client", "chat or network secret sentinel");
			StringAssert.DoesNotContain("chat or network secret sentinel", GraphicsFailureDiagnostics.GetSnapshot());
		}

		[Test]
		public void ShaderLinkFailureIncludesCompilerDetailAndGpuCapabilities()
		{
			SetBinding(nameof(OpenGL.glGetError), (OpenGL.GetError)(() => OpenGL.GL_NO_ERROR));
			SetBinding(nameof(OpenGL.glCreateShader), (OpenGL.CreateShader)(_ => 1));
			SetBinding(nameof(OpenGL.glShaderSource), (OpenGL.ShaderSource)((shader, count, code, length) => { }));
			SetBinding(nameof(OpenGL.glCompileShader), (OpenGL.CompileShader)(_ => { }));
			SetBinding(nameof(OpenGL.glGetShaderiv), (OpenGL.GetShaderiv)((uint shader, int name, out int value) => { value = 1; return 0; }));
			SetBinding(nameof(OpenGL.glCreateProgram), (OpenGL.CreateProgram)(() => 2));
			SetBinding(nameof(OpenGL.glAttachShader), (OpenGL.AttachShader)((program, shader) => { }));
			SetBinding(nameof(OpenGL.glLinkProgram), (OpenGL.LinkProgram)(_ => { }));
			SetBinding(nameof(OpenGL.glGetProgramiv), (OpenGL.GetProgramiv)((uint program, int name, out int value) =>
				value = name == OpenGL.GL_LINK_STATUS ? OpenGL.GL_FALSE : 64));
			SetBinding(nameof(OpenGL.glGetProgramInfoLog), (OpenGL.GetProgramInfoLog)((uint program, int maximum, out int length, StringBuilder text) =>
			{
				text.Append("shader link detail sentinel");
				length = text.Length;
			}));
			Assert.Throws<InvalidProgramException>(() => new Shader(new TestShaderBindings()));
			var snapshot = GraphicsFailureDiagnostics.GetSnapshot();
			StringAssert.Contains("shader link detail sentinel", snapshot);
			StringAssert.Contains("Vendor: test vendor", snapshot);
			StringAssert.Contains("Renderer: test GPU", snapshot);
			StringAssert.Contains("GL Version: OpenGL ES 3.2", snapshot);
			StringAssert.Contains("GL_TEST_EXTENSION_199", snapshot);
		}

		[TestCase(GLProfile.Embedded, OpenGL.GL_RGBA)]
		[TestCase(GLProfile.Modern, OpenGL.GL_RGBA8)]
		public void FramebufferCopyUsesLegalInternalFormat(GLProfile profile, int expected)
		{
			SetBinding(nameof(OpenGL.glGetError), (OpenGL.GetError)(() => OpenGL.GL_NO_ERROR));
			SetBinding(nameof(OpenGL.glGenTextures), (OpenGL.GenTextures)((int n, out uint texture) => texture = 1));
			SetBinding(nameof(OpenGL.glDeleteTextures), (OpenGL.DeleteTextures)((int n, ref uint texture) => { }));
			SetBinding(nameof(OpenGL.glBindTexture), (OpenGL.BindTexture)((target, texture) => { }));
			SetBinding(nameof(OpenGL.glTexParameteri), (OpenGL.TexParameteri)((target, name, value) => { }));
			SetBinding(nameof(OpenGL.glTexParameterf), (OpenGL.TexParameterf)((target, name, value) => { }));
			var copied = false;
			SetBinding(nameof(OpenGL.glCopyTexImage2D), (OpenGL.CopyTexImage2D)((target, level, format, x, y, width, height, border) =>
			{
				Assert.That(format, Is.EqualTo(expected));
				Assert.That(width, Is.EqualTo(256)); Assert.That(height, Is.EqualTo(128));
				copied = true;
			}));
			var property = typeof(OpenGL).GetProperty(nameof(OpenGL.Profile));
			var previous = property.GetValue(null);
			try
			{
				property.SetValue(null, profile);
				using var texture = new Texture();
				texture.SetDataFromReadBuffer(new OpenRA.Primitives.Rectangle(0, 0, 256, 128));
				Assert.That(copied, Is.True);
			}
			finally { property.SetValue(null, previous); }
		}

		[TestCase(false)]
		[TestCase(true)]
		public void RealGlErrorsAreCheckedWithOrWithoutDebugCallback(bool callbackEnabled)
		{
			var getter = typeof(OpenGL).GetProperty(nameof(OpenGL.glGetError));
			var features = typeof(OpenGL).GetProperty(nameof(OpenGL.Features));
			var oldGetter = getter.GetValue(null); var oldFeatures = features.GetValue(null);
			var reads = 0;
			try
			{
				features.SetValue(null, callbackEnabled ? OpenGL.GLFeatures.DebugMessagesCallback : OpenGL.GLFeatures.None);
				getter.SetValue(null, (OpenGL.GetError)(() => ++reads == 1 ? OpenGL.GL_OUT_OF_MEMORY : OpenGL.GL_NO_ERROR));
				Assert.Throws<OutOfMemoryException>(() => OpenGL.CheckGLError());
				Assert.That(reads, Is.EqualTo(2));
			}
			finally { getter.SetValue(null, oldGetter); features.SetValue(null, oldFeatures); }
		}

		[Test]
		public void BrokenDriverErrorQueueCannotLoopForever()
		{
			var getter = typeof(OpenGL).GetProperty(nameof(OpenGL.glGetError));
			var previous = getter.GetValue(null); var reads = 0;
			try
			{
				getter.SetValue(null, (OpenGL.GetError)(() => { reads++; return OpenGL.GL_INVALID_OPERATION; }));
				Assert.Throws<InvalidOperationException>(() => OpenGL.CheckGLError());
				Assert.That(reads, Is.LessThanOrEqualTo(33));
			}
			finally { getter.SetValue(null, previous); }
		}

		[TestCase(OpenGL.GL_DEBUG_TYPE_PERFORMANCE)]
		[TestCase(OpenGL.GL_DEBUG_TYPE_PORTABILITY)]
		[TestCase(OpenGL.GL_DEBUG_TYPE_DEPRECATED_BEHAVIOR)]
		[TestCase(OpenGL.GL_DEBUG_TYPE_OTHER)]
		public void HighSeverityAdvisoryDoesNotTerminateRendering(int type)
		{
			var callback = typeof(OpenGL).GetMethod("DebugMessageHandler", BindingFlags.NonPublic | BindingFlags.Static);
			Assert.DoesNotThrow(() => callback.Invoke(null, new object[] {
				OpenGL.GL_DEBUG_SOURCE_API, type, 7u, OpenGL.GL_DEBUG_SEVERITY_HIGH, 20,
				new StringBuilder("Performance:glTexImage2D::Texture is allocated as non-AFBC"), IntPtr.Zero }));
		}

		[Test]
		public void FatalCallbackPreservesDriverMessageIdSeverityAndFloatUploadParameters()
		{
			GraphicsFailureDiagnostics.BeginFloatTextureUpload(2, 64);
			var callback = typeof(OpenGL).GetMethod("DebugMessageHandler", BindingFlags.NonPublic | BindingFlags.Static);
			Assert.DoesNotThrow(() => callback.Invoke(null,
				new object[] { OpenGL.GL_DEBUG_SOURCE_API, OpenGL.GL_DEBUG_TYPE_ERROR, 42u, OpenGL.GL_DEBUG_SEVERITY_HIGH,
					20, new StringBuilder("invalid floating texture"), IntPtr.Zero }));
			var property = typeof(OpenGL).GetProperty(nameof(OpenGL.glGetError));
			var previous = property.GetValue(null);
			try
			{
				property.SetValue(null, (OpenGL.GetError)(() => OpenGL.GL_NO_ERROR));
				Assert.Throws<InvalidOperationException>(() => OpenGL.CheckGLError());
			}
			finally { property.SetValue(null, previous); }
			GraphicsFailureDiagnostics.EndFloatTextureUpload();
			var snapshot = GraphicsFailureDiagnostics.GetSnapshot();
			StringAssert.Contains("invalid floating texture", snapshot);
			StringAssert.Contains("GL debug ID: 42 (0x2A)", snapshot);
			StringAssert.Contains("source=0x8246; type=0x824C; severity=0x9146", snapshot);
			StringAssert.Contains("width=2; height=64; internalFormat=GL_RGBA16F; format=GL_RGBA; type=GL_FLOAT", snapshot);
			OpenGL.WriteGraphicsLog("later non-texture error");
			StringAssert.Contains("Active operation: unavailable", GraphicsFailureDiagnostics.GetSnapshot());
			StringAssert.Contains("Latest GL error: later non-texture error", GraphicsFailureDiagnostics.GetSnapshot());
		}

		[Test]
		public void SecondaryCapabilityQueryFailureDoesNotReplaceTheOriginalError()
		{
			failVendor = true;
			Assert.DoesNotThrow(() => OpenGL.WriteGraphicsLog("original GPU failure"));
			StringAssert.Contains("original GPU failure", GraphicsFailureDiagnostics.GetSnapshot());
			StringAssert.Contains("[graphics information incomplete: InvalidOperationException]", GraphicsFailureDiagnostics.GetSnapshot());
		}

		[Test]
		public void LargeLogsKeepTheErrorAndGpuIdentityAndMarkTruncation()
		{
			GraphicsFailureDiagnostics.BeginError("primary error " + new string('x', 100000));
			GraphicsFailureDiagnostics.AppendInformation("Vendor: first vendor\nRenderer: first GPU");
			GraphicsFailureDiagnostics.AppendInformation(new string('e', 100000));
			GraphicsFailureDiagnostics.AppendLog("newest shader diagnostic " + new string('r', 100000));
			var snapshot = GraphicsFailureDiagnostics.GetSnapshot();
			StringAssert.Contains("primary error", snapshot);
			StringAssert.Contains("Vendor: first vendor", snapshot);
			StringAssert.Contains("[graphics log truncated]", snapshot);
			StringAssert.Contains("newest shader diagnostic", snapshot);
			Assert.That(snapshot.Length, Is.LessThanOrEqualTo(GraphicsFailureDiagnostics.MaximumSnapshotCharacters));
			GraphicsFailureDiagnostics.Reset();
			Assert.That(GraphicsFailureDiagnostics.GetSnapshot(), Is.Null);
		}

		[TestCase(OpenGL.GL_INVALID_ENUM)]
		[TestCase(OpenGL.GL_INVALID_VALUE)]
		[TestCase(OpenGL.GL_INVALID_OPERATION)]
		public void RejectedOptionalCopyCanDisableEffectWithoutStoppingGame(int error)
		{
			var calls = 0;
			SetBinding(nameof(OpenGL.glGetError), (OpenGL.GetError)(() => calls++ == 0 ? error : OpenGL.GL_NO_ERROR));
			var guard = new OptionalGraphicsOperation();
			Assert.That(guard.TryRun(() => OpenGL.CheckGLError(optionalOperation: true), 2048, 2048, 64L * 1024 * 1024), Is.False);
			Assert.That(guard.TryRun(() => Assert.Fail("Must not retry disabled effect"), 2048, 2048, 64L * 1024 * 1024), Is.False);
		}

		[TestCase(8192, 8192)]
		[TestCase(int.MaxValue, int.MaxValue)]
		[TestCase(-1, 64)]
		public void OptionalSnapshotBudgetIsCheckedBeforeAllocation(int width, int height)
		{
			var guard = new OptionalGraphicsOperation();
			Assert.That(guard.TryRun(() => Assert.Fail("Must not allocate"), width, height, 64L * 1024 * 1024), Is.False);
		}

		[Test]
		public void OptionalGuardPreservesRealFailuresAndSuccessfulFrames()
		{
			var guard = new OptionalGraphicsOperation();
			Assert.Throws<OutOfMemoryException>(() => guard.TryRun(() => throw new OutOfMemoryException(), 64, 64, 65536));
			Assert.Throws<InvalidOperationException>(() => guard.TryRun(() => throw new InvalidOperationException(), 64, 64, 65536));
			Assert.That(guard.TryRun(() => { }, 64, 64, 65536), Is.True);
			Assert.That(guard.TryRun(() => { }, 64, 64, 65536), Is.True);
		}

		[TestCase(OpenGL.GL_CONTEXT_LOST)]
		[TestCase(OpenGL.GL_INVALID_FRAMEBUFFER_OPERATION)]
		[TestCase(0x1234)]
		public void OptionalCopyCannotHideUnsafeDriverErrors(int error)
		{
			var reads = 0;
			SetBinding(nameof(OpenGL.glGetError), (OpenGL.GetError)(() => reads++ == 0 ? error : OpenGL.GL_NO_ERROR));
			var guard = new OptionalGraphicsOperation();
			Assert.Throws<InvalidOperationException>(() => guard.TryRun(() => OpenGL.CheckGLError(true), 64, 64, 65536));
		}

		[Test]
		public void OptionalCopyCannotHideUndefinedBehaviorOrOutOfMemory()
		{
			var reads = 0;
			var error = OpenGL.GL_INVALID_OPERATION;
			SetBinding(nameof(OpenGL.glGetError), (OpenGL.GetError)(() => reads++ == 0 ? error : OpenGL.GL_NO_ERROR));
			var callback = typeof(OpenGL).GetMethod("DebugMessageHandler", BindingFlags.NonPublic | BindingFlags.Static);
			callback.Invoke(null, new object[] { OpenGL.GL_DEBUG_SOURCE_API, OpenGL.GL_DEBUG_TYPE_UNDEFINED_BEHAVIOR,
				8u, OpenGL.GL_DEBUG_SEVERITY_HIGH, 8, new StringBuilder("undefined"), IntPtr.Zero });
			var guard = new OptionalGraphicsOperation();
			Assert.Throws<InvalidOperationException>(() => guard.TryRun(() => OpenGL.CheckGLError(true), 64, 64, 65536));
			reads = 0;
			error = OpenGL.GL_OUT_OF_MEMORY;
			Assert.Throws<OutOfMemoryException>(() => guard.TryRun(() => OpenGL.CheckGLError(true), 64, 64, 65536));
		}

		[Test]
		public void OptionalCopyCannotRecoverFromAnUndrainedErrorQueue()
		{
			SetBinding(nameof(OpenGL.glGetError), (OpenGL.GetError)(() => OpenGL.GL_INVALID_ENUM));
			var guard = new OptionalGraphicsOperation();
			Assert.Throws<InvalidOperationException>(() => guard.TryRun(() => OpenGL.CheckGLError(true), 64, 64, 65536));
		}

		[Test]
		public void OptionalSnapshotAllowsExactBudgetBoundary()
		{
			var guard = new OptionalGraphicsOperation();
			Assert.That(guard.TryRun(() => { }, 4096, 4096, 64L * 1024 * 1024), Is.True);
		}

		static Delegate ReplaceBinding(string fieldName, string methodName)
		{
			var field = typeof(OpenGL).GetField(fieldName, BindingFlags.Static | BindingFlags.NonPublic);
			var previous = (Delegate)field.GetValue(null);
			field.SetValue(null, Delegate.CreateDelegate(field.FieldType,
				typeof(GraphicsFailureDiagnosticsTest).GetMethod(methodName, BindingFlags.Static | BindingFlags.NonPublic)));
			return previous;
		}

		[Test]
		public void AndroidOnlySkipsProvenBindingsUntilUploadDeletionFailureOrFrameEnd()
		{
			var used = 0;
			var checks = 0;
			var activations = 0;
			var binds = 0;
			var parameters = 0;
			var error = OpenGL.GL_NO_ERROR;
			uint current = 0;
			uint next = 0;
			SetBinding(nameof(OpenGL.glGetError), (OpenGL.GetError)(() =>
			{
				var result = error;
				error = OpenGL.GL_NO_ERROR;
				return result;
			}));
			SetBinding(nameof(OpenGL.glCreateShader), (OpenGL.CreateShader)(_ => 1));
			SetBinding(nameof(OpenGL.glShaderSource), (OpenGL.ShaderSource)((shader, count, code, length) => { }));
			SetBinding(nameof(OpenGL.glCompileShader), (OpenGL.CompileShader)(_ => { }));
			SetBinding(nameof(OpenGL.glGetShaderiv), (OpenGL.GetShaderiv)((uint shader, int name, out int value) => { value = 1; return 0; }));
			SetBinding(nameof(OpenGL.glCreateProgram), (OpenGL.CreateProgram)(() => ++next));
			SetBinding(nameof(OpenGL.glAttachShader), (OpenGL.AttachShader)((program, shader) => { }));
			SetBinding(nameof(OpenGL.glLinkProgram), (OpenGL.LinkProgram)(_ => { }));
			SetBinding(nameof(OpenGL.glGetProgramiv), (OpenGL.GetProgramiv)((uint program, int name, out int value) => value = 1));
			SetBinding(nameof(OpenGL.glGetActiveUniform), (OpenGL.GetActiveUniform)((uint program, int i, int length,
				out int written, out int size, out int type, StringBuilder name) =>
			{
				written = size = 1;
				type = OpenGL.GL_SAMPLER_2D;
				name.Append("T");
			}));
			SetBinding(nameof(OpenGL.glGetUniformLocation), (OpenGL.GetUniformLocation)((program, name) => 0));
			SetBinding(nameof(OpenGL.glUniform1i), (OpenGL.Uniform1i)((location, value) => { }));
			SetBinding(nameof(OpenGL.glUniform2fv), (OpenGL.Uniform2fv)((location, count, value) => { }));
			SetBinding(nameof(OpenGL.glUseProgram), (OpenGL.UseProgram)(id => { current = id; used++; }));
			SetBinding(nameof(OpenGL.glIsTexture), (OpenGL.IsTexture)(id => { checks++; return id != 0; }));
			SetBinding(nameof(OpenGL.glActiveTexture), (OpenGL.ActiveTexture)(slot => activations++));
			var failBind = false;
			SetBinding(nameof(OpenGL.glBindTexture), (OpenGL.BindTexture)((target, texture) =>
			{
				binds++;
				if (failBind)
					error = OpenGL.GL_OUT_OF_MEMORY;
			}));
			SetBinding(nameof(OpenGL.glGenTextures), (OpenGL.GenTextures)((int n, out uint texture) => texture = 42));
			SetBinding(nameof(OpenGL.glDeleteTextures), (OpenGL.DeleteTextures)((int n, ref uint texture) => { }));
			SetBinding(nameof(OpenGL.glTexParameteri), (OpenGL.TexParameteri)((t, name, v) => parameters++));
			SetBinding(nameof(OpenGL.glTexParameterf), (OpenGL.TexParameterf)((t, name, v) => parameters++));
			SetBinding(nameof(OpenGL.glTexImage2D), (OpenGL.TexImage2D)((t, level, format, w, h, border, f, type, data) => { }));

			var state = new AndroidDrawState();
			var shader = new Shader(new TestShaderBindings(), state);
			var other = new Shader(new TestShaderBindings(), state);
			using var first = new Texture(state);
			first.SetEmpty(16, 16);
			shader.SetTexture("T", first);
			state.BeginFrame();
			used = binds = 0;
			for (var i = 0; i < 120; i++)
				shader.PrepareRender();
			TestContext.WriteLine($"120 identical draws: use={used}, isTexture={checks}, active={activations}, bind={binds}");
			Assert.That((used, checks, activations, binds), Is.EqualTo((1, 1, 1, 1)));

			other.SetVec("T", new float[2], 2);
			Assert.That(current, Is.EqualTo(2));
			shader.PrepareRender();
			Assert.That(current, Is.EqualTo(1));
			Assert.That(binds, Is.EqualTo(1));
			first.SetEmpty(16, 16);
			Assert.That(parameters, Is.EqualTo(6));
			first.ScaleFilter = TextureScaleFilter.Linear;
			Assert.That(parameters, Is.EqualTo(8));
			shader.PrepareRender();
			Assert.That(binds, Is.EqualTo(4));
			state.EndFrame();
			state.BeginFrame();
			failBind = true;
			Assert.Throws<OutOfMemoryException>(() => shader.PrepareRender());
			failBind = false;
			shader.PrepareRender();
			Assert.That(binds, Is.EqualTo(6), "A failed bind must never become a cache hit.");

			first.Dispose();
			Assert.That(first.ID, Is.Zero);
			using var recycled = new Texture(state);
			recycled.SetEmpty(16, 16);
			shader.PrepareRender();
			Assert.That(binds, Is.EqualTo(7), "A stale shader slot must not sample a recycled GL name.");
			shader.SetTexture("T", recycled);
			shader.PrepareRender();
			Assert.That(binds, Is.EqualTo(8));
			state.EndFrame();
			shader.PrepareRender();
			shader.PrepareRender();
			Assert.That(binds, Is.EqualTo(10), "No binding reuse while SDL can change contexts.");
		}

		[TestCase(false)]
		[TestCase(true)]
		public void ScreenCanOmitDepthWithoutChangingOtherTargets(bool depth)
		{
			int allocated = 0, attached = 0, freed = 0, color = 0;
			SetBinding(nameof(OpenGL.glGetError), (OpenGL.GetError)(() => OpenGL.GL_NO_ERROR));
			SetBinding(nameof(OpenGL.glGenTextures), (OpenGL.GenTextures)((int n, out uint id) => id = 1));
			SetBinding(nameof(OpenGL.glDeleteTextures), (OpenGL.DeleteTextures)((int n, ref uint id) => { }));
			SetBinding(nameof(OpenGL.glBindTexture), (OpenGL.BindTexture)((target, id) => { }));
			SetBinding(nameof(OpenGL.glTexParameteri), (OpenGL.TexParameteri)((t, name, v) => { }));
			SetBinding(nameof(OpenGL.glTexParameterf), (OpenGL.TexParameterf)((t, name, v) => { }));
			SetBinding(nameof(OpenGL.glTexImage2D), (OpenGL.TexImage2D)((t, l, format, w, h, b, f, type, data) => { }));
			SetBinding(nameof(OpenGL.glGenFramebuffers), (OpenGL.GenFramebuffers)((int n, out uint id) => id = 2));
			SetBinding(nameof(OpenGL.glBindFramebuffer), (OpenGL.BindFramebuffer)((t, id) => { }));
			SetBinding(nameof(OpenGL.glDeleteFramebuffers), (OpenGL.DeleteFramebuffers)((int n, ref uint id) => { }));
			SetBinding(nameof(OpenGL.glFramebufferTexture2D), (OpenGL.FramebufferTexture2D)((t, a, tt, id, l) => color++));
			SetBinding(nameof(OpenGL.glGenRenderbuffers), (OpenGL.GenRenderbuffers)((int n, out uint id) => id = 3));
			SetBinding(nameof(OpenGL.glBindRenderbuffer), (OpenGL.BindRenderbuffer)((t, id) => { }));
			SetBinding(nameof(OpenGL.glRenderbufferStorage), (OpenGL.RenderbufferStorage)((t, f, w, h) => allocated++));
			SetBinding(nameof(OpenGL.glFramebufferRenderbuffer), (OpenGL.FramebufferRenderbuffer)((t, a, rt, id) => attached++));
			SetBinding(nameof(OpenGL.glDeleteRenderbuffers), (OpenGL.DeleteRenderbuffers)((int n, ref uint id) => freed++));
			SetBinding(nameof(OpenGL.glCheckFramebufferStatus), (OpenGL.CheckFramebufferStatus)(_ => OpenGL.GL_FRAMEBUFFER_COMPLETE));
			var buffer = new FrameBuffer(new Primitives.Size(16, 16), new Texture(), default, depth);
			buffer.Dispose();
			buffer.Dispose();
			Assert.That(color, Is.EqualTo(1));
			Assert.That((allocated, attached, freed), Is.EqualTo(depth ? (1, 1, 1) : (0, 0, 0)));
		}

		void SetBinding(string name, Delegate value)
		{
			var property = typeof(OpenGL).GetProperty(name);
			oldProperties.Add(property, property.GetValue(null));
			property.SetValue(null, value);
		}

		sealed class TestShaderBindings : IShaderBindings
		{
			public string VertexShaderName => "test vertex";
			public string VertexShaderCode => "void main() {}";
			public string FragmentShaderName => "test fragment";
			public string FragmentShaderCode => "void main() {}";
			public int Stride => 0;
			public ShaderVertexAttribute[] Attributes => Array.Empty<ShaderVertexAttribute>();
		}

		static IntPtr Text(string value)
		{
			var result = Marshal.StringToHGlobalAnsi(value);
			Strings.Add(result);
			return result;
		}

		static IntPtr GetString(int name)
		{
			if (failVendor)
				throw new InvalidOperationException("secondary capability query failure");
			return Text(name switch
			{
				OpenGL.GL_VENDOR => "test vendor",
				OpenGL.GL_RENDERER => "test GPU",
				OpenGL.GL_VERSION => "OpenGL ES 3.2",
				OpenGL.GL_SHADING_LANGUAGE_VERSION => "GLSL ES 3.20",
				_ => "unavailable"
			});
		}

		static IntPtr GetStringi(int name, uint index) => Text("GL_TEST_EXTENSION_" + index);
		static int GetIntegerv(int name, out int value)
		{
			value = 200;
			return 0;
		}
	}
}

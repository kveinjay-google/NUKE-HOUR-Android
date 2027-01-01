using System;
using System.Collections.Generic;
using System.Threading;
using NUnit.Framework;
using OpenRA.Platforms.Default;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture]
	public class ThreadedGraphicsBackendTest
	{
		sealed class Context : IGraphicsContext
		{
			public int Owner = Environment.CurrentManagedThreadId;
			public int Disposed;
			public readonly List<int> Calls = new();
			public Texture LastTexture;
			public FrameBuffer LastFrameBuffer;
			public Shader LastShader;
			public void Check() => Assert.That(Environment.CurrentManagedThreadId, Is.EqualTo(Owner));
			public string GLVersion { get { Check(); return "fake backend"; } }
			public void Dispose() { Check(); Disposed++; }
			public void Clear() { Check(); Calls.Add(1); }
			public void Present() { Check(); Calls.Add(2); }
			public IVertexBuffer<T> CreateVertexBuffer<T>(int size) where T : struct => throw new NotSupportedException();
			public T[] CreateVertices<T>(int size) where T : struct => new T[size];
			public IIndexBuffer CreateIndexBuffer(uint[] indices) => throw new NotSupportedException();
			public ITexture CreateTexture() { Check(); return LastTexture = new Texture(this); }
			public IFrameBuffer CreateFrameBuffer(Size size) => CreateFrameBuffer(size, Color.Transparent);
			public IFrameBuffer CreateFrameBuffer(Size size, Color color) { Check(); return LastFrameBuffer = new FrameBuffer(this); }
			public IShader CreateShader(IShaderBindings bindings) { Check(); return LastShader = new Shader(this); }
			public void EnableScissor(int x, int y, int width, int height) => Check();
			public void DisableScissor() => Check();
			public void DrawPrimitives(PrimitiveType type, int first, int count) => Check();
			public void DrawElements(int count, int offset) => Check();
			public void EnableDepthBuffer() => Check();
			public void DisableDepthBuffer() => Check();
			public void ClearDepthBuffer() => Check();
			public void SetBlendMode(BlendMode mode) => Check();
			public void SetVSyncEnabled(bool enabled) => Check();
		}

		sealed class Texture : ITexture
		{
			readonly Context owner;
			TextureScaleFilter filter;
			public byte[] Bytes;
			public float[] Floats;
			public int Disposed;
			public Texture(Context owner) { this.owner = owner; owner.Check(); }
			public Size Size { get { owner.Check(); return new Size(1, 1); } }
			public TextureScaleFilter ScaleFilter
			{
				get { owner.Check(); return filter; }
				set { owner.Check(); filter = value; }
			}
			public void SetData(byte[] colors, int width, int height) { owner.Check(); Bytes = (byte[])colors.Clone(); }
			public void SetFloatData(float[] data, int width, int height) { owner.Check(); Floats = (float[])data.Clone(); }
			public void SetDataFromReadBuffer(Rectangle rect) => owner.Check();
			public byte[] GetData() { owner.Check(); return Bytes; }
			public void Dispose() { owner.Check(); Disposed++; }
		}

		sealed class FrameBuffer : IFrameBuffer
		{
			readonly Context owner;
			public readonly Texture InnerTexture;
			public readonly List<string> Calls = new();
			public FrameBuffer(Context owner) { this.owner = owner; owner.Check(); InnerTexture = new Texture(owner); }
			public ITexture Texture { get { owner.Check(); return InnerTexture; } }
			public void Bind() { owner.Check(); Calls.Add("bind"); }
			public void Unbind() { owner.Check(); Calls.Add("unbind"); }
			public void EnableScissor(Rectangle rect) { owner.Check(); Calls.Add("scissor"); }
			public void DisableScissor() { owner.Check(); Calls.Add("unscissor"); }
			public void Dispose() { owner.Check(); Calls.Add("dispose"); InnerTexture.Dispose(); }
		}

		sealed class Shader : IShader
		{
			readonly Context owner;
			public ITexture Texture;
			public float[] Matrix, Vector;
			public Shader(Context owner) { this.owner = owner; owner.Check(); }
			public void Bind() => owner.Check();
			public void PrepareRender() => owner.Check();
			public void SetBool(string name, bool value) => owner.Check();
			public void SetVec(string name, float value) => owner.Check();
			public void SetVec(string name, float x, float y) => owner.Check();
			public void SetVec(string name, float x, float y, float z) => owner.Check();
			public void SetVec(string name, float[] values, int length)
			{
				owner.Check(); Vector = new float[length]; Array.Copy(values, Vector, length);
			}
			public void SetMatrix(string name, float[] values) { owner.Check(); Matrix = (float[])values.Clone(); }
			public void SetTexture(string name, ITexture value) { owner.Check(); Texture = value; }
		}

		[Test, Timeout(5000)]
		public void FrameBufferAndStandaloneTexturesUnwrapOnlyOnTheirOwningWorker()
		{
			Context inner = null;
			using var context = new ThreadedGraphicsContext(() => inner = new Context(), 64, 64);
			var frameBuffer = context.CreateFrameBuffer(new Size(1, 1));
			var texture = frameBuffer.Texture;
			Assert.That(texture, Is.Not.SameAs(inner.LastFrameBuffer.InnerTexture));
			Assert.That(frameBuffer.Texture, Is.SameAs(texture));
			var shader = context.CreateShader(null);
			shader.SetTexture("WorldTexture", texture);
			frameBuffer.Bind();
			frameBuffer.EnableScissor(new Rectangle(0, 0, 1, 1));
			frameBuffer.DisableScissor();
			frameBuffer.Unbind();
			texture.ScaleFilter = TextureScaleFilter.Linear;
			Assert.That(texture.ScaleFilter, Is.EqualTo(TextureScaleFilter.Linear));
			Assert.That(texture.Size, Is.EqualTo(new Size(1, 1)));
			context.Clear();
			Assert.That(inner.LastShader.Texture, Is.SameAs(inner.LastFrameBuffer.InnerTexture));
			var standalone = context.CreateTexture();
			shader.SetTexture("Texture0", standalone);
			shader.PrepareRender(); shader.Bind();
			context.Clear();
			Assert.That(inner.LastShader.Texture, Is.SameAs(inner.LastTexture));
			frameBuffer.Dispose(); standalone.Dispose();
			context.Clear();
			Assert.That(inner.LastFrameBuffer.Calls, Is.EqualTo(new[] { "bind", "scissor", "unscissor", "unbind", "dispose" }));
			Assert.That(inner.LastFrameBuffer.InnerTexture.Disposed, Is.EqualTo(1));
			Assert.That(inner.LastTexture.Disposed, Is.EqualTo(1));
		}

		[Test, Timeout(5000)]
		public void QueuedUniformsAndSmallTextureUploadsSnapshotCallerArrays()
		{
			Context inner = null;
			using var context = new ThreadedGraphicsContext(() => inner = new Context(), 64, 64);
			var shader = context.CreateShader(null);
			var texture = context.CreateTexture();
			using var blocked = new ManualResetEventSlim();
			using var unblock = new ManualResetEventSlim();
			context.Post(() => { blocked.Set(); unblock.Wait(2000); });
			Assert.That(blocked.Wait(1000), Is.True);
			try
			{
				var matrix = new float[16]; matrix[0] = 1; matrix[15] = 2;
				var vector = new[] { 3f, 4f, 5f };
				var bytes = new byte[] { 6, 7, 8, 9 };
				var floats = new[] { 10f, 11f, 12f, 13f };
				shader.SetMatrix("View", matrix);
				shader.SetVec("Scroll", vector, 3);
				texture.SetData(bytes, 1, 1);
				texture.SetFloatData(floats, 1, 1);
				matrix[0] = matrix[15] = 99; vector[0] = 99; bytes[0] = 99; floats[0] = 99;
			}
			finally { unblock.Set(); }
			context.Clear();
			Assert.That(inner.LastShader.Matrix[0], Is.EqualTo(1));
			Assert.That(inner.LastShader.Matrix[15], Is.EqualTo(2));
			Assert.That(inner.LastShader.Vector, Is.EqualTo(new[] { 3f, 4f, 5f }));
			Assert.That(texture.GetData(), Is.EqualTo(new byte[] { 6, 7, 8, 9 }));
			Assert.That(inner.LastTexture.Floats, Is.EqualTo(new[] { 10f, 11f, 12f, 13f }));
			texture.Dispose();
		}

		[Test, Timeout(5000)]
		public void ShaderRejectsTextureFromAnotherWorkerBeforeBackendReceivesIt()
		{
			Context first = null;
			using var context = new ThreadedGraphicsContext(() => first = new Context(), 64, 64);
			using var other = new ThreadedGraphicsContext(() => new Context(), 64, 64);
			var shader = context.CreateShader(null);
			var foreignTexture = other.CreateTexture();
			shader.SetTexture("WorldTexture", foreignTexture);
			Assert.Throws<ArgumentException>(() => context.Clear());
			Assert.That(first.LastShader.Texture, Is.Null);
			foreignTexture.Dispose();
		}

		[Test, Timeout(5000)]
		public void FactoryAndAllWorkAndDisposeUseOneWorkerInFifoOrder()
		{
			Context inner = null;
			var caller = Environment.CurrentManagedThreadId;
			var context = new ThreadedGraphicsContext(() => inner = new Context(), 64, 64);
			Assert.That(inner.Owner, Is.Not.EqualTo(caller));
			Assert.That(context.GLVersion, Is.EqualTo("fake backend"));
			context.Clear(); context.Present(); context.Clear();
			context.Dispose(); context.Dispose();
			Assert.That(inner.Calls, Is.EqualTo(new[] { 1, 2, 1 }));
			Assert.That(inner.Disposed, Is.EqualTo(1));
			Assert.Throws<ObjectDisposedException>(() => context.Clear());
		}

		[Test, Timeout(5000)]
		public void FactoryFailureReturnsToCallerWithoutHanging()
		{
			Assert.Throws<InvalidOperationException>(() => new ThreadedGraphicsContext(
				() => throw new InvalidOperationException("factory failed"), 64, 64));
		}

		[TestCase(-1, 64), TestCase(0, 64), TestCase(int.MaxValue, 64)]
		[TestCase(64, -1), TestCase(64, 0), TestCase(64, int.MaxValue)]
		public void InvalidBatchCapacityFailsBeforeCreatingWorker(int vertices, int indices)
		{
			var created = false;
			Assert.Throws<ArgumentOutOfRangeException>(() => new ThreadedGraphicsContext(
				() => { created = true; return new Context(); }, vertices, indices));
			Assert.That(created, Is.False);
		}

		[Test, Timeout(10000)]
		public void SaturatedQueueTimesOutAndCanDrainWithoutLosingAcceptedWork()
		{
			using var context = new ThreadedGraphicsContext(() => new Context(), 64, 64);
			using var blocked = new ManualResetEventSlim();
			using var unblock = new ManualResetEventSlim();
			var completed = 0;
			context.Post(() => { blocked.Set(); unblock.Wait(8000); });
			Assert.That(blocked.Wait(1000), Is.True);
			try
			{
				for (var i = 0; i < 4096; i++) context.Post(() => completed++);
				Assert.Throws<TimeoutException>(() => context.Post(() => completed++));
				Assert.That(completed, Is.Zero);
			}
			finally { unblock.Set(); }
			context.Clear();
			Assert.That(completed, Is.EqualTo(4096));
		}

		[Test, Timeout(5000)]
		public void PostedFailureStillAllowsShutdownAndReleasesContext()
		{
			Context inner = null;
			var context = new ThreadedGraphicsContext(() => inner = new Context(), 64, 64);
			using var failed = new ManualResetEventSlim();
			context.Post(() => { failed.Set(); throw new InvalidOperationException("draw failed"); });
			Assert.That(failed.Wait(1000), Is.True);
			context.Dispose();
			Assert.That(inner.Disposed, Is.EqualTo(1));
			Assert.That(Assert.Throws<InvalidOperationException>(() => context.Clear()).Message, Is.EqualTo("draw failed"));
		}

		[Test, Timeout(5000)]
		public void InitializationTimeoutDefersHostReleaseUntilWorkerOwnsAndDisposesContext()
		{
			using var unblock = new ManualResetEventSlim();
			using var cleaned = new ManualResetEventSlim();
			Context inner = null;
			var error = Assert.Throws<GraphicsWorkerTimeoutException>(() => new ThreadedGraphicsContext(
				() => { unblock.Wait(2000); return inner = new Context(); }, 64, 64, initializationTimeoutMs: 20));
			error.Context.AfterWorkerStopped(() => { Assert.That(inner.Disposed, Is.EqualTo(1)); cleaned.Set(); });
			Assert.That(cleaned.IsSet, Is.False);
			unblock.Set();
			Assert.That(cleaned.Wait(2000), Is.True);
			error.Context.Dispose();
		}
	}
}

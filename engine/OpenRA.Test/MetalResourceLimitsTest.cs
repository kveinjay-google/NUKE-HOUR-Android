using System;
using System.Runtime.InteropServices;
using NUnit.Framework;
using OpenRA.Platforms.Default;
using OpenRA.Graphics;

namespace OpenRA.Test
{
	[TestFixture]
	public class MetalResourceLimitsTest
	{
		[Test]
		public void EveryRegisteredPipelineAcceptsItsActualEngineBindings()
		{
			var bindings = new IShaderBindings[]
			{
				new CombinedShaderBindings(), new ModelShaderBindings(),
				new RenderPostProcessPassShaderBindings("tint"),
				new RenderPostProcessPassShaderBindings("flash"),
				new RenderPostProcessPassShaderBindings("chronoshift"),
				new RenderPostProcessPassShaderBindings("menufade"),
				new RenderPostProcessPassTexturedShaderBindings("vortex")
			};
			for (var program = 0; program < bindings.Length; program++)
			{
				var shader = new MetalShader(null, bindings[program]);
				Assert.That(shader.Program, Is.EqualTo(program));
				Assert.That(shader.Stride, Is.EqualTo(bindings[program].Stride));
			}
		}

		[Test]
		public void ModelPipelineAcceptsTheActualEngineVertexLayout()
		{
			var bindings = new ModelShaderBindings();
			var shader = new MetalShader(null, bindings);
			Assert.That(shader.Program, Is.EqualTo(1));
			Assert.That(shader.Stride, Is.EqualTo(Marshal.SizeOf<ModelVertex>()));
			Assert.That(shader.Stride, Is.EqualTo(36));
		}

		[Test]
		public void ManagedNativePacketLayoutsMatchTheVersionedAbi()
		{
			Assert.That(Marshal.SizeOf<MetalNative.Error>(), Is.EqualTo(512));
			Assert.That(Marshal.SizeOf<MetalNative.Stats>(), Is.EqualTo(40));
			Assert.That(Marshal.SizeOf<MetalNative.TimingStats>(), Is.EqualTo(88));
			Assert.That(Marshal.SizeOf<MetalNative.DrawPacket>(), Is.EqualTo(664));
		}

		[TestCase(-1, 1, 4)]
		[TestCase(0, 1, 4)]
		[TestCase(1, 0, 4)]
		[TestCase(16385, 1, 4)]
		[TestCase(int.MaxValue, int.MaxValue, 8)]
		[TestCase(16384, 16384, 8)]
		[TestCase(1, 1, 3)]
		public void InvalidTextureSizeIsRejectedBeforeAllocation(int width, int height, int format)
		{
			Assert.Throws<ArgumentOutOfRangeException>(() => MetalResourceLimits.TextureBytes(width, height, format));
		}

		[Test]
		public void NonPowerOfTwoTextureUsesExactRowBytes()
		{
			Assert.That(MetalResourceLimits.TextureBytes(3, 5, 4), Is.EqualTo(60));
			Assert.That(MetalResourceLimits.TextureBytes(3, 5, 8), Is.EqualTo(120));
		}

		[TestCase(-1, 0, 0, 0)]
		[TestCase(0, -1, 0, 0)]
		[TestCase(0, 0, -1, 0)]
		[TestCase(int.MaxValue, 0, 1, 1)]
		[TestCase(0, int.MaxValue, 1, 1)]
		public void InvalidBufferRangesAreRejectedWithoutOverflow(int offset, int start, int length, int count)
		{
			Assert.Throws<ArgumentOutOfRangeException>(() => MetalResourceLimits.ValidateRange(count, count, offset, start, length));
		}

		[Test]
		public void ZeroLengthAndIndependentSourceDestinationRangesAreSupported()
		{
			MetalResourceLimits.ValidateRange(0, 0, 0, 0, 0);
			MetalResourceLimits.ValidateRange(8, 10, 2, 5, 3);
			Assert.Throws<ArgumentOutOfRangeException>(() => MetalResourceLimits.ValidateRange(8, 10, 6, 5, 3));
			Assert.Throws<ArgumentOutOfRangeException>(() => MetalResourceLimits.ValidateRange(8, 10, 2, 8, 3));
		}
	}
}

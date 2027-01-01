using System;

using System.IO;
using System.Net.Sockets;
using NUnit.Framework;
using OpenRA.Network;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class LocalSocketPairTest
	{
		[Test]
		public void LocalTransportExchangesDataAndSignalsPeerClosure()
		{
			if (!OperatingSystem.IsMacOS())
				Assert.Ignore("Darwin socket pair");

			var (client, server) = LocalSocketPair.Create();
			using (client)
			using (server)
			using (var clientStream = LocalSocketPair.OpenStream(client))
			using (var serverStream = LocalSocketPair.OpenStream(server))
			{
				clientStream.WriteAsync(new byte[] { 7 }.AsMemory()).GetAwaiter().GetResult();
				Assert.That(serverStream.ReadByte(), Is.EqualTo(7));
				client.ReceiveTimeout = server.ReceiveTimeout = 2000;
				clientStream.WriteByte(42);
				Assert.That(serverStream.ReadByte(), Is.EqualTo(42));
				serverStream.WriteByte(17);
				Assert.That(clientStream.ReadByte(), Is.EqualTo(17));
				server.Dispose();
				Assert.That(clientStream.ReadByte(), Is.EqualTo(-1));
			}
		}
	}
}

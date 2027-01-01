#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRA.Network;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class LiveReplayConnectionTest
	{
		sealed class TestListener : TcpListener, IDisposable
		{
			public TestListener() : base(IPAddress.Loopback, 0) { }
			void IDisposable.Dispose() => Stop();
		}

		[Test]
		public void ObservationCredentialsStayOutOfHttpUri()
		{
			var endpoint = LiveReplayConnection.ParseLink(new Uri("https://example.com/observe#ticket=secret&epoch=match"), out var ticket, out var epoch);
			Assert.That(endpoint.AbsoluteUri, Is.EqualTo("https://example.com/observe"));
			Assert.That(ticket, Is.EqualTo("secret"));
			Assert.That(epoch, Is.EqualTo("match"));
		}

		[TestCase("http://example.com/observe#ticket=a&epoch=b")]
		[TestCase("https://example.com/observe?ticket=a#ticket=a&epoch=b")]
		[TestCase("https://example.com/observe#ticket=a")]
		[TestCase("https://example.com/observe#ticket=a&ticket=b&epoch=c")]
		[TestCase("https://u:p@example.com/observe#ticket=a&epoch=b")]
		public void RejectsUnsafeObservationLinks(string link)
		{
			Assert.Throws<ArgumentException>(() => LiveReplayConnection.ParseLink(new Uri(link), out _, out _));
		}

		[TestCase("200 OK", "{\"epoch\":\"match\",\"core\":\"core\",\"available\":true,\"started\":true,\"completed\":true,\"nextCursor\":0,\"map\":\"map\",\"records\":[]}", true)]
		[TestCase("200 OK", "{\"epoch\":\"wrong\",\"core\":\"core\"}", false)]
		[TestCase("302 Found", "", false)]
		public async Task PollingUsesBearerOnlyAndFailsClosed(string status, string body, bool success)
		{
			using var listener = new TestListener();
			listener.Start();
			var port = ((IPEndPoint)listener.LocalEndpoint).Port;
			var exchange = Task.Run(async () =>
			{
				using var socket = await listener.AcceptTcpClientAsync();
				using var stream = socket.GetStream();
				var header = new StringBuilder();
				var one = new byte[1];
				while (!header.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
				{
					if (header.Length > 8192 || await stream.ReadAsync(one) == 0) throw new Exception("Invalid request.");
					header.Append((char)one[0]);
				}

				var response = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + "\r\nContent-Length: " + Encoding.UTF8.GetByteCount(body) + "\r\nLocation: http://127.0.0.1:1/should-not-follow\r\nConnection: close\r\n\r\n" + body);
				await stream.WriteAsync(response);
				return header.ToString();
			});
			using var connection = new LiveReplayConnection(new Uri($"http://127.0.0.1:{port}/observe#ticket=secret&epoch=match"), "core", downloadMap: false);
			await connection.Completion.WaitAsync(TimeSpan.FromSeconds(10));
			var request = await exchange.WaitAsync(TimeSpan.FromSeconds(10));
			Assert.That(request.Split('\n')[0], Does.Not.Contain("secret"));
			Assert.That(request, Does.Contain("Authorization: Bearer secret"));
			Assert.That(request, Does.Contain("cursor=0&epoch=match"));
			Assert.That(connection.Completed, Is.EqualTo(success));
			Assert.That(connection.Error == null, Is.EqualTo(success));
			if (connection.Error != null) Assert.That(connection.Error, Does.Not.Contain("secret"));
		}

		static async Task<string> Respond(TcpListener listener, string body, string headers = "")
		{
			using var socket = await listener.AcceptTcpClientAsync();
			using var stream = socket.GetStream();
			var header = new StringBuilder();
			var one = new byte[1];
			while (!header.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
			{
				if (header.Length > 8192 || await stream.ReadAsync(one) == 0) throw new Exception("Invalid request.");
				header.Append((char)one[0]);
			}

			await stream.WriteAsync(Encoding.UTF8.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: " + Encoding.UTF8.GetByteCount(body) + "\r\n" + headers + "Connection: close\r\n\r\n" + body));
			return header.ToString();
		}

		[Test]
		public async Task WaitingLobbyRenewsTicketAndThenFollowsStartedMatch()
		{
			using var listener = new TestListener();
			listener.Start();
			var port = ((IPEndPoint)listener.LocalEndpoint).Port;
			var server = Task.Run(async () =>
			{
				await Respond(listener, "{\"epoch\":\"match\",\"core\":\"core\",\"available\":true,\"started\":false}", "X-Observation-Ticket: renewed\r\n");
				return await Respond(listener, "{\"epoch\":\"match\",\"core\":\"core\",\"available\":true,\"started\":true,\"completed\":true,\"nextCursor\":0,\"map\":\"map\",\"records\":[]}");
			});
			using var connection = new LiveReplayConnection(new Uri($"http://127.0.0.1:{port}/observe#ticket=secret&epoch=match"), "core", false);
			await connection.Completion.WaitAsync(TimeSpan.FromSeconds(10));
			Assert.That(connection.Error, Is.Null);
			Assert.That(await server.WaitAsync(TimeSpan.FromSeconds(10)), Does.Contain("Authorization: Bearer renewed"));
		}

		[TestCase(false)]
		[TestCase(true)]
		public async Task DownloadsAndValidatesMapBeforePublishingArchive(bool corruptHash)
		{
			using var archiveStream = new MemoryStream();
			using (var zip = new ZipArchive(archiveStream, ZipArchiveMode.Create, true))
			{
				using (var yaml = zip.CreateEntry("map.yaml").Open())
					yaml.Write(Encoding.UTF8.GetBytes("MapFormat: 12\nRequiresMod: ra2\nTitle: Test\nAuthor: Test\nTileset: TEMPERATE\nMapSize: 4,4\nBounds: 0,0,4,4\nVisibility: Lobby\nCategories: Conquest\nPlayers:\n\tPlayerReference@Neutral:\n\t\tName: Neutral\n\t\tOwnsWorld: True\n\tPlayerReference@Multi0:\n\t\tName: Multi0\n\t\tPlayable: True\nActors:\n"));
				using var terrain = zip.CreateEntry("map.bin").Open();
				var data = new byte[85]; data[0] = 1; data[1] = 4; data[3] = 4; terrain.Write(data);
			}

			var archive = archiveStream.ToArray();
			var uid = RoomMapArchive.Validate(archive);
			var hash = corruptHash ? new string('0', 64) : RoomMapArchive.Hash(archive);
			using var listener = new TestListener();
			listener.Start();
			var port = ((IPEndPoint)listener.LocalEndpoint).Port;
			var server = Task.Run(async () =>
			{
				await Respond(listener, JsonSerializer.Serialize(new { epoch = "match", core = "core", available = true, started = true, completed = true, nextCursor = 0, map = uid, records = Array.Empty<object>() }));
				return await Respond(listener, JsonSerializer.Serialize(new { epoch = "match", map = uid, sha256 = hash, total = archive.Length, offset = 0, data = Convert.ToBase64String(archive) }));
			});
			using var connection = new LiveReplayConnection(new Uri($"http://127.0.0.1:{port}/observe#ticket=secret&epoch=match"), "core");
			await connection.Completion.WaitAsync(TimeSpan.FromSeconds(10));
			Assert.That(await server.WaitAsync(TimeSpan.FromSeconds(10)), Does.Contain("map_offset=0&epoch=match"));
			Assert.That(connection.Error == null, Is.EqualTo(!corruptHash));
			if (corruptHash) Assert.That(connection.MapArchive, Is.Null);
			else { Assert.That(connection.MapArchive, Is.EqualTo(archive)); Assert.That(connection.MapSha256, Is.EqualTo(hash)); }
		}

		[TestCase(false)]
		[TestCase(true)]
		public async Task InitialSessionStartAndRegularFrameProduceUsableReplay(bool mismatchedMap)
		{
			var session = new Session();
			session.GlobalSettings.Map = new string('a', 40);
			var initial = new OrderPacket(new[] { Order.FromTargetString("SyncInfo", session.Serialize(), true), Order.FromTargetString("StartGame", "", true) }).Serialize(0);
			var regular = new OrderPacket(Array.Empty<Order>()).Serialize(7);
			using var listener = new TestListener();
			listener.Start();
			var port = ((IPEndPoint)listener.LocalEndpoint).Port;
			var server = Task.Run(() => Respond(listener, JsonSerializer.Serialize(new
			{
				epoch = "match", core = "core", available = true, started = true, completed = true, nextCursor = 2,
				map = mismatchedMap ? new string('b', 40) : session.GlobalSettings.Map,
				records = new[] { new { clientId = 0, packet = Convert.ToBase64String(initial) }, new { clientId = 1, packet = Convert.ToBase64String(regular) } }
			})));
			using var connection = new LiveReplayConnection(new Uri($"http://127.0.0.1:{port}/observe#ticket=secret&epoch=match"), "core", false);
			await connection.Completion.WaitAsync(TimeSpan.FromSeconds(10));
			await server.WaitAsync(TimeSpan.FromSeconds(10));
			if (mismatchedMap)
			{
				Assert.That(connection.Error, Is.Not.Null);
				Assert.That(connection.IsValid, Is.False);
				return;
			}

			Assert.That(connection.Error, Is.Null);
			Assert.That(connection.IsValid, Is.True);
			Assert.That(connection.LobbyInfo.GlobalSettings.Map, Is.EqualTo(session.GlobalSettings.Map));
			Assert.That(connection.LatestFrame, Is.EqualTo(7));
			Assert.That(connection.LocalClientId, Is.EqualTo(-1));
		}

		[Test]
		public async Task InstalledMapSkipsArchiveEndpointEvenWithDownloadEnabled()
		{
			var uid = new string('a', 40);
			using var listener = new TestListener();
			listener.Start();
			var port = ((IPEndPoint)listener.LocalEndpoint).Port;
			var server = Task.Run(() => Respond(listener, JsonSerializer.Serialize(new
			{
				epoch = "match", core = "core", available = true, started = true, completed = true,
				nextCursor = 0, map = uid, records = Array.Empty<object>()
			})));
			using var connection = new LiveReplayConnection(new Uri($"http://127.0.0.1:{port}/observe#ticket=secret&epoch=match"), "core", availableMapUids: new[] { uid });
			await connection.Completion.WaitAsync(TimeSpan.FromSeconds(5));
			await server.WaitAsync(TimeSpan.FromSeconds(5));
			Assert.That(connection.Error, Is.Null);
			Assert.That(connection.Completed, Is.True);
			Assert.That(connection.MapArchive, Is.Null);
			Assert.That(listener.Pending(), Is.False, "Installed maps must not request a restricted archive export.");
		}

		[Test]
		public void AllowsLoopbackHttpForOfflineTests()
		{
			Assert.That(LiveReplayConnection.ParseLink(new Uri("http://127.0.0.1/observe#ticket=a&epoch=b"), out _, out _).Scheme, Is.EqualTo("http"));
		}
	}
}

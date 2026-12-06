using NordvikManager.WebRTC;
using SIPSorcery.Net;
using System;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace NordvikManager.Tests.WebRTC
{
    // How fast a large message (a card's HTML and scripts, a picture: base64 in an api-response)
    // reaches a player through SIPSorcery's data channel, as WebRTCPlayerConnection sends it.
    // SIPSorcery 10.0.5 to 10.0.17 carried about 0.15 MB/s here (a 3 MB card took ~20 s to open;
    // 10.0.3 and 10.0.21 take well under a second): this keeps an upgrade from bringing that back.
    public class SipsorceryThroughputTests
    {
        private sealed class ChannelSender : IDataChannelSender
        {
            private readonly RTCDataChannel _channel;
            public ChannelSender(RTCDataChannel channel) => _channel = channel;
            public bool IsOpen => _channel.readyState == RTCDataChannelState.open;
            public ulong BufferedAmount => _channel.bufferedAmount;
            public void Send(string message) => _channel.send(message);
        }

        [Fact]
        public async Task SendMessageToPlayer_ArrivesInUnderFiveSeconds_TwoMegabytesOverSipsorcery()
        {
            var gm = new RTCPeerConnection(new RTCConfiguration());
            var player = new RTCPeerConnection(new RTCConfiguration());
            try
            {
                gm.onicecandidate += c =>
                {
                    if (c != null)
                        player.addIceCandidate(new RTCIceCandidateInit { candidate = c.candidate, sdpMid = c.sdpMid, sdpMLineIndex = c.sdpMLineIndex });
                };
                player.onicecandidate += c =>
                {
                    if (c != null)
                        gm.addIceCandidate(new RTCIceCandidateInit { candidate = c.candidate, sdpMid = c.sdpMid, sdpMLineIndex = c.sdpMLineIndex });
                };

                // The player opens the channel, as the browser does.
                var gmChannel = new TaskCompletionSource<RTCDataChannel>(TaskCreationOptions.RunContinuationsAsynchronously);
                var playerChannel = await player.createDataChannel("game");
                gm.ondatachannel += dc =>
                {
                    dc.onopen += () => gmChannel.TrySetResult(dc);
                    if (dc.readyState == RTCDataChannelState.open)
                        gmChannel.TrySetResult(dc);
                };

                var offer = player.createOffer(null);
                await player.setLocalDescription(offer);
                gm.setRemoteDescription(new RTCSessionDescriptionInit { type = RTCSdpType.offer, sdp = offer.sdp });
                var answer = gm.createAnswer(null);
                await gm.setLocalDescription(answer);
                player.setRemoteDescription(new RTCSessionDescriptionInit { type = RTCSdpType.answer, sdp = answer.sdp });

                var channel = await gmChannel.Task.WaitAsync(TimeSpan.FromSeconds(30));

                var json = new string('A', 2 * 1024 * 1024);
                long expected = Encoding.UTF8.GetByteCount(json); // the chunks' data alone; their envelopes add more
                long received = 0;
                var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                playerChannel.onmessage += (_, _, data) =>
                {
                    if (Interlocked.Add(ref received, data.Length) >= expected)
                        arrived.TrySetResult();
                };

                var connection = new WebRTCPlayerConnection(new ChannelSender(channel));
                var watch = Stopwatch.StartNew();
                Assert.True(await connection.SendMessageToPlayer(json));
                await arrived.Task.WaitAsync(TimeSpan.FromSeconds(60));
                watch.Stop();

                Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5),
                    $"2 MB took {watch.ElapsedMilliseconds} ms to reach the player over loopback");
            }
            finally
            {
                gm.close();
                player.close();
            }
        }
    }
}

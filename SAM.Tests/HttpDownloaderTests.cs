using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SAM.Core.Net;
using Xunit;

namespace SAM.Tests
{
    /// <summary>
    /// Exercises TryGetBytesAsync's transient/permanent classification against a minimal,
    /// hand-rolled HTTP responder on a loopback socket.
    /// </summary>
    /// <remarks>
    /// A raw <see cref="TcpListener"/> rather than <see cref="HttpListener"/>: the latter needs
    /// a URL ACL reservation or elevation for its prefix on Windows, which a plain loopback TCP
    /// socket on an OS-assigned port does not.
    /// </remarks>
    [Collection(TimingCollection.Name)]
    [Trait(TestCategory.Name, TestCategory.Integration)]
    public class HttpDownloaderTests
    {
        private static Uri StartOneShotServer(int statusCode, string reason, string body = "")
        {
            TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;

            _ = Task.Run(async () =>
            {
                try
                {
                    using var client = await listener.AcceptTcpClientAsync().ConfigureAwait(false);
                    using var stream = client.GetStream();

                    var buffer = new byte[8192];
                    var received = "";
                    while (received.Contains("\r\n\r\n") == false)
                    {
                        var read = await stream.ReadAsync(buffer).ConfigureAwait(false);
                        if (read <= 0)
                        {
                            return;
                        }
                        received += Encoding.ASCII.GetString(buffer, 0, read);
                    }

                    var bodyBytes = Encoding.UTF8.GetBytes(body ?? "");
                    var header = $"HTTP/1.1 {statusCode} {reason}\r\nContent-Length: {bodyBytes.Length}\r\nConnection: close\r\n\r\n";
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(header)).ConfigureAwait(false);
                    await stream.WriteAsync(bodyBytes).ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // The test asserts on TryGetBytesAsync's own outcome; a torn-down
                    // connection here has nothing left to report to.
                }
                finally
                {
                    listener.Stop();
                }
            });

            return new Uri($"http://127.0.0.1:{port}/");
        }

        [Fact]
        public async Task NotFoundIsClassifiedAsPermanent()
        {
            var uri = StartOneShotServer(404, "Not Found");

            var result = await HttpDownloader.TryGetBytesAsync(uri, CancellationToken.None);

            Assert.Null(result.Data);
            Assert.False(result.IsTransientFailure);
        }

        [Fact]
        public async Task ServerErrorIsClassifiedAsTransient()
        {
            var uri = StartOneShotServer(503, "Service Unavailable");

            var result = await HttpDownloader.TryGetBytesAsync(uri, CancellationToken.None);

            Assert.Null(result.Data);
            Assert.True(result.IsTransientFailure);
        }

        [Fact]
        public async Task SuccessReturnsTheBodyAndIsNotAFailureOfEitherKind()
        {
            const string payload = "hello from the loopback server";
            var uri = StartOneShotServer(200, "OK", payload);

            var result = await HttpDownloader.TryGetBytesAsync(uri, CancellationToken.None);

            Assert.NotNull(result.Data);
            Assert.Equal(payload, Encoding.UTF8.GetString(result.Data));
            Assert.False(result.IsTransientFailure);
        }

        [Fact]
        public async Task GenuineCancellationPropagatesRatherThanBeingSwallowedAsTransient()
        {
            using CancellationTokenSource cts = new();
            cts.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => HttpDownloader.TryGetBytesAsync(new Uri("http://127.0.0.1:1/unreachable"), cts.Token));
        }

        [Fact]
        public async Task NullUriIsPermanentWithoutAttemptingAnyRequest()
        {
            var result = await HttpDownloader.TryGetBytesAsync(null, CancellationToken.None);

            Assert.Null(result.Data);
            Assert.False(result.IsTransientFailure);
        }

        /// <summary>
        /// A loopback responder that reads the request headers and then hands the raw stream to
        /// <paramref name="respond"/>, for responses the one-shot server above cannot shape: a
        /// chunked body, a body that stalls part-way through.
        /// </summary>
        private static Uri StartServer(Func<NetworkStream, Task> respond)
        {
            TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;

            _ = Task.Run(async () =>
            {
                try
                {
                    using var client = await listener.AcceptTcpClientAsync().ConfigureAwait(false);
                    using var stream = client.GetStream();

                    var buffer = new byte[8192];
                    var received = "";
                    while (received.Contains("\r\n\r\n") == false)
                    {
                        var read = await stream.ReadAsync(buffer).ConfigureAwait(false);
                        if (read <= 0)
                        {
                            return;
                        }
                        received += Encoding.ASCII.GetString(buffer, 0, read);
                    }

                    await respond(stream).ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // The client giving up on a stalled response tears the connection down
                    // under this; that is the outcome being tested, not a failure.
                }
                finally
                {
                    listener.Stop();
                }
            });

            return new Uri($"http://127.0.0.1:{port}/");
        }

        private static Task WriteAsciiAsync(NetworkStream stream, string text) =>
            stream.WriteAsync(Encoding.ASCII.GetBytes(text)).AsTask();

        [Fact]
        public async Task ABodyExactlyAtTheLimitIsAccepted()
        {
            var payload = new string('x', 1024);
            var uri = StartOneShotServer(200, "OK", payload);

            var result = await HttpDownloader.TryGetBytesAsync(uri, 1024, TimeSpan.FromSeconds(30), CancellationToken.None);

            Assert.NotNull(result.Data);
            Assert.Equal(1024, result.Data.Length);
        }

        /// <summary>
        /// A body the server itself declares too large is refused before any of it is read, and
        /// refused for good: asking again will not make it smaller.
        /// </summary>
        [Fact]
        public async Task ABodyAdvertisedOverTheLimitIsAPermanentFailure()
        {
            var uri = StartOneShotServer(200, "OK", new string('x', 4096));

            var result = await HttpDownloader.TryGetBytesAsync(uri, 1024, TimeSpan.FromSeconds(30), CancellationToken.None);

            Assert.Null(result.Data);
            Assert.False(result.IsTransientFailure);
        }

        /// <summary>
        /// A chunked response carries no length up front, which is exactly the case where
        /// buffering the whole body first -- what ReadAsByteArrayAsync did -- let a server decide
        /// how much memory a 32-bit process would spend on it.
        /// </summary>
        [Fact]
        public async Task AChunkedBodyThatGrowsPastTheLimitIsCutOffAndRefused()
        {
            var uri = StartServer(async stream =>
            {
                await WriteAsciiAsync(stream, "HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\nConnection: close\r\n\r\n");
                var chunk = new string('y', 1000);
                for (var i = 0; i < 8; i++)
                {
                    await WriteAsciiAsync(stream, $"{chunk.Length:X}\r\n{chunk}\r\n");
                }
                await WriteAsciiAsync(stream, "0\r\n\r\n");
            });

            var result = await HttpDownloader.TryGetBytesAsync(uri, 4096, TimeSpan.FromSeconds(30), CancellationToken.None);

            Assert.Null(result.Data);
            Assert.False(result.IsTransientFailure);
        }

        [Fact]
        public async Task AChunkedBodyWithinTheLimitIsReassembledWhole()
        {
            var uri = StartServer(async stream =>
            {
                await WriteAsciiAsync(stream, "HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\nConnection: close\r\n\r\n");
                await WriteAsciiAsync(stream, "5\r\nhello\r\n6\r\n world\r\n0\r\n\r\n");
            });

            var result = await HttpDownloader.TryGetBytesAsync(uri, 4096, TimeSpan.FromSeconds(30), CancellationToken.None);

            Assert.Equal("hello world", Encoding.ASCII.GetString(result.Data));
        }

        /// <summary>
        /// Headers, a little of the body, then nothing. HttpClient's own timeout stops covering a
        /// streamed response once the headers are in, and the body read took no token, so this
        /// used to hang for as long as the server kept the connection open -- holding the
        /// network slot the download was using the whole time.
        /// </summary>
        [Fact]
        public async Task ABodyThatStallsPartWayThroughTimesOutAsATransientFailure()
        {
            using var release = new SemaphoreSlim(0);
            var uri = StartServer(async stream =>
            {
                await WriteAsciiAsync(stream, "HTTP/1.1 200 OK\r\nContent-Length: 100\r\nConnection: close\r\n\r\n0123456789");
                await release.WaitAsync(TimeSpan.FromSeconds(30));
            });

            var watch = System.Diagnostics.Stopwatch.StartNew();
            var result = await HttpDownloader.TryGetBytesAsync(uri, 4096, TimeSpan.FromMilliseconds(500), CancellationToken.None);
            watch.Stop();
            release.Release();

            Assert.Null(result.Data);
            Assert.True(result.IsTransientFailure);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(15), $"Took {watch.Elapsed} to give up on a stalled body.");
        }

        /// <summary>
        /// The idle deadline restarts with every chunk, so a slow download that keeps making
        /// progress completes even when it takes longer in total than the deadline itself.
        /// </summary>
        /// <remarks>
        /// Each gap is a small fraction of the deadline, and the download still outlasts the
        /// deadline, which the test checks: one that finished sooner would prove nothing. A busy CI
        /// runner can hold every thread of the test up for seconds, and a hold-up counts against
        /// the gap it falls in: 150 ms gaps under a 1 s deadline once failed that way, and 100 ms
        /// gaps under 3 s later failed after a hold-up of more than 2.9 s. So the server notes when
        /// each part actually went out. A failed download in which some gap, or the wait from the
        /// last part to the failure, grew past half the deadline did not test the premise, and that
        /// run is repeated, up to three runs. A download that fails while every gap stayed short
        /// fails the test at once.
        /// </remarks>
        [Fact]
        public async Task ASlowButSteadyBodyIsNotMistakenForAStalledOne()
        {
            const int runs = 3;
            var deadline = TimeSpan.FromSeconds(3);
            var premise = deadline / 2;
            var body = new StringBuilder();
            for (var i = 0; i < 40; i++)
            {
                body.Append((i % 10).ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            var expected = body.ToString();

            for (var run = 1; ; run++)
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                ConcurrentQueue<TimeSpan> sent = new();
                var uri = StartServer(async stream =>
                {
                    sent.Enqueue(clock.Elapsed);
                    await WriteAsciiAsync(
                        stream,
                        "HTTP/1.1 200 OK\r\nContent-Length: "
                        + expected.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "\r\nConnection: close\r\n\r\n");
                    sent.Enqueue(clock.Elapsed);
                    for (var i = 0; i < expected.Length; i++)
                    {
                        await Task.Delay(100);
                        await WriteAsciiAsync(stream, expected.Substring(i, 1));
                        await stream.FlushAsync();
                        sent.Enqueue(clock.Elapsed);
                    }
                });

                var start = clock.Elapsed;
                var result = await HttpDownloader.TryGetBytesAsync(uri, 4096, deadline, CancellationToken.None);
                var end = clock.Elapsed;
                var marks = sent.ToArray();

                if (result.Data != null)
                {
                    Assert.Equal(expected, Encoding.ASCII.GetString(result.Data));
                    Assert.True(end - start > deadline, $"The download took {end - start}, no longer than its {deadline} deadline.");
                    return;
                }

                var longestGap = LongestGap(start, marks, end);
                Assert.True(
                    longestGap > premise,
                    $"The download failed after {end - start} (transient: {result.IsTransientFailure}), "
                    + $"although no gap in it was longer than {longestGap}.");
                Assert.True(
                    run < runs,
                    $"The runner stalled in all {runs} runs, the last time for {longestGap}: the premise of "
                    + $"gaps well inside the {deadline} deadline never held.");
            }
        }

        /// <summary>
        /// The longest wait in a download: from its start to the first part sent, between parts,
        /// and from the last part sent to the end.
        /// </summary>
        private static TimeSpan LongestGap(TimeSpan start, TimeSpan[] sent, TimeSpan end)
        {
            var longest = TimeSpan.Zero;
            var previous = start;
            foreach (var mark in sent)
            {
                longest = mark - previous > longest ? mark - previous : longest;
                previous = mark;
            }

            return end - previous > longest ? end - previous : longest;
        }

        [Fact]
        public async Task CancellationDuringTheBodyPropagatesRatherThanBeingSwallowed()
        {
            using var release = new SemaphoreSlim(0);
            var uri = StartServer(async stream =>
            {
                await WriteAsciiAsync(stream, "HTTP/1.1 200 OK\r\nContent-Length: 100\r\nConnection: close\r\n\r\n01234");
                await release.WaitAsync(TimeSpan.FromSeconds(30));
            });

            using CancellationTokenSource cts = new(TimeSpan.FromMilliseconds(300));

            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => HttpDownloader.TryGetBytesAsync(uri, 4096, TimeSpan.FromSeconds(30), cts.Token));
            release.Release();
        }

        /// <summary>
        /// "Try" means it: an address the HTTP stack will not even send used to escape as an
        /// InvalidOperationException, straight past a caller that only expected a result.
        /// </summary>
        [Fact]
        public async Task ARelativeAddressIsAPermanentFailureRatherThanAnException()
        {
            var result = await HttpDownloader.TryGetBytesAsync(new Uri("images/capsule.jpg", UriKind.Relative), CancellationToken.None);

            Assert.Null(result.Data);
            Assert.False(result.IsTransientFailure);
        }

        [Fact]
        public async Task AnUnsupportedSchemeIsAFailureRatherThanAnException()
        {
            var result = await HttpDownloader.TryGetBytesAsync(new Uri("ftp://127.0.0.1/file.bin"), CancellationToken.None);

            Assert.Null(result.Data);
        }
    }
}

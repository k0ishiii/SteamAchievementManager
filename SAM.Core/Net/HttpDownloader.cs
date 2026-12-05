/* Copyright (c) 2024 Rick (rick 'at' gibbed 'dot' us)
 *
 * This software is provided 'as-is', without any express or implied
 * warranty. In no event will the authors be held liable for any damages
 * arising from the use of this software.
 *
 * Permission is granted to anyone to use this software for any purpose,
 * including commercial applications, and to alter it and redistribute it
 * freely, subject to the following restrictions:
 *
 * 1. The origin of this software must not be misrepresented; you must not
 *    claim that you wrote the original software. If you use this software
 *    in a product, an acknowledgment in the product documentation would
 *    be appreciated but is not required.
 *
 * 2. Altered source versions must be plainly marked as such, and must not
 *    be misrepresented as being the original software.
 *
 * 3. This notice may not be removed or altered from any source
 *    distribution.
 */

using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using static SAM.Core.InvariantShorthand;

namespace SAM.Core.Net
{
    /// <summary>
    /// The single <see cref="HttpClient"/> used by the whole application.
    /// </summary>
    /// <remarks>
    /// One long-lived client is deliberate: a client per request leaks sockets in TIME_WAIT
    /// and re-pays connection setup on every icon. The instance is created once and disposed
    /// once, on the way out of <c>Main</c>.
    /// </remarks>
    public static class HttpDownloader
    {
        private const int _MaximumConnectionsPerServer = 16;

        /// <summary>
        /// The largest response body this will accept. Nothing SAM downloads comes close -- a
        /// capsule or an avatar is kilobytes, the game list a few megabytes -- and it matches the
        /// largest entry the disk cache will store, so anything bigger could never have been
        /// kept anyway. It exists so a misbehaving or hostile server cannot make a 32-bit process
        /// buffer a body of whatever size it likes.
        /// </summary>
        internal const int MaximumResponseLength = 32 * 1024 * 1024;

        private const int _ReadChunkLength = 81920;

        /// <summary>
        /// Derived from the assembly rather than written out again. The literal it replaces had
        /// fallen a whole major version behind what the project was shipping, because a
        /// hand-copied version only stays right until someone forgets it; taking it from the
        /// build means it cannot drift.
        /// </summary>
        private static readonly string _UserAgent = "SteamAchievementManager/" + GetProductVersion();

        private static string GetProductVersion()
        {
            var version = typeof(HttpDownloader).Assembly.GetName().Version;
            return version == null ? "unknown" : _($"{version.Major}.{version.Minor}");
        }

        private static readonly TimeSpan _RequestTimeout = TimeSpan.FromSeconds(30);
        private static readonly object _Lock = new();

        private static HttpClient _Client;

        public static HttpClient Client
        {
            get
            {
                lock (_Lock)
                {
                    return _Client ??= Create();
                }
            }
        }

        private static HttpClient Create()
        {
            // MaxConnectionsPerServer below is the whole of it. There used to be a
            // ServicePointManager.DefaultConnectionLimit assignment here, carried over from a
            // .NET Framework idiom along with a comment describing that framework -- but this
            // project targets modern .NET, where HttpClient runs on SocketsHttpHandler and never
            // consults ServicePointManager, so the assignment did nothing and the comment
            // explained behaviour the application did not have.
            HttpClientHandler handler = new()
            {
                AllowAutoRedirect = true,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
                MaxConnectionsPerServer = _MaximumConnectionsPerServer,
            };

            HttpClient client = new(handler, disposeHandler: true)
            {
                Timeout = _RequestTimeout,
            };
            client.DefaultRequestHeaders.UserAgent.ParseAdd(_UserAgent);
            return client;
        }

        /// <summary>
        /// Downloads a resource. <see cref="DownloadResult.Data"/> is <see langword="null"/>
        /// for anything that is not a usable payload, with
        /// <see cref="DownloadResult.IsTransientFailure"/> saying whether the failure is worth
        /// trying again later (a timeout, a DNS or transport failure, a server error) or is
        /// as good as permanent (a 404: retrying will not make the resource exist).
        /// </summary>
        /// <remarks>
        /// Never throws for anything but the caller's own cancellation: a body over
        /// <see cref="MaximumResponseLength"/> is a permanent failure, and so is an address the
        /// HTTP stack refuses outright.
        /// </remarks>
        public static Task<DownloadResult> TryGetBytesAsync(Uri uri, CancellationToken cancellationToken)
        {
            return TryGetBytesAsync(uri, MaximumResponseLength, _RequestTimeout, cancellationToken);
        }

        /// <summary>
        /// <see cref="TryGetBytesAsync(Uri, CancellationToken)"/> with its two limits exposed,
        /// so tests can exercise them without transferring megabytes or waiting half a minute.
        /// </summary>
        /// <param name="idleTimeout">
        /// How long the exchange may go without making progress: until the headers arrive, and
        /// then between one chunk of the body and the next.
        /// </param>
        internal static async Task<DownloadResult> TryGetBytesAsync(
            Uri uri,
            int maximumLength,
            TimeSpan idleTimeout,
            CancellationToken cancellationToken)
        {
            if (uri == null)
            {
                return DownloadResult.Permanent;
            }

            // HttpClient.Timeout stops applying the moment the headers arrive when a response is
            // streamed, and the body read this replaces took no token at all -- so a server that
            // sent headers and then stalled held the download, and the network slot waiting on
            // it, open for the rest of the session, shutdown included. This deadline covers the
            // body too, and is pushed back each time a chunk arrives, so a slow but steady
            // download still completes while a stalled one gives up.
            using CancellationTokenSource idle = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            idle.CancelAfter(idleTimeout);

            try
            {
                using (HttpRequestMessage request = new(HttpMethod.Get, uri))
                using (var response = await Client
                    .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, idle.Token)
                    .ConfigureAwait(false))
                {
                    if (response.IsSuccessStatusCode == false)
                    {
                        // A 404 means the resource does not exist; nothing about trying again
                        // changes that. Anything else -- rate limiting, a server-side error --
                        // is the server's problem this moment, not a verdict on the asset.
                        return response.StatusCode == HttpStatusCode.NotFound
                            ? DownloadResult.Permanent
                            : DownloadResult.Transient;
                    }

                    // A body the server itself says is too large is refused before a byte of it
                    // is read. It is not the only check -- a compressed or chunked response
                    // advertises no usable length -- which is what the bounded read is for.
                    if (response.Content.Headers.ContentLength > maximumLength)
                    {
                        return DownloadResult.Permanent;
                    }

                    var data = await ReadBoundedAsync(response.Content, maximumLength, idle, idleTimeout)
                        .ConfigureAwait(false);
                    return data == null
                        ? DownloadResult.Permanent
                        : new DownloadResult(data, isTransientFailure: false);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested == true)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                // The idle deadline, or HttpClient's own timeout, surfaced as a cancellation.
                return DownloadResult.Transient;
            }
            catch (HttpRequestException)
            {
                return DownloadResult.Transient;
            }
            catch (IOException)
            {
                return DownloadResult.Transient;
            }
            catch (ObjectDisposedException)
            {
                // Shutdown raced with an in-flight request -- not a real signal either way,
                // but "transient" is the safe side to default to.
                return DownloadResult.Transient;
            }
            catch (InvalidOperationException)
            {
                // An address HttpClient will not send at all -- relative, say. Asking again
                // will not change its mind. (Ordered after ObjectDisposedException, which
                // derives from this and means something else entirely.)
                return DownloadResult.Permanent;
            }
            catch (NotSupportedException)
            {
                // A scheme the handler does not speak.
                return DownloadResult.Permanent;
            }
        }

        /// <summary>
        /// Reads a response body, giving up -- with <see langword="null"/> -- the moment it grows
        /// past <paramref name="maximumLength"/>, rather than buffering it whole first and only
        /// then finding out how large it was.
        /// </summary>
        private static async Task<byte[]> ReadBoundedAsync(
            HttpContent content,
            int maximumLength,
            CancellationTokenSource idle,
            TimeSpan idleTimeout)
        {
            var advertised = content.Headers.ContentLength;

            using var body = await content.ReadAsStreamAsync(idle.Token).ConfigureAwait(false);
            using MemoryStream buffer = advertised > 0 ? new((int)advertised.Value) : new();

            var chunk = new byte[_ReadChunkLength];
            while (true)
            {
                var read = await body.ReadAsync(chunk, idle.Token).ConfigureAwait(false);
                if (read == 0)
                {
                    return buffer.ToArray();
                }

                if (buffer.Length + read > maximumLength)
                {
                    return null;
                }

                buffer.Write(chunk, 0, read);

                // Progress: the stall deadline starts over from here.
                idle.CancelAfter(idleTimeout);
            }
        }

        public readonly struct DownloadResult
        {
            public static readonly DownloadResult Permanent = new(null, isTransientFailure: false);
            public static readonly DownloadResult Transient = new(null, isTransientFailure: true);

            public readonly byte[] Data;
            public readonly bool IsTransientFailure;

            public DownloadResult(byte[] data, bool isTransientFailure)
            {
                this.Data = data;
                this.IsTransientFailure = isTransientFailure;
            }
        }

        /// <summary>
        /// Releases the shared client. Call once, after the message loop has ended.
        /// </summary>
        public static void Shutdown()
        {
            HttpClient client;
            lock (_Lock)
            {
                client = _Client;
                _Client = null;
            }
            client?.Dispose();
        }
    }
}

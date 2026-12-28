namespace Legacy.OpenTelemetry.Tests.Infrastructure
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Net;
    using System.Net.Http;
    using System.Net.Sockets;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;

    internal sealed class RecordingHandler : HttpMessageHandler
    {
        private readonly Queue<Func<HttpResponseMessage>> responses = new Queue<Func<HttpResponseMessage>>();

        public int CallCount { get; private set; }

        public Uri RequestUri { get; private set; }

        public string ContentType { get; private set; }

        public string Body { get; private set; }

        public void Enqueue(HttpStatusCode statusCode)
        {
            this.responses.Enqueue(() => new HttpResponseMessage(statusCode));
        }

        public void EnqueueException(Exception exception)
        {
            this.responses.Enqueue(() => throw exception);
        }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            this.CallCount++;
            this.RequestUri = request.RequestUri;
            this.ContentType = request.Content?.Headers.ContentType?.MediaType;
            this.Body = request.Content == null ? null : await request.Content.ReadAsStringAsync().ConfigureAwait(false);
            return this.responses.Count == 0
                ? new HttpResponseMessage(HttpStatusCode.OK)
                : this.responses.Dequeue()();
        }
    }

    internal sealed class SingleClientFactory : IHttpClientFactory
    {
        private readonly HttpClient client;

        public SingleClientFactory(HttpClient client)
        {
            this.client = client;
        }

        public string LastName { get; private set; }

        public HttpClient CreateClient(string name)
        {
            this.LastName = name;
            return this.client;
        }
    }

    internal sealed class LoopbackHttpServer : IDisposable
    {
        private readonly TcpListener listener;

        public LoopbackHttpServer()
        {
            this.listener = new TcpListener(IPAddress.Loopback, 0);
            this.listener.Start();
            var endpoint = (IPEndPoint)this.listener.LocalEndpoint;
            this.BaseAddress = new Uri($"http://127.0.0.1:{endpoint.Port}/");
        }

        public Uri BaseAddress { get; }

        public async Task<ReceivedRequest> ReceiveAndRespondAsync(HttpStatusCode statusCode = HttpStatusCode.OK)
        {
            using (var client = await this.listener.AcceptTcpClientAsync().ConfigureAwait(false))
            using (var stream = client.GetStream())
            {
                var headerBytes = new List<byte>();
                var tail = new Queue<byte>();
                while (true)
                {
                    var value = await ReadByteAsync(stream).ConfigureAwait(false);
                    if (value < 0)
                    {
                        throw new EndOfStreamException("HTTP headers ended unexpectedly.");
                    }

                    var current = (byte)value;
                    headerBytes.Add(current);
                    tail.Enqueue(current);
                    while (tail.Count > 4)
                    {
                        tail.Dequeue();
                    }

                    if (tail.Count == 4 && string.Equals(
                        Encoding.ASCII.GetString(tail.ToArray()),
                        "\r\n\r\n",
                        StringComparison.Ordinal))
                    {
                        break;
                    }
                }

                var headerText = Encoding.ASCII.GetString(headerBytes.ToArray());
                var lines = headerText.Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
                var requestLine = lines[0].Split(' ');
                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (var i = 1; i < lines.Length; i++)
                {
                    var separator = lines[i].IndexOf(':');
                    if (separator > 0)
                    {
                        headers[lines[i].Substring(0, separator).Trim()] = lines[i].Substring(separator + 1).Trim();
                    }
                }

                var contentLength = headers.TryGetValue("Content-Length", out var lengthText)
                    ? int.Parse(lengthText)
                    : 0;
                var bodyBytes = new byte[contentLength];
                var offset = 0;
                while (offset < bodyBytes.Length)
                {
                    var read = await stream.ReadAsync(bodyBytes, offset, bodyBytes.Length - offset).ConfigureAwait(false);
                    if (read == 0)
                    {
                        throw new EndOfStreamException("HTTP body ended unexpectedly.");
                    }

                    offset += read;
                }

                var reason = statusCode == HttpStatusCode.OK ? "OK" : "Error";
                var response = Encoding.ASCII.GetBytes(
                    $"HTTP/1.1 {(int)statusCode} {reason}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(response, 0, response.Length).ConfigureAwait(false);

                return new ReceivedRequest(
                    requestLine[0],
                    requestLine[1],
                    headers,
                    Encoding.UTF8.GetString(bodyBytes));
            }
        }

        public void Dispose()
        {
            this.listener.Stop();
        }

        private static async Task<int> ReadByteAsync(Stream stream)
        {
            var buffer = new byte[1];
            var read = await stream.ReadAsync(buffer, 0, 1).ConfigureAwait(false);
            return read == 0 ? -1 : buffer[0];
        }
    }

    internal sealed class ReceivedRequest
    {
        public ReceivedRequest(string method, string path, IDictionary<string, string> headers, string body)
        {
            this.Method = method;
            this.Path = path;
            this.Headers = headers;
            this.Body = body;
        }

        public string Method { get; }

        public string Path { get; }

        public IDictionary<string, string> Headers { get; }

        public string Body { get; }
    }
}

using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using PrivacyGuard.Connectors;
using PrivacyGuard.DTOs;
using PrivacyGuard.Helpers;
using PrivacyGuard.Interfaces.Services;

namespace PrivacyGuard.Services
{
    /// <summary>
    /// HTTP side of API Bridge. Uses the named client "ApiBridge" (no redirects, 30 s timeout) and checks the host with
    /// <see cref="ConnectorNetworkGuard"/> before every call, so a stored URL can never be used to reach Kavach's own network.
    /// </summary>
    public sealed class ApiBridgeClient : IApiBridgeClient
    {
        public const string HttpClientName = "ApiBridge";
        private const int MaxAnswerBytes = 25 * 1024 * 1024;
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

        private readonly IHttpClientFactory _httpClients;
        private readonly ConnectorNetworkGuard _networkGuard;

        public ApiBridgeClient(IHttpClientFactory httpClients, ConnectorNetworkGuard networkGuard)
        {
            _httpClients = httpClients;
            _networkGuard = networkGuard;
        }

        public async Task<ApiBridgeCallResult> SendAsync(string endpointUrl, byte[] secret, ApiBridgeOutboundRequest request,
            CancellationToken cancellationToken)
        {
            if (!Uri.TryCreate(endpointUrl, UriKind.Absolute, out var uri))
                return new ApiBridgeCallResult(null, null, "The API Bridge endpoint address is not valid.", Transient: false);

            try
            {
                await _networkGuard.EnsureAllowedAsync(uri.Host, cancellationToken);
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                return new ApiBridgeCallResult(null, null, ex.Message, Transient: false);
            }

            var body = JsonSerializer.SerializeToUtf8Bytes(request, Json);
            var timestamp = WebhookSignature.Now();

            using var message = new HttpRequestMessage(HttpMethod.Post, uri) { Content = new ByteArrayContent(body) };
            message.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            message.Headers.Add(WebhookSignature.TimestampHeader, timestamp);
            message.Headers.Add(WebhookSignature.SignatureHeader, WebhookSignature.Sign(secret, timestamp, body));
            message.Headers.Add("X-Kavach-Request-Id", request.RequestId.ToString());

            HttpResponseMessage response;
            try
            {
                response = await _httpClients.CreateClient(HttpClientName)
                    .SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return new ApiBridgeCallResult(null, null, "The source system did not answer in time.", Transient: true);
            }
            catch (HttpRequestException ex)
            {
                return new ApiBridgeCallResult(null, null, "Could not reach the source system: " + ex.Message, Transient: true);
            }

            using (response)
            {
                var status = (int)response.StatusCode;
                ApiBridgeResultPayload? payload = null;

                if (response.Content.Headers.ContentLength is > MaxAnswerBytes)
                    return new ApiBridgeCallResult(status, null, "The source system's answer is too large.", Transient: false);

                var text = await response.Content.ReadAsStringAsync(cancellationToken);
                if (text.Length > MaxAnswerBytes)
                    return new ApiBridgeCallResult(status, null, "The source system's answer is too large.", Transient: false);

                if (!string.IsNullOrWhiteSpace(text))
                {
                    try { payload = JsonSerializer.Deserialize<ApiBridgeResultPayload>(text, Json); }
                    catch (JsonException) { payload = null; }
                }

                if (response.IsSuccessStatusCode)
                    return new ApiBridgeCallResult(status, payload, null, Transient: false);

                // 408 / 429 / 5xx: try again later. Other 4xx: a setup problem that retrying cannot fix.
                var transient = response.StatusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests || status >= 500;
                var reason = payload?.Message ?? response.ReasonPhrase ?? "error";
                return new ApiBridgeCallResult(status, payload, $"The source system answered {status} ({Shorten(reason)}).", transient);
            }
        }

        private static string Shorten(string value) => value.Length <= 200 ? value : value[..200];
    }
}

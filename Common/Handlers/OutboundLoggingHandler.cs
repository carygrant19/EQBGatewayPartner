using Common.Services.IService;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Common.Handlers
{
    public class OutboundLoggingHandler : DelegatingHandler
    {
        public static readonly HttpRequestOptionsKey<string> TransactionIdKey = new("LogTransactionId");
        public static readonly HttpRequestOptionsKey<bool> SkipTraceHeaderKey = new("SkipTraceHeader");

        private readonly ITransactionLogService _transactionLogService;

        public OutboundLoggingHandler(ITransactionLogService transactionLogService)
        {
            _transactionLogService = transactionLogService;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var requestDate = DateTime.Now;
            string traceId = _transactionLogService.GetCurrentTraceId();

            bool skipTraceHeader = request.Options.TryGetValue(SkipTraceHeaderKey, out bool skip) && skip;
            if (!skipTraceHeader && !request.Headers.Contains("X-TraceID"))
            {
                request.Headers.TryAddWithoutValidation("X-TraceID", traceId);
            }

            string? transactionId = ResolveTransactionId(request);
            string endpointUrl = Truncate(request.RequestUri?.ToString() ?? string.Empty, 500);
            string formattedRequest = await FormatRequestPayloadAsync(request, cancellationToken);

            long logId = await _transactionLogService.LogRequestAsync(
                string.IsNullOrWhiteSpace(transactionId) ? null : Truncate(transactionId, 50),
                endpointUrl,
                formattedRequest,
                requestDate
            );

            string formattedResponse = string.Empty;
            string status = "FAILED";

            try
            {
                HttpResponseMessage response = await base.SendAsync(request, cancellationToken);
                status = response.IsSuccessStatusCode ? "SUCCESS" : "FAILED";
                formattedResponse = await FormatResponsePayloadAsync(response, cancellationToken);
                return response;
            }
            catch (OperationCanceledException ex)
            {
                status = cancellationToken.IsCancellationRequested ? "CANCELLED" : "TIMEOUT";
                formattedResponse = JsonConvert.SerializeObject(new
                {
                    Type = ex.GetType().Name,
                    Error = ex.Message,
                    InnerError = ex.InnerException?.Message
                }, Formatting.Indented);

                await _transactionLogService.LogExceptionAsync($"OutboundLoggingHandler.{status}", ex);
                throw;
            }
            catch (Exception ex)
            {
                status = "ERROR";
                formattedResponse = JsonConvert.SerializeObject(new
                {
                    Type = ex.GetType().Name,
                    Error = ex.Message,
                    InnerError = ex.InnerException?.Message,
                    StackTrace = ex.StackTrace
                }, Formatting.Indented);

                await _transactionLogService.LogExceptionAsync("OutboundLoggingHandler", ex);
                throw;
            }
            finally
            {
                await _transactionLogService.LogResponseAsync(
                    logId,
                    formattedResponse,
                    DateTime.Now,
                    status
                );
            }
        }

        private static string? ResolveTransactionId(HttpRequestMessage request)
        {
            if (request.Options.TryGetValue(TransactionIdKey, out var optionId) && !string.IsNullOrWhiteSpace(optionId))
                return optionId;

            if (request.Headers.TryGetValues("uniqueIdentifier", out var uIdValues))
                return string.Join(",", uIdValues);

            if (request.Headers.TryGetValues("uId", out var altValues))
                return string.Join(",", altValues);

            if (request.RequestUri is { IsAbsoluteUri: true } uri && !string.IsNullOrEmpty(uri.Query))
            {
                var pairs = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries);
                foreach (var pair in pairs)
                {
                    var kv = pair.Split('=', 2);
                    if (kv.Length == 2 && kv[0].Equals("uId", StringComparison.OrdinalIgnoreCase))
                        return Uri.UnescapeDataString(kv[1]);
                }
            }

            return null;
        }

        private static async Task<string> FormatRequestPayloadAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var headers = new Dictionary<string, string>();
            foreach (var header in request.Headers)
            {
                headers[header.Key] = string.Join(", ", header.Value);
            }

            string rawBody = string.Empty;
            if (request.Content != null)
            {
                foreach (var header in request.Content.Headers)
                {
                    headers[header.Key] = string.Join(", ", header.Value);
                }

                await request.Content.LoadIntoBufferAsync();
                rawBody = await request.Content.ReadAsStringAsync(cancellationToken);
            }

            var payload = new
            {
                Method = request.Method.Method,
                Headers = headers,
                Body = ParseBody(rawBody)
            };

            return JsonConvert.SerializeObject(payload, Formatting.Indented);
        }

        private static async Task<string> FormatResponsePayloadAsync(HttpResponseMessage response, CancellationToken cancellationToken)
        {
            var headers = new Dictionary<string, string>();
            foreach (var header in response.Headers)
            {
                headers[header.Key] = string.Join(", ", header.Value);
            }

            string rawBody = string.Empty;
            if (response.Content != null)
            {
                foreach (var header in response.Content.Headers)
                {
                    headers[header.Key] = string.Join(", ", header.Value);
                }

                rawBody = await response.Content.ReadAsStringAsync(cancellationToken);
            }

            var payload = new
            {
                StatusCode = (int)response.StatusCode,
                Headers = headers,
                Body = ParseBody(rawBody)
            };

            return JsonConvert.SerializeObject(payload, Formatting.Indented);
        }

        private static object ParseBody(string content)
        {
            if (string.IsNullOrWhiteSpace(content))
            {
                return "[Empty Body]";
            }

            try
            {
                return JsonConvert.DeserializeObject(content) ?? content;
            }
            catch
            {
                return content;
            }
        }

        private static string Truncate(string value, int maxLength)
        {
            return value.Length <= maxLength ? value : value[..maxLength];
        }
    }
}
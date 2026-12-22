using PortalMicroService.Services.IService.v1;
using System.Text;
using System.Text.Json;

namespace PortalMicroService.Middleware
{
    public class PortalRequestLoggingMiddleware(RequestDelegate next)
    {
        private readonly RequestDelegate _next = next;

        public async Task InvokeAsync(HttpContext context, IPortalTransactionLogService portalLogService)
        {
            string path = context.Request.Path.Value ?? string.Empty;

            // I-log lang ang API endpoints (i-skip ang scalar, openapi, swagger, static files)
            if (!path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase))
            {
                await _next(context);
                return;
            }

            string module = ResolveModule(path);
            string uniqueIdentifier = context.Request.Headers["X-TraceID"].FirstOrDefault()
                                      ?? context.Request.Headers["uId"].FirstOrDefault()
                                      ?? Guid.NewGuid().ToString();

            string fullUrl = $"{context.Request.Scheme}://{context.Request.Host}{context.Request.Path}{context.Request.QueryString}";
            string requestBody = await ReadRequestBodyAsync(context.Request);
            string requestHeaders = SerializeSafeHeaders(context.Request.Headers);

            // Kunin ang ReferenceNo sa query string o sa JSON body
            string referenceNo = context.Request.Query["referenceNo"].FirstOrDefault()
                                 ?? ExtractReferenceNo(requestBody)
                                 ?? string.Empty;

            long logId = await portalLogService.LogRequestAsync(
                module,
                uniqueIdentifier,
                Truncate(referenceNo, 50),
                Truncate(fullUrl, 500),
                string.IsNullOrWhiteSpace(requestBody) ? context.Request.QueryString.Value ?? string.Empty : requestBody,
                requestHeaders,
                DateTime.Now);

            // I-capture ang response body ng PortalMicroService
            var originalBodyStream = context.Response.Body;
            using var responseBodyStream = new MemoryStream();
            context.Response.Body = responseBodyStream;

            string? responseText = null;
            string responseCode = "500";

            try
            {
                await _next(context);

                responseBodyStream.Seek(0, SeekOrigin.Begin);
                responseText = await new StreamReader(responseBodyStream, Encoding.UTF8, leaveOpen: true).ReadToEndAsync();
                responseBodyStream.Seek(0, SeekOrigin.Begin);

                responseCode = context.Response.StatusCode.ToString();

                await responseBodyStream.CopyToAsync(originalBodyStream);
            }
            catch (Exception ex)
            {
                responseText = ex.Message;
                responseCode = "500";
                throw;
            }
            finally
            {
                context.Response.Body = originalBodyStream;

                // Kung blangko ang referenceNo sa request (hal. auto-generated sa /transfer), kunin sa response JSON
                string? finalRefNo = string.IsNullOrWhiteSpace(referenceNo)
                    ? ExtractReferenceNo(responseText)
                    : null;

                await portalLogService.LogResponseAsync(
                    logId,
                    responseText,
                    responseCode,
                    DateTime.Now,
                    finalRefNo is not null ? Truncate(finalRefNo, 50) : null);
            }
        }

        private static string ResolveModule(string path)
        {
            if (path.StartsWith("/api/v1/ps", StringComparison.OrdinalIgnoreCase))
                return "MEDILINK";
            if (path.StartsWith("/api/v1/banks", StringComparison.OrdinalIgnoreCase))
                return "BANKS";

            return "PORTAL";
        }

        private static async Task<string> ReadRequestBodyAsync(HttpRequest request)
        {
            if (request.ContentLength is null or 0)
                return string.Empty;

            request.EnableBuffering();
            using var reader = new StreamReader(request.Body, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
            string body = await reader.ReadToEndAsync();
            request.Body.Position = 0;
            return body;
        }

        private static string SerializeSafeHeaders(IHeaderDictionary headers)
        {
            var dict = new Dictionary<string, string>();
            foreach (var h in headers)
            {
                if (h.Key.Equals("Authorization", StringComparison.OrdinalIgnoreCase) ||
                    h.Key.Equals("Cookie", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                dict[h.Key] = string.Join(", ", h.Value.ToArray());
            }

            return JsonSerializer.Serialize(dict);
        }

        private static string? ExtractReferenceNo(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;

            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (root.ValueKind != JsonValueKind.Object) return null;

                // Direct property: { "referenceNo": "..." }
                if (TryGetPropertyIgnoreCase(root, "referenceNo", out var directProp) && directProp.ValueKind == JsonValueKind.String)
                    return directProp.GetString();

                // Nested sa ApiResponse.Data: { "data": { "referenceNo": "..." } }
                if (TryGetPropertyIgnoreCase(root, "data", out var dataProp) &&
                    dataProp.ValueKind == JsonValueKind.Object &&
                    TryGetPropertyIgnoreCase(dataProp, "referenceNo", out var nestedProp) &&
                    nestedProp.ValueKind == JsonValueKind.String)
                {
                    return nestedProp.GetString();
                }
            }
            catch
            {
                // Ignore non-JSON payloads
            }

            return null;
        }

        private static bool TryGetPropertyIgnoreCase(JsonElement element, string propertyName, out JsonElement value)
        {
            foreach (var prop in element.EnumerateObject())
            {
                if (prop.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase))
                {
                    value = prop.Value;
                    return true;
                }
            }

            value = default;
            return false;
        }

        private static string Truncate(string value, int maxLength)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            return value.Length <= maxLength ? value : value[..maxLength];
        }
    }
}
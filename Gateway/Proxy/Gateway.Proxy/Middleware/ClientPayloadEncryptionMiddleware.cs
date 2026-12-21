using Gateway.BLL.DTO.Common;
using Gateway.BLL.Helper;
using Gateway.Data.Models;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using System.IO.Pipelines;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Model = Gateway.Data.Models;

namespace Gateway.Proxy.Middleware
{
    public class ClientPayloadEncryptionMiddleware(RequestDelegate next)
    {
        private readonly RequestDelegate _next = next;

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        public async Task InvokeAsync(HttpContext context, EFDbContext dbContext, IConfiguration configuration)
        {
            var path = context.Request.Path.Value ?? "";

            // 1. I-skip ang internal endpoints
            if (path.Equals("/health", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith("/health", StringComparison.OrdinalIgnoreCase) ||
                path.Equals("/internal/gateway/reload", StringComparison.OrdinalIgnoreCase))
            {
                await _next(context);
                return;
            }

            // 2. I-skip kung INTERNAL_AUTH o kung parehong naka-OFF ang Request at Response encryption
            var endpoint = context.Items["MatchedEndpoint"] as Model.Route;
            if (endpoint == null ||
                endpoint.IntegrationType.Equals("INTERNAL_AUTH", StringComparison.OrdinalIgnoreCase) ||
                (!endpoint.IsRequestEncrypted && !endpoint.IsResponseEncrypted))
            {
                await _next(context);
                return;
            }

            // 3. Kunin ang ApiKey mula sa request header
            string? apiKey = context.Items["UsedApiKey"]?.ToString()
                             ?? GetHeaderValue(context.Request, "X-Api-Key", "X-External-Api-Key");

            if (string.IsNullOrWhiteSpace(apiKey))
            {
                await WriteErrorResponse(context, StatusCodes.Status401Unauthorized,
                    "X-Api-Key header is required for encrypted routes.");
                return;
            }

            // 4. Kunin ang Active ClientCredential sa database gamit ang ApiKey
            var credential = await dbContext.Set<Model.ClientCredential>()
                .AsNoTracking()
                .Include(c => c.Client)
                .FirstOrDefaultAsync(c =>
                    c.IsActive &&
                    c.ApiKey == apiKey &&
                    c.Client != null &&
                    !c.Client.Deleted &&
                    c.Client.Status == "Active");

            if (credential == null || string.IsNullOrWhiteSpace(credential.ApiSecret))
            {
                await WriteErrorResponse(context, StatusCodes.Status401Unauthorized,
                    "Active client credentials with valid API secret not found.");
                return;
            }

            string apiSecret = ResolveStoredApiSecret(credential.ApiSecret, configuration);

            // =========================================================================
            // STEP A: DECRYPT INCOMING REQUEST (Applicable lang kapag may payload)
            // =========================================================================
            bool isBodylessMethod = HttpMethods.IsGet(context.Request.Method) ||
                                    HttpMethods.IsHead(context.Request.Method) ||
                                    HttpMethods.IsOptions(context.Request.Method) ||
                                    HttpMethods.IsTrace(context.Request.Method);

            if (endpoint.IsRequestEncrypted && !isBodylessMethod)
            {
                context.Request.EnableBuffering();
                context.Request.Body.Position = 0;

                string rawRequestBody;
                using (var reader = new StreamReader(context.Request.Body, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true))
                {
                    rawRequestBody = await reader.ReadToEndAsync();
                }
                context.Request.Body.Position = 0;

                // Mag-decrypt lang kapag may aktwal na request body/payload
                if (!string.IsNullOrWhiteSpace(rawRequestBody))
                {
                    try
                    {
                        var envelope = JsonSerializer.Deserialize<EncryptedPayloadEnvelope>(rawRequestBody, JsonOptions);

                        bool hasData = envelope != null && !string.IsNullOrWhiteSpace(envelope.Data);
                        bool hasAttachments = envelope?.Attachments != null && envelope.Attachments.Count > 0;

                        if (envelope == null || (!hasData && !hasAttachments))
                        {
                            await WriteErrorResponse(context, StatusCodes.Status400BadRequest,
                                "Invalid encrypted request format. Expected { \"data\": \"...\", \"attachments\": [...] }.");
                            return;
                        }

                        string? decryptedJson = hasData
                            ? PayloadCryptoHelper.Decrypt(envelope.Data!, apiSecret)
                            : null;

                        if (hasAttachments)
                        {
                            var multipartContent = new MultipartFormDataContent();

                            if (!string.IsNullOrWhiteSpace(decryptedJson))
                            {
                                using var doc = JsonDocument.Parse(decryptedJson);
                                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                                {
                                    foreach (var prop in doc.RootElement.EnumerateObject())
                                    {
                                        string fieldVal = prop.Value.ValueKind == JsonValueKind.String
                                            ? prop.Value.GetString() ?? ""
                                            : prop.Value.GetRawText();

                                        multipartContent.Add(new StringContent(fieldVal, Encoding.UTF8), prop.Name);
                                    }
                                }
                                else
                                {
                                    multipartContent.Add(new StringContent(decryptedJson, Encoding.UTF8, "application/json"), "data");
                                }
                            }

                            foreach (var att in envelope.Attachments!)
                            {
                                if (string.IsNullOrWhiteSpace(att.Data))
                                    continue;

                                byte[] encryptedFileBytes = Convert.FromBase64String(att.Data);
                                byte[] decryptedFileBytes = PayloadCryptoHelper.DecryptBytes(encryptedFileBytes, apiSecret);

                                var fileContent = new ByteArrayContent(decryptedFileBytes);
                                if (!string.IsNullOrWhiteSpace(att.ContentType))
                                {
                                    fileContent.Headers.ContentType = MediaTypeHeaderValue.Parse(att.ContentType);
                                }

                                string fieldName = string.IsNullOrWhiteSpace(att.FieldName) ? "file" : att.FieldName;
                                string fileName = string.IsNullOrWhiteSpace(att.FileName) ? "attachment.bin" : att.FileName;

                                multipartContent.Add(fileContent, fieldName, fileName);
                            }

                            var newBodyStream = new MemoryStream();
                            await multipartContent.CopyToAsync(newBodyStream);
                            newBodyStream.Position = 0;

                            context.Request.Body = newBodyStream;
                            context.Features.Set<IHttpRequestBodyDetectionFeature>(new CustomRequestBodyDetectionFeature(true));

                            context.Request.Headers.Remove("Transfer-Encoding");
                            context.Request.Headers.Remove("Content-Encoding");
                            context.Request.ContentLength = newBodyStream.Length;
                            context.Request.ContentType = multipartContent.Headers.ContentType?.ToString();
                        }
                        else
                        {
                            byte[] decryptedBytes = Encoding.UTF8.GetBytes(decryptedJson!);
                            var newBodyStream = new MemoryStream(decryptedBytes) { Position = 0 };

                            context.Request.Body = newBodyStream;
                            context.Features.Set<IHttpRequestBodyDetectionFeature>(new CustomRequestBodyDetectionFeature(true));

                            context.Request.Headers.Remove("Transfer-Encoding");
                            context.Request.Headers.Remove("Content-Encoding");
                            context.Request.ContentLength = decryptedBytes.Length;
                            context.Request.ContentType = "application/json; charset=utf-8";
                        }
                    }
                    catch (JsonException ex)
                    {
                        await WriteErrorResponse(context, StatusCodes.Status400BadRequest,
                            $"Malformed JSON request body: {ex.Message}");
                        return;
                    }
                    catch (Exception ex) when (ex is CryptographicException or FormatException)
                    {
                        await WriteErrorResponse(context, StatusCodes.Status401Unauthorized,
                            $"Payload or attachment decryption failed: {ex.Message}");
                        return;
                    }
                }
            }

            // =========================================================================
            // STEP B: PARTIAL ENCRYPT OUTGOING RESPONSE (Applicable lang pag may data)
            // =========================================================================
            if (!endpoint.IsResponseEncrypted)
            {
                await _next(context);
                return;
            }

            var originalResponseFeature = context.Features.Get<IHttpResponseBodyFeature>()!;
            var originalBodyStream = context.Response.Body;

            using var responseBuffer = new MemoryStream();
            var bufferedResponseFeature = new BufferedResponseBodyFeature(responseBuffer);

            context.Response.Body = responseBuffer;
            context.Features.Set<IHttpResponseBodyFeature>(bufferedResponseFeature);

            try
            {
                await _next(context);

                await bufferedResponseFeature.CompleteAsync();

                context.Features.Set(originalResponseFeature);
                context.Response.Body = originalBodyStream;

                if (responseBuffer.Length > 0 && context.Response.StatusCode != StatusCodes.Status204NoContent)
                {
                    string respContentType = context.Response.ContentType ?? "application/json";
                    bool isJsonResponse = respContentType.Contains("json", StringComparison.OrdinalIgnoreCase);
                    bool isTextOrXmlResponse =
                        respContentType.StartsWith("text/", StringComparison.OrdinalIgnoreCase) ||
                        respContentType.Contains("xml", StringComparison.OrdinalIgnoreCase);

                    string finalJson;

                    if (isJsonResponse)
                    {
                        responseBuffer.Position = 0;
                        string rawResponseBody = await new StreamReader(responseBuffer, Encoding.UTF8).ReadToEndAsync();
                        finalJson = EncryptOnlyDataPropertyInJson(rawResponseBody, apiSecret, context.Response.StatusCode);
                    }
                    else if (isTextOrXmlResponse)
                    {
                        responseBuffer.Position = 0;
                        string rawResponseBody = await new StreamReader(responseBuffer, Encoding.UTF8).ReadToEndAsync();
                        bool isSuccess = context.Response.StatusCode is >= 200 and < 300;

                        finalJson = JsonSerializer.Serialize(new
                        {
                            success = isSuccess,
                            message = isSuccess ? "Request processed successfully." : "Request failed.",
                            data = PayloadCryptoHelper.Encrypt(rawResponseBody, apiSecret)
                        });
                    }
                    else
                    {
                        byte[] rawFileBytes = responseBuffer.ToArray();
                        byte[] encryptedFileBytes = PayloadCryptoHelper.EncryptBytes(rawFileBytes, apiSecret);
                        string fileName = ExtractFileName(context.Response.Headers["Content-Disposition"].ToString());
                        bool isSuccess = context.Response.StatusCode is >= 200 and < 300;

                        finalJson = JsonSerializer.Serialize(new
                        {
                            success = isSuccess,
                            message = isSuccess ? "File retrieved successfully." : "File download failed.",
                            attachments = new[]
                            {
                                new EncryptedAttachmentDto
                                {
                                    FieldName = "file",
                                    FileName = fileName,
                                    ContentType = respContentType,
                                    Data = Convert.ToBase64String(encryptedFileBytes)
                                }
                            }
                        });
                    }

                    byte[] finalBytes = Encoding.UTF8.GetBytes(finalJson);

                    context.Response.Headers.Remove("Transfer-Encoding");
                    context.Response.Headers.Remove("Content-Encoding");
                    context.Response.Headers.Remove("Content-Disposition");
                    context.Response.ContentLength = finalBytes.Length;
                    context.Response.ContentType = "application/json; charset=utf-8";

                    await originalBodyStream.WriteAsync(finalBytes);
                }
            }
            finally
            {
                context.Features.Set(originalResponseFeature);
                context.Response.Body = originalBodyStream;
            }
        }

        private static string EncryptOnlyDataPropertyInJson(string rawResponseBody, string apiSecret, int statusCode)
        {
            try
            {
                var node = JsonNode.Parse(rawResponseBody);

                if (node is JsonObject jsonObj)
                {
                    string? dataKey = jsonObj
                        .Select(kvp => kvp.Key)
                        .FirstOrDefault(k => k.Equals("data", StringComparison.OrdinalIgnoreCase));

                    if (dataKey != null)
                    {
                        var dataNode = jsonObj[dataKey];

                        // I-encrypt lang kapag may laman ang data (hindi null at hindi empty string)
                        if (dataNode != null && dataNode.GetValueKind() != JsonValueKind.Null)
                        {
                            bool isEmptyString = dataNode.GetValueKind() == JsonValueKind.String &&
                                                 string.IsNullOrWhiteSpace(dataNode.GetValue<string>());

                            if (!isEmptyString)
                            {
                                string rawDataJson = dataNode.ToJsonString();
                                string encryptedData = PayloadCryptoHelper.Encrypt(rawDataJson, apiSecret);
                                jsonObj[dataKey] = JsonValue.Create(encryptedData);
                            }
                        }

                        return jsonObj.ToJsonString();
                    }

                    bool hasEnvelopeFields = jsonObj.Any(kvp =>
                        kvp.Key.Equals("success", StringComparison.OrdinalIgnoreCase) ||
                        kvp.Key.Equals("message", StringComparison.OrdinalIgnoreCase));

                    if (hasEnvelopeFields)
                    {
                        return jsonObj.ToJsonString();
                    }
                }

                bool isSuccess = statusCode is >= 200 and < 300;
                return JsonSerializer.Serialize(new
                {
                    success = isSuccess,
                    message = isSuccess ? "Request processed successfully." : "Request failed.",
                    data = PayloadCryptoHelper.Encrypt(rawResponseBody, apiSecret)
                });
            }
            catch (JsonException)
            {
                bool isSuccess = statusCode is >= 200 and < 300;
                return JsonSerializer.Serialize(new
                {
                    success = isSuccess,
                    message = isSuccess ? "Request processed successfully." : "Request failed.",
                    data = PayloadCryptoHelper.Encrypt(rawResponseBody, apiSecret)
                });
            }
        }

        private static string ExtractFileName(string contentDisposition)
        {
            if (string.IsNullOrWhiteSpace(contentDisposition))
                return "download.bin";

            var parts = contentDisposition.Split(';', StringSplitOptions.RemoveEmptyEntries);
            foreach (var part in parts)
            {
                var trimmed = part.Trim();
                if (trimmed.StartsWith("filename=", StringComparison.OrdinalIgnoreCase))
                {
                    return trimmed["filename=".Length..].Trim('"');
                }
            }
            return "download.bin";
        }

        private static string? GetHeaderValue(HttpRequest request, params string[] keys)
        {
            foreach (var key in keys)
            {
                if (request.Headers.TryGetValue(key, out var val) && !string.IsNullOrWhiteSpace(val))
                    return val.ToString().Trim();
            }
            return null;
        }

        private static string ResolveStoredApiSecret(string storedSecret, IConfiguration configuration)
        {
            string? encKey = configuration["AppContext:EncryptionKey"];
            if (string.IsNullOrWhiteSpace(encKey))
                return storedSecret;

            try
            {
                return StringManipulation.Decrypt(storedSecret, encKey);
            }
            catch
            {
                return storedSecret;
            }
        }

        private sealed class CustomRequestBodyDetectionFeature(bool canHaveBody) : IHttpRequestBodyDetectionFeature
        {
            public bool CanHaveBody { get; } = canHaveBody;
        }

        private sealed class BufferedResponseBodyFeature(MemoryStream bufferStream) : IHttpResponseBodyFeature
        {
            private PipeWriter? _pipeWriter;

            public Stream Stream { get; } = bufferStream;

            public PipeWriter Writer => _pipeWriter ??= PipeWriter.Create(Stream, new StreamPipeWriterOptions(leaveOpen: true));

            public void DisableBuffering() { }

            public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

            public async Task CompleteAsync()
            {
                if (_pipeWriter != null)
                {
                    await _pipeWriter.FlushAsync();
                }
            }

            public Task SendFileAsync(string path, long offset, long? count, CancellationToken cancellationToken = default)
            {
                throw new NotSupportedException();
            }
        }

        private static async Task WriteErrorResponse(HttpContext context, int statusCode, string message)
        {
            context.Response.StatusCode = statusCode;
            context.Response.ContentType = "application/json; charset=utf-8";
            await context.Response.WriteAsJsonAsync(new
            {
                success = false,
                message,
                data = (string?)null
            });
        }
    }
}
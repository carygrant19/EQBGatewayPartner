using System.Text.Json.Serialization;

namespace Gateway.BLL.DTO.Common
{
    public class EncryptedPayloadEnvelope
    {
        [JsonPropertyName("data")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Data { get; set; }

        [JsonPropertyName("attachments")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<EncryptedAttachmentDto>? Attachments { get; set; }
    }

    public class EncryptedAttachmentDto
    {
        [JsonPropertyName("fieldName")]
        public string FieldName { get; set; } = "file";

        [JsonPropertyName("fileName")]
        public string FileName { get; set; } = string.Empty;

        [JsonPropertyName("contentType")]
        public string ContentType { get; set; } = "application/octet-stream";

        [JsonPropertyName("data")]
        public string Data { get; set; } = string.Empty;
    }
}
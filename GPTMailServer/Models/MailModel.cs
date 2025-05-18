using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using System.Text.Json;

namespace GPTMailServer.Models
{
    public class EmailRequest
    {
        [EmailAddress]
        public required string Sender { get; set; }
        public required List<string> Recipient { get; set; }
        public List<string>? ccRecipient { get; set; }
        public List<string>? bccRecipient { get; set; }
        public string? Subject { get; set; }
        public string? Body { get; set; }
        public string? SenderName { get; set; }
    }

    public class SingleMailRequest
    {
        [EmailAddress]
        public string? Sender { get; set; }
        [EmailAddress]
        public string? Recipient { get; set; }
        public string? SenderName { get; set; }
        [EmailAddress]
        public string? ccRecipient { get; set; }
        [EmailAddress]
        public string? bccRecipient { get; set; }
        public string? Subject { get; set; }
        public string? Body { get; set; }
    }

    public class DynamicMailRequest
    {
        [EmailAddress]
        public string? Sender { get; set; }

        [JsonConverter(typeof(SingleOrArrayConverter<string>))]
        public List<string>? Recipient { get; set; }

        public object? SenderName { get; set; }

        [JsonConverter(typeof(SingleOrArrayConverter<string>))]
        public List<string>? ccRecipient { get; set; }

        [JsonConverter(typeof(SingleOrArrayConverter<string>))]
        public List<string>? bccRecipient { get; set; }

        public string? Subject { get; set; }

        public string? Body { get; set; }

        public List<IFormFile>? Attachments { get; set; } = new List<IFormFile>();
    }

    public class SingleOrArrayConverter<T> : JsonConverter<List<T>>
    {
        public override List<T> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.StartArray)
            {
                return JsonSerializer.Deserialize<List<T>>(ref reader, options) ?? new List<T>();
            }
            else
            {
                var singleValue = JsonSerializer.Deserialize<T>(ref reader, options);
                // return new List<T> { singleValue };
                return singleValue != null ? new List<T> { singleValue } : new List<T>();
            }
        }

        public override void Write(Utf8JsonWriter writer, List<T> value, JsonSerializerOptions options)
        {
            if (value.Count == 1)
            {
                JsonSerializer.Serialize(writer, value[0], options);
            }
            else
            {
                JsonSerializer.Serialize(writer, value, options);
            }
        }
    }

    public class EmailStorageRequest
    {
        public required string From { get; set; }
        public required string Recipients { get; set; }
        public required string EmailData { get; set; }
        public List<EmailAttachment>? Attachments { get; set; }
    }
    public class EmailAttachment
    {
        public required string FileName { get; set; }
        public required string ContentType { get; set; }
        public required string Base64Data { get; set; }
        public bool IsInline { get; set; }
        public string? ContentId { get; set; }
    }
}


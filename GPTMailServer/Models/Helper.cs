using MailKit.Net.Smtp;

namespace GPTMailServer.Models
{
    public class Helper
    {
        public class DataResult
        {
            public bool IsSuccess { get; set; }
            public string? Message { get; set; }
        }
        
        public class DataResult<T>
        {
            public bool IsSuccess { get; set; }
            public string? Message { get; set; }
            public List<T>? Data { get; set; }
        }

        // Helper class for parsed email data
        public class ParsedEmail
        {
            public string? FromName { get; set; }
            public string Subject { get; set; } = string.Empty;
            public string? TextBody { get; set; }
            public string? HtmlBody { get; set; }
            public string? MessageId { get; set; }
            public string? InReplyTo { get; set; }
            public string? ThreadId { get; set; }
            public Dictionary<string, string> Headers { get; set; } = new();
            public List<ParsedAttachment> Attachments { get; set; } = new();
        }

        public class ParsedAttachment
        {
            public string FileName { get; set; } = string.Empty;
            public byte[] Data { get; set; } = Array.Empty<byte>();
            public string ContentType { get; set; } = "application/octet-stream";
            public bool IsInline { get; set; }
            public string? ContentId { get; set; }
        }
        public class Authentication
        {
            public string? Username { get; set; }
            public string? Password { get; set; }
        }
    }
}

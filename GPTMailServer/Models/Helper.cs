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
    }
}

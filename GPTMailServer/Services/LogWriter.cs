namespace GPTMailServer.Services
{
    public class LogWriter
    {
        private readonly string _logDirectory = @"C:\Log";
        private readonly string _logFilePath;

        public LogWriter()
        {
            _logFilePath = Path.Combine(_logDirectory, "Mail.txt");
            EnsureLogDirectoryExists();
        }

        private void EnsureLogDirectoryExists()
        {
            try
            {
                if (!Directory.Exists(_logDirectory))
                {
                    Directory.CreateDirectory(_logDirectory);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error creating log directory: {ex.Message}");
                throw; // Re-throw if you want calling code to handle this
            }
        }

        public void WriteLog(string message)
        {
            try
            {
                // Create a formatted log entry with timestamp
                string logEntry = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} - {message}";

                // Thread-safe way to append text (creates file if it doesn't exist)
                File.AppendAllText(_logFilePath, logEntry + Environment.NewLine);
            }
            catch (UnauthorizedAccessException)
            {
                Console.WriteLine("Permission denied when writing to log file");
                throw;
            }
            catch (IOException ioEx)
            {
                Console.WriteLine($"I/O error writing to log file: {ioEx.Message}");
                throw;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Unexpected error writing to log file: {ex.Message}");
                throw;
            }
        }
    }
}
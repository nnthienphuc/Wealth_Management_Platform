using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Mail;
using System.Text.Json;

namespace PersonalPortfolioTracker.Services.EmailService
{
    public class EmailSenderService
    {
        private readonly IConfiguration _config;
        private readonly HttpClient _client;
        private readonly ILogger<EmailSenderService> _logger;

        public EmailSenderService(IConfiguration config, HttpClient client, ILogger<EmailSenderService> logger)
        {
            _config = config;
            _client = client;
            _logger = logger;
        }

        public async Task SendEmailAsync(string toEmail, string subject, string body)
        {
            var apiKey = _config["EmailSettings:ResendApiKey"]?.Trim();
            var senderEmail = _config["EmailSettings:SenderEmail"]?.Trim();
            var senderName = _config["EmailSettings:SenderName"] ?? "Wealth Management Platform Admin";

            if (string.IsNullOrWhiteSpace(apiKey) || string.IsNullOrWhiteSpace(senderEmail))
            {
                throw new HttpRequestException("Resend requires EmailSettings:ResendApiKey and EmailSettings:SenderEmail.");
            }

            using var request = new HttpRequestMessage(HttpMethod.Post, "emails");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            request.Content = JsonContent.Create(new
            {
                from = new MailAddress(senderEmail, senderName).ToString(),
                to = new[] { toEmail },
                subject,
                html = body
            });

            using var response = await _client.SendAsync(request);
            ResendResponse? result = null;
            try
            {
                result = await response.Content.ReadFromJsonAsync<ResendResponse>();
            }
            catch (JsonException)
            {
                _logger.LogWarning("Resend returned an unreadable response with HTTP {StatusCode}.", (int)response.StatusCode);
            }

            if (!response.IsSuccessStatusCode)
            {
                var errorName = result?.Name;
                if (string.IsNullOrEmpty(errorName) || errorName.Length > 64 ||
                    errorName.Any(c => c is not (>= 'a' and <= 'z' or '_')))
                {
                    errorName = "unknown";
                }

                _logger.LogWarning("Resend rejected the email with HTTP {StatusCode} ({ErrorName}).",
                    (int)response.StatusCode, errorName);
                response.EnsureSuccessStatusCode();
            }

            if (Guid.TryParse(result?.Id, out var emailId))
            {
                _logger.LogInformation("Resend accepted the email with ID {ResendEmailId}.", emailId);
            }
        }

        private sealed record ResendResponse(string? Id, string? Name);
    }
}

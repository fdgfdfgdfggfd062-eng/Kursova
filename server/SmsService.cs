using System;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;

public interface ISmsSender
{
    Task SendAsync(string phone, string message);
}

public class SmsFlySender : ISmsSender
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IConfiguration _configuration;

    public SmsFlySender(IHttpClientFactory httpClientFactory, IConfiguration configuration)
    {
        _httpClientFactory = httpClientFactory;
        _configuration = configuration;
    }

    public async Task SendAsync(string phone, string message)
    {
        var apiKey = _configuration["SMSFLY_API_KEY"];
        var source = _configuration["SMSFLY_SENDER"] ?? "InfoCenter";

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException("SMSFLY_API_KEY не заданий у змінних середовища.");
        }

        var client = _httpClientFactory.CreateClient();
        var cleanPhone = new string(phone.Where(char.IsDigit).ToArray());

        var jsonPayload =
            "{\"auth\":{\"key\":\"" + apiKey + "\"}," +
            "\"action\":\"SENDMESSAGE\"," +
            "\"data\":{\"recipient\":\"" + cleanPhone + "\"," +
            "\"channels\":[\"sms\"]," +
            "\"sms\":{\"source\":\"" + source + "\",\"text\":\"" + EscapeJson(message) + "\"}}}";

        using var content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");
        using var response = await client.PostAsync("https://sms-fly.ua/api/v2/api.php", content);
        var body = await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException("SMS-провайдер повернув помилку: " + body);
        }

        Console.WriteLine("[SMS-FLY] " + body);
    }

    private static string EscapeJson(string value) =>
        value.Replace("\\", "\\\\").Replace("\"", "\\\"");
}

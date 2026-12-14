using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AtelierVerve.Models;

namespace AtelierVerve.Services;

public record PaymentInitResult(
    bool Success,
    bool RequiresRedirect,
    string? RedirectUrl,
    string? Reference,
    string? ErrorMessage
);

public class PaymentService
{
    private readonly IConfiguration _config;
    private readonly IHttpClientFactory _httpFactory;

    public PaymentService(IConfiguration config, IHttpClientFactory httpFactory)
    {
        _config = config;
        _httpFactory = httpFactory;
    }

    public bool IsStripeConfigured =>
        !string.IsNullOrWhiteSpace(_config["Payments:Stripe:SecretKey"]);

    public bool IsPaystackConfigured =>
        !string.IsNullOrWhiteSpace(_config["Payments:Paystack:SecretKey"]);

    public async Task<PaymentInitResult> InitializePaymentAsync(Order order, string provider, string originUrl)
    {
        provider = provider?.Trim() ?? "DemoCard";

        if (provider.Equals("Stripe", StringComparison.OrdinalIgnoreCase) && IsStripeConfigured)
        {
            return await CreateStripeCheckoutSessionAsync(order, originUrl);
        }

        if (provider.Equals("Paystack", StringComparison.OrdinalIgnoreCase) && IsPaystackConfigured)
        {
            return await CreatePaystackTransactionAsync(order, originUrl);
        }

        // Built-in DemoCard / Test Gateway
        var reference = $"SIM-{Guid.NewGuid().ToString("N")[..10].ToUpperInvariant()}";
        return new PaymentInitResult(true, false, null, reference, null);
    }

    private async Task<PaymentInitResult> CreateStripeCheckoutSessionAsync(Order order, string originUrl)
    {
        var secretKey = _config["Payments:Stripe:SecretKey"]!;
        var client = _httpFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", secretKey);

        var formFields = new List<KeyValuePair<string, string>>
        {
            new("mode", "payment"),
            new("customer_email", order.CustomerEmail),
            new("client_reference_id", order.OrderNumber),
            new("success_url", $"{originUrl}/Checkout/Confirmation?orderNumber={order.OrderNumber}&provider=Stripe&session_id={{CHECKOUT_SESSION_ID}}"),
            new("cancel_url", $"{originUrl}/Checkout?cancelled=true&orderNumber={order.OrderNumber}")
        };

        var idx = 0;
        foreach (var item in order.Items)
        {
            formFields.Add(new($"line_items[{idx}][price_data][currency]", "usd"));
            formFields.Add(new($"line_items[{idx}][price_data][product_data][name]", $"{item.ProductName} ({item.SelectedSize})"));
            formFields.Add(new($"line_items[{idx}][price_data][unit_amount]", ((long)Math.Round(item.UnitPrice * 100)).ToString()));
            formFields.Add(new($"line_items[{idx}][quantity]", item.Quantity.ToString()));
            idx++;
        }

        if (order.ShippingCost + order.TaxAmount > 0)
        {
            formFields.Add(new($"line_items[{idx}][price_data][currency]", "usd"));
            formFields.Add(new($"line_items[{idx}][price_data][product_data][name]", "Shipping & Estimated Tax"));
            formFields.Add(new($"line_items[{idx}][price_data][unit_amount]", ((long)Math.Round((order.ShippingCost + order.TaxAmount) * 100)).ToString()));
            formFields.Add(new($"line_items[{idx}][quantity]", "1"));
        }

        var response = await client.PostAsync("https://api.stripe.com/v1/checkout/sessions", new FormUrlEncodedContent(formFields));
        var json = await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode)
        {
            return new PaymentInitResult(false, false, null, null, $"Stripe error: {json}");
        }

        using var doc = JsonDocument.Parse(json);
        var url = doc.RootElement.GetProperty("url").GetString();
        var id = doc.RootElement.GetProperty("id").GetString();
        return new PaymentInitResult(true, true, url, id, null);
    }

    private async Task<PaymentInitResult> CreatePaystackTransactionAsync(Order order, string originUrl)
    {
        var secretKey = _config["Payments:Paystack:SecretKey"]!;
        var client = _httpFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", secretKey);

        var payload = new
        {
            email = order.CustomerEmail,
            amount = (long)Math.Round(order.TotalAmount * 100),
            reference = order.OrderNumber,
            callback_url = $"{originUrl}/Checkout/Confirmation?orderNumber={order.OrderNumber}&provider=Paystack"
        };

        var response = await client.PostAsync(
            "https://api.paystack.co/transaction/initialize",
            new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        );

        var json = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
        {
            return new PaymentInitResult(false, false, null, null, $"Paystack error: {json}");
        }

        using var doc = JsonDocument.Parse(json);
        var data = doc.RootElement.GetProperty("data");
        var authUrl = data.GetProperty("authorization_url").GetString();
        var reference = data.GetProperty("reference").GetString();
        return new PaymentInitResult(true, true, authUrl, reference, null);
    }

    public async Task<bool> VerifyExternalPaymentAsync(string provider, string referenceOrSessionId)
    {
        if (string.IsNullOrWhiteSpace(referenceOrSessionId)) return false;

        if (provider.Equals("Stripe", StringComparison.OrdinalIgnoreCase) && IsStripeConfigured)
        {
            var client = _httpFactory.CreateClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _config["Payments:Stripe:SecretKey"]!);
            var resp = await client.GetAsync($"https://api.stripe.com/v1/checkout/sessions/{referenceOrSessionId}");
            if (!resp.IsSuccessStatusCode) return false;
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            return doc.RootElement.TryGetProperty("payment_status", out var ps) && ps.GetString() == "paid";
        }

        if (provider.Equals("Paystack", StringComparison.OrdinalIgnoreCase) && IsPaystackConfigured)
        {
            var client = _httpFactory.CreateClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _config["Payments:Paystack:SecretKey"]!);
            var resp = await client.GetAsync($"https://api.paystack.co/transaction/verify/{referenceOrSessionId}");
            if (!resp.IsSuccessStatusCode) return false;
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            return doc.RootElement.TryGetProperty("data", out var data)
                   && data.TryGetProperty("status", out var status)
                   && status.GetString() == "success";
        }

        return false;
    }

    public bool VerifyStripeWebhookSignature(string payload, string signatureHeader)
    {
        var secret = _config["Payments:Stripe:WebhookSecret"];
        if (string.IsNullOrWhiteSpace(secret) || string.IsNullOrWhiteSpace(signatureHeader))
            return false;

        string? timestamp = null;
        string? sigV1 = null;
        foreach (var part in signatureHeader.Split(',', StringSplitOptions.TrimEntries))
        {
            if (part.StartsWith("t=")) timestamp = part[2..];
            else if (part.StartsWith("v1=")) sigV1 = part[3..];
        }
        if (string.IsNullOrEmpty(timestamp) || string.IsNullOrEmpty(sigV1))
            return false;

        var signedPayload = $"{timestamp}.{payload}";
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(signedPayload));
        var computed = Convert.ToHexString(hash).ToLowerInvariant();
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(computed), Encoding.UTF8.GetBytes(sigV1.ToLowerInvariant()));
    }

    public bool VerifyPaystackWebhookSignature(string payload, string signatureHeader)
    {
        var secret = _config["Payments:Paystack:SecretKey"];
        if (string.IsNullOrWhiteSpace(secret) || string.IsNullOrWhiteSpace(signatureHeader))
            return false;

        using var hmac = new HMACSHA512(Encoding.UTF8.GetBytes(secret));
        var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(payload));
        var computed = Convert.ToHexString(hash).ToLowerInvariant();
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(computed), Encoding.UTF8.GetBytes(signatureHeader.Trim().ToLowerInvariant()));
    }
}

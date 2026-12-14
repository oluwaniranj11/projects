using System.Net;
using System.Net.Mail;
using AtelierVerve.Data;
using AtelierVerve.Models;

namespace AtelierVerve.Services;

public class EmailService
{
    private readonly ApplicationDbContext _db;
    private readonly IConfiguration _config;

    public EmailService(ApplicationDbContext db, IConfiguration config)
    {
        _db = db;
        _config = config;
    }

    public async Task SendAsync(string toEmail, string subject, string htmlBody)
    {
        var record = new EmailOutbox
        {
            ToEmail = toEmail.Trim(),
            Subject = subject.Trim(),
            HtmlBody = htmlBody,
            Status = "LocalOutbox"
        };

        var smtpHost = _config["Email:SmtpHost"];
        var smtpUser = _config["Email:SmtpUser"];
        var smtpPass = _config["Email:SmtpPass"];
        var fromEmail = _config["Email:FromEmail"] ?? smtpUser ?? "concierge@atelierverve.local";

        if (!string.IsNullOrWhiteSpace(smtpHost) && !string.IsNullOrWhiteSpace(smtpUser) && !string.IsNullOrWhiteSpace(smtpPass))
        {
            try
            {
                var port = int.TryParse(_config["Email:SmtpPort"], out var p) ? p : 587;
                using var client = new SmtpClient(smtpHost, port)
                {
                    EnableSsl = true,
                    Credentials = new NetworkCredential(smtpUser, smtpPass)
                };
                using var msg = new MailMessage(fromEmail, toEmail, subject, htmlBody) { IsBodyHtml = true };
                await client.SendMailAsync(msg);
                record.Status = "Sent";
            }
            catch (Exception ex)
            {
                record.Status = "Failed";
                record.ErrorMessage = ex.Message[..Math.Min(380, ex.Message.Length)];
            }
        }

        _db.EmailOutbox.Add(record);
        await _db.SaveChangesAsync();
    }

    public async Task SendOrderConfirmationAsync(Order order)
    {
        var itemsHtml = string.Join("", order.Items.Select(i =>
            $"<li><strong>{WebUtility.HtmlEncode(i.ProductName)}</strong> (Size {WebUtility.HtmlEncode(i.SelectedSize)}) &times; {i.Quantity} — ${(i.UnitPrice * i.Quantity):N2}</li>"));

        var html = $"""
            <div style="font-family:Georgia,serif;color:#181715;max-width:600px;">
                <h2 style="letter-spacing:0.12em;">ATELIER VERVE</h2>
                <p>Dear {WebUtility.HtmlEncode(order.CustomerName)},</p>
                <p>Thank you for your order <strong>{WebUtility.HtmlEncode(order.OrderNumber)}</strong>.</p>
                <ul>{itemsHtml}</ul>
                <p><strong>Total Paid:</strong> ${order.TotalAmount:N2}</p>
                <p>Shipping to: {WebUtility.HtmlEncode(order.ShippingAddress)}, {WebUtility.HtmlEncode(order.City)}, {WebUtility.HtmlEncode(order.Country)}</p>
            </div>
            """;

        await SendAsync(order.CustomerEmail, $"Order Confirmed — {order.OrderNumber}", html);
    }

    public async Task SendShippingNotificationAsync(Order order)
    {
        var trackInfo = string.IsNullOrWhiteSpace(order.TrackingNumber)
            ? "Tracking details will be updated shortly."
            : $"Carrier: <strong>{WebUtility.HtmlEncode(order.CarrierName ?? "Atelier Express")}</strong> &middot; Tracking: <code>{WebUtility.HtmlEncode(order.TrackingNumber)}</code>";

        var html = $"""
            <div style="font-family:Georgia,serif;color:#181715;max-width:600px;">
                <h2 style="letter-spacing:0.12em;">ATELIER VERVE</h2>
                <p>Your order <strong>{WebUtility.HtmlEncode(order.OrderNumber)}</strong> is now <strong>{order.Status}</strong>.</p>
                <p>{trackInfo}</p>
            </div>
            """;

        await SendAsync(order.CustomerEmail, $"Order Update ({order.Status}) — {order.OrderNumber}", html);
    }

    public async Task SendOtpEmailAsync(string toEmail, string fullName, string otpCode)
    {
        var html = $"""
            <div style="font-family:Georgia,serif;color:#181715;max-width:560px;">
                <h2 style="letter-spacing:0.12em;">ATELIER VERVE</h2>
                <p>Hello {WebUtility.HtmlEncode(fullName)},</p>
                <p>Use the 6-digit verification code below to confirm your email address. This code expires in 10 minutes.</p>
                <div style="font-size:28px;font-weight:700;letter-spacing:0.25em;padding:14px 20px;background:#F2EFE9;display:inline-block;margin:10px 0;">
                    {WebUtility.HtmlEncode(otpCode)}
                </div>
                <p style="font-size:12px;color:#6B655E;">If you did not create an AtelierVerve account, you can safely ignore this message.</p>
            </div>
            """;

        await SendAsync(toEmail, $"Your AtelierVerve Verification Code: {otpCode}", html);
    }
}

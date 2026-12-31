using System.Net;
using System.Net.Mail;
using System.Text;
using Microsoft.Extensions.Options;

namespace Ticketing.Api.Services;

public class SmtpOptions
{
    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 1025;
    public string From { get; set; } = "no-reply@eventticket.local";
    public string FromName { get; set; } = "Event Ticketing";
    public bool EnableSsl { get; set; }
    public string? Username { get; set; }
    public string? Password { get; set; }
}

/// <summary>Gửi email qua SMTP. Khi phát triển, Mailpit nhận mọi email ở cổng 1025 và hiện ở http://localhost:8025.</summary>
public class EmailSender
{
    private readonly SmtpOptions _opt;
    public EmailSender(IOptions<SmtpOptions> opt) => _opt = opt.Value;

    public async Task SendAsync(string to, string subject, string body,
        IEnumerable<(string FileName, byte[] Bytes)>? attachments = null, CancellationToken ct = default)
    {
        using var msg = new MailMessage
        {
            From = new MailAddress(_opt.From, _opt.FromName, Encoding.UTF8),
            Subject = subject,
            SubjectEncoding = Encoding.UTF8,
            Body = body,
            BodyEncoding = Encoding.UTF8,
            IsBodyHtml = false
        };
        msg.To.Add(new MailAddress(to));

        var streams = new List<MemoryStream>();
        try
        {
            foreach (var (name, bytes) in attachments ?? Enumerable.Empty<(string, byte[])>())
            {
                var ms = new MemoryStream(bytes);
                streams.Add(ms);
                msg.Attachments.Add(new Attachment(ms, name, "application/pdf"));
            }

            using var client = new SmtpClient(_opt.Host, _opt.Port) { EnableSsl = _opt.EnableSsl, Timeout = 15000 };
            if (!string.IsNullOrEmpty(_opt.Username))
                client.Credentials = new NetworkCredential(_opt.Username, _opt.Password);

            await client.SendMailAsync(msg, ct);
        }
        finally
        {
            foreach (var s in streams) s.Dispose();
        }
    }
}

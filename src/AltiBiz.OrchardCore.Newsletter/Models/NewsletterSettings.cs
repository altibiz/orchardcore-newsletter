namespace AltiBiz.OrchardCore.Newsletter.Models;

/// <summary>Site settings. Secrets are stored encrypted with ASP.NET Core data protection.</summary>
public sealed class NewsletterSettings
{
    public const string Listmonk = "listmonk";
    public const string Brevo = "brevo";

    /// <summary><see cref="Listmonk"/> or <see cref="Brevo"/>; empty until configured.</summary>
    public string? Provider { get; set; }

    public string? FromName { get; set; }

    public string? FromEmail { get; set; }

    /// <summary>Default addresses for test sends, comma or newline separated.</summary>
    public string? TestRecipients { get; set; }

    /// <summary>Lists the public subscribe endpoint may add people to.</summary>
    public int[] PublicListIds { get; set; } = [];

    /// <summary>Liquid template that wraps the newsletter body; null uses <see cref="DefaultLayout"/>.</summary>
    public string? LayoutTemplate { get; set; }

    public string? ListmonkUrl { get; set; }

    public string? ListmonkUsername { get; set; }

    public string? ListmonkTokenProtected { get; set; }

    /// <summary>listmonk campaign template id; use a template that is only <c>{{ template "content" . }}</c>.</summary>
    public int? ListmonkTemplateId { get; set; }

    public string? BrevoApiKeyProtected { get; set; }

    /// <summary>Brevo double opt-in template; when set, public subscriptions go through double opt-in.</summary>
    public int? BrevoDoubleOptInTemplateId { get; set; }

    public string? BrevoDoubleOptInRedirectUrl { get; set; }

    public const string DefaultLayout = """
        <!DOCTYPE html>
        <html>
        <head>
          <meta charset="utf-8">
          <meta name="viewport" content="width=device-width, initial-scale=1">
          <title>{{ subject }}</title>
        </head>
        <body style="margin:0;padding:0;background:#f4f4f5;">
          <div style="display:none;max-height:0;overflow:hidden;opacity:0;">{{ preheader }}</div>
          <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="background:#f4f4f5;">
            <tr><td align="center" style="padding:24px 12px;">
              <table role="presentation" width="600" cellpadding="0" cellspacing="0" style="max-width:600px;width:100%;background:#ffffff;font-family:Arial,Helvetica,sans-serif;font-size:16px;line-height:1.5;color:#18181b;">
                <tr><td style="padding:32px;">{{ body | raw }}</td></tr>
              </table>
              <p style="font-family:Arial,Helvetica,sans-serif;font-size:12px;color:#71717a;">
                {{ site_name }} · <a href="{{ unsubscribe_url | raw }}" style="color:#71717a;">Odjava / Unsubscribe</a>
              </p>
            </td></tr>
          </table>
        </body>
        </html>
        """;
}

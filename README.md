# AltiBiz.OrchardCore.Newsletter

Newsletters as Orchard Core content items, sent through **listmonk** or **Brevo**.

Orchard is where newsletters are written, reviewed and approved, and where the numbers show up.
The newsletter service stores subscribers, sends the mail, and handles unsubscribes, bounces and
open and click tracking.

- A **Newsletter** content type (title, subject, preview text, lists, HTML body), draftable and versioned.
- **Review & send** page: preview, test send, then approve to send now or at a set time. Only the **published** version is sent.
- **Dashboard** with recipients, opens, clicks, bounces and unsubscribes per newsletter, refreshed every 15 minutes for 30 days.
- **Subscribe form** shape and endpoint with a consent record (source, wording, time), double opt-in and a honeypot.
- `INewsletterSubscriptionService` for other modules, e.g. a petition form.
- Works for Orchard Core 3.0.x on .NET 10.

## Why sending is separate from editing

Whether and when a newsletter goes out is stored in its own record (`NewsletterDispatch`), not in
the content item. Only the module's admin actions, behind the **Approve and send newsletters**
permission, can change it. Anyone who may edit newsletters can write and publish them. That
includes an AI client connected over MCP. None of them can send unless they also hold that
permission. Publishing never sends anything.

| Permission | Allows | Default roles |
|---|---|---|
| `SendNewsletterTests` | Test sends, review page, dashboard | Administrator, Editor |
| `SendNewsletters` | Approve, schedule, send, cancel | Administrator |
| `ManageNewsletterSettings` | Settings → Newsletter | Administrator |

## Setup

1. Reference the package from the web project and enable the **Newsletter** feature.
2. Set up the service:
   - **listmonk** (v4+): under *Users*, create an API user and copy its token. Under
     *Campaigns → Templates*, create a campaign template whose whole body is
     `{{ template "content" . }}`, because the email layout is rendered in Orchard. Note its id.
     Connect an SMTP provider such as Amazon SES, and set up bounce processing (SES → SNS → listmonk).
   - **Brevo**: create an API key. Optionally create a double opt-in template.
     If you want consent attributes stored, create the attributes `CONSENT_SOURCE`, `CONSENT_TEXT`
     and `CONSENT_UTC` under *Contacts → Settings*.
3. In Orchard, go to **Settings → Newsletter**. Choose the service and enter the URL and credentials,
   the sender name and address, default test recipients and, if you use the subscribe form, the public
   list ids. Secrets are stored encrypted with ASP.NET Core data protection. On multi-instance
   hosting, the data protection keys must be shared between instances.
4. The sender address must be on a domain verified with the service (SPF, DKIM, DMARC).

## Sending a newsletter

1. **Newsletters → All newsletters → New**. Fill in the title (internal), subject, preview text and lists, and write the body. Publish it.
2. **Review & send**: check the preview and send a test. With listmonk, test addresses must exist as subscribers.
3. Tick the confirmation box and **Approve**. Leave the time empty to send now, or set a time in the site's time zone.
   A scheduled newsletter can be cancelled until it starts.
4. Stats appear on the review page and the **Dashboard**.

If the published version changes after approval, the approved content is still what gets sent.
The review page warns about this; cancel and approve again to send the new version.

## Writing newsletters with an AI client (MCP)

The **Newsletter MCP tools** feature (`AltiBiz.OrchardCore.Newsletter.Mcp`) adds an MCP endpoint
(Streamable HTTP, stateless) at `/newsletter/mcp` with four tools:

| Tool | Does |
|---|---|
| `list_newsletter_lists` | The service's lists: id, name, subscriber count |
| `list_newsletters` | Recently changed newsletters and their send status |
| `get_newsletter` | One newsletter, with its HTML body |
| `save_newsletter` | Creates or updates a newsletter as a draft; `publish: true` also publishes it |

None of them sends anything; a person approves the send on the **Review & send** page.
The tools only touch Newsletter content items, and each call checks the caller's permissions
(`UseNewsletterMcp`, plus the Newsletter type's View/Edit/Publish permissions).

Clients authenticate with an access token from Orchard's OpenID server:

1. Enable **OpenID Authorization Server** (token endpoint, client credentials flow) and
   **OpenID Token Validation** (this tenant), then this feature.
2. Create a role, e.g. `NewsletterAuthor`, with `UseNewsletterMcp`, `ListContent_Newsletter`,
   `View_Newsletter`, `Preview_Newsletter`, `Edit_Newsletter` and, if it may publish, `Publish_Newsletter`.
   Do not give it `SendNewsletters`.
3. Under **Security → OpenID Connect → Applications**, add a confidential application with the
   client credentials flow and that role.
4. The client gets a token from `/connect/token` (`grant_type=client_credentials`) and sends it
   as `Authorization: Bearer <token>`.

The feature uses the `ModelContextProtocol.AspNetCore` MCP server in the tenant's container, so
don't enable another MCP server feature (such as CrestApps' MCP Server) in the same tenant.

## Email layout

The newsletter body is wrapped in a Liquid layout (Settings → Newsletter → Email layout). If that
field is empty, a simple built-in layout is used. Available variables:

| Variable | Value |
|---|---|
| `subject`, `preheader` | From the newsletter |
| `body` | The HTML body; output it with `{{ body \| raw }}` |
| `unsubscribe_url` | The service's per-recipient placeholder; output it with `\| raw` |
| `site_name` | The site name |
| `Model` | The content item |

## Subscribe form

```liquid
{% shape "NewsletterSubscribeForm", list_id: 3, source: "Petition: clean rivers", consent_text: "I want updates about this petition." %}
```

```html
<shape type="NewsletterSubscribeForm" prop-list-id="3" prop-source="Homepage" />
```

The form posts to `/newsletter/subscribe`. It only accepts lists named in *Public list ids*, and it
redirects back with `?newsletter=ok|invalid|error`. To restyle it, override `NewsletterSubscribeForm.cshtml`
in your theme.

From code, for example when someone signs a petition and ticks "keep me informed":

```csharp
await newsletterSubscriptionService.SubscribeAsync(
    email, name, listIds: [petitionListId],
    source: "Petition: clean rivers",
    consentText: "Keep me informed about this petition.",
    doubleOptIn: true);
```

## Using it with Claude (MCP)

With the CrestApps **MCP Server** feature (`CrestApps.OrchardCore.AI.Mcp.Server`), Claude can write
newsletter drafts through Orchard's content tools.

- Create a dedicated user for the MCP client. Give it a role that can only edit and publish
  `Newsletter` items (and optionally `SendNewsletterTests`). **Never** give it `SendNewsletters`.
- Expose only the content tools (search, create, update, publish). Leave out users, roles,
  features, workflows and delete.
- Claude sets the `NewsletterPart` fields (`Subject`, `Preheader`, `ListIds`) and `HtmlBodyPart.Html`.
  A person then reviews, tests and approves the newsletter in the admin.

## Development

```
dotnet test orchardcore-newsletter.slnx
```

The tests cover both providers against recorded API shapes. They also run a real Orchard Core site
in-process (SQLite, admin theme) against a fake listmonk, to check the whole flow: test send,
approval, sending, stats, scheduling, cancelling, every admin page, and the subscribe endpoint.

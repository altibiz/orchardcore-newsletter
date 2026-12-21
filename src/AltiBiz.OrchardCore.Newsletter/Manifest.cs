using OrchardCore.Modules.Manifest;

[assembly: Module(
    Name = "Newsletter",
    Author = "AltiBiz",
    Website = "https://github.com/altibiz/orchardcore-newsletter",
    Version = "0.1.0"
)]

// Once a module declares a feature, Orchard no longer adds the module's own feature by itself,
// so the main feature is declared too. Startup classes without [Feature] belong to it.
[assembly: Feature(
    Id = "AltiBiz.OrchardCore.Newsletter",
    Name = "Newsletter",
    Description = "Newsletters as content items, sent through listmonk or Brevo, with approval, scheduling and campaign stats.",
    Category = "Content",
    Dependencies =
    [
        "OrchardCore.Contents",
        "OrchardCore.Html",
        "OrchardCore.Title",
        "OrchardCore.Liquid",
        "OrchardCore.Settings",
    ]
)]

[assembly: Feature(
    Id = "AltiBiz.OrchardCore.Newsletter.Mcp",
    Name = "Newsletter MCP tools",
    Category = "Content",
    Description = "An MCP endpoint at /newsletter/mcp for AI clients to list, write and publish newsletters (never send). Clients sign in with a bearer token through Orchard's Api scheme, e.g. from the OpenID server.",
    Dependencies =
    [
        "AltiBiz.OrchardCore.Newsletter",
    ]
)]

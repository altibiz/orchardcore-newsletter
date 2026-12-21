using OrchardCore.Modules.Manifest;

[assembly: Module(
    Name = "Newsletter",
    Author = "AltiBiz",
    Website = "https://github.com/altibiz/orchardcore-newsletter",
    Version = "0.1.0",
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
    Description = "An MCP endpoint at /newsletter/mcp for AI clients to list, write and publish newsletters (never send). Clients sign in with an Orchard OpenID access token.",
    Dependencies =
    [
        "AltiBiz.OrchardCore.Newsletter",
        "OrchardCore.OpenId.Validation",
    ]
)]

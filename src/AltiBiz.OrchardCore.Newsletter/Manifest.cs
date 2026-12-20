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

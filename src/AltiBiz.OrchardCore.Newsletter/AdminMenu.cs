using Microsoft.Extensions.Localization;
using OrchardCore.Navigation;

namespace AltiBiz.OrchardCore.Newsletter;

public sealed class AdminMenu(IStringLocalizer<AdminMenu> localizer) : INavigationProvider
{
    private readonly IStringLocalizer S = localizer;

    public ValueTask BuildNavigationAsync(string name, NavigationBuilder builder)
    {
        if (!string.Equals(name, "admin", StringComparison.OrdinalIgnoreCase))
        {
            return ValueTask.CompletedTask;
        }

        builder.Add(S["Newsletters"], "4", newsletters => newsletters
            .AddClass("newsletters").Id("newsletters")
            .Add(S["Dashboard"], "1", item => item
                .Action("Index", "Admin", new { area = "AltiBiz.OrchardCore.Newsletter" })
                .Permission(Permissions.SendNewsletterTests)
                .LocalNav())
            .Add(S["All newsletters"], "2", item => item
                .Action("List", "Admin", new { area = "OrchardCore.Contents", contentTypeId = Migrations.ContentType })
                .LocalNav())
            .Add(S["Settings"], "3", item => item
                .Action("Index", "Admin", new { area = "OrchardCore.Settings", groupId = NewsletterSettingsGroup.Id })
                .Permission(Permissions.ManageNewsletterSettings)
                .LocalNav()),
            ["icon-class-fas", "icon-class-fa-envelope-open-text"]);

        return ValueTask.CompletedTask;
    }
}

public static class NewsletterSettingsGroup
{
    public const string Id = "newsletter";
}

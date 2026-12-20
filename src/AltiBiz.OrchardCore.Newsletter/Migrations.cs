using AltiBiz.OrchardCore.Newsletter.Indexes;
using AltiBiz.OrchardCore.Newsletter.Models;
using OrchardCore.ContentManagement.Metadata;
using OrchardCore.ContentManagement.Metadata.Settings;
using OrchardCore.Data.Migration;
using YesSql.Sql;

namespace AltiBiz.OrchardCore.Newsletter;

public sealed class Migrations(IContentDefinitionManager contentDefinitionManager) : DataMigration
{
    public const string ContentType = "Newsletter";

    public async Task<int> CreateAsync()
    {
        await contentDefinitionManager.AlterPartDefinitionAsync(nameof(NewsletterPart), part => part
            .WithDisplayName("Newsletter")
            .WithDescription("Subject, preview text and recipient lists of a newsletter."));

        await contentDefinitionManager.AlterTypeDefinitionAsync(ContentType, type => type
            .WithDisplayName("Newsletter")
            .Creatable()
            .Listable()
            .Draftable()
            .Versionable()
            .Securable()
            .WithPart("TitlePart", p => p.WithPosition("0"))
            .WithPart(nameof(NewsletterPart), p => p.WithPosition("1"))
            .WithPart("HtmlBodyPart", p => p.WithPosition("2").WithEditor("Wysiwyg")));

        await SchemaBuilder.CreateMapIndexTableAsync<NewsletterDispatchIndex>(table => table
            .Column<string>(nameof(NewsletterDispatchIndex.ContentItemId), c => c.WithLength(26))
            .Column<string>(nameof(NewsletterDispatchIndex.Status), c => c.WithLength(20))
            .Column<DateTime?>(nameof(NewsletterDispatchIndex.ScheduledUtc))
            .Column<DateTime>(nameof(NewsletterDispatchIndex.CreatedUtc)));

        await SchemaBuilder.AlterIndexTableAsync<NewsletterDispatchIndex>(table => table
            .CreateIndex("IDX_NewsletterDispatchIndex_ContentItemId", "DocumentId", nameof(NewsletterDispatchIndex.ContentItemId)));

        await SchemaBuilder.AlterIndexTableAsync<NewsletterDispatchIndex>(table => table
            .CreateIndex("IDX_NewsletterDispatchIndex_Status", "DocumentId", nameof(NewsletterDispatchIndex.Status), nameof(NewsletterDispatchIndex.ScheduledUtc)));

        return 1;
    }
}

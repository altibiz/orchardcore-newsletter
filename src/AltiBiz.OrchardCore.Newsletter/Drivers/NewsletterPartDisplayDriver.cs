using AltiBiz.OrchardCore.Newsletter.Models;
using AltiBiz.OrchardCore.Newsletter.Services;
using AltiBiz.OrchardCore.Newsletter.ViewModels;
using Microsoft.Extensions.Localization;
using OrchardCore.ContentManagement.Display.ContentDisplay;
using OrchardCore.ContentManagement.Display.Models;
using OrchardCore.DisplayManagement.Views;
using OrchardCore.Mvc.ModelBinding;

namespace AltiBiz.OrchardCore.Newsletter.Drivers;

public sealed class NewsletterPartDisplayDriver(
    NewsletterListCache listCache,
    NewsletterDispatcher dispatcher,
    IStringLocalizer<NewsletterPartDisplayDriver> localizer) : ContentPartDisplayDriver<NewsletterPart>
{
    private readonly IStringLocalizer S = localizer;

    public override IDisplayResult Display(NewsletterPart part, BuildPartDisplayContext context) =>
        Initialize<NewsletterPartSummaryViewModel>("NewsletterPart_SummaryAdmin", async model =>
        {
            model.Dispatch = await dispatcher.GetCurrentAsync(part.ContentItem.ContentItemId);
        })
        .Location("SummaryAdmin", "Meta:20");

    public override IDisplayResult Edit(NewsletterPart part, BuildPartEditorContext context) =>
        Initialize<NewsletterPartEditViewModel>(GetEditorShapeType(context), async model =>
        {
            model.Subject = part.Subject;
            model.Preheader = part.Preheader;
            model.ListIds = part.ListIds ?? [];
            model.ContentItemId = context.IsNew ? null : part.ContentItem.ContentItemId;
            (model.AvailableLists, model.ListsError) = await listCache.GetAsync();

            if (model.ContentItemId is not null)
            {
                model.Dispatch = await dispatcher.GetCurrentAsync(model.ContentItemId);
            }
        });

    public override async Task<IDisplayResult> UpdateAsync(NewsletterPart part, UpdatePartEditorContext context)
    {
        var model = new NewsletterPartEditViewModel();
        await context.Updater.TryUpdateModelAsync(model, Prefix, m => m.Subject, m => m.Preheader, m => m.ListIds);

        if (string.IsNullOrWhiteSpace(model.Subject))
        {
            context.Updater.ModelState.AddModelError(Prefix, nameof(model.Subject), S["The subject is required."]);
        }

        part.Subject = model.Subject?.Trim();
        part.Preheader = string.IsNullOrWhiteSpace(model.Preheader) ? null : model.Preheader.Trim();
        part.ListIds = (model.ListIds ?? []).Where(id => id > 0).Distinct().ToArray();

        return Edit(part, context);
    }
}

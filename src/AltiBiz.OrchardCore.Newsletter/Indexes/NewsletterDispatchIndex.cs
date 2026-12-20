using AltiBiz.OrchardCore.Newsletter.Models;
using YesSql.Indexes;

namespace AltiBiz.OrchardCore.Newsletter.Indexes;

public sealed class NewsletterDispatchIndex : MapIndex
{
    public string? ContentItemId { get; set; }

    public string? Status { get; set; }

    public DateTime? ScheduledUtc { get; set; }

    public DateTime CreatedUtc { get; set; }
}

public sealed class NewsletterDispatchIndexProvider : IndexProvider<NewsletterDispatch>
{
    public override void Describe(DescribeContext<NewsletterDispatch> context) =>
        context.For<NewsletterDispatchIndex>()
            .Map(d => new NewsletterDispatchIndex
            {
                ContentItemId = d.ContentItemId,
                Status = d.Status.ToString(),
                ScheduledUtc = d.ScheduledUtc,
                CreatedUtc = d.CreatedUtc,
            });
}

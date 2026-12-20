using System.Globalization;
using AltiBiz.OrchardCore.Newsletter.Models;

namespace AltiBiz.OrchardCore.Newsletter.ViewModels;

/// <summary>Formatting shared by the admin views.</summary>
public static class DispatchDisplay
{
    public static string BadgeClass(DispatchStatus? status) => status switch
    {
        DispatchStatus.Scheduled => "text-bg-warning",
        DispatchStatus.Sending => "text-bg-info",
        DispatchStatus.Sent => "text-bg-success",
        DispatchStatus.Failed => "text-bg-danger",
        _ => "text-bg-secondary",
    };

    public static string Label(DispatchStatus? status) => status?.ToString() ?? "Not sent";

    public static string Number(long? value) => value?.ToString("N0", CultureInfo.CurrentCulture) ?? "–";

    /// <summary>Rate against delivered (or sent) messages, e.g. "41.2 %".</summary>
    public static string Rate(long? value, NewsletterStats stats)
    {
        var baseline = stats.Delivered is > 0 ? stats.Delivered : stats.Sent;
        return value is null || baseline is not > 0
            ? ""
            : ((double)value.Value / baseline.Value).ToString("P1", CultureInfo.CurrentCulture);
    }
}

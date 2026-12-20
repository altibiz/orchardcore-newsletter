using OrchardCore;
using OrchardCore.Security.Permissions;

namespace AltiBiz.OrchardCore.Newsletter;

public sealed class Permissions : IPermissionProvider
{
    public static readonly Permission ManageNewsletterSettings = new("ManageNewsletterSettings", "Manage newsletter settings");

    /// <summary>Approve, schedule, send and cancel newsletters. Keep this away from accounts used by AI clients.</summary>
    public static readonly Permission SendNewsletters = new("SendNewsletters", "Approve and send newsletters to subscribers");

    public static readonly Permission SendNewsletterTests = new("SendNewsletterTests", "Send test newsletters and view newsletter stats", [SendNewsletters]);

    private readonly IEnumerable<Permission> _all = [ManageNewsletterSettings, SendNewsletters, SendNewsletterTests];

    public Task<IEnumerable<Permission>> GetPermissionsAsync() => Task.FromResult(_all);

    public IEnumerable<PermissionStereotype> GetDefaultStereotypes() =>
    [
        new PermissionStereotype { Name = OrchardCoreConstants.Roles.Administrator, Permissions = _all },
        new PermissionStereotype { Name = OrchardCoreConstants.Roles.Editor, Permissions = [SendNewsletterTests] },
    ];
}

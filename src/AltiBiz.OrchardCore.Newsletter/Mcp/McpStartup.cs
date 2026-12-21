using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using OrchardCore;
using OrchardCore.Modules;
using OrchardCore.Security;
using OrchardCore.Security.Permissions;

namespace AltiBiz.OrchardCore.Newsletter.Mcp;

public sealed class McpPermissions : IPermissionProvider
{
    /// <summary>Use the newsletter MCP endpoint. The content permissions of the Newsletter type still apply to each tool.</summary>
    public static readonly Permission UseNewsletterMcp = new("UseNewsletterMcp", "Use the newsletter tools over MCP (write newsletters, never send)");

    public Task<IEnumerable<Permission>> GetPermissionsAsync() => Task.FromResult<IEnumerable<Permission>>([UseNewsletterMcp]);

    public IEnumerable<PermissionStereotype> GetDefaultStereotypes() =>
    [
        new PermissionStereotype { Name = OrchardCoreConstants.Roles.Administrator, Permissions = [UseNewsletterMcp] },
    ];
}

/// <summary>
/// An MCP endpoint (Streamable HTTP, stateless) at <see cref="Path"/> with the newsletter tools only.
/// Clients authenticate with an access token from Orchard's OpenID server (client credentials) and
/// act with the roles of that OpenID application.
/// </summary>
[Feature(McpFeatureId)]
public sealed class McpStartup : StartupBase
{
    public const string McpFeatureId = "AltiBiz.OrchardCore.Newsletter.Mcp";
    public const string Path = "/newsletter/mcp";

    // Orchard's "Api" scheme authenticates bearer tokens through the enabled OpenID validation.
    private const string ApiScheme = "Api";

    public override void ConfigureServices(IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddPermissionProvider<McpPermissions>();
        services.AddMcpServer(options => options.ServerInfo = new() { Name = "Orchard newsletters", Version = "1.0.0" })
            .WithHttpTransport(options => options.Stateless = true)
            .WithTools<NewsletterMcpTools>();
    }

    public override void Configure(IApplicationBuilder app, IEndpointRouteBuilder routes, IServiceProvider serviceProvider)
    {
        var policy = new AuthorizationPolicyBuilder(ApiScheme)
            .RequireAuthenticatedUser()
            .AddRequirements(new PermissionRequirement(McpPermissions.UseNewsletterMcp))
            .Build();

        routes.MapMcp(Path).RequireAuthorization(policy);
    }
}

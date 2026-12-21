using System.Text.Json;
using AltiBiz.OrchardCore.Newsletter.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders.Physical;
using Microsoft.Extensions.Logging;
using OrchardCore.Environment.Extensions;
using OrchardCore.Environment.Shell;
using OrchardCore.Environment.Shell.Scope;
using OrchardCore.Recipes.Models;
using OrchardCore.Recipes.Services;

namespace AltiBiz.OrchardCore.Newsletter.Tests;

/// <summary>
/// A real Orchard Core CMS running in-process on SQLite with the newsletter module enabled. The
/// module's HTTP client talks to <see cref="Http"/> instead of a real listmonk or Brevo.
/// </summary>
public sealed class TestSite : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly string _root;

    private TestSite(string root, WebApplication app, FakeHttp http, LogSink logs)
    {
        _root = root;
        _app = app;
        Http = http;
        Logs = logs;
    }

    public FakeHttp Http { get; }

    public LogSink Logs { get; }

    public HttpClient Client => _app.GetTestClient();

    public TestServer Server => _app.GetTestServer();

    public static async Task<TestSite> StartAsync(FakeHttp http)
    {
        var logs = new LogSink();
        var root = Path.Combine(Path.GetTempPath(), "newsletter-tests", Guid.NewGuid().ToString("n"));
        var recipes = Path.Combine(root, "recipes", "OrchardCore.Contents");
        Directory.CreateDirectory(recipes);
        File.WriteAllText(Path.Combine(recipes, "setup.recipe.json"), SetupRecipe);

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(TestSite).Assembly.GetName().Name,
            ContentRootPath = root,
            EnvironmentName = "Production",
        });

        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(logs);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["OrchardCore:OrchardCore_AutoSetup:AutoSetupPath"] = "",
            ["OrchardCore:OrchardCore_AutoSetup:Tenants:0:ShellName"] = ShellSettings.DefaultShellName,
            ["OrchardCore:OrchardCore_AutoSetup:Tenants:0:SiteName"] = "Newsletter tests",
            ["OrchardCore:OrchardCore_AutoSetup:Tenants:0:SiteTimeZone"] = "Europe/Zagreb",
            ["OrchardCore:OrchardCore_AutoSetup:Tenants:0:AdminUsername"] = "admin",
            ["OrchardCore:OrchardCore_AutoSetup:Tenants:0:AdminEmail"] = "admin@example.com",
            ["OrchardCore:OrchardCore_AutoSetup:Tenants:0:AdminPassword"] = "Newsletter-Tests-1",
            ["OrchardCore:OrchardCore_AutoSetup:Tenants:0:DatabaseProvider"] = "Sqlite",
            ["OrchardCore:OrchardCore_AutoSetup:Tenants:0:DatabaseConnectionString"] = "",
            ["OrchardCore:OrchardCore_AutoSetup:Tenants:0:DatabaseTablePrefix"] = "",
            ["OrchardCore:OrchardCore_AutoSetup:Tenants:0:RecipeName"] = "newsletter-test-setup",
        });

        builder.Services
            .AddOrchardCms()
            .AddSetupFeatures("OrchardCore.AutoSetup")
            .ConfigureServices(services =>
            {
                services.AddScoped<IRecipeHarvester>(sp => new FolderRecipeHarvester(Path.Combine(root, "recipes"), sp.GetRequiredService<IExtensionManager>()));
                services.AddHttpClient(NewsletterProviderFactory.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => http);
            });

        var app = builder.Build();
        app.UseOrchardCore();
        await app.StartAsync();

        var site = new TestSite(root, app, http, logs);
        await site.WaitUntilReadyAsync();
        return site;
    }

    public async Task<T> InTenantAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        var shellHost = _app.Services.GetRequiredService<IShellHost>();
        var scope = await shellHost.GetScopeAsync(ShellSettings.DefaultShellName);
        T result = default!;
        await scope.UsingAsync(async s => result = await action(s.ServiceProvider));
        return result;
    }

    public Task InTenantAsync(Func<IServiceProvider, Task> action) =>
        InTenantAsync<object?>(async sp =>
        {
            await action(sp);
            return null;
        });

    /// <summary>Waits until setup ran and the module's services resolve in the tenant.</summary>
    private async Task WaitUntilReadyAsync()
    {
        var deadline = DateTime.UtcNow.AddMinutes(2);
        Exception? last = null;

        while (DateTime.UtcNow < deadline)
        {
            try
            {
                await Client.GetAsync("/");
                if (await InTenantAsync(sp => Task.FromResult(sp.GetService<NewsletterDispatcher>() is not null)))
                {
                    return;
                }
            }
            catch (Exception ex)
            {
                last = ex;
            }

            await Task.Delay(250);
        }

        // Include the warnings and errors the site logged, or a failed setup only says "timed out".
        throw new TimeoutException("The test site did not finish setup. Log:\n" + string.Join("\n", Logs.Messages.TakeLast(20)), last);
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // Best effort; it's in the temp folder.
        }
    }

    private const string SetupRecipe = """
        {
          "name": "newsletter-test-setup",
          "displayName": "Newsletter tests",
          "issetuprecipe": true,
          "steps": [
            {
              "name": "feature",
              "enable": [
                "OrchardCore.Admin",
                "OrchardCore.Contents",
                "OrchardCore.ContentTypes",
                "OrchardCore.Html",
                "OrchardCore.Liquid",
                "OrchardCore.Navigation",
                "OrchardCore.Themes",
                "TheAdmin",
                "OrchardCore.Settings",
                "OrchardCore.Title",
                "OrchardCore.Users",
                "AltiBiz.OrchardCore.Newsletter"
              ]
            },
            {
              "name": "themes",
              "admin": "TheAdmin",
              "site": ""
            }
          ]
        }
        """;

    /// <summary>Serves <c>folder/&lt;extension id&gt;/*.recipe.json</c> as that extension's recipes.</summary>
    private sealed class FolderRecipeHarvester(string folder, IExtensionManager extensionManager) : IRecipeHarvester
    {
        public Task<IEnumerable<RecipeDescriptor>> HarvestRecipesAsync()
        {
            var result = new List<RecipeDescriptor>();

            foreach (var dir in Directory.GetDirectories(folder))
            {
                var extension = extensionManager.GetExtension(Path.GetFileName(dir));
                foreach (var path in Directory.GetFiles(dir, "*.recipe.json"))
                {
                    using var json = JsonDocument.Parse(File.ReadAllText(path));
                    result.Add(new RecipeDescriptor
                    {
                        Name = json.RootElement.GetProperty("name").GetString(),
                        IsSetupRecipe = true,
                        BasePath = extension.SubPath + "/Recipes",
                        RecipeFileInfo = new PhysicalFileInfo(new FileInfo(path)),
                    });
                }
            }

            return Task.FromResult<IEnumerable<RecipeDescriptor>>(result);
        }
    }
}

/// <summary>Keeps warnings and errors the site logged, for failure messages.</summary>
public sealed class LogSink : ILoggerProvider
{
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> _messages = new();

    public IReadOnlyList<string> Messages => _messages.ToArray();

    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    public void Dispose()
    {
    }

    private sealed class Logger(LogSink sink, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
            {
                sink._messages.Enqueue($"{logLevel} {category}: {formatter(state, exception)} {exception}");
            }
        }
    }
}

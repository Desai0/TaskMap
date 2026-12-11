using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TaskMap.Web.Data;
using TaskMap.Web.Models.Api;

namespace TaskMap.Tests;

public sealed partial class TaskMapWebFactory : WebApplicationFactory<Program>
{
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly string _dbPath = Path.Combine(
        Path.GetTempPath(),
        $"taskmap-test-{Guid.NewGuid():N}.db");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var connectionString = $"Data Source={_dbPath}";

        builder.UseEnvironment("Development");
        builder.UseSetting("Testing:DisablePersistentKeys", "true");
        builder.UseSetting("ConnectionStrings:DefaultConnection", connectionString);

        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = connectionString,
                ["Testing:DisablePersistentKeys"] = "true"
            });
        });

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
            services.AddDbContext<AppDbContext>(options => options.UseSqlite(connectionString));
        });
    }

    public HttpClient CreateCookieClient(bool allowAutoRedirect = false) =>
        CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = allowAutoRedirect,
            HandleCookies = true
        });

    public async Task<T> ExecuteScopeAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        using var scope = Services.CreateScope();
        return await action(scope.ServiceProvider);
    }

    public async Task ExecuteScopeAsync(Func<IServiceProvider, Task> action)
    {
        using var scope = Services.CreateScope();
        await action(scope.ServiceProvider);
    }

    public Task<T> ExecuteDbAsync<T>(Func<AppDbContext, Task<T>> action) =>
        ExecuteScopeAsync(sp => action(sp.GetRequiredService<AppDbContext>()));

    public Task ExecuteDbAsync(Func<AppDbContext, Task> action) =>
        ExecuteScopeAsync(sp => action(sp.GetRequiredService<AppDbContext>()));

    public async Task LoginViaCookieAsync(HttpClient client, string email, string password)
    {
        using var getResponse = await client.GetAsync("/Account/Login");
        getResponse.EnsureSuccessStatusCode();
        var html = await getResponse.Content.ReadAsStringAsync();
        var token = ExtractAntiforgeryInputToken(html);

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Input.Email"] = email,
            ["Input.Password"] = password,
            ["Input.RememberMe"] = "false",
            ["__RequestVerificationToken"] = token
        });

        using var postResponse = await client.PostAsync("/Account/Login", form);

        var isRedirectSuccess = postResponse.StatusCode == HttpStatusCode.Found;
        var isAutoRedirectSuccess = postResponse.StatusCode == HttpStatusCode.OK
            && !string.Equals(
                postResponse.RequestMessage?.RequestUri?.AbsolutePath,
                "/Account/Login",
                StringComparison.OrdinalIgnoreCase);

        if (!isRedirectSuccess && !isAutoRedirectSuccess)
        {
            throw new InvalidOperationException(
                $"Cookie login failed for '{email}'. Status={postResponse.StatusCode}, Uri={postResponse.RequestMessage?.RequestUri}");
        }
    }

    public async Task<LoginResponse> LoginViaApiAsync(HttpClient client, string email, string password)
    {
        using var response = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest { Email = email, Password = password });

        response.EnsureSuccessStatusCode();

        var login = await response.Content.ReadFromJsonAsync<LoginResponse>(JsonOptions);
        return login ?? throw new InvalidOperationException("LoginResponse was null.");
    }

    public async Task<(HttpClient Client, LoginResponse Login)> CreateAuthenticatedApiClientAsync(
        string email,
        string password)
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false
        });

        var login = await LoginViaApiAsync(client, email, password);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return (client, login);
    }

    public static string ExtractAntiforgeryInputToken(string html)
    {
        var match = AntiforgeryInputForwardRegex().Match(html);
        if (!match.Success)
        {
            match = AntiforgeryInputReverseRegex().Match(html);
        }

        if (!match.Success)
        {
            throw new InvalidOperationException("Could not find __RequestVerificationToken input in HTML.");
        }

        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    public static string ExtractMetaCsrfToken(string html)
    {
        var match = MetaCsrfForwardRegex().Match(html);
        if (!match.Success)
        {
            match = MetaCsrfReverseRegex().Match(html);
        }

        if (!match.Success)
        {
            throw new InvalidOperationException("Could not find <meta name=\"csrf-token\"> in HTML.");
        }

        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (disposing)
        {
            SqliteConnection.ClearAllPools();
            TryDeleteFile(_dbPath);
            TryDeleteFile($"{_dbPath}-wal");
            TryDeleteFile($"{_dbPath}-shm");
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // Ignore transient file locks during test host shutdown.
        }
        catch (UnauthorizedAccessException)
        {
            // Ignore transient file locks during test host shutdown.
        }
    }

    [GeneratedRegex("""<input\b[^>]*\bname="__RequestVerificationToken"[^>]*\bvalue="([^"]+)" """, RegexOptions.IgnoreCase | RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex AntiforgeryInputForwardRegex();

    [GeneratedRegex("""<input\b[^>]*\bvalue="([^"]+)"[^>]*\bname="__RequestVerificationToken" """, RegexOptions.IgnoreCase | RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex AntiforgeryInputReverseRegex();

    [GeneratedRegex("""<meta\b[^>]*\bname="csrf-token"[^>]*\bcontent="([^"]+)" """, RegexOptions.IgnoreCase | RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex MetaCsrfForwardRegex();

    [GeneratedRegex("""<meta\b[^>]*\bcontent="([^"]+)"[^>]*\bname="csrf-token" """, RegexOptions.IgnoreCase | RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex MetaCsrfReverseRegex();
}

using System.Net.Http.Headers;
using Applications.Tests;
using Insurance.Events;
using Insurance.TestSupport;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Insurance.Common.Process;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(PostgresFixture))]

namespace Applications.Tests;

/// <summary>One PostgreSQL container (same image as docker compose) for the whole test run; tests isolate by unique keys.</summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:18.7-alpine").Build();

    public string ConnectionString => _container.GetConnectionString();

    public async ValueTask InitializeAsync() => await _container.StartAsync();

    public async ValueTask DisposeAsync() => await _container.DisposeAsync();
}

/// <summary>
/// The service against the test database; migrations run when the host starts. Customer tokens are validated with the
/// test key (TestTokens) instead of Keycloak's.
/// </summary>
public sealed class ApplicationsApiFactory(PostgresFixture database) : WebApplicationFactory<Program>
{
    /// <summary>Messages to the process; the dispatcher does not run on its own in tests (ProcessDispatcherTests call it).</summary>
    public FakeProcess Process { get; } = new();

    /// <summary>Application events for Kafka; without Kafka:BootstrapServers the dispatcher does not run on its own (EventDispatcherTests call it).</summary>
    public FakeEvents Events { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Applications", database.ConnectionString);
        builder.UseSetting("Auth:Issuer", TestTokens.Issuer);
        builder.UseSetting("Process:Dispatch", "false");
        builder.ConfigureTestServices(services =>
        {
            services.UseTestKey();
            services.AddSingleton<IProcessMessages>(Process);
            services.AddSingleton<IApplicationEventPublisher>(Events);
        });
    }

    /// <summary>A client that calls as the given customer (audience applications), with the insurer's number if there is one.</summary>
    public HttpClient CustomerClient(string customer, string? customerNumber = null)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            TestTokens.Customer(customer, "applications", customerNumber: customerNumber));
        return client;
    }
}

public sealed record TestFile(string Slot, string FileName, string MediaType, byte[] Content);

public static class TestFiles
{
    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "TestDocuments", "V04");

    /// <summary>The 8 files of V04's submission: text, registration document, claims certificate (scans) and five photos.</summary>
    public static IReadOnlyList<TestFile> V04() => Directory.GetFiles(Folder).Order(StringComparer.Ordinal).Select(path =>
    {
        var name = Path.GetFileName(path);
        var slot = Path.GetFileNameWithoutExtension(name);
        var mediaType = Path.GetExtension(name) switch
        {
            ".jpg" => "image/jpeg",
            ".pdf" => "application/pdf",
            _ => "text/plain",
        };
        return new TestFile(slot, name, mediaType, File.ReadAllBytes(path));
    }).ToList();

    public static TestFile Text(string slot, string text) => new(slot, $"{slot}.txt", "text/plain", System.Text.Encoding.UTF8.GetBytes(text));

    public static MultipartFormDataContent Form(IEnumerable<TestFile> files, string? externalReference = null,
        IReadOnlyDictionary<string, string>? fields = null)
    {
        var form = new MultipartFormDataContent();
        foreach (var (name, value) in fields ?? new Dictionary<string, string>())
        {
            form.Add(new StringContent(value), name);
        }

        foreach (var f in files)
        {
            var part = new ByteArrayContent(f.Content);
            part.Headers.ContentType = new MediaTypeHeaderValue(f.MediaType);
            form.Add(part, f.Slot, f.FileName);
        }

        if (externalReference is not null)
        {
            form.Add(new StringContent(externalReference), "externalReference");
        }

        return form;
    }

    public static HttpRequestMessage Post(string url, MultipartFormDataContent form, string? idempotencyKey)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = form };
        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        return request;
    }

    public static string Key() => $"test-{Guid.NewGuid():N}";
}

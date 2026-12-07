using System.Net.Http.Headers;
using Applications.Tests;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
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

/// <summary>The service against the test database; migrations run when the host starts.</summary>
public sealed class ApplicationsApiFactory(PostgresFixture database) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.UseSetting("ConnectionStrings:Applications", database.ConnectionString);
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

    public static MultipartFormDataContent Form(IEnumerable<TestFile> files, string? externalReference = null)
    {
        var form = new MultipartFormDataContent();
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

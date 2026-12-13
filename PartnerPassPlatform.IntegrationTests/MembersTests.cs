using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using PartnerPassPlatform.Core;
using PartnerPassPlatform.Infrastructure;

namespace PartnerPassPlatform.IntegrationTests;

public sealed class MembersTests
{
    [Fact]
    public async Task Create_get_replay_conflict_and_partner_isolation()
    {
        await using var factory = new TestFactory();
        using var a = factory.Client(Guid.NewGuid());
        using var b = factory.Client(Guid.NewGuid());
        var body = new { externalRef = "external-1", email = "member@example.test" };

        using var created = await Post(a, "key-1", body);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var original = await created.Content.ReadAsStringAsync();
        var member = JsonSerializer.Deserialize<MemberResponse>(original, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.NotEqual(Guid.Empty, member.Id);
        Assert.Equal(TimeSpan.Zero, member.CreatedAt.Offset);
        Assert.Equal($"/v1/members/{member.Id}", created.Headers.Location!.OriginalString);

        using var get = await a.GetAsync(created.Headers.Location);
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        var retrieved = await get.Content.ReadFromJsonAsync<MemberResponse>();
        Assert.Equal(member, retrieved);
        using var otherGet = await b.GetAsync(created.Headers.Location);
        Assert.Equal(HttpStatusCode.NotFound, otherGet.StatusCode);
        await AssertProblem(otherGet);

        using var replay = await Post(a, "key-1", body);
        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        Assert.Equal(original, await replay.Content.ReadAsStringAsync());
        Assert.Equal(created.Headers.Location, replay.Headers.Location);
        using var conflict = await Post(a, "key-1", new { externalRef = "changed", email = "member@example.test" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, conflict.StatusCode);
        await AssertProblem(conflict);

        using var otherCreate = await Post(b, "key-1", body);
        Assert.Equal(HttpStatusCode.Created, otherCreate.StatusCode);
        Assert.NotEqual(original, await otherCreate.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Concurrent_requests_with_same_key_create_only_one_member()
    {
        await using var factory = new TestFactory();
        var partnerId = Guid.NewGuid();
        using var client = factory.Client(partnerId);
        var body = new { externalRef = "concurrent", email = "member@example.test" };
        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Post(client, "concurrent-key", body)));
        try
        {
            Assert.All(responses, response => Assert.Equal(HttpStatusCode.Created, response.StatusCode));
            var bodies = await Task.WhenAll(responses.Select(x => x.Content.ReadAsStringAsync()));
            Assert.Single(bodies.Distinct());
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<PartnerDbContext>();
            Assert.Equal(1, await db.Members.IgnoreQueryFilters().CountAsync());
            Assert.Equal(1, await db.IdempotencyRecords.IgnoreQueryFilters().CountAsync());
        }
        finally
        {
            foreach (var response in responses) response.Dispose();
        }
    }

    [Fact]
    public async Task Concurrent_different_requests_with_same_key_do_not_create_two_members()
    {
        await using var factory = new TestFactory();
        using var client = factory.Client(Guid.NewGuid());
        var responses = await Task.WhenAll(
            Post(client, "shared-key", new { externalRef = "first", email = "member@example.test" }),
            Post(client, "shared-key", new { externalRef = "second", email = "member@example.test" }));
        try
        {
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Created);
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.UnprocessableEntity);
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<PartnerDbContext>();
            Assert.Equal(1, await db.Members.IgnoreQueryFilters().CountAsync());
            Assert.Equal(1, await db.IdempotencyRecords.IgnoreQueryFilters().CountAsync());
        }
        finally
        {
            foreach (var response in responses) response.Dispose();
        }
    }

    [Fact]
    public async Task Authentication_and_authorization_fail_closed()
    {
        await using var factory = new TestFactory();
        using var client = factory.CreateClient();
        async Task Check(string? token, HttpStatusCode expected)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"/v1/members/{Guid.NewGuid()}");
            if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await client.SendAsync(request);
            Assert.Equal(expected, response.StatusCode);
            await AssertProblem(response);
        }
        var partner = Guid.NewGuid();
        await Check(null, HttpStatusCode.Unauthorized);
        await Check(factory.Token(partner, role: false), HttpStatusCode.Forbidden);
        await Check(factory.Token(null), HttpStatusCode.Unauthorized);
        await Check(factory.Token(partner, version: "1.0"), HttpStatusCode.Unauthorized);
        await Check(factory.Token(partner, delegated: true), HttpStatusCode.Unauthorized);
        await Check(factory.Token(partner, issuer: "https://wrong.example"), HttpStatusCode.Unauthorized);
        await Check(factory.Token(partner, audience: "wrong"), HttpStatusCode.Unauthorized);
        await Check(factory.Token(partner, expired: true), HttpStatusCode.Unauthorized);
        await Check(factory.Token(partner, wrongKey: true), HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Invalid_input_and_missing_key_return_problem_details()
    {
        await using var factory = new TestFactory();
        using var client = factory.Client(Guid.NewGuid());
        using var noKey = await client.PostAsJsonAsync("/v1/members", new { externalRef = "x", email = "a@example.test" });
        Assert.Equal(HttpStatusCode.BadRequest, noKey.StatusCode);
        await AssertProblem(noKey);
        using var invalid = await Post(client, "key", new { externalRef = "", email = "invalid" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        await AssertProblem(invalid);
        using var injected = await Post(client, "key", new { externalRef = "x", email = "a@example.test", partnerId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.BadRequest, injected.StatusCode);
        await AssertProblem(injected);
    }

    [Fact]
    public async Task OpenApi_describes_member_endpoints_and_required_idempotency_header()
    {
        await using var factory = new TestFactory();
        using var client = factory.CreateClient();
        using var document = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json"));
        var paths = document.RootElement.GetProperty("paths");
        var post = paths.GetProperty("/v1/members").GetProperty("post");
        var header = post.GetProperty("parameters").EnumerateArray()
            .Single(p => p.GetProperty("name").GetString() == "Idempotency-Key");
        Assert.True(header.GetProperty("required").GetBoolean());
        Assert.Equal("header", header.GetProperty("in").GetString());
        Assert.True(paths.GetProperty("/v1/members/{id}").TryGetProperty("get", out _));
    }

    private static async Task<HttpResponseMessage> Post(HttpClient client, string key, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/members") { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", key);
        return await client.SendAsync(request);
    }

    private static async Task AssertProblem(HttpResponseMessage response)
    {
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal((int)response.StatusCode, json.RootElement.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(json.RootElement.GetProperty("correlationId").GetString()));
    }
}

internal sealed class TestFactory : WebApplicationFactory<Program>
{
    private const string Issuer = "https://issuer.example/v2.0";
    private const string Audience = "test-audience";
    private static readonly byte[] Key = Encoding.UTF8.GetBytes("a-test-only-signing-key-with-at-least-32-bytes");
    private readonly string database = Path.Combine(Path.GetTempPath(), $"partner-tests-{Guid.NewGuid():N}.db");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Authentication:Authority"] = Issuer,
            ["Authentication:Audience"] = Audience
        }));
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<PartnerDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<PartnerDbContext>>();
            services.Replace(ServiceDescriptor.Singleton<IUniqueViolationDetector, SqliteUniqueViolationDetector>());
            var connectionString = new SqliteConnectionStringBuilder { DataSource = database, DefaultTimeout = 30 }.ToString();
            services.AddDbContext<PartnerDbContext>(options => options.UseSqlite(connectionString));
            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                options.Authority = null;
                options.Configuration = new OpenIdConnectConfiguration { Issuer = Issuer };
                options.Configuration.SigningKeys.Add(new SymmetricSecurityKey(Key));
                options.ConfigurationManager = null;
                options.TokenValidationParameters.IssuerSigningKey = new SymmetricSecurityKey(Key);
                options.TokenValidationParameters.ValidIssuer = Issuer;
                options.TokenValidationParameters.ValidAudience = Audience;
                options.TokenValidationParameters.ClockSkew = TimeSpan.Zero;
            });
        });
    }

    internal sealed class SqliteUniqueViolationDetector : IUniqueViolationDetector
    {
        public bool IsUniqueViolation(DbUpdateException exception) =>
            exception.InnerException is SqliteException { SqliteExtendedErrorCode: 2067 or 1555 };
    }

    public HttpClient Client(Guid partnerId)
    {
        var client = CreateClient();
        using var scope = Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<PartnerDbContext>().Database.EnsureCreated();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(partnerId));
        return client;
    }

    public string Token(Guid? partner, bool role = true, string version = "2.0", bool delegated = false,
        string? issuer = null, string? audience = null, bool expired = false, bool wrongKey = false)
    {
        var claims = new List<Claim> { new("ver", version) };
        if (partner.HasValue) claims.Add(new Claim("azp", partner.Value.ToString()));
        if (role) claims.Add(new Claim("roles", "Members.Access"));
        if (delegated) claims.Add(new Claim("scp", "members.read"));
        var signingKey = wrongKey ? Encoding.UTF8.GetBytes("another-test-signing-key-with-at-least-32-bytes") : Key;
        var token = new JwtSecurityToken(issuer ?? Issuer, audience ?? Audience, claims,
            DateTime.UtcNow.AddMinutes(-10), DateTime.UtcNow.AddMinutes(expired ? -5 : 10),
            new SigningCredentials(new SymmetricSecurityKey(signingKey), SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            SqliteConnection.ClearAllPools();
            foreach (var path in new[] { database, database + "-wal", database + "-shm" })
                if (File.Exists(path)) File.Delete(path);
        }
    }
}

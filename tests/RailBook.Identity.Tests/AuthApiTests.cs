using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace RailBook.Identity.Tests;

public sealed class AuthApiTests(IdentityApiFactory factory) : IClassFixture<IdentityApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Cookies are handled manually so tests can replay old refresh tokens.
    private HttpClient Client() => factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });

    private static object NewUser(string tag) => new
    {
        fullName = "Test User",
        email = $"{tag}@example.com",
        mobile = $"9{Random.Shared.NextInt64(100_000_000, 999_999_999)}",
        password = "correct-horse-1",
    };

    [Fact]
    public async Task Register_returns_token_that_works_for_me()
    {
        using var client = Client();

        var response = await client.PostAsJsonAsync("/api/auth/register", NewUser("reg-me"), Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var auth = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

        using var me = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        me.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.GetProperty("accessToken").GetString());
        var profile = await (await client.SendAsync(me, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);

        Assert.Equal("reg-me@example.com", profile.GetProperty("email").GetString());
        Assert.Equal("user", profile.GetProperty("role").GetString());
    }

    [Fact]
    public async Task Register_sets_httponly_strict_refresh_cookie()
    {
        using var client = Client();

        var response = await client.PostAsJsonAsync("/api/auth/register", NewUser("cookie"), Ct);

        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.StartsWith("rb_refresh=", cookie, StringComparison.Ordinal);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/api/auth", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Duplicate_email_is_rejected_case_insensitively()
    {
        using var client = Client();
        await client.PostAsJsonAsync("/api/auth/register", NewUser("dup"), Ct);

        var again = await client.PostAsJsonAsync("/api/auth/register", NewUser("DUP"), Ct);

        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        var problem = await again.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("email_taken", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Invalid_registration_returns_field_errors()
    {
        using var client = Client();

        var response = await client.PostAsJsonAsync("/api/auth/register",
            new { fullName = "A", email = "not-an-email", mobile = "12345", password = "short" }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors");
        foreach (var field in new[] { "FullName", "Email", "Mobile", "Password" })
        {
            Assert.True(errors.TryGetProperty(field, out _), $"missing error for {field}");
        }
    }

    [Fact]
    public async Task Repeated_wrong_passwords_lock_the_account()
    {
        using var client = Client();
        await client.PostAsJsonAsync("/api/auth/register", NewUser("lock"), Ct);
        var wrong = new { email = "lock@example.com", password = "wrong-password-1" };

        for (var i = 0; i < 3; i++)
        {
            var attempt = await client.PostAsJsonAsync("/api/auth/login", wrong, Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, attempt.StatusCode);
        }

        var correct = await client.PostAsJsonAsync("/api/auth/login", new { email = "lock@example.com", password = "correct-horse-1" }, Ct);
        Assert.Equal(HttpStatusCode.Locked, correct.StatusCode);
    }

    [Fact]
    public async Task Unknown_email_and_wrong_password_look_identical()
    {
        using var client = Client();
        await client.PostAsJsonAsync("/api/auth/register", NewUser("enum"), Ct);

        var unknown = await client.PostAsJsonAsync("/api/auth/login", new { email = "nobody@example.com", password = "whatever-1" }, Ct);
        var wrong = await client.PostAsJsonAsync("/api/auth/login", new { email = "enum@example.com", password = "whatever-1" }, Ct);

        Assert.Equal(unknown.StatusCode, wrong.StatusCode);
        Assert.Equal(
            (await unknown.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("detail").GetString(),
            (await wrong.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Refresh_rotates_and_replayed_token_revokes_the_session()
    {
        using var client = Client();
        var register = await client.PostAsJsonAsync("/api/auth/register", NewUser("rotate"), Ct);
        var first = RefreshCookie(register);

        var rotated = await Refresh(client, first);
        Assert.Equal(HttpStatusCode.OK, rotated.StatusCode);
        var second = RefreshCookie(rotated);
        Assert.NotEqual(first, second);

        // An attacker replays the old token well after it was rotated...
        factory.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(client, first)).StatusCode);

        // ...which also kills the legitimate user's current token.
        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(client, second)).StatusCode);
    }

    [Fact]
    public async Task Refresh_without_cookie_is_an_anonymous_session()
    {
        using var client = Client();
        using var response = await client.PostAsync(new Uri("/api/auth/refresh", UriKind.Relative), null, Ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task Logout_revokes_refresh_token()
    {
        using var client = Client();
        var register = await client.PostAsJsonAsync("/api/auth/register", NewUser("logout"), Ct);
        var cookie = RefreshCookie(register);

        using var logout = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout");
        logout.Headers.Add("Cookie", $"rb_refresh={cookie}");
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(logout, Ct)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(client, cookie)).StatusCode);
    }

    [Fact]
    public async Task Jwks_publishes_public_key_only()
    {
        using var client = Client();

        var jwks = await client.GetFromJsonAsync<JsonElement>("/.well-known/jwks.json", Ct);

        var key = jwks.GetProperty("keys")[0];
        Assert.Equal("RSA", key.GetProperty("kty").GetString());
        Assert.False(key.TryGetProperty("d", out _), "private exponent must never be published");
    }

    private static async Task<HttpResponseMessage> Refresh(HttpClient client, string cookie)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        request.Headers.Add("Cookie", $"rb_refresh={cookie}");
        return await client.SendAsync(request, Ct);
    }

    private static string RefreshCookie(HttpResponseMessage response)
    {
        var header = response.Headers.GetValues("Set-Cookie").First(c => c.StartsWith("rb_refresh=", StringComparison.Ordinal));
        return header["rb_refresh=".Length..header.IndexOf(';', StringComparison.Ordinal)];
    }
}

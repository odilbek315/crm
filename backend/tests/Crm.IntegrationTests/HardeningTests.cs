using System.Net;
using Xunit;

namespace Crm.IntegrationTests;

public class HardeningTests(DbApiFactory f) : IClassFixture<DbApiFactory>
{
    [Fact]
    public async Task Security_headers_present()
    {
        var r = await f.CreateClient().GetAsync("/api/v1/ping");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("nosniff", r.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.True(r.Headers.Contains("Strict-Transport-Security"));
        Assert.False(r.Headers.Contains("Server"));
    }

    [Fact]
    public async Task Unknown_json_field_rejected()
    {
        var c = await ApiClient.Create(f);
        var r = await c.Post("/api/v1/auth/register", new
        { email = "a@b.uz", password = "longenoughpass", name = "A", organizationName = "O", role = "Administrator" });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Oversized_body_rejected()
    {
        var c = await ApiClient.Create(f);
        var r = await c.Post("/api/v1/auth/register", new { email = "a@b.uz", password = new string('a', 2 * 1024 * 1024) });
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, r.StatusCode);
    }

    [Fact]
    public async Task Errors_are_problem_json_without_internals()
    {
        var r = await f.CreateClient().GetAsync("/api/v1/nope");
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        Assert.DoesNotContain("Exception", await r.Content.ReadAsStringAsync());
    }
}

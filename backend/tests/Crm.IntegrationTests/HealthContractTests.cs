using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Crm.IntegrationTests;

public class HealthContractTests(TestingFactory f) : IClassFixture<TestingFactory>
{
    [Fact]
    public async Task Live_ok() =>
        Assert.Equal(HttpStatusCode.OK, (await f.CreateClient().GetAsync("/health/live")).StatusCode);

    [Fact]
    public async Task Ready_ok_when_no_dependencies_configured() =>
        Assert.Equal(HttpStatusCode.OK, (await f.CreateClient().GetAsync("/health/ready")).StatusCode);

    [Fact]
    public async Task Ready_503_when_database_unreachable()
    {
        var factory = new TestingFactory().WithWebHostBuilder(b =>
            b.UseSetting("ConnectionStrings:App", "Host=127.0.0.1;Port=1;Username=x;Password=x;Database=x;Timeout=1"));
        var r = await factory.CreateClient().GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, r.StatusCode);
        Assert.DoesNotContain("127.0.0.1", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task OpenApi_matches_committed_contract()
    {
        var actual = await f.CreateClient().GetStringAsync("/openapi/v1.json");
        var path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../contracts/openapi.v1.json"));
        if (Environment.GetEnvironmentVariable("UPDATE_CONTRACT") == "1") File.WriteAllText(path, actual);
        Assert.True(File.Exists(path), "contracts/openapi.v1.json yo'q: UPDATE_CONTRACT=1 bilan yarating");
        Assert.Equal(File.ReadAllText(path).ReplaceLineEndings(), actual.ReplaceLineEndings());
    }
}

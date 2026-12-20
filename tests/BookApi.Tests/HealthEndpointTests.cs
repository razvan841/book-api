using System.Net;
using System.Net.Http.Json;
using Testcontainers.PostgreSql;

namespace BookApi.Tests;

public class HealthEndpointTests
{
    [Fact]
    public async Task Redis_outage_is_degraded_and_postgres_outage_is_unhealthy()
    {
        // Has its own database, because this test stops it.
        await using var postgres = new PostgreSqlBuilder("postgres:18-alpine").WithPassword("super-secret").Build();
        await postgres.StartAsync();
        await using var api = new ApiFactory(postgres.GetConnectionString());
        var client = api.CreateClient();

        var withoutRedis = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, withoutRedis.StatusCode);
        var body = await withoutRedis.Content.ReadFromJsonAsync<HealthResponse>();
        Assert.Equal("Degraded", body!.Status);
        Assert.Equal("Healthy", body.Checks["postgres"]);
        Assert.Equal("Degraded", body.Checks["redis"]);

        await postgres.StopAsync();
        var withoutPostgres = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, withoutPostgres.StatusCode);
        var raw = await withoutPostgres.Content.ReadAsStringAsync();
        Assert.Contains("\"postgres\":\"Unhealthy\"", raw);
        Assert.DoesNotContain("super-secret", raw);
        Assert.DoesNotContain("127.0.0.1", raw);
    }

    private record HealthResponse(string Status, Dictionary<string, string> Checks);
}

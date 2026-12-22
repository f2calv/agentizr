using CasCap.Client.Constants;
using CasCap.Tests.Integration;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using System.Text.Json;

namespace CasCap.IntegrationTests;

/// <summary>Checks assignment and explicit pointer changes against the same authority as eligibility.</summary>
[Collection(HostIntegrationCollection.Name)]
[Trait("Category", "Integration")]
[Trait("Category", "PostgreSQL")]
public sealed class EvaluationActivationPolicyProtocolTests(PostgreSqlFixture fixture) : IClassFixture<PostgreSqlFixture>
{
    [Fact]
    public async Task ReviewAsync_AssignmentAndRollback()
    {
        const string agent = "review";
        var token = TestContext.Current.CancellationToken;
        var policy = AdministrationRoutes.Format(OperationalEvaluationRoutes.ActivationPolicy, "default", agent);
        var review = OperationalEvaluationRoutes.EligibilityPath("default", agent, "v1");
        var activate = AdministrationRoutes.Format(AdministrationRoutes.DefinitionActivation, "default", agent, "v1");
        using (var initial = new EvaluationPolicyHost(fixture))
        using (var client = initial.CreateClient())
        {
            var machine = new AgentDefinitionAdminClient(client);
            await machine.PublishAsync(agent, AgentDefinitionTestData.CreatePublishRequest("v1", "model"), token);
            await machine.PublishAsync(agent, AgentDefinitionTestData.CreatePublishRequest("v2", "model"), token);
            await AdministrationTestClient.PrepareAsync(client, AdministrationSignInWebApplicationFactory.DefaultAppAdministrator);
            Assert.False((await client.GetFromJsonAsync<ActivationPolicyState>(policy, token))!.Configured);
            Assert.True((await client.GetFromJsonAsync<ActivationEligibility>(review, token))!.Eligible);
            using var first = await client.PutAsJsonAsync(activate, new { changeReason = "initial" }, token);
            Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
            var path = AdministrationRoutes.Format(AdministrationRoutes.DefinitionActivation, "default", agent, "v2");
            using var next = await client.PutAsJsonAsync(path, new { changeReason = "next", expectedActiveVersion = "v1" }, token);
            Assert.Equal(HttpStatusCode.NoContent, next.StatusCode);
        }

        using var host = new EvaluationPolicyHost(fixture, EvaluationActivationPolicyTestData.Policy(agent) with { AppId = "default" });
        using var admin = host.CreateClient();
        using var other = host.CreateClient();
        await AdministrationTestClient.PrepareAsync(admin, AdministrationSignInWebApplicationFactory.DefaultAppAdministrator);
        await AdministrationTestClient.PrepareAsync(other, AdministrationSignInWebApplicationFactory.OtherAppAdministrator);
        foreach (var path in new[] { policy, review })
        {
            using var forbidden = await other.GetAsync(path, token);
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
            using var response = await admin.GetAsync(path, token);
            response.EnsureSuccessStatusCode();
            Assert.True(response.Headers.CacheControl?.NoStore);
        }
        Assert.True((await admin.GetFromJsonAsync<ActivationPolicyState>(policy, token))!.Configured);
        var decision = await admin.GetFromJsonAsync<ActivationEligibility>(review, token);
        Assert.False(decision!.Eligible);
        Assert.Equal("v2", decision.ObservedActiveVersion);
        Assert.Equal(["evidenceUnavailable"], Assert.Single(decision.Requirements).ReasonCodes);
        using var rollback = await admin.PutAsJsonAsync(activate, new { changeReason = "rollback", expectedActiveVersion = "v2" }, token);
        Assert.Equal(HttpStatusCode.BadRequest, rollback.StatusCode);
        Assert.Equal("v2", (await admin.GetFromJsonAsync<ActivationEligibility>(review, token))!.ObservedActiveVersion);
        using var absent = await admin.GetAsync(OperationalEvaluationRoutes.EligibilityPath("default", agent, "unknown"), token);
        Assert.Equal(HttpStatusCode.NotFound, absent.StatusCode);
    }
}

internal sealed class EvaluationPolicyHost(PostgreSqlFixture fixture, params EvaluationActivationPolicyConfig[] policies)
    : AdministrationSignInWebApplicationFactory
{
    /// <summary>Optional complete catalog of approved synthetic suites.</summary>
    internal ApprovedEvaluationSuite[]? Suites { get; init; }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        const string connection = "CasCap__DatabaseConfig__ConnectionString";
        const string database = "CasCap__DatabaseConfig__DatabaseName";
        var original = Environment.GetEnvironmentVariable(connection);
        var name = Environment.GetEnvironmentVariable(database);
        try
        {
            Environment.SetEnvironmentVariable(connection, fixture.ConnectionString);
            Environment.SetEnvironmentVariable(database, new Npgsql.NpgsqlConnectionStringBuilder(fixture.ConnectionString).Database);
            return base.CreateHost(builder);
        }
        finally
        {
            Environment.SetEnvironmentVariable(connection, original);
            Environment.SetEnvironmentVariable(database, name);
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureAppConfiguration((_, config) => config.AddJsonStream(new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(new
        {
            CasCap = new
            {
                OperationalEvaluationOptions = new
                {
                    HistoryEnabled = true,
                    ActivationPolicies = policies,
                    Suites = Suites is null ? null : JsonSerializer.Serialize(Suites, JsonSerializerOptions.Web),
                },
            },
        }))));
        builder.ConfigureTestServices(services =>
        {
            services.AddScoped<IAgentDefinitionStore>(sp => sp.GetRequiredService<PostgresAgentDefinitionStore>());
            services.AddScoped<IAgentDefinitionAdministrationStore>(sp => sp.GetRequiredService<PostgresAgentDefinitionStore>());
        });
    }
}

using CasCap.Client.Constants;

namespace CasCap.IntegrationTests;

/// <summary>History is private to assigned administrators even when no results exist.</summary>
[Trait("Category", "Integration")]
[Collection(HostIntegrationCollection.Name)]
public sealed class OperationalEvaluationEvidenceProtocolTests
{
    [Fact]
    public async Task History_AssignmentAndAbsence()
    {
        using var host = new AdministrationSignInWebApplicationFactory();
        using var client = host.CreateClient();
        using var other = host.CreateClient();
        var token = TestContext.Current.CancellationToken;
        await AdministrationTestClient.PrepareAsync(client, AdministrationSignInWebApplicationFactory.DefaultAppAdministrator);
        await AdministrationTestClient.PrepareAsync(other, AdministrationSignInWebApplicationFactory.OtherAppAdministrator);
        var path = AdministrationRoutes.Format(OperationalEvaluationRoutes.History, "default", "assistant");
        using var denied = await other.GetAsync(path, token);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var list = await client.GetAsync(path, token);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.True(list.Headers.CacheControl?.NoStore);
        using var invalid = await client.GetAsync(path + "?cursor=invalid", token);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var detail = await client.GetAsync(path + "/missing", token);
        Assert.Equal(HttpStatusCode.NotFound, detail.StatusCode);
        using var delete = await client.DeleteAsync(path + "/missing", token);
        Assert.Equal(HttpStatusCode.NotFound, delete.StatusCode);
        using var forbidden = await other.DeleteAsync(path + "/missing", token);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }
}

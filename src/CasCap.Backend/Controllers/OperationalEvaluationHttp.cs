using CasCap.AgentRuntime.Contracts.V1;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Features;
using System.Text.Json;

namespace CasCap.Controllers;

internal static class OperationalEvaluationHttp
{
    internal static Results<Ok<EvaluationPreview>, NotFound, ValidationProblem> Preview(
        (EvaluationPreview? Preview, bool Missing) result)
        => result.Preview is { } preview ? TypedResults.Ok(preview)
            : result.Missing ? TypedResults.NotFound()
            : TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["request"] = ["Invalid evaluation selection or limits."] });

    internal static async Task StreamAsync(HttpResponse response, OperationalEvaluationRunService runSvc,
        string agentName, bool administration, RunEvaluationRequest request, CancellationToken cancellationToken)
    {
        async Task EmitAsync(EvaluationEvent item, CancellationToken token)
        {
            if (!response.HasStarted)
            {
                response.HttpContext.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
                response.ContentType = "text/event-stream";
                response.Headers["X-Accel-Buffering"] = "no";
            }
            var data = JsonSerializer.Serialize(item, JsonSerializerOptions.Web);
            await response.WriteAsync($"event: {item.Event}\ndata: {data}\n\n", token);
            await response.Body.FlushAsync(token);
        }

        var status = await runSvc.RunAsync(agentName, administration, request, EmitAsync, cancellationToken);
        if (!response.HasStarted)
            response.StatusCode = status;
    }
}

using System.Text.Json;

namespace CasCap.Services;

/// <summary>Runs inside SDK retries, immediately above the non-redirecting comparison transport.</summary>
internal sealed class EvaluationBudgetHandler(
    EvaluationBudget budget, EvaluationComparisonOptions.Profile profile, HttpMessageHandler transport,
    OperationalEvaluationDispatch? dispatch = null)
    : DelegatingHandler(transport)
{
    private bool _retry;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budget.Token);
        linked.Token.ThrowIfCancellationRequested();
        if (!profile.Supported || request.Method != HttpMethod.Post || request.RequestUri is not { } uri
            || !profile.Endpoint.IsBaseOf(uri) || request.Content is null)
            throw new NotSupportedException("Comparison transport or pricing is unsupported.");
        await request.Content.LoadIntoBufferAsync(profile.MaximumInputBytes, linked.Token);
        var bytes = await request.Content.ReadAsByteArrayAsync(linked.Token);
        if (bytes.Length > profile.MaximumInputBytes)
            throw new InvalidOperationException("Comparison input limit exceeded.");
        using var json = JsonDocument.Parse(bytes);
        var root = json.RootElement;
        var bounds = root.EnumerateObject().Where(p => p.Name is "max_tokens" or "max_completion_tokens" or "max_output_tokens")
            .Select(p => p.Value).ToList();
        if (profile.Type == AgentType.Ollama && root.TryGetProperty("options", out var options)
            && options.TryGetProperty("num_predict", out var predict))
            bounds.Add(predict);
        if (bounds.Count != 1 || !bounds[0].TryGetInt32(out var limit) || limit < 1 || limit > profile.MaximumOutputTokens
            || root.TryGetProperty("model", out var model) && model.GetString() != profile.Model
            || root.TryGetProperty("n", out var count) && count.GetInt32() != 1)
            throw new InvalidOperationException("A bounded single response is required.");
        linked.Token.ThrowIfCancellationRequested();
        if (dispatch is null)
            budget.Reserve(profile.MaximumCost!.Value);
        else
            await dispatch.ReserveAsync(budget, profile.MaximumCost!.Value, _retry, linked.Token);
        // Each trial (or judge) uses its own sequential SDK client. Failed sends and exceptions leave a retry pending.
        _retry = true;
        var response = await base.SendAsync(request, linked.Token);
        _retry = !response.IsSuccessStatusCode;
        return response;
    }
}

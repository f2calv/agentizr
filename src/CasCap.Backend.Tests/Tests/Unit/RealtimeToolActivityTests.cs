using CasCap.AgentRuntime.Contracts.V1.Constants;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using ModelContextProtocol.Protocol;
using System.Text.Json;

namespace CasCap.Tests.Unit;

/// <summary>Verifies runtime-confirmed activity, terminal failures, bounded metadata and payload exclusion.</summary>
[Trait("Category", "Realtime")]
public sealed class RealtimeToolActivityTests
{
    [Fact]
    public async Task Dispatch_RecordsStartAndSuccessOnceWithoutArgumentsResultsOrProviderIds()
    {
        var clock = new FakeTimeProvider();
        var activity = new RealtimeToolActivity("synthetic-owner", clock);
        var tool = AIFunctionFactory.Create((string text) =>
        {
            clock.Advance(TimeSpan.FromMilliseconds(84));
            return text;
        }, "record_mistake");
        var dispatcher = new RealtimeToolDispatcher([tool], TimeSpan.FromSeconds(5), NullLogger.Instance, activity, clock);

        await dispatcher.InvokeAsync("private-provider-id", tool.Name, """{"text":"private payload"}""",
            TestContext.Current.CancellationToken);
        Assert.Null(await dispatcher.InvokeAsync("private-provider-id", tool.Name, "{}",
            TestContext.Current.CancellationToken));

        var response = activity.Snapshot(completed: false).Activity;
        Assert.Collection(response.Entries,
            entry => Assert.Equal(RealtimeToolActivityStatus.Started, entry.Status),
            entry =>
            {
                Assert.Equal(RealtimeToolActivityStatus.Succeeded, entry.Status);
                Assert.Equal(84, entry.DurationMilliseconds);
                Assert.Equal(84, entry.OffsetMilliseconds);
            });
        Assert.All(response.Entries, entry => Assert.Equal(1, entry.Invocation));
        var json = JsonSerializer.Serialize(response);
        Assert.DoesNotContain("private", json, StringComparison.Ordinal);
        Assert.DoesNotContain("synthetic-owner", json, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("exception", RealtimeToolActivityStatus.Failed)]
    [InlineData("mcp-error", RealtimeToolActivityStatus.Failed)]
    [InlineData("timeout", RealtimeToolActivityStatus.TimedOut)]
    [InlineData("cancelled", RealtimeToolActivityStatus.Cancelled)]
    public async Task Dispatch_RecordsTerminalFailureWithoutErrorContent(string mode, string expected)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var activity = new RealtimeToolActivity("synthetic-owner", TimeProvider.System);
        async Task<object?> Invoke(CancellationToken token)
        {
            if (mode == "exception")
                throw new InvalidOperationException("private error");
            if (mode == "mcp-error")
                return new CallToolResult { IsError = true, Content = [new TextContentBlock { Text = "private error" }] };
            if (mode == "cancelled")
                await cancellation.CancelAsync();
            await Task.Delay(Timeout.Infinite, token);
            return null;
        }
        var tool = AIFunctionFactory.Create(Invoke, "synthetic_tool");
        var dispatcher = new RealtimeToolDispatcher([tool],
            mode == "timeout" ? TimeSpan.Zero : TimeSpan.FromSeconds(5), NullLogger.Instance, activity);

        if (mode == "cancelled")
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                dispatcher.InvokeAsync("provider-id", tool.Name, "{}", cancellation.Token));
        else
            await dispatcher.InvokeAsync("provider-id", tool.Name, "{}", cancellation.Token);

        var entries = activity.Snapshot(completed: true).Activity.Entries;
        Assert.Equal(2, entries.Count);
        Assert.Equal(expected, entries[1].Status);
        Assert.NotNull(entries[1].DurationMilliseconds);
        Assert.DoesNotContain("private error", JsonSerializer.Serialize(entries), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Dispatch_RejectsUnknownNamesAndInvalidArgumentsWithoutPublishingModelText()
    {
        var activity = new RealtimeToolActivity("synthetic-owner", TimeProvider.System);
        var tool = AIFunctionFactory.Create(() => "not called", "synthetic_tool");
        var dispatcher = new RealtimeToolDispatcher([tool], TimeSpan.FromSeconds(5), NullLogger.Instance, activity);

        await dispatcher.InvokeAsync("one", "private-model-text", "{}", TestContext.Current.CancellationToken);
        await dispatcher.InvokeAsync("two", tool.Name, "[]", TestContext.Current.CancellationToken);

        var entries = activity.Snapshot(completed: false).Activity.Entries;
        Assert.Equal(RealtimeToolActivityStatus.Rejected, entries[0].Status);
        Assert.Equal("unavailable", entries[0].ToolName);
        Assert.Equal(RealtimeToolActivityStatus.InvalidArguments, entries[1].Status);
        Assert.DoesNotContain("private-model-text", JsonSerializer.Serialize(entries), StringComparison.Ordinal);
    }

    [Fact]
    public void Snapshot_BoundsEventsAndReturnsAnIndependentProjection()
    {
        var activity = new RealtimeToolActivity("synthetic-owner", TimeProvider.System);
        activity.Record(1, "synthetic_tool", RealtimeToolActivityStatus.Started);
        var earlier = activity.Snapshot(completed: false);
        for (var index = 0; index < 110; index++)
            activity.Record(1, "synthetic_tool", RealtimeToolActivityStatus.Succeeded, 1);

        var latest = activity.Snapshot(completed: true);
        Assert.Single(earlier.Activity.Entries);
        Assert.False(earlier.Activity.Completed);
        Assert.Equal(100, latest.Activity.Entries.Count);
        Assert.Equal(11, latest.Activity.DroppedEvents);
        Assert.Equal(12, latest.Activity.Entries[0].Sequence);
        Assert.True(latest.Activity.Completed);
    }
}

using CasCap.Common.Services;
using Cronos;
using System.Data.Common;

namespace CasCap.Services;

/// <summary>Reconcile one bounded batch on startup and at each UTC quarter hour without overlapping passes.</summary>
internal sealed partial class EvaluationEvidenceMaintenanceService(
    ILogger<EvaluationEvidenceMaintenanceService> logger,
    TimeProvider timeProvider,
    IEvaluationEvidenceStore evaluationEvidenceStore) : BackgroundService
{
    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await MaintainAsync(stoppingToken);
        await CoalescingScheduleRunner.RunAsync(CronExpression.Parse("*/15 * * * *"), timeProvider,
            (_, token) => MaintainAsync(token), stoppingToken);
    }

    private async Task MaintainAsync(CancellationToken token)
    {
        try
        {
            await evaluationEvidenceStore.MaintainAsync(token);
        }
        catch (Exception ex) when (ex is DbException or TimeoutException)
        {
            token.ThrowIfCancellationRequested();
            MaintenanceFailed(logger, nameof(EvaluationEvidenceMaintenanceService), ex.GetType().Name);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "{ClassName} Evidence maintenance failed; retry at next interval. ErrorType={ErrorType}")]
    private static partial void MaintenanceFailed(ILogger logger, string className, string errorType);
}

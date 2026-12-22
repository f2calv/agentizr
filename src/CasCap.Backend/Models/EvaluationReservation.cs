namespace CasCap.Models;

/// <summary>Server-owned connected run handle; only the run identifier is exposed for cancellation.</summary>
internal sealed record EvaluationReservation(
    EvaluationAdmission Admission,
    string RunId,
    long AcceptanceSequence,
    DateTimeOffset AcceptedAt,
    DateTimeOffset ExecutionDeadline,
    DateTimeOffset? ExpiresAt,
    string ConditionsDigest);

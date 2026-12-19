// Logical purpose: Pure schedule calculator for Unknown payment re-queries (no database dependency).
// Business purpose: Computes when an Unknown payment is due for its 1, 5, and 15 minute re-query attempts
//                   using biller_calls.attempt_no so the schedule survives restarts (FR-13, US-29, D-28).

namespace PayLink.Api.Modules.BillerIntegration.Application.Commands;

public static class ReQuerySchedule
{
    public static readonly TimeSpan[] Delays =
    [
        TimeSpan.FromMinutes(1),
        TimeSpan.FromMinutes(5),
        TimeSpan.FromMinutes(15)
    ];

    public const int MaxReQueries = 3;

    // Initial PayAsync uses attempt_no = 1; re-queries use attempt_no = 2, 3, 4.
    public static int? GetDueAttemptNo(DateTime unknownSinceUtc, int completedReQueries, int highestAttemptNo, DateTime utcNow)
    {
        if (completedReQueries < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(completedReQueries));
        }

        if (completedReQueries >= Delays.Length)
        {
            return null;
        }

        var dueAt = unknownSinceUtc + Delays[completedReQueries];
        if (utcNow < dueAt)
        {
            return null;
        }

        return Math.Max(highestAttemptNo, 1) + 1;
    }
}

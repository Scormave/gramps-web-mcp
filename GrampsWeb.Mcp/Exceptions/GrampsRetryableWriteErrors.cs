namespace GrampsWeb.Mcp.Exceptions;

internal static class GrampsRetryableWriteErrors
{
    public const int DefaultRetryAfterMs = 500;
    public const int DefaultRateLimitRetryAfterMs = 1000;

    /// <summary>
    /// Added to the error of a write with <see cref="GrampsApiException.OutcomeUnknown"/>, unless the tool gives
    /// its own advice.
    /// </summary>
    public const string OutcomeUnknown =
        "Gramps Web may have saved the change all the same. Look at get_recent_changes before calling again: " +
        "repeating a saved change can enter it twice.";

    public static string DatabaseLocked(int retryAfterMs = DefaultRetryAfterMs) =>
        "Gramps Web database is locked (SQLite single-writer). " +
        "Wait briefly, then retry this same write; do not retry immediately. " +
        $"Retry after ~{retryAfterMs}ms.";

    public static string RateLimited(int retryAfterMs) =>
        "Gramps Web rate-limited this write (HTTP 429). " +
        "Wait briefly, then retry this same write; do not retry immediately. " +
        $"Retry after ~{retryAfterMs}ms.";

    public static string GateTimeout(int retryAfterMs = DefaultRetryAfterMs) =>
        "Another write is still in progress (single-writer queue timed out). " +
        "Wait briefly, then retry this same write; do not retry immediately. " +
        $"Retry after ~{retryAfterMs}ms.";
}

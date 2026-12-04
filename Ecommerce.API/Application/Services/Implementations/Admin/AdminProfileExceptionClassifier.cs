using Ecommerce_Backend.Application.Services.Implementations.Auth;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Application.Services.Implementations.Admin;

internal static class AdminProfileExceptionClassifier
{
    internal static bool IsDatabaseUnavailable(Exception exception) =>
        EnumerateExceptionChain(exception).Any(SqlServerAvailability.IsUnavailable);

    internal static bool IsConcurrencyConflict(Exception exception) =>
        EnumerateExceptionChain(exception).Any(candidate =>
            candidate is DbUpdateConcurrencyException or SqlException { Number: 1205 });

    private static IEnumerable<Exception> EnumerateExceptionChain(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        var pending = new Stack<Exception>();
        var visited = new HashSet<Exception>();
        pending.Push(exception);

        while (pending.TryPop(out var current))
        {
            if (!visited.Add(current))
            {
                continue;
            }

            yield return current;

            if (current.InnerException is { } inner)
            {
                pending.Push(inner);
            }

            if (current is AggregateException aggregate)
            {
                foreach (var nested in aggregate.InnerExceptions)
                {
                    pending.Push(nested);
                }
            }
        }
    }
}

using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;

namespace OperatorCertificationRecord.Web.Filters;

public sealed class GuestReportRateLimit : IRateLimiterPolicy<string>
{
    public const string Name = "GuestReports";

    public Func<OnRejectedContext, CancellationToken, ValueTask>? OnRejected =>
        static (context, cancellationToken) => new ValueTask(
            context.HttpContext.Response.WriteAsync("Reports are busy. Please try again shortly.", cancellationToken));

    public RateLimitPartition<string> GetPartition(HttpContext context)
    {
        if (context.GetEndpoint()?.Metadata.GetMetadata<IAllowAnonymous>() == null ||
            !string.IsNullOrWhiteSpace(context.Session.GetString("UserCode")))
            return RateLimitPartition.GetNoLimiter("OtherRequests");

        // Share capacity across report formats and endpoints to bound export memory use.
        return RateLimitPartition.GetConcurrencyLimiter(Name, _ => new ConcurrencyLimiterOptions
        {
            PermitLimit = 8,
            QueueLimit = 0
        });
    }
}

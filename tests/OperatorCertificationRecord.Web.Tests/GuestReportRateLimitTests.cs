using System.Collections.Generic;
using System.Threading.RateLimiting;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using OperatorCertificationRecord.Web.Filters;
using OperatorCertificationRecord.Web.Tests.Fakes;
using Xunit;

namespace OperatorCertificationRecord.Web.Tests;

public sealed class GuestReportRateLimitTests
{
    [Fact]
    public void AnonymousReportsShareEightPermitsAndReleaseThemOnCompletion()
    {
        var policy = new GuestReportRateLimit();
        using var limiter = PartitionedRateLimiter.Create<HttpContext, string>(policy.GetPartition);
        var firstReport = ReportContext("/Download/Section");
        var secondReport = ReportContext("/Download/SkillInventory");
        var leases = new List<RateLimitLease>();

        try
        {
            for (var i = 0; i < 8; i++)
            {
                var lease = limiter.AttemptAcquire(i % 2 == 0 ? firstReport : secondReport);
                leases.Add(lease);
                Assert.True(lease.IsAcquired);
            }

            using var rejected = limiter.AttemptAcquire(secondReport);
            Assert.False(rejected.IsAcquired);

            leases[0].Dispose();
            leases.RemoveAt(0);
            using var available = limiter.AttemptAcquire(secondReport);
            Assert.True(available.IsAcquired);
        }
        finally
        {
            foreach (var lease in leases) lease.Dispose();
        }
    }

    [Fact]
    public void SignedInAndUnmarkedRequestsDoNotConsumeGuestPermits()
    {
        var policy = new GuestReportRateLimit();
        using var limiter = PartitionedRateLimiter.Create<HttpContext, string>(policy.GetPartition);
        var guest = ReportContext("/Download/Section");
        var signedIn = ReportContext("/Download/Section");
        signedIn.Session.SetString("UserCode", "0000001");
        var unmarked = new DefaultHttpContext();
        unmarked.SetEndpoint(new Endpoint(_ => Task.CompletedTask, EndpointMetadataCollection.Empty, "/api/download/skillmatrix/data"));

        using var fullGuestCapacity = limiter.AttemptAcquire(guest, 8);
        Assert.True(fullGuestCapacity.IsAcquired);

        using var signedInLease = limiter.AttemptAcquire(signedIn, 9);
        Assert.True(signedInLease.IsAcquired);
        using var unmarkedLease = limiter.AttemptAcquire(unmarked, 9);
        Assert.True(unmarkedLease.IsAcquired);
    }

    private static HttpContext ReportContext(string path)
    {
        var context = new DefaultHttpContext { Session = new TestSession() };
        context.Request.Path = path;
        context.SetEndpoint(new Endpoint(_ => Task.CompletedTask, new EndpointMetadataCollection(new AllowAnonymousAttribute()), path));
        return context;
    }
}

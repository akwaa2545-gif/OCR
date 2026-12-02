using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using OperatorCertificationRecord.Web.Controllers;
using OperatorCertificationRecord.Web.Filters;
using OperatorCertificationRecord.Web.Pages.Download;
using OperatorCertificationRecord.Web.Tests.Fakes;
using Xunit;

namespace OperatorCertificationRecord.Web.Tests;

public sealed class GuestDownloadAccessTests
{
    [Theory]
    [InlineData("disqualified", true)]
    [InlineData("meta/disqualified", true)]
    [InlineData("disqualified/count", true)]
    [InlineData("resign/count", true)]
    [InlineData("resign", true)]
    [InlineData("expiry/count", true)]
    [InlineData("expiry", true)]
    [InlineData("obsoleted/count", true)]
    [InlineData("obsoleted", true)]
    [InlineData("section/count", true)]
    [InlineData("skillinventory/count", true)]
    [InlineData("operator-noskill/count", true)]
    [InlineData("operator-noskill", true)]
    [InlineData("expiry/preview", false)]
    [InlineData("skillmatrix/filters", false)]
    [InlineData("skillmatrix/data", false)]
    public void AnonymousReportAccessFollowsTheEndpointPolicy(string route, bool allowGuest)
    {
        var controller = typeof(DownloadController);
        var method = controller.GetMethods().Single(action =>
            action.GetCustomAttributes<HttpGetAttribute>().Any(attribute => attribute.Template == route));
        var gate = Assert.IsType<DownloadSessionAttribute>(controller.GetCustomAttribute<DownloadSessionAttribute>());
        var metadata = method.GetCustomAttributes(inherit: true);
        var http = new DefaultHttpContext { Session = new TestSession() };
        http.Request.Method = HttpMethods.Get;
        http.SetEndpoint(new Endpoint(_ => Task.CompletedTask, new EndpointMetadataCollection(metadata), route));
        var descriptor = new ControllerActionDescriptor
        {
            ControllerTypeInfo = controller.GetTypeInfo(),
            MethodInfo = method
        };
        var action = new ActionContext(http, new RouteData(), descriptor);
        var authorization = new AuthorizationFilterContext(action, new IFilterMetadata[] { gate });

        gate.OnAuthorization(authorization);

        if (allowGuest)
        {
            Assert.Contains(metadata, attribute => attribute is IAllowAnonymous);
            Assert.Null(authorization.Result);
        }
        else
        {
            Assert.IsType<UnauthorizedResult>(authorization.Result);
        }
    }

    [Fact]
    public void RazorExportPagesPermitAnonymousAccess()
    {
        Assert.Null(typeof(SectionModel).GetCustomAttribute<DownloadSessionAttribute>());
        Assert.Null(typeof(SkillInventoryModel).GetCustomAttribute<DownloadSessionAttribute>());
    }
}

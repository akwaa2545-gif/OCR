using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace OperatorCertificationRecord.Web.Filters;

/// <summary>Requires an employee session unless the endpoint explicitly allows guest report access.</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class DownloadSessionAttribute : Attribute, IAuthorizationFilter
{
    private readonly bool _api;

    public DownloadSessionAttribute(bool api = false) => _api = api;

    public void OnAuthorization(AuthorizationFilterContext context)
    {
        if (context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<IAllowAnonymous>() != null) return;
        if (!string.IsNullOrWhiteSpace(context.HttpContext.Session.GetString("UserCode"))) return;
        context.Result = _api ? new UnauthorizedResult() : new RedirectToPageResult("/Login");
    }
}

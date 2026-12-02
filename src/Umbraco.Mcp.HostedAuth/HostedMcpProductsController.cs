using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Umbraco.Cms.Api.Management.Controllers;
using Umbraco.Cms.Api.Management.Routing;
using Umbraco.Cms.Web.Common.Authorization;

namespace Umbraco.Mcp.HostedAuth;

/// <summary>
/// Lists the site's hosted MCP products and whether each is usable, for the
/// combined MCP router. Backoffice-authenticated, no section policy (like
/// <c>server/information</c>); hidden from the Management API OpenAPI document.
/// </summary>
[ApiVersion("1.0")]
[VersionedApiBackOfficeRoute("hosted-mcp")]
[ApiExplorerSettings(IgnoreApi = true)]
[Authorize(Policy = AuthorizationPolicies.BackOfficeAccess)]
public sealed class HostedMcpProductsController : ManagementApiControllerBase
{
    private readonly IOptionsMonitor<HostedMcpOptions> _options;
    private readonly HostedMcpModeResolver _modeResolver;

    public HostedMcpProductsController(IOptionsMonitor<HostedMcpOptions> options, HostedMcpModeResolver modeResolver)
    {
        _options = options;
        _modeResolver = modeResolver;
    }

    [HttpGet("products")]
    [ProducesResponseType<HostedMcpProductsResponse>(200)]
    public IActionResult Products()
    {
        // Read per call so a reloaded config shows up without a restart.
        Response.Headers.CacheControl = "no-store";
        return Ok(HostedMcpProductsReport.Build(_options.CurrentValue, _modeResolver.Resolve()));
    }
}

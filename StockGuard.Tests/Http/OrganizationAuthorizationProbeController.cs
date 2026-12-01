using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace StockGuard.Tests.Http;

[ApiController]
[Route("api/test-only/organizations/{organizationId}")]
public sealed class OrganizationAuthorizationProbeController
    : ControllerBase
{
    [HttpGet("dashboard")]
    [Authorize(Policy = "Organization.ViewDashboard")]
    public IActionResult Dashboard()
    {
        return Ok(new
        {
            authorized = true
        });
    }

    [HttpGet("audits")]
    [Authorize(Policy = "Organization.RunAudits")]
    public IActionResult Audits()
    {
        return Ok(new
        {
            authorized = true
        });
    }

    [HttpGet("integrations")]
    [Authorize(Policy = "Organization.ManageIntegrations")]
    public IActionResult Integrations()
    {
        return Ok(new
        {
            authorized = true
        });
    }

    [HttpGet("ownership")]
    [Authorize(Policy = "Organization.TransferOwnership")]
    public IActionResult Ownership()
    {
        return Ok(new
        {
            authorized = true
        });
    }
}

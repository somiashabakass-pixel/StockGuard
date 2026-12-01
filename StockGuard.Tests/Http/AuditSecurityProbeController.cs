using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using StockGuard.Api.Services.Authorization;

namespace StockGuard.Tests.Http;

[ApiController]
[Route("api/test-only/organizations/{organizationId:guid}")]
[Authorize(Policy = "Organization.RunAudits")]
[ServiceFilter(typeof(AuditRequestSecurityFilter))]
public sealed class AuditSecurityProbeController
    : ControllerBase
{
    [HttpPost("compare")]
    public IActionResult Compare(
        Guid organizationId)
    {
        var verified =
            AuditRequestSecurityFilter.GetVerifiedContext(HttpContext)
            ?? throw new InvalidOperationException(
                "Verified request context is missing.");

        return Ok(new
        {
            verifiedUserId = verified.UserId,
            verifiedSessionId = verified.SessionId,
            verifiedOrganizationId = verified.OrganizationId,
            verifiedRole = verified.Role.ToString(),
            authorized = true,
            organizationId
        });
    }

    [HttpPost(
        "stores/{storeId:guid}/warehouses/{warehouseId:guid}/audit")]
    public IActionResult Audit(
        Guid organizationId,
        Guid storeId,
        Guid warehouseId)
    {
        var verified =
            AuditRequestSecurityFilter.GetVerifiedContext(HttpContext)
            ?? throw new InvalidOperationException(
                "Verified request context is missing.");

        return Ok(new
        {
            verifiedUserId = verified.UserId,
            verifiedSessionId = verified.SessionId,
            verifiedOrganizationId = verified.OrganizationId,
            verifiedRole = verified.Role.ToString(),
            authorized = true,
            organizationId,
            storeId,
            warehouseId
        });
    }
}

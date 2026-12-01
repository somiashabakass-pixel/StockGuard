using Microsoft.AspNetCore.Authorization;
using StockGuard.Api.Services.Authorization;
using Microsoft.AspNetCore.Mvc;
using StockGuard.Api.Dtos;
using StockGuard.Infrastructure.Data;

namespace StockGuard.Api.Controllers;

[ApiController]
[Route("api/organizations/{organizationId:guid}/audits/history")]
[Authorize(Policy = "Organization.ViewAuditReports")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class AuditHistoryController : ControllerBase
{
    private readonly AuditHistoryService _historyService;
    private readonly OrganizationContextResolver _resolver;
    private readonly OrganizationPermissionService _permissions;

    public AuditHistoryController(
        AuditHistoryService historyService,
        OrganizationContextResolver resolver,
        OrganizationPermissionService permissions)
    {
        _historyService = historyService;
        _resolver = resolver;
        _permissions = permissions;
    }

    [HttpGet]
    public async Task<ActionResult<List<AuditHistoryDto>>> GetHistory(
        Guid organizationId,
        [FromQuery] int limit = 50,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        Response.Headers["Cache-Control"] = "no-store";
        Response.Headers["Pragma"] = "no-cache";

        if (!Request.IsHttps)
            return Unauthorized();

        if (Request.Headers.TryGetValue(
                "Sec-Fetch-Site", out var fetchSite))
        {
            if (fetchSite.Count != 1 ||
                !string.Equals(fetchSite[0],
                    "same-origin",
                    StringComparison.Ordinal))
            {
                return StatusCode(403);
            }
        }

        if (organizationId == Guid.Empty)
            return StatusCode(403);

        var verified = await _resolver.ResolveAsync(
            HttpContext,
            organizationId,
            cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();

        if (verified is null ||
            verified.OrganizationId != organizationId ||
            !_permissions.HasPermission(
                verified,
                OrganizationPermission.ViewAuditReports))
        {
            return StatusCode(403);
        }

        if (limit < 1 || limit > 100)
        {
            ModelState.AddModelError(
                "limit",
                "Limit must be between 1 and 100.");

            return ValidationProblem(ModelState);
        }

        cancellationToken.ThrowIfCancellationRequested();

        var audits =
            await _historyService.GetAuditHistoryAsync(
                verified.OrganizationId,
                limit,
                cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();

        var response = audits.Select(x =>
            new AuditHistoryDto
            {
                AuditId = x.Id,
                StartedAtUtc = x.StartedAtUtc,
                CompletedAtUtc = x.CompletedAtUtc,
                Status = x.Status,
                TotalProducts = x.TotalProducts,
                MatchingProducts = x.MatchingProducts,
                MismatchedProducts = x.MismatchedProducts,
                MissingProducts = x.MissingProducts,
                TotalUnitsDiscrepancy =
                    x.TotalUnitsDiscrepancy
            }).ToList();

        return Ok(response);
    }

    [HttpGet("{auditId:guid}/results")]
    public async Task<ActionResult<List<AuditResultDto>>> GetResults(
        Guid organizationId,
        Guid auditId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        Response.Headers["Cache-Control"] = "no-store";
        Response.Headers["Pragma"] = "no-cache";

        if (!Request.IsHttps)
            return Unauthorized();

        if (Request.Headers.TryGetValue(
                "Sec-Fetch-Site", out var fetchSite))
        {
            if (fetchSite.Count != 1 ||
                !string.Equals(fetchSite[0],
                    "same-origin",
                    StringComparison.Ordinal))
            {
                return StatusCode(403);
            }
        }

        if (organizationId == Guid.Empty)
            return StatusCode(403);

        var verified = await _resolver.ResolveAsync(
            HttpContext,
            organizationId,
            cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();

        if (verified is null ||
            verified.OrganizationId != organizationId ||
            !_permissions.HasPermission(
                verified,
                OrganizationPermission.ViewAuditReports))
        {
            return StatusCode(403);
        }

        cancellationToken.ThrowIfCancellationRequested();

        var results =
            await _historyService.GetAuditResultsAsync(
                verified.OrganizationId,
                auditId,
                cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();

        if (results.Count == 0)
        {
            return NotFound();
        }

        var response = results.Select(x =>
            new AuditResultDto
            {
                SKU = x.SKU,
                ShopifyQuantity = x.ShopifyQuantity,
                WarehouseQuantity = x.WarehouseQuantity,
                Difference = x.Difference,
                Status = x.Status,
                Severity = x.Severity
            }).ToList();

        return Ok(response);
    }
}

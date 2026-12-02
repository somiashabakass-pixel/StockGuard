using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using StockGuard.Api.Services.Authorization;
using StockGuard.Core.Models.Analytics;
using StockGuard.Infrastructure.Data;

namespace StockGuard.Api.Controllers;

[ApiController]
[Route("api/organizations/{organizationId:guid}/analytics/inventory")]
[Authorize(Policy = "Organization.ViewDashboard")]
[Authorize(Policy = "Organization.ViewAuditReports")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class InventoryAnalyticsController : ControllerBase
{
    private readonly InventoryAnalyticsService _analytics;
    private readonly OrganizationContextResolver _resolver;
    private readonly OrganizationPermissionService _permissions;

    public InventoryAnalyticsController(
        InventoryAnalyticsService analytics,
        OrganizationContextResolver resolver,
        OrganizationPermissionService permissions)
    {
        _analytics = analytics;
        _resolver = resolver;
        _permissions = permissions;
    }

    [HttpGet("filter-options")]
    public async Task<IActionResult> GetFilterOptions(
        Guid organizationId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        Response.Headers["Cache-Control"] = "no-store";
        Response.Headers["Pragma"] = "no-cache";

        if (!Request.IsHttps)
        {
            return Unauthorized();
        }

        if (Request.Headers.TryGetValue(
                "Sec-Fetch-Site", out var fetchSite))
        {
            if (fetchSite.Count != 1 ||
                !string.Equals(
                    fetchSite[0],
                    "same-origin",
                    StringComparison.Ordinal))
            {
                return StatusCode(403);
            }
        }

        if (organizationId == Guid.Empty)
        {
            return StatusCode(403);
        }

        var verified = await _resolver.ResolveAsync(
            HttpContext,
            organizationId,
            cancellationToken);

        if (verified is null ||
            verified.OrganizationId != organizationId ||
            !_permissions.HasPermission(
                verified,
                OrganizationPermission.ViewDashboard) ||
            !_permissions.HasPermission(
                verified,
                OrganizationPermission.ViewAuditReports))
        {
            return StatusCode(403);
        }

        var options = await _analytics.GetFilterOptionsAsync(
            verified.OrganizationId,
            cancellationToken);

        return Ok(options);
    }

    [HttpGet("summary")]
    public async Task<IActionResult> GetSummary(
        Guid organizationId,
        [FromQuery] Guid? storeId = null,
        [FromQuery] Guid? warehouseId = null,
        [FromQuery] DateTimeOffset? fromUtc = null,
        [FromQuery] DateTimeOffset? toUtcExclusive = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        Response.Headers["Cache-Control"] = "no-store";
        Response.Headers["Pragma"] = "no-cache";

        if (!Request.IsHttps)
        {
            return Unauthorized();
        }

        if (Request.Headers.TryGetValue(
                "Sec-Fetch-Site", out var fetchSite))
        {
            if (fetchSite.Count != 1 ||
                !string.Equals(
                    fetchSite[0],
                    "same-origin",
                    StringComparison.Ordinal))
            {
                return StatusCode(403);
            }
        }

        if (organizationId == Guid.Empty)
        {
            return StatusCode(403);
        }

        var verified = await _resolver.ResolveAsync(
            HttpContext,
            organizationId,
            cancellationToken);

        if (verified is null ||
            verified.OrganizationId != organizationId ||
            !_permissions.HasPermission(
                verified,
                OrganizationPermission.ViewDashboard) ||
            !_permissions.HasPermission(
                verified,
                OrganizationPermission.ViewAuditReports))
        {
            return StatusCode(403);
        }

        var query = new InventoryAnalyticsQuery(
            verified.OrganizationId,
            storeId,
            warehouseId,
            fromUtc?.UtcDateTime,
            toUtcExclusive?.UtcDateTime);

        try
        {
            query.Validate();
        }
        catch (ArgumentException exception)
        {
            ModelState.AddModelError(
                exception.ParamName ?? "query",
                exception.Message);

            return ValidationProblem(ModelState);
        }

        var summary = await _analytics.GetLatestAuditAsync(
            query,
            cancellationToken);

        var consolidatedInventory =
            await _analytics.GetConsolidatedSummaryAsync(
                query,
                cancellationToken);

        var severity =
            await _analytics.GetSeveritySummaryAsync(
                query,
                cancellationToken);

        var pairPerformance =
            await _analytics.GetPairPerformanceAsync(
                query,
                cancellationToken);

        var financial =
            await _analytics.GetFinancialSummaryAsync(
                query,
                cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();

        return Ok(new
        {
            hasData = summary is not null,
            latestAudit = summary,
            consolidatedInventory,
            severity,
            pairPerformance,
            financial
        });
    }

    [HttpGet("history")]
    public async Task<IActionResult> GetHistory(
        Guid organizationId,
        [FromQuery] AnalyticsReportingInterval interval =
            AnalyticsReportingInterval.Daily,
        [FromQuery] Guid? storeId = null,
        [FromQuery] Guid? warehouseId = null,
        [FromQuery] DateTimeOffset? fromUtc = null,
        [FromQuery] DateTimeOffset? toUtcExclusive = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        Response.Headers["Cache-Control"] = "no-store";
        Response.Headers["Pragma"] = "no-cache";

        if (!Request.IsHttps)
        {
            return Unauthorized();
        }

        if (Request.Headers.TryGetValue(
                "Sec-Fetch-Site", out var fetchSite))
        {
            if (fetchSite.Count != 1 ||
                !string.Equals(
                    fetchSite[0],
                    "same-origin",
                    StringComparison.Ordinal))
            {
                return StatusCode(403);
            }
        }

        if (organizationId == Guid.Empty)
        {
            return StatusCode(403);
        }

        var verified = await _resolver.ResolveAsync(
            HttpContext,
            organizationId,
            cancellationToken);

        if (verified is null ||
            verified.OrganizationId != organizationId ||
            !_permissions.HasPermission(
                verified,
                OrganizationPermission.ViewDashboard) ||
            !_permissions.HasPermission(
                verified,
                OrganizationPermission.ViewAuditReports))
        {
            return StatusCode(403);
        }

        if (!Enum.IsDefined(interval))
        {
            ModelState.AddModelError(
                nameof(interval),
                "Unsupported reporting interval.");

            return ValidationProblem(ModelState);
        }

        var query = new InventoryAnalyticsQuery(
            verified.OrganizationId,
            storeId,
            warehouseId,
            fromUtc?.UtcDateTime,
            toUtcExclusive?.UtcDateTime);

        try
        {
            query.Validate();
        }
        catch (ArgumentException exception)
        {
            ModelState.AddModelError(
                exception.ParamName ?? "query",
                exception.Message);

            return ValidationProblem(ModelState);
        }

        var periods =
            await _analytics.GetHistoricalInventoryAsync(
                query,
                interval,
                cancellationToken);

        var recoveryPeriods =
            await _analytics.GetHistoricalRecoveryAsync(
                query,
                interval,
                cancellationToken);

        return Ok(new
        {
            hasData = periods.Count > 0,
            hasFinancialData = recoveryPeriods.Count > 0,
            interval = interval.ToString(),
            fromUtc = query.FromUtc,
            toUtcExclusive = query.ToUtcExclusive,
            periods,
            recoveryPeriods
        });
    }
}

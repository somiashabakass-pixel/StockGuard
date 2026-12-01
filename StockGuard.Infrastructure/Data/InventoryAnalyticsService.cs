using Microsoft.EntityFrameworkCore;
using StockGuard.Core.Models.Analytics;
using StockGuard.Infrastructure.Data.Entities;

namespace StockGuard.Infrastructure.Data;

public sealed class InventoryAnalyticsService
{
    private readonly StockGuardDbContext _context;

    public InventoryAnalyticsService(
        StockGuardDbContext context)
    {
        _context = context;
    }

    private IQueryable<AuditRun> CreateCompletedAuditQuery(
        InventoryAnalyticsQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);

        query.Validate();

        var audits = _context.AuditRuns
            .AsNoTracking()
            .Where(audit =>
                audit.OrganizationId == query.OrganizationId &&
                audit.Status == "Completed" &&
                audit.CompletedAtUtc.HasValue);

        if (query.StoreId.HasValue)
        {
            audits = audits.Where(audit =>
                audit.StoreId == query.StoreId.Value);
        }

        if (query.WarehouseId.HasValue)
        {
            audits = audits.Where(audit =>
                audit.WarehouseId == query.WarehouseId.Value);
        }

        if (query.FromUtc.HasValue)
        {
            audits = audits.Where(audit =>
                audit.CompletedAtUtc >= query.FromUtc.Value);
        }

        if (query.ToUtcExclusive.HasValue)
        {
            audits = audits.Where(audit =>
                audit.CompletedAtUtc < query.ToUtcExclusive.Value);
        }

        return audits;
    }

    public async Task<InventoryAnalyticsSummary?>
        GetLatestAuditAsync(
            InventoryAnalyticsQuery query,
            CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return await CreateCompletedAuditQuery(query)
            .OrderByDescending(audit => audit.CompletedAtUtc)
            .ThenByDescending(audit => audit.Id)
            .Select(audit => new InventoryAnalyticsSummary(
                audit.Id,
                audit.StoreId,
                audit.WarehouseId,
                audit.StartedAtUtc,
                audit.CompletedAtUtc!.Value,
                audit.TotalProducts,
                audit.MatchingProducts,
                audit.MismatchedProducts,
                audit.MissingProducts,
                audit.TotalUnitsDiscrepancy))
            .FirstOrDefaultAsync(cancellationToken);
    }
}

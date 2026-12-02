using Microsoft.EntityFrameworkCore;
using StockGuard.Core.Integrations.Models;
using StockGuard.Infrastructure.Data;

namespace StockGuard.Infrastructure.Integrations;

public sealed class IntegrationConnectionService
{
    private readonly StockGuardDbContext _db;

    public IntegrationConnectionService(StockGuardDbContext db)
    {
        ArgumentNullException.ThrowIfNull(db);

        _db = db;
    }

    public async Task<IntegrationConnectionSummary?> GetAsync(
        Guid organizationId,
        Guid storeId,
        IntegrationProvider provider,
        CancellationToken cancellationToken = default)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException(
                "Organization identifier is required.",
                nameof(organizationId));
        }

        if (storeId == Guid.Empty)
        {
            throw new ArgumentException(
                "Store identifier is required.",
                nameof(storeId));
        }

        if (!Enum.IsDefined(provider))
        {
            throw new ArgumentOutOfRangeException(
                nameof(provider));
        }

        cancellationToken.ThrowIfCancellationRequested();

        return await _db.IntegrationConnections
            .AsNoTracking()
            .Where(connection =>
                connection.OrganizationId == organizationId &&
                connection.StoreId == storeId &&
                connection.Provider == provider &&
                connection.Organization.IsActive &&
                connection.Store.IsActive)
            .Select(connection =>
                new IntegrationConnectionSummary(
                    connection.Id,
                    connection.OrganizationId,
                    connection.StoreId,
                    connection.Provider,
                    connection.Status,
                    connection.ExternalStoreDomain,
                    connection.ExternalStoreId,
                    connection.ExternalStoreName,
                    connection.CreatedAtUtc,
                    connection.UpdatedAtUtc,
                    connection.ConnectedAtUtc,
                    connection.LastVerifiedAtUtc,
                    connection.DisconnectedAtUtc,
                    connection.LastFailureCode))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<Guid?> CreatePendingAsync(
        Guid organizationId,
        Guid storeId,
        IntegrationProvider provider,
        CancellationToken cancellationToken = default)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException(
                "Organization identifier is required.",
                nameof(organizationId));
        }

        if (storeId == Guid.Empty)
        {
            throw new ArgumentException(
                "Store identifier is required.",
                nameof(storeId));
        }

        if (provider != IntegrationProvider.Shopify)
        {
            throw new ArgumentOutOfRangeException(
                nameof(provider));
        }

        cancellationToken.ThrowIfCancellationRequested();

        if (_db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException(
                "Connection initialization requires a managed transaction.");
        }

        var store = await _db.Stores
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item =>
                    item.OrganizationId == organizationId &&
                    item.Id == storeId &&
                    item.IsActive &&
                    item.Organization.IsActive,
                cancellationToken);

        if (store is null)
        {
            return null;
        }

        var existing = await _db.IntegrationConnections
            .AsNoTracking()
            .SingleOrDefaultAsync(
                connection =>
                    connection.OrganizationId == organizationId &&
                    connection.StoreId == storeId &&
                    connection.Provider == provider,
                cancellationToken);

        if (existing is not null)
        {
            return existing.Id;
        }

        var domain = store.ShopifyDomain
            .Trim()
            .ToLowerInvariant();

        if (!System.Text.RegularExpressions.Regex.IsMatch(
                domain,
                @"\A[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.myshopify\.com\z",
                System.Text.RegularExpressions.RegexOptions.CultureInvariant,
                TimeSpan.FromMilliseconds(100)))
        {
            throw new InvalidOperationException(
                "The registered store domain is invalid.");
        }

        var now = DateTime.UtcNow;

        var connection =
            new StockGuard.Infrastructure.Data.Entities.IntegrationConnection
            {
                OrganizationId = organizationId,
                StoreId = storeId,
                Provider = provider,
                Status = IntegrationConnectionStatus.PendingAuthorization,
                ExternalStoreDomain = domain,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };

        _db.IntegrationConnections.Add(connection);

        await _db.SaveChangesAsync(cancellationToken);

        return connection.Id;
    }
}

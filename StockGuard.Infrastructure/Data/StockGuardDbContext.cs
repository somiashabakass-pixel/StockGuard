using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using StockGuard.Infrastructure.Data.Entities;

namespace StockGuard.Infrastructure.Data;

public class StockGuardDbContext
    : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>
{
    public StockGuardDbContext(
        DbContextOptions<StockGuardDbContext> options)
        : base(options)
    {
    }

    public DbSet<Organization> Organizations
        => Set<Organization>();

    public DbSet<IntegrationConnection> IntegrationConnections => Set<IntegrationConnection>();

    public DbSet<Store> Stores
        => Set<Store>();

    public DbSet<Warehouse> Warehouses
        => Set<Warehouse>();

    public DbSet<AuditRun> AuditRuns
        => Set<AuditRun>();

    public DbSet<AuditResultEntity> AuditResults
        => Set<AuditResultEntity>();

    public DbSet<OrganizationMembership> OrganizationMemberships
        => Set<OrganizationMembership>();

    public DbSet<UserSession> UserSessions
        => Set<UserSession>();

    public DbSet<InventoryValuation> InventoryValuations
        => Set<InventoryValuation>();

    public DbSet<FinancialLossCase> FinancialLossCases
        => Set<FinancialLossCase>();

    public DbSet<FinancialExposure> FinancialExposures
        => Set<FinancialExposure>();

    public DbSet<FinancialRecoveryTransaction> FinancialRecoveryTransactions
        => Set<FinancialRecoveryTransaction>();

    private AuditTransactionAuthorization? _auditAuthorization;

    private sealed record AuditTransactionAuthorization(
        Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction Transaction,
        Guid UserId,
        Guid SessionId,
        Guid OrganizationId,
        Guid StoreId,
        Guid WarehouseId);

    internal void BindAuditAuthorization(
        Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction,
        Guid userId,
        Guid sessionId,
        Guid organizationId,
        Guid storeId,
        Guid warehouseId)
    {
        ArgumentNullException.ThrowIfNull(transaction);

        if (!ReferenceEquals(
                Database.CurrentTransaction,
                transaction) ||
            userId == Guid.Empty ||
            sessionId == Guid.Empty ||
            organizationId == Guid.Empty ||
            storeId == Guid.Empty ||
            warehouseId == Guid.Empty)
        {
            throw new InvalidOperationException(
                "Invalid audit transaction authorization.");
        }

        if (_auditAuthorization is not null &&
            ReferenceEquals(
                _auditAuthorization.Transaction,
                transaction))
        {
            throw new InvalidOperationException(
                "Audit transaction authorization is already bound.");
        }

        _auditAuthorization =
            new AuditTransactionAuthorization(
                transaction,
                userId,
                sessionId,
                organizationId,
                storeId,
                warehouseId);
    }

    internal bool HasAuditAuthorization(Guid organizationId)
    {
        var authorization = _auditAuthorization;

        return authorization is not null &&
            ReferenceEquals(
                Database.CurrentTransaction,
                authorization.Transaction) &&
            authorization.OrganizationId == organizationId;
    }

    internal bool HasAuditAuthorization(
        Guid organizationId,
        Guid storeId,
        Guid warehouseId)
    {
        var authorization = _auditAuthorization;

        return authorization is not null &&
            ReferenceEquals(
                Database.CurrentTransaction,
                authorization.Transaction) &&
            authorization.OrganizationId == organizationId &&
            authorization.StoreId == storeId &&
            authorization.WarehouseId == warehouseId;
    }

    internal bool HasExactAuditAuthorization(
        Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction,
        Guid userId,
        Guid sessionId,
        Guid organizationId,
        Guid storeId,
        Guid warehouseId)
    {
        var authorization = _auditAuthorization;

        return authorization is not null &&
            ReferenceEquals(
                Database.CurrentTransaction,
                transaction) &&
            ReferenceEquals(
                authorization.Transaction,
                transaction) &&
            authorization.UserId == userId &&
            authorization.SessionId == sessionId &&
            authorization.OrganizationId == organizationId &&
            authorization.StoreId == storeId &&
            authorization.WarehouseId == warehouseId;
    }

    protected override void OnModelCreating(
        ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.ApplyConfigurationsFromAssembly(
            typeof(StockGuardDbContext).Assembly);
    }
}

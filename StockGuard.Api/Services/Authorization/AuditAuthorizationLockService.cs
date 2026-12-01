using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using StockGuard.Api.Services.Auth;
using StockGuard.Infrastructure.Data;

namespace StockGuard.Api.Services.Authorization;

public sealed class AuditAuthorizationLockService
{
    private readonly StockGuardDbContext _db;
    private readonly SessionValidationService _sessions;
    private readonly SessionCookieService _cookies;
    private readonly OrganizationPermissionService _permissions;

    public AuditAuthorizationLockService(
        StockGuardDbContext db,
        SessionValidationService sessions,
        SessionCookieService cookies,
        OrganizationPermissionService permissions)
    {
        _db = db;
        _sessions = sessions;
        _cookies = cookies;
        _permissions = permissions;
    }

    internal async Task<IDbContextTransaction?> AcquireAsync(
        HttpContext httpContext,
        VerifiedOrganizationContext verified,
        Guid storeId,
        Guid warehouseId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(verified);

        cancellationToken.ThrowIfCancellationRequested();

        if (!httpContext.Request.IsHttps ||
            storeId == Guid.Empty ||
            warehouseId == Guid.Empty)
        {
            return null;
        }

        var token = _cookies.Read(httpContext.Request);

        var initialSession = await _sessions.ValidateAsync(
            token, cancellationToken);

        if (!initialSession.Succeeded ||
            initialSession.UserId != verified.UserId ||
            initialSession.SessionId is not Guid sessionId ||
            verified.SessionId != sessionId)
        {
            return null;
        }

        var userId = verified.UserId;
        var organizationId = verified.OrganizationId;

        var transaction =
            await _db.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted,
                cancellationToken);

        bool acquired = false;

        try
        {
            var users = await _db.Users
                .FromSqlInterpolated(
                    $"""
                    SELECT * FROM users
                    WHERE "Id" = {userId}
                    FOR SHARE
                    """)
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            if (users.Count != 1)
            {
                return null;
            }

            var sessions = await _db.UserSessions
                .FromSqlInterpolated(
                    $"""
                    SELECT * FROM user_sessions
                    WHERE "Id" = {sessionId}
                    AND "UserId" = {userId}
                    FOR SHARE
                    """)
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            if (sessions.Count != 1)
            {
                return null;
            }

            var organizations = await _db.Organizations
                .FromSqlInterpolated(
                    $"""
                    SELECT * FROM organizations
                    WHERE "Id" = {organizationId}
                    FOR SHARE
                    """)
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            if (organizations.Count != 1 ||
                !organizations[0].IsActive)
            {
                return null;
            }

            var memberships = await _db.OrganizationMemberships
                .FromSqlInterpolated(
                    $"""
                    SELECT * FROM organization_memberships
                    WHERE "UserId" = {userId}
                    AND "OrganizationId" = {organizationId}
                    FOR SHARE
                    """)
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            if (memberships.Count != 1 ||
                !memberships[0].IsActive ||
                !Enum.IsDefined(memberships[0].Role))
            {
                return null;
            }

            var currentContext =
                new VerifiedOrganizationContext(
                    userId,
                    organizationId,
                    memberships[0].Role,
                    sessionId);

            if (!_permissions.HasPermission(
                currentContext,
                OrganizationPermission.RunAudits))
            {
                return null;
            }

            var stores = await _db.Stores
                .FromSqlInterpolated(
                    $"""
                    SELECT * FROM stores
                    WHERE "Id" = {storeId}
                    AND "OrganizationId" = {organizationId}
                    FOR SHARE
                    """)
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            if (stores.Count != 1 ||
                !stores[0].IsActive)
            {
                return null;
            }

            var warehouses = await _db.Warehouses
                .FromSqlInterpolated(
                    $"""
                    SELECT * FROM warehouses
                    WHERE "Id" = {warehouseId}
                    AND "OrganizationId" = {organizationId}
                    FOR SHARE
                    """)
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            if (warehouses.Count != 1 ||
                !warehouses[0].IsActive)
            {
                return null;
            }

            var currentSession = await _sessions.ValidateAsync(
                token, cancellationToken);

            if (!currentSession.Succeeded ||
                currentSession.UserId != userId ||
                currentSession.SessionId != sessionId)
            {
                return null;
            }

            cancellationToken.ThrowIfCancellationRequested();

            _db.BindAuditAuthorization(
                transaction,
                userId,
                sessionId,
                organizationId,
                storeId,
                warehouseId);

            acquired = true;

            return transaction;
        }
        finally
        {
            if (!acquired)
            {
                await transaction.DisposeAsync();
            }
        }
    }

    internal async Task<bool> TryCommitAsync(
        IDbContextTransaction transaction,
        HttpContext httpContext,
        VerifiedOrganizationContext verified,
        Guid storeId,
        Guid warehouseId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(verified);

        cancellationToken.ThrowIfCancellationRequested();

        if (!httpContext.Request.IsHttps ||
            verified.SessionId is not Guid sessionId ||
            !_db.HasExactAuditAuthorization(
                transaction,
                verified.UserId,
                sessionId,
                verified.OrganizationId,
                storeId,
                warehouseId))
        {
            return false;
        }

        var token = _cookies.Read(httpContext.Request);

        var session = await _sessions.ValidateAsync(
            token,
            cancellationToken);

        if (!session.Succeeded ||
            session.UserId != verified.UserId ||
            session.SessionId != sessionId)
        {
            return false;
        }

        cancellationToken.ThrowIfCancellationRequested();

        await transaction.CommitAsync(cancellationToken);

        return true;
    }

}

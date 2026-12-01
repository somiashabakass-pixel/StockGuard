using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using StockGuard.Api.Services.Auth;
using StockGuard.Infrastructure.Data;

namespace StockGuard.Api.Services.Authorization;

public sealed class OrganizationManagementAuthorizationService
{
    private ManagementAuthorizationBinding? _binding;

    private sealed record ManagementAuthorizationBinding(
        IDbContextTransaction Transaction,
        Guid UserId,
        Guid SessionId,
        Guid OrganizationId,
        OrganizationPermission Permission);

    private readonly StockGuardDbContext _db;
    private readonly SessionValidationService _sessions;
    private readonly SessionCookieService _cookies;
    private readonly OrganizationPermissionService _permissions;

    public OrganizationManagementAuthorizationService(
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
        OrganizationPermission permission,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(verified);

        cancellationToken.ThrowIfCancellationRequested();

        if (!httpContext.Request.IsHttps ||
            verified.SessionId is not Guid sessionId)
        {
            return null;
        }

        var token = _cookies.Read(httpContext.Request);

        var initialSession = await _sessions.ValidateAsync(
            token, cancellationToken);

        if (!initialSession.Succeeded ||
            initialSession.UserId != verified.UserId ||
            initialSession.SessionId != sessionId)
        {
            return null;
        }

        var userId = verified.UserId;
        var organizationId = verified.OrganizationId;

        var transaction =
            await _db.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted,
                cancellationToken);

        var acquired = false;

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
                    FOR UPDATE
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
                currentContext, permission))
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

            _binding = new ManagementAuthorizationBinding(
                transaction,
                userId,
                sessionId,
                organizationId,
                permission);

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
        OrganizationPermission permission,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(verified);

        cancellationToken.ThrowIfCancellationRequested();

        if (!httpContext.Request.IsHttps ||
            verified.SessionId is not Guid sessionId ||
            !ReferenceEquals(
                _db.Database.CurrentTransaction,
                transaction))
        {
            return false;
        }

        var binding = _binding;

        if (binding is null ||
            !ReferenceEquals(binding.Transaction, transaction) ||
            binding.UserId != verified.UserId ||
            binding.SessionId != sessionId ||
            binding.OrganizationId != verified.OrganizationId ||
            binding.Permission != permission)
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

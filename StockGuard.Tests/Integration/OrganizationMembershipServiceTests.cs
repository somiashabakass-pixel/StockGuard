using System.Security.Claims;
using StockGuard.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;
using StockGuard.Api.Services.Authorization;
using StockGuard.Infrastructure.Data;
using StockGuard.Infrastructure.Data.Entities;

namespace StockGuard.Tests.Integration;

public sealed class OrganizationMembershipServiceTests
{
    private static async Task WithMembershipAsync(
        Func<Guid, Guid, Task> test,
        OrganizationRole role = OrganizationRole.Owner,
        bool userActive = true,
        bool emailConfirmed = true,
        bool organizationActive = true,
        bool membershipActive = true)
    {
        await using var db = TestDatabase.CreateContext();

        Assert.Equal(
            "stockguard_test",
            db.Database.GetDbConnection().Database);

        var email = $"{Guid.NewGuid():N}@example.test";

        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            Email = email,
            UserName = email,
            NormalizedEmail = email.ToUpperInvariant(),
            NormalizedUserName = email.ToUpperInvariant(),
            FirstName = "Membership",
            LastName = "Test",
            EmailConfirmed = emailConfirmed,
            IsActive = userActive,
            SecurityStamp = Guid.NewGuid().ToString("N")
        };

        var organization = new Organization
        {
            Id = Guid.NewGuid(),
            Name = $"Membership Test {Guid.NewGuid():N}",
            IsActive = organizationActive
        };

        var membership = new OrganizationMembership
        {
            UserId = user.Id,
            OrganizationId = organization.Id,
            Role = role,
            IsActive = membershipActive
        };

        db.Users.Add(user);
        db.Organizations.Add(organization);
        db.OrganizationMemberships.Add(membership);

        try
        {
            await db.SaveChangesAsync();

            await test(user.Id, organization.Id);
        }
        finally
        {
            await using var cleanup =
                TestDatabase.CreateContext();

            await using var transaction =
                await cleanup.Database.BeginTransactionAsync();

            await cleanup.OrganizationMemberships
                .Where(x =>
                    x.UserId == user.Id &&
                    x.OrganizationId == organization.Id)
                .ExecuteDeleteAsync();

            await cleanup.Users
                .Where(x => x.Id == user.Id)
                .ExecuteDeleteAsync();

            await cleanup.Organizations
                .Where(x => x.Id == organization.Id)
                .ExecuteDeleteAsync();

            await transaction.CommitAsync();
        }
    }

    private static async Task<OrganizationRole?> GetRoleAsync(
        Guid userId,
        Guid organizationId)
    {
        await using var db = TestDatabase.CreateContext();

        var service = new OrganizationMembershipService(db);

        return await service.GetActiveRoleAsync(
            userId,
            organizationId);
    }

    [Theory]
    [InlineData(OrganizationRole.Owner)]
    [InlineData(OrganizationRole.Admin)]
    [InlineData(OrganizationRole.Analyst)]
    [InlineData(OrganizationRole.Viewer)]
    public async Task ActiveMembership_ReturnsCorrectRole(
        OrganizationRole role)
    {
        await WithMembershipAsync(
            async (userId, organizationId) =>
            {
                Assert.Equal(
                    role,
                    await GetRoleAsync(userId, organizationId));
            },
            role: role);
    }

    [Fact]
    public async Task CrossOrganizationAccess_IsDenied()
    {
        await WithMembershipAsync(async (userA, organizationA) =>
        {
            await WithMembershipAsync(async (userB, organizationB) =>
            {
                Assert.NotNull(
                    await GetRoleAsync(userA, organizationA));

                Assert.NotNull(
                    await GetRoleAsync(userB, organizationB));

                Assert.Null(
                    await GetRoleAsync(userA, organizationB));

                Assert.Null(
                    await GetRoleAsync(userB, organizationA));
            });
        });
    }

    [Fact]
    public async Task InactiveMembership_IsDenied()
    {
        await WithMembershipAsync(
            async (userId, organizationId) =>
            {
                Assert.Null(
                    await GetRoleAsync(userId, organizationId));
            },
            membershipActive: false);
    }

    [Fact]
    public async Task InactiveOrganization_IsDenied()
    {
        await WithMembershipAsync(
            async (userId, organizationId) =>
            {
                Assert.Null(
                    await GetRoleAsync(userId, organizationId));
            },
            organizationActive: false);
    }

    [Fact]
    public async Task InactiveCustomer_IsDenied()
    {
        await WithMembershipAsync(
            async (userId, organizationId) =>
            {
                Assert.Null(
                    await GetRoleAsync(userId, organizationId));
            },
            userActive: false);
    }

    [Fact]
    public async Task UnconfirmedCustomer_IsDenied()
    {
        await WithMembershipAsync(
            async (userId, organizationId) =>
            {
                Assert.Null(
                    await GetRoleAsync(userId, organizationId));
            },
            emailConfirmed: false);
    }

    [Fact]
    public async Task UnknownCustomer_IsDenied()
    {
        await WithMembershipAsync(async (_, organizationId) =>
        {
            Assert.Null(
                await GetRoleAsync(
                    Guid.NewGuid(),
                    organizationId));
        });
    }

    [Fact]
    public async Task UnknownOrganization_IsDenied()
    {
        await WithMembershipAsync(async (userId, _) =>
        {
            Assert.Null(
                await GetRoleAsync(
                    userId,
                    Guid.NewGuid()));
        });
    }

    [Fact]
    public async Task EmptyCustomerId_IsDenied()
    {
        Assert.Null(
            await GetRoleAsync(
                Guid.Empty,
                Guid.NewGuid()));
    }

    [Fact]
    public async Task EmptyOrganizationId_IsDenied()
    {
        Assert.Null(
            await GetRoleAsync(
                Guid.NewGuid(),
                Guid.Empty));
    }

    [Fact]
    public async Task RevokedMembership_IsImmediatelyDenied()
    {
        await WithMembershipAsync(async (userId, organizationId) =>
        {
            await using var db = TestDatabase.CreateContext();

            var service = new OrganizationMembershipService(db);

            Assert.Equal(
                OrganizationRole.Owner,
                await service.GetActiveRoleAsync(
                    userId, organizationId));

            await using var update = TestDatabase.CreateContext();

            var affected = await update.OrganizationMemberships
                .Where(x =>
                    x.UserId == userId &&
                    x.OrganizationId == organizationId)
                .ExecuteUpdateAsync(setters =>
                    setters.SetProperty(x => x.IsActive, false));

            Assert.Equal(1, affected);

            Assert.Null(
                await service.GetActiveRoleAsync(
                    userId, organizationId));
        });
    }

    [Fact]
    public async Task ChangedRole_IsImmediatelyReflected()
    {
        await WithMembershipAsync(async (userId, organizationId) =>
        {
            await using var db = TestDatabase.CreateContext();

            var service = new OrganizationMembershipService(db);

            Assert.Equal(
                OrganizationRole.Owner,
                await service.GetActiveRoleAsync(
                    userId, organizationId));

            await using var update = TestDatabase.CreateContext();

            var affected = await update.OrganizationMemberships
                .Where(x =>
                    x.UserId == userId &&
                    x.OrganizationId == organizationId)
                .ExecuteUpdateAsync(setters =>
                    setters.SetProperty(
                        x => x.Role,
                        OrganizationRole.Viewer));

            Assert.Equal(1, affected);

            Assert.Equal(
                OrganizationRole.Viewer,
                await service.GetActiveRoleAsync(
                    userId, organizationId));
        });
    }

    [Fact]
    public async Task CancelledRequest_ThrowsCancellation()
    {
        await using var db = TestDatabase.CreateContext();

        var service = new OrganizationMembershipService(db);

        using var cancellation = new CancellationTokenSource();

        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () =>
            {
                await service.GetActiveRoleAsync(
                    Guid.NewGuid(),
                    Guid.NewGuid(),
                    cancellation.Token);
            });
    }

    private static ClaimsPrincipal CreateResolverPrincipal(
        Guid userId,
        string claimedRole = "Owner")
    {
        return new ClaimsPrincipal(
            new ClaimsIdentity(
                new[]
                {
                    new Claim(
                        ClaimTypes.NameIdentifier,
                        userId.ToString("D")),

                    new Claim(
                        SessionAuthenticationHandler.SessionIdClaim,
                        Guid.NewGuid().ToString("D")),

                    new Claim(
                        ClaimTypes.Role,
                        claimedRole)
                },
                SessionAuthenticationHandler.SchemeName));
    }

    private static async Task<VerifiedOrganizationContext?>
        ResolveContextAsync(
            Guid userId,
            Guid organizationId)
    {
        await using var db = TestDatabase.CreateContext();

        var resolver = new OrganizationContextResolver(
            new OrganizationMembershipService(db));

        return await resolver.ResolveAsync(
            CreateResolverPrincipal(userId),
            organizationId);
    }

    [Theory]
    [InlineData(OrganizationRole.Owner)]
    [InlineData(OrganizationRole.Admin)]
    [InlineData(OrganizationRole.Analyst)]
    [InlineData(OrganizationRole.Viewer)]
    public async Task Resolver_ReturnsVerifiedContext(
        OrganizationRole role)
    {
        await WithMembershipAsync(
            async (userId, organizationId) =>
            {
                await using var db = TestDatabase.CreateContext();

                var resolver = new OrganizationContextResolver(
                    new OrganizationMembershipService(db));

                var principal = CreateResolverPrincipal(userId);

                var sessionId = Guid.Parse(
                    principal.FindFirst(
                        SessionAuthenticationHandler.SessionIdClaim)!.Value);

                var result = await resolver.ResolveAsync(
                    principal,
                    organizationId);

                Assert.NotNull(result);
                Assert.Equal(sessionId, result.SessionId);
                Assert.Equal(userId, result.UserId);
                Assert.Equal(organizationId, result.OrganizationId);
                Assert.Equal(role, result.Role);
            },
            role: role);
    }

    [Fact]
    public async Task Resolver_DistinctSessionIdentities_ArePreserved()
    {
        await WithMembershipAsync(async (userId, organizationId) =>
        {
            await using var db = TestDatabase.CreateContext();

            var resolver = new OrganizationContextResolver(
                new OrganizationMembershipService(db));

            var firstPrincipal = CreateResolverPrincipal(userId);
            var secondPrincipal = CreateResolverPrincipal(userId);

            var firstSessionId = Guid.Parse(
                firstPrincipal.FindFirst(
                    SessionAuthenticationHandler.SessionIdClaim)!.Value);

            var secondSessionId = Guid.Parse(
                secondPrincipal.FindFirst(
                    SessionAuthenticationHandler.SessionIdClaim)!.Value);

            Assert.NotEqual(firstSessionId, secondSessionId);

            var first = await resolver.ResolveAsync(
                firstPrincipal,
                organizationId);

            var second = await resolver.ResolveAsync(
                secondPrincipal,
                organizationId);

            Assert.NotNull(first);
            Assert.NotNull(second);

            Assert.Equal(userId, first.UserId);
            Assert.Equal(userId, second.UserId);

            Assert.Equal(firstSessionId, first.SessionId);
            Assert.Equal(secondSessionId, second.SessionId);

            Assert.NotEqual(first.SessionId, second.SessionId);
        });
    }

    [Fact]
    public async Task Resolver_CrossOrganizationAccess_IsDenied()
    {
        await WithMembershipAsync(async (userA, organizationA) =>
        {
            await WithMembershipAsync(async (userB, organizationB) =>
            {
                Assert.NotNull(
                    await ResolveContextAsync(userA, organizationA));

                Assert.NotNull(
                    await ResolveContextAsync(userB, organizationB));

                Assert.Null(
                    await ResolveContextAsync(userA, organizationB));

                Assert.Null(
                    await ResolveContextAsync(userB, organizationA));
            });
        });
    }

    [Theory]
    [InlineData(false, true, true, true)]
    [InlineData(true, false, true, true)]
    [InlineData(true, true, false, true)]
    [InlineData(true, true, true, false)]
    public async Task Resolver_InactiveAccess_IsDenied(
        bool userActive,
        bool emailConfirmed,
        bool organizationActive,
        bool membershipActive)
    {
        await WithMembershipAsync(
            async (userId, organizationId) =>
            {
                Assert.Null(
                    await ResolveContextAsync(
                        userId,
                        organizationId));
            },
            userActive: userActive,
            emailConfirmed: emailConfirmed,
            organizationActive: organizationActive,
            membershipActive: membershipActive);
    }

    [Fact]
    public async Task Resolver_UnknownOrganization_IsDenied()
    {
        await WithMembershipAsync(async (userId, _) =>
        {
            Assert.Null(
                await ResolveContextAsync(
                    userId,
                    Guid.NewGuid()));
        });
    }

    [Fact]
    public async Task Resolver_UnknownCustomer_IsDenied()
    {
        await WithMembershipAsync(async (_, organizationId) =>
        {
            Assert.Null(
                await ResolveContextAsync(
                    Guid.NewGuid(),
                    organizationId));
        });
    }

    [Theory]
    [InlineData(OrganizationRole.Viewer)]
    [InlineData(OrganizationRole.Analyst)]
    [InlineData(OrganizationRole.Admin)]
    public async Task Resolver_FakeOwnerClaim_IsIgnored(
        OrganizationRole actualRole)
    {
        await WithMembershipAsync(
            async (userId, organizationId) =>
            {
                await using var db =
                    TestDatabase.CreateContext();

                var resolver =
                    new OrganizationContextResolver(
                        new OrganizationMembershipService(db));

                var principal =
                    CreateResolverPrincipal(userId, "Owner");

                Assert.True(principal.IsInRole("Owner"));

                var result = await resolver.ResolveAsync(
                    principal,
                    organizationId);

                Assert.NotNull(result);
                Assert.Equal(actualRole, result.Role);
                Assert.NotEqual(
                    OrganizationRole.Owner,
                    result.Role);
            },
            role: actualRole);
    }

    [Fact]
    public async Task Resolver_RevokedMembership_IsDenied()
    {
        await WithMembershipAsync(async (userId, organizationId) =>
        {
            await using var db = TestDatabase.CreateContext();

            var resolver = new OrganizationContextResolver(
                new OrganizationMembershipService(db));

            var principal = CreateResolverPrincipal(userId);

            Assert.NotNull(
                await resolver.ResolveAsync(
                    principal,
                    organizationId));

            await using var update =
                TestDatabase.CreateContext();

            var affected = await update.OrganizationMemberships
                .Where(x =>
                    x.UserId == userId &&
                    x.OrganizationId == organizationId)
                .ExecuteUpdateAsync(setters =>
                    setters.SetProperty(x => x.IsActive, false));

            Assert.Equal(1, affected);

            Assert.Null(
                await resolver.ResolveAsync(
                    principal,
                    organizationId));
        });
    }

    [Fact]
    public async Task Resolver_ChangedRole_IsReflected()
    {
        await WithMembershipAsync(async (userId, organizationId) =>
        {
            await using var db = TestDatabase.CreateContext();

            var resolver = new OrganizationContextResolver(
                new OrganizationMembershipService(db));

            var principal = CreateResolverPrincipal(userId);

            var before = await resolver.ResolveAsync(
                principal,
                organizationId);

            Assert.NotNull(before);
            Assert.Equal(OrganizationRole.Owner, before.Role);

            await using var update =
                TestDatabase.CreateContext();

            var affected = await update.OrganizationMemberships
                .Where(x =>
                    x.UserId == userId &&
                    x.OrganizationId == organizationId)
                .ExecuteUpdateAsync(setters =>
                    setters.SetProperty(
                        x => x.Role,
                        OrganizationRole.Viewer));

            Assert.Equal(1, affected);

            var after = await resolver.ResolveAsync(
                principal,
                organizationId);

            Assert.NotNull(after);
            Assert.Equal(OrganizationRole.Viewer, after.Role);
        });
    }

    [Fact]
    public async Task Resolver_MultipleOrganizations_AreIndependent()
    {
        await WithMembershipAsync(async (userA, organizationA) =>
        {
            await WithMembershipAsync(async (userB, organizationB) =>
            {
                await using var db =
                    TestDatabase.CreateContext();

                var membership = new OrganizationMembership
                {
                    UserId = userA,
                    OrganizationId = organizationB,
                    Role = OrganizationRole.Viewer,
                    IsActive = true
                };

                db.OrganizationMemberships.Add(membership);

                try
                {
                    await db.SaveChangesAsync();

                    var resolver =
                        new OrganizationContextResolver(
                            new OrganizationMembershipService(db));

                    var principal =
                        CreateResolverPrincipal(userA);

                    var first = await resolver.ResolveAsync(
                        principal,
                        organizationA);

                    var second = await resolver.ResolveAsync(
                        principal,
                        organizationB);

                    Assert.NotNull(first);
                    Assert.NotNull(second);

                    Assert.Equal(organizationA, first.OrganizationId);
                    Assert.Equal(organizationB, second.OrganizationId);

                    Assert.Equal(OrganizationRole.Owner, first.Role);
                    Assert.Equal(OrganizationRole.Viewer, second.Role);

                    Assert.Equal(userA, first.UserId);
                    Assert.Equal(userA, second.UserId);

                    Assert.Null(
                        await resolver.ResolveAsync(
                            CreateResolverPrincipal(userB),
                            organizationA));
                }
                finally
                {
                    await using var cleanup =
                        TestDatabase.CreateContext();

                    await cleanup.OrganizationMemberships
                        .Where(x =>
                            x.UserId == userA &&
                            x.OrganizationId == organizationB)
                        .ExecuteDeleteAsync();
                }
            });
        });
    }


    [Fact]
    public async Task Directory_ReturnsActiveOrganizations()
    {
        await WithMembershipAsync(async (userId, organizationId) =>
        {
            await using var db = TestDatabase.CreateContext();
            var service = new OrganizationMembershipService(db);

            var results = await service.GetActiveOrganizationsAsync(userId);

            var result = Assert.Single(results);
            Assert.Equal(organizationId, result.OrganizationId);
            Assert.Equal(OrganizationRole.Owner, result.Role);
            Assert.StartsWith("Membership Test", result.OrganizationName);
        });
    }

    [Theory]
    [InlineData(false, true, true, true)]
    [InlineData(true, false, true, true)]
    [InlineData(true, true, false, true)]
    [InlineData(true, true, true, false)]
    public async Task Directory_ExcludesInactiveOrUnconfirmedAccess(
        bool userActive,
        bool emailConfirmed,
        bool organizationActive,
        bool membershipActive)
    {
        await WithMembershipAsync(
            async (userId, _) =>
            {
                await using var db = TestDatabase.CreateContext();
                var service = new OrganizationMembershipService(db);

                var results = await service.GetActiveOrganizationsAsync(userId);

                Assert.Empty(results);
            },
            userActive: userActive,
            emailConfirmed: emailConfirmed,
            organizationActive: organizationActive,
            membershipActive: membershipActive);
    }

    [Fact]
    public async Task Directory_UnknownUser_ReturnsEmptyList()
    {
        await using var db = TestDatabase.CreateContext();
        var service = new OrganizationMembershipService(db);

        var results = await service.GetActiveOrganizationsAsync(Guid.NewGuid());

        Assert.Empty(results);
    }

    [Fact]
    public async Task Directory_EmptyUserId_ReturnsEmptyList()
    {
        await using var db = TestDatabase.CreateContext();
        var service = new OrganizationMembershipService(db);

        var results = await service.GetActiveOrganizationsAsync(Guid.Empty);

        Assert.Empty(results);
    }

    [Fact]
    public async Task Directory_CancelledRequest_ThrowsCancellation()
    {
        await using var db = TestDatabase.CreateContext();
        var service = new OrganizationMembershipService(db);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () =>
            {
                await service.GetActiveOrganizationsAsync(
                    Guid.NewGuid(),
                    cancellation.Token);
            });
    }}

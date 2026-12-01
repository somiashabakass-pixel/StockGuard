using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StockGuard.Infrastructure.Data;
using StockGuard.Infrastructure.Data.Entities;
using StockGuard.Tests.Integration;
using Xunit;

namespace StockGuard.Tests.Http;

public sealed class AuthenticatedTestSessionTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    public AuthenticatedTestSessionTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData(OrganizationRole.Owner)]
    [InlineData(OrganizationRole.Admin)]
    [InlineData(OrganizationRole.Analyst)]
    [InlineData(OrganizationRole.Viewer)]
    public async Task Session_AuthenticatesWithCorrectRole(
        OrganizationRole role)
    {
        await HttpTestData.InitializeAsync();

        await using var session =
            await AuthenticatedTestSession.CreateAsync(
                _factory,
                DevelopmentDataService.OrganizationId,
                role);

        using var response = await session.Client.GetAsync(
            $"/api/organizations/{session.OrganizationId:D}");

        Assert.Equal(
            HttpStatusCode.OK,
            response.StatusCode);

        using var json = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        Assert.Equal(
            session.OrganizationId,
            json.RootElement
                .GetProperty("organizationId")
                .GetGuid());

        Assert.Equal(
            role.ToString(),
            json.RootElement
                .GetProperty("role")
                .GetString());
    }

    [Fact]
    public async Task Dispose_RemovesTemporaryRecords()
    {
        await HttpTestData.InitializeAsync();

        Guid userId;
        Guid sessionId;
        Guid organizationId;

        await using (var session =
            await AuthenticatedTestSession.CreateAsync(
                _factory,
                DevelopmentDataService.OrganizationId))
        {
            userId = session.UserId;
            sessionId = session.SessionId;
            organizationId = session.OrganizationId;

            await using var db =
                TestDatabase.CreateContext();

            Assert.True(await db.Users.AnyAsync(
                x => x.Id == userId));

            Assert.True(await db.UserSessions.AnyAsync(
                x => x.Id == sessionId));

            Assert.True(await db.OrganizationMemberships.AnyAsync(
                x => x.UserId == userId &&
                     x.OrganizationId == organizationId));
        }

        await using var cleanup =
            TestDatabase.CreateContext();

        Assert.False(await cleanup.Users.AnyAsync(
            x => x.Id == userId));

        Assert.False(await cleanup.UserSessions.AnyAsync(
            x => x.Id == sessionId));

        Assert.False(await cleanup.OrganizationMemberships.AnyAsync(
            x => x.UserId == userId));

        Assert.True(await cleanup.Organizations.AnyAsync(
            x => x.Id == organizationId));
    }

    [Fact]
    public async Task EmptyOrganization_IsRejected()
    {
        await Assert.ThrowsAsync<ArgumentException>(
            () => AuthenticatedTestSession.CreateAsync(
                _factory,
                Guid.Empty));
    }

    [Fact]
    public async Task UnknownOrganization_IsRejected()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => AuthenticatedTestSession.CreateAsync(
                _factory,
                Guid.NewGuid()));
    }

    [Fact]
    public async Task UndefinedRole_IsRejected()
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => AuthenticatedTestSession.CreateAsync(
                _factory,
                DevelopmentDataService.OrganizationId,
                (OrganizationRole)999));
    }
}

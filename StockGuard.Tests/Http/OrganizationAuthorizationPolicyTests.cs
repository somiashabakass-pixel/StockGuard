using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using StockGuard.Api.Services.Auth;
using StockGuard.Api.Services.Authorization;
using Xunit;

namespace StockGuard.Tests.Http;

public sealed class OrganizationAuthorizationPolicyTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    public OrganizationAuthorizationPolicyTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    public static IEnumerable<object[]> PolicyCases()
    {
        foreach (var permission in
            Enum.GetValues<OrganizationPermission>())
        {
            yield return new object[]
            {
                permission,
                "Organization." + permission
            };
        }
    }

    [Theory]
    [MemberData(nameof(PolicyCases))]
    public async Task RegisteredPolicy_RequiresCorrectPermission(
        OrganizationPermission permission,
        string expectedName)
    {
        _factory.VerifyDatabaseIsolation();

        using var scope =
            _factory.Services.CreateScope();

        var provider = scope.ServiceProvider
            .GetRequiredService<IAuthorizationPolicyProvider>();

        Assert.Equal(
            expectedName,
            OrganizationAuthorizationPolicies
                .GetPolicyName(permission));

        var policy =
            await provider.GetPolicyAsync(expectedName);

        Assert.NotNull(policy);

        Assert.Equal(
            SessionAuthenticationHandler.SchemeName,
            Assert.Single(policy.AuthenticationSchemes));

        var requirement = Assert.Single(
            policy.Requirements
                .OfType<OrganizationPermissionRequirement>());

        Assert.Equal(
            permission,
            requirement.Permission);

        Assert.Single(
            policy.Requirements
                .OfType<DenyAnonymousAuthorizationRequirement>());

        Assert.Equal(
            2,
            policy.Requirements.Count);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(99)]
    [InlineData(int.MaxValue)]
    public void InvalidPermission_CannotCreateRequirement(
        int value)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new OrganizationPermissionRequirement(
                (OrganizationPermission)value));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(99)]
    [InlineData(int.MaxValue)]
    public void InvalidPermission_CannotCreatePolicyName(
        int value)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => OrganizationAuthorizationPolicies
                .GetPolicyName(
                    (OrganizationPermission)value));
    }

    [Theory]
    [InlineData("Organization.Unknown")]
    [InlineData("Organization.0")]
    [InlineData("Organization.999")]
    public async Task UndefinedPolicy_IsNotRegistered(
        string policyName)
    {
        _factory.VerifyDatabaseIsolation();

        using var scope =
            _factory.Services.CreateScope();

        var provider = scope.ServiceProvider
            .GetRequiredService<IAuthorizationPolicyProvider>();

        Assert.Null(
            await provider.GetPolicyAsync(policyName));
    }

    [Fact]
    public void AuthorizationHandler_IsScoped()
    {
        _factory.VerifyDatabaseIsolation();

        using var firstScope =
            _factory.Services.CreateScope();

        using var secondScope =
            _factory.Services.CreateScope();

        var first = Assert.Single(
            firstScope.ServiceProvider
                .GetServices<IAuthorizationHandler>()
                .OfType<OrganizationPermissionHandler>());

        var repeated = Assert.Single(
            firstScope.ServiceProvider
                .GetServices<IAuthorizationHandler>()
                .OfType<OrganizationPermissionHandler>());

        var second = Assert.Single(
            secondScope.ServiceProvider
                .GetServices<IAuthorizationHandler>()
                .OfType<OrganizationPermissionHandler>());

        Assert.Same(first, repeated);

        Assert.NotSame(first, second);
    }

    [Fact]
    public void PolicyNames_AreUniqueAndComplete()
    {
        var permissions =
            Enum.GetValues<OrganizationPermission>();

        Assert.Equal(14, permissions.Length);

        var names = permissions
            .Select(
                OrganizationAuthorizationPolicies.GetPolicyName)
            .ToArray();

        Assert.Equal(
            permissions.Length,
            names.Distinct(
                StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void NullServiceCollection_IsRejected()
    {
        Assert.Throws<ArgumentNullException>(
            () => OrganizationAuthorizationPolicies
                .AddOrganizationAuthorization(null!));
    }
}

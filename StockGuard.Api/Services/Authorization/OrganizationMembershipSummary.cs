using StockGuard.Infrastructure.Data.Entities;

namespace StockGuard.Api.Services.Authorization;

public sealed record OrganizationMembershipSummary(
    Guid OrganizationId,
    string OrganizationName,
    OrganizationRole Role);

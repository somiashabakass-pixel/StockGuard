namespace StockGuard.Core.Integrations.Models;

public static class IntegrationConnectionLifecycle
{
    public static bool CanTransition(
        IntegrationConnectionStatus current,
        IntegrationConnectionStatus next)
    {
        if (!Enum.IsDefined(current) ||
            !Enum.IsDefined(next))
        {
            return false;
        }

        if (current == next)
        {
            return true;
        }

        return current switch
        {
            IntegrationConnectionStatus.PendingAuthorization =>
                next is
                    IntegrationConnectionStatus.Connected or
                    IntegrationConnectionStatus.Disconnected or
                    IntegrationConnectionStatus.Revoked,

            IntegrationConnectionStatus.Connected =>
                next is
                    IntegrationConnectionStatus.ReauthorizationRequired or
                    IntegrationConnectionStatus.Disconnected or
                    IntegrationConnectionStatus.Revoked,

            IntegrationConnectionStatus.ReauthorizationRequired =>
                next is
                    IntegrationConnectionStatus.PendingAuthorization or
                    IntegrationConnectionStatus.Disconnected or
                    IntegrationConnectionStatus.Revoked,

            IntegrationConnectionStatus.Disconnected =>
                next is
                    IntegrationConnectionStatus.PendingAuthorization or
                    IntegrationConnectionStatus.Revoked,

            IntegrationConnectionStatus.Revoked =>
                next == IntegrationConnectionStatus.PendingAuthorization,

            _ => false
        };
    }

    public static void EnsureTransition(
        IntegrationConnectionStatus current,
        IntegrationConnectionStatus next)
    {
        if (!CanTransition(current, next))
        {
            throw new InvalidOperationException(
                $"Invalid integration connection transition: {current} to {next}.");
        }
    }
}

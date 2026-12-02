namespace StockGuard.Core.Integrations.Models;

public enum SynchronizationStatus
{
    Pending = 1,
    Running = 2,
    Completed = 3,
    Failed = 4,
    Cancelled = 5
}

using StockGuard.Core.Models;

namespace StockGuard.Core.Services;

public static class InventoryValidationService
{
    public const int MaximumSkuLength = 255;

    public static string NormalizeSku(string sku)
    {
        ArgumentNullException.ThrowIfNull(sku);

        string normalized = sku.Trim().ToUpperInvariant();

        if (normalized.Length == 0)
        {
            throw new ArgumentException(
                "SKU must not be empty.",
                nameof(sku));
        }

        if (normalized.Length > MaximumSkuLength)
        {
            throw new ArgumentException(
                "SKU exceeds the maximum supported length.",
                nameof(sku));
        }

        if (sku.Any(char.IsControl))
        {
            throw new ArgumentException(
                "SKU contains unsupported control characters.",
                nameof(sku));
        }

        return normalized;
    }

    public static Dictionary<string, int> CreateInventoryIndex(
        IEnumerable<InventoryRecord> inventory,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(inventory);

        cancellationToken.ThrowIfCancellationRequested();

        Dictionary<string, int> index =
            new(StringComparer.Ordinal);

        foreach (InventoryRecord item in inventory)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (item is null)
            {
                throw new ArgumentException(
                    "Inventory contains an invalid record.",
                    nameof(inventory));
            }

            string sku = NormalizeSku(item.SKU);

            if (item.Quantity < 0)
            {
                throw new ArgumentException(
                    "Inventory quantities must not be negative.",
                    nameof(inventory));
            }

            if (!index.TryAdd(sku, item.Quantity))
            {
                throw new ArgumentException(
                    "Inventory contains a duplicate SKU.",
                    nameof(inventory));
            }
        }

        cancellationToken.ThrowIfCancellationRequested();

        return index;
    }
}
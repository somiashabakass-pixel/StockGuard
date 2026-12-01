using StockGuard.Core.Models;
using StockGuard.Core.Services;
using Xunit;

namespace StockGuard.Tests;

public class InventoryIntegrityTests
{
    [Fact]
    public void CompareInventory_NormalizesSkusWithoutMutatingInputs()
    {
        var shopify = new List<InventoryRecord>
        {
            new() { SKU = " sku-001 ", Quantity = 50 }
        };

        var warehouse = new List<InventoryRecord>
        {
            new() { SKU = "SKU-001", Quantity = 50 }
        };

        var service = new InventoryAuditService();

        var result = Assert.Single(
            service.CompareInventory(shopify, warehouse));

        Assert.Equal("SKU-001", result.SKU);
        Assert.Equal("Match", result.Status);
        Assert.Equal(0, result.Difference);
        Assert.Equal(" sku-001 ", shopify[0].SKU);
    }

    [Fact]
    public void CompareInventory_RejectsDuplicateNormalizedSkus()
    {
        var inventory = new List<InventoryRecord>
        {
            new() { SKU = "SKU-001", Quantity = 10 },
            new() { SKU = " sku-001 ", Quantity = 20 }
        };

        var service = new InventoryAuditService();

        Assert.Throws<ArgumentException>(() =>
            service.CompareInventory(inventory, new()));

        Assert.Throws<ArgumentException>(() =>
            service.CompareInventory(new(), inventory));
    }

    [Theory]
    [InlineData("SKU-001", -1)]
    [InlineData("", 10)]
    [InlineData("   ", 10)]
    [InlineData("SKU\n001", 10)]
    public void CompareInventory_RejectsInvalidRecords(
        string sku,
        int quantity)
    {
        var inventory = new List<InventoryRecord>
        {
            new() { SKU = sku, Quantity = quantity }
        };

        var service = new InventoryAuditService();

        Assert.Throws<ArgumentException>(() =>
            service.CompareInventory(inventory, new()));
    }

    [Fact]
    public void CalculateRisk_SupportsDiscrepanciesBeyondInt32()
    {
        var shopify = new List<InventoryRecord>
        {
            new() { SKU = "SKU-001", Quantity = int.MaxValue },
            new() { SKU = "SKU-002", Quantity = 0 }
        };

        var warehouse = new List<InventoryRecord>
        {
            new() { SKU = "SKU-001", Quantity = 0 },
            new() { SKU = "SKU-002", Quantity = int.MaxValue }
        };

        var auditService = new InventoryAuditService();
        var riskService = new InventoryRiskService();

        var results = auditService.CompareInventory(
            shopify, warehouse);

        var summary = riskService.CalculateRisk(results);

        Assert.Equal(2, results.Count);
        Assert.Equal(2, summary.HighSeverity);
        Assert.Equal(4294967294L, summary.TotalUnitsDiscrepancy);
    }
}
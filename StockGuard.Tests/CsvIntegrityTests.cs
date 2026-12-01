using System.Globalization;
using CsvHelper;
using StockGuard.Core.Models;
using StockGuard.Infrastructure.Services;
using Xunit;

namespace StockGuard.Tests;

public class CsvIntegrityTests
{
    [Fact]
    public void WarehouseImport_PreservesQuotedSku()
    {
        string path = Path.Combine(
            AppContext.BaseDirectory,
            $"{Guid.NewGuid()}.csv");

        try
        {
            File.WriteAllText(
                path,
                "SKU,Quantity\n\"SKU,\"\"BLUE\"\"\",25\n");

            var service = new CsvInventoryService();
            var result = Assert.Single(
                service.LoadInventory(path));

            Assert.Equal("SKU,\"BLUE\"", result.SKU);
            Assert.Equal(25, result.Quantity);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("SKU-001,Main,-1")]
    [InlineData(",Main,10")]
    [InlineData("SKU-001,Main,10\nsku-001,Main,20")]
    [InlineData("SKU-001,Main,10\nSKU-002,Other,20")]
    public void ShopifyImport_RejectsInvalidInventory(
        string rows)
    {
        string path = Path.Combine(
            AppContext.BaseDirectory,
            $"{Guid.NewGuid()}.csv");

        try
        {
            File.WriteAllText(
                path,
                "SKU,Location,On hand (current)\n" + rows);

            var service = new ShopifyCsvImportService();

            Assert.Throws<FormatException>(() =>
                service.LoadInventory(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ExportReport_PreservesDataAndProtectsText()
    {
        string path = Path.Combine(
            AppContext.BaseDirectory,
            "StockGuard_Report.csv");

        byte[]? original = File.Exists(path)
            ? File.ReadAllBytes(path)
            : null;

        try
        {
            var results = new List<AuditResult>
            {
                new()
                {
                    SKU = "SKU,\"BLUE\"",
                    ShopifyQuantity = 5,
                    WarehouseQuantity = 10,
                    Difference = -5,
                    Status = "Mismatch",
                    Severity = "Low"
                },
                new()
                {
                    SKU = "=1+1",
                    ShopifyQuantity = 10,
                    WarehouseQuantity = null,
                    Difference = null,
                    Status = "Missing from Warehouse",
                    Severity = "Missing"
                }
            };

            var service = new CsvInventoryService();

            Assert.Equal(path, service.ExportReport(results));

            using var reader = new StreamReader(path);
            using var csv = new CsvReader(
                reader, CultureInfo.InvariantCulture);

            Assert.True(csv.Read());
            csv.ReadHeader();

            Assert.Equal(
                new[]
                {
                    "SKU",
                    "ShopifyQuantity",
                    "WarehouseQuantity",
                    "Status",
                    "Difference",
                    "Severity"
                },
                csv.HeaderRecord);

            Assert.True(csv.Read());
            Assert.Equal("SKU,\"BLUE\"", csv.GetField("SKU"));
            Assert.Equal(-5, csv.GetField<int>("Difference"));

            Assert.True(csv.Read());
            Assert.Equal("'=1+1", csv.GetField("SKU"));
            Assert.Equal("", csv.GetField("WarehouseQuantity"));
            Assert.Equal("", csv.GetField("Difference"));

            Assert.False(csv.Read());
            Assert.Equal("=1+1", results[1].SKU);
        }
        finally
        {
            if (original is null)
                File.Delete(path);
            else
                File.WriteAllBytes(path, original);
        }
    }
}
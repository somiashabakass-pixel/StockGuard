using System.Globalization;
using System.Text;
using CsvHelper;
using CsvHelper.Configuration;
using StockGuard.Core.Models;

namespace StockGuard.Infrastructure.Services;

public class CsvInventoryService
{
    public List<InventoryRecord> LoadInventory(string fileName)
    {
        string filePath = Path.Combine(
            AppContext.BaseDirectory,
            fileName);

        using FileStream stream = File.OpenRead(filePath);

        try
        {
            return new CsvUploadService().ReadLocalInventory(
                stream,
                "Quantity");
        }
        catch (InvalidDataException exception)
        {
            throw new FormatException(
                exception.Message,
                exception);
        }
    }

    public string ExportReport(List<AuditResult> results)
    {
        ArgumentNullException.ThrowIfNull(results);

        string reportPath = Path.Combine(
            AppContext.BaseDirectory,
            "StockGuard_Report.csv");

        var configuration = new CsvConfiguration(
            CultureInfo.InvariantCulture);

        using var writer = new StreamWriter(
            reportPath,
            false,
            new UTF8Encoding(true));

        using var csv = new CsvWriter(
            writer,
            configuration);

        csv.WriteField("SKU");
        csv.WriteField("ShopifyQuantity");
        csv.WriteField("WarehouseQuantity");
        csv.WriteField("Status");
        csv.WriteField("Difference");
        csv.WriteField("Severity");
        csv.NextRecord();

        foreach (AuditResult result in results)
        {
            csv.WriteField(ProtectSpreadsheetText(result.SKU));
            csv.WriteField(result.ShopifyQuantity);
            csv.WriteField(result.WarehouseQuantity);
            csv.WriteField(ProtectSpreadsheetText(result.Status));
            csv.WriteField(result.Difference);
            csv.WriteField(ProtectSpreadsheetText(result.Severity));
            csv.NextRecord();
        }

        return reportPath;
    }

    private static string ProtectSpreadsheetText(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        if (value.Length == 0)
        {
            return value;
        }

        string trimmed = value.TrimStart();

        bool unsafePrefix =
            char.IsControl(value[0]) ||
            (trimmed.Length > 0 &&
             trimmed[0] is '=' or '+' or '-' or '@'
                 or '\uFF1D' or '\uFF0B'
                 or '\uFF0D' or '\uFF20');

        return unsafePrefix
            ? "'" + value
            : value;
    }
}
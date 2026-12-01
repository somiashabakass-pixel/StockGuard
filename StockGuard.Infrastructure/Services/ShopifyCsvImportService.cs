using StockGuard.Core.Models;

namespace StockGuard.Infrastructure.Services;

public class ShopifyCsvImportService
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
                "On hand (current)");
        }
        catch (InvalidDataException exception)
        {
            throw new FormatException(
                exception.Message,
                exception);
        }
    }
}
using System.Text.Json;

namespace BetterSaves.Configuration;

public static class BetterSavesOptionsStore
{
    private const string TEMPORARY_FILE_SUFFIX = ".tmp";

    /// <summary>
    /// Throws <see cref="InvalidDataException"/> for a broken file, which stays as it is.
    /// </summary>
    public static BetterSavesOptions LoadOrCreate(string configurationFilePath)
    {
        if (!File.Exists(configurationFilePath))
        {
            BetterSavesOptions defaultOptions = new BetterSavesOptions().Normalize();
            Save(configurationFilePath, defaultOptions);
            return defaultOptions;
        }

        BetterSavesOptions? loadedOptions;

        try
        {
            using FileStream configurationFile = new(configurationFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            loadedOptions = JsonSerializer.Deserialize(configurationFile, BetterSavesJsonContext.Default.BetterSavesOptions);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"{configurationFilePath} is not valid: {exception.Message}", exception);
        }

        return (loadedOptions ?? new BetterSavesOptions()).Normalize();
    }

    /// <summary>
    /// Comments and unknown entries in the file are lost.
    /// </summary>
    public static void Save(string configurationFilePath, BetterSavesOptions options)
    {
        string? directoryPath = Path.GetDirectoryName(configurationFilePath);

        if (!string.IsNullOrEmpty(directoryPath))
        {
            Directory.CreateDirectory(directoryPath);
        }

        string temporaryFilePath = configurationFilePath + TEMPORARY_FILE_SUFFIX;

        try
        {
            using (FileStream temporaryFile = new(temporaryFilePath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(temporaryFile, options, BetterSavesJsonContext.Default.BetterSavesOptions);
                temporaryFile.Flush(flushToDisk: true);
            }

            File.Move(temporaryFilePath, configurationFilePath, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            TryDelete(temporaryFilePath);
            throw;
        }
    }

    private static void TryDelete(string filePath)
    {
        try
        {
            File.Delete(filePath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The leftover is overwritten by the next save.
        }
    }
}

using System.IO;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

namespace PCL.Test;

internal static class SqliteTestCleanup
{
    public static async Task DeleteDirectoryAsync(string databasePath)
    {
        foreach (
            var suffix in new[]
            {
                "",
                ";Pooling=True"
            })
        {
            await using var connection =
                new SqliteConnection($"Data Source={databasePath}{suffix}");
            SqliteConnection.ClearPool(connection);
        }

        var directory = Path.GetDirectoryName(databasePath)!;
        for (var attempt = 1; Directory.Exists(directory); attempt++)
            try
            {
                Directory.Delete(directory, true);
                return;
            }
            catch (IOException) when (attempt < 10)
            {
                await Task.Delay(50);
            }
    }
}
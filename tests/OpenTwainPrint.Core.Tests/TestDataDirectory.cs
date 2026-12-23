using Microsoft.Data.Sqlite;

namespace OpenTwainPrint.Core.Tests;

internal static class TestDataDirectory
{
    public static void Delete(string directory)
    {
        if (!Directory.Exists(directory)) return;

        // Windows keeps the database locked while connections are pooled.
        var options = new SqliteConnectionStringBuilder { DataSource = Path.Combine(directory, "otp.db") };
        using (var connection = new SqliteConnection(options.ToString()))
        {
            SqliteConnection.ClearPool(connection);
        }
        Directory.Delete(directory, recursive: true);
    }
}

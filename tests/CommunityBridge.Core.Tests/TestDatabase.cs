using CommunityBridge.Core;
using Microsoft.Data.Sqlite;

namespace CommunityBridge.Core.Tests;

/// <summary>A freshly seeded database in its own temporary folder.</summary>
public sealed class TestDatabase : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("community-bridge-");

    public string Path { get; }

    public TestDatabase()
    {
        Path = System.IO.Path.Combine(_folder.FullName, "test.db");
        Database.Reset(Path);
    }

    /// <summary>Runs raw SQL, bypassing the service.</summary>
    public int Execute(string sql)
    {
        using var connection = Database.Open(Path);
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteNonQuery();
    }

    public object? Scalar(string sql)
    {
        using var connection = Database.Open(Path);
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    public void Dispose() => _folder.Delete(recursive: true);
}

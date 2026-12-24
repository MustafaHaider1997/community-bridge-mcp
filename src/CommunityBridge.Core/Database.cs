using System.Buffers.Binary;
using Microsoft.Data.Sqlite;

namespace CommunityBridge.Core;

public static class Database
{
    public const string PathVariable = "COMMUNITY_BRIDGE_DB";
    public const string DefaultPath = "./data/community-bridge.db";
    private const int ApplicationId = 0x43425244; // Same value as in schema.sql.

    public static string ConfiguredPath() =>
        Environment.GetEnvironmentVariable(PathVariable) is { Length: > 0 } path ? path : DefaultPath;

    /// <summary>Opens an existing database. Never creates one (R-15).</summary>
    public static SqliteConnection Open(string path) => Connect(path, SqliteOpenMode.ReadWrite);

    private static SqliteConnection Connect(string path, SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = mode,
            ForeignKeys = true,   // SQLite needs this on every connection.
            DefaultTimeout = 10,  // Seconds to wait for a lock before BUSY.
            Pooling = false,
        }.ToString());
        connection.Open();
        return connection;
    }

    /// <summary>Replaces the database with fresh seed data. Stop running servers first.</summary>
    public static void Reset(string path)
    {
        path = Path.GetFullPath(path);
        if (Directory.Exists(path) || (File.Exists(path) && !IsCommunityBridgeDatabase(path)))
            throw new InvalidOperationException($"{path} is not a Community Bridge database. Nothing was changed.");

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        // Build beside the target, then swap, so a failure leaves the old database alone.
        var fresh = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var connection = Connect(fresh, SqliteOpenMode.ReadWriteCreate))
            {
                Execute(connection, ReadResource("schema.sql"));
                Execute(connection, ReadResource("seed.sql"));
            }
            // A journal left by a crash belongs to the old file and would corrupt the new one.
            File.Delete(path + "-journal");
            File.Move(fresh, path, overwrite: true);
        }
        finally
        {
            File.Delete(fresh);
        }
    }

    public static bool IsCommunityBridgeDatabase(string path)
    {
        // SQLite stores application_id as a big-endian integer at byte 68 of its 100-byte header.
        Span<byte> header = stackalloc byte[100];
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return file.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) == header.Length
            && header.StartsWith("SQLite format 3\0"u8)
            && BinaryPrimitives.ReadInt32BigEndian(header[68..]) == ApplicationId;
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static string ReadResource(string name)
    {
        using var reader = new StreamReader(typeof(Database).Assembly.GetManifestResourceStream(name)!);
        return reader.ReadToEnd();
    }
}

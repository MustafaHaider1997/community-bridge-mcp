using CommunityBridge.Core;

if (args is not ["reset"])
{
    Console.Error.WriteLine($"Usage: CommunityBridge.Admin reset\nReplaces the database at {Database.PathVariable} (default {Database.DefaultPath}) with seed data.");
    return 2;
}

try
{
    Database.Reset(Database.ConfiguredPath());
    Console.WriteLine($"Database reset with seed data: {Path.GetFullPath(Database.ConfiguredPath())}");
    return 0;
}
catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException)
{
    Console.Error.WriteLine($"Reset failed: {e.Message}");
    return 1;
}

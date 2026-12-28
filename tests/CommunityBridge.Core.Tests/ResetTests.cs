namespace CommunityBridge.Core.Tests;

/// <summary>R-15: reset is explicit, repeatable, and refuses files that are not ours.</summary>
public class ResetTests
{
    [Fact]
    public void Reset_restores_seed_data()
    {
        using var db = new TestDatabase();
        db.Execute("INSERT INTO nonprofits VALUES ('extra', 'Extra')");
        Database.Reset(db.Path);
        Assert.Equal(2L, db.Scalar("SELECT COUNT(*) FROM nonprofits"));
        Assert.Equal([db.Path], Directory.GetFiles(Path.GetDirectoryName(db.Path)!)); // No temporary files left.
    }

    [Theory]
    [InlineData("")]
    [InlineData("My important notes")]
    public void Reset_refuses_to_replace_another_file(string content)
    {
        using var db = new TestDatabase();
        var other = db.Path + ".txt";
        File.WriteAllText(other, content);
        Assert.Throws<InvalidOperationException>(() => Database.Reset(other));
        Assert.Equal(content, File.ReadAllText(other));
    }

    [Fact]
    public void Opening_a_missing_database_does_not_create_it()
    {
        var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".db");
        Assert.ThrowsAny<Exception>(() => Database.Open(missing));
        Assert.False(File.Exists(missing));
    }
}

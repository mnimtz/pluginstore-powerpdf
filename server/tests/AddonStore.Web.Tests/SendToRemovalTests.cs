using AddonStore.Web.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AddonStore.Web.Tests;

/// <summary>S2.8.11: the former "Send to" feature leaves nothing behind in the database.</summary>
public class SendToRemovalTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly AppDbContext _db;

    public SendToRemovalTests()
    {
        _conn = new SqliteConnection("Data Source=:memory:");
        _conn.Open();
        _db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
    }

    public void Dispose() { _db.Dispose(); _conn.Dispose(); }

    private void Exec(string sql) { using var c = _conn.CreateCommand(); c.CommandText = sql; c.ExecuteNonQuery(); }
    private long Scalar(string sql) { using var c = _conn.CreateCommand(); c.CommandText = sql; return (long)c.ExecuteScalar()!; }
    private long SendToTableCount() => Scalar("SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name LIKE 'SendTo%'");

    [Fact]
    public void A_new_database_has_no_send_to_tables() => Assert.Equal(0, SendToTableCount());

    [Fact]
    public void Tables_and_settings_of_an_old_database_are_dropped_and_the_rest_stays()
    {
        foreach (var t in SchemaUpgrade.SendToTables) Exec($"CREATE TABLE \"{t}\" (Id TEXT NOT NULL PRIMARY KEY)");
        Exec("INSERT INTO SendToUsers (Id) VALUES ('u1')");
        Exec("INSERT INTO AppSettings (\"Key\", \"Value\") VALUES ('SendTo.Enabled', 'true'), ('SendTo.Storage.Access', 'dp:x'), ('Inventory.Enabled', 'on')");

        SchemaUpgrade.DropSendTo(_db, NullLogger.Instance);

        Assert.Equal(0, SendToTableCount());
        Assert.Equal(0, Scalar("SELECT COUNT(*) FROM AppSettings WHERE \"Key\" LIKE 'SendTo.%'"));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM AppSettings WHERE \"Key\" = 'Inventory.Enabled'"));

        SchemaUpgrade.DropSendTo(_db, NullLogger.Instance);   // second start: nothing to do
        Assert.Equal(0, SendToTableCount());
    }
}

using AddonStore.Web.Data;
using AddonStore.Web.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AddonStore.Web.Tests;

/// <summary>LightVersions and the catalog generations are static: these tests run alone.</summary>
[CollectionDefinition("LightVersions", DisableParallelization = true)]
public class LightVersionsCollection { }

/// <summary>
/// S2.8.12: manifest and changelog of a version are read once (they never change after the upload); a reload reads
/// the small columns only, and a change to an add-on alone (a highlight) does not reload the version rows at all.
/// </summary>
[Collection("LightVersions")]
public class LightVersionTextTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ServiceProvider _sp;
    private readonly string _sha = "sha-" + Guid.NewGuid().ToString("N");   // the texts are kept per id and package hash

    public LightVersionTextTests()
    {
        _conn = new SqliteConnection("Data Source=:memory:");
        _conn.Open();
        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(o => o.UseSqlite(_conn));
        _sp = services.BuildServiceProvider();
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Database.EnsureCreated();
        db.Users.Add(new AppUser { Id = "u1", UserName = "dev@example.org", Email = "dev@example.org", DisplayName = "Dev One" });
        db.Packages.Add(new Package { Id = "com.example.a", OwnerId = "u1" });
        db.PackageVersions.Add(new PackageVersion
        {
            PackageId = "com.example.a", Version = "1.0.0", Status = VersionStatus.Live, Sha256 = _sha,
            ManifestJson = "{\"name\":\"A\"}", Changelog = "first",
        });
        db.SaveChanges();
    }

    public void Dispose() { _sp.Dispose(); _conn.Dispose(); }

    private async Task<PackageVersion> RowAsync()
    {
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return (await LightVersions.AllAsync(db)).Single(v => v.PackageId == "com.example.a");
    }

    private void Sql(string sql)
    {
        using var c = _conn.CreateCommand();
        c.CommandText = sql;
        c.ExecuteNonQuery();
    }

    [Fact]
    public async Task Texts_are_read_once_and_the_small_columns_every_time()
    {
        CatalogUi.Invalidate("PackageVersion");
        var a = await RowAsync();
        Assert.Equal("{\"name\":\"A\"}", a.ManifestJson);
        Assert.Equal("first", a.Changelog);

        // the text columns are not read again (they never change after the upload), the small ones are
        Sql("UPDATE PackageVersions SET ManifestJson = '{}', Changelog = 'other', Downloads = 7");
        CatalogUi.Invalidate("PackageVersion");
        var b = await RowAsync();
        Assert.Equal("{\"name\":\"A\"}", b.ManifestJson);
        Assert.Equal("first", b.Changelog);
        Assert.Equal(7, b.Downloads);

        // another package under the same id (e.g. after a restore): its texts are read
        Sql("UPDATE PackageVersions SET Sha256 = 'x" + _sha + "'");
        CatalogUi.Invalidate("PackageVersion");
        var c = await RowAsync();
        Assert.Equal("{}", c.ManifestJson);
        Assert.Equal("other", c.Changelog);
    }

    [Fact]
    public async Task A_highlight_keeps_the_version_rows()
    {
        CatalogUi.Invalidate("PackageVersion");
        Assert.Equal(0, (await RowAsync()).Downloads);
        Sql("UPDATE PackageVersions SET Downloads = 9");

        CatalogUi.Invalidate("Package");   // what saving a highlight does
        Assert.Equal(0, (await RowAsync()).Downloads);

        CatalogUi.Invalidate("PackageVersion");
        Assert.Equal(9, (await RowAsync()).Downloads);
    }
}

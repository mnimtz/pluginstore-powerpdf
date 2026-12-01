using AddonStore.Web.Data;
using AddonStore.Web.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AddonStore.Web.Tests;

/// <summary>
/// S2.8.10: the public catalog is renewed only by a change it shows. A sign-in rewrites the account (security stamp,
/// failed attempts) and used to throw the whole catalog away; on the production share the next visitors then waited
/// seconds for it.
/// </summary>
public class CatalogCacheTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ServiceProvider _sp;

    public CatalogCacheTests()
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
        db.SaveChanges();
    }

    public void Dispose() { _sp.Dispose(); _conn.Dispose(); }

    // what the save would renew the catalog for (the generation itself is shared by tests running in parallel)
    private string? Change(Action<AppUser> edit)
    {
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var u = db.Users.Single(x => x.Id == "u1");
        edit(u);
        db.ChangeTracker.DetectChanges();
        var touch = db.CatalogTouch();
        db.SaveChanges();
        return touch;
    }

    [Fact]
    public void SignInFieldsKeepTheCatalog()
    {
        Assert.Null(Change(u => { u.SecurityStamp = Guid.NewGuid().ToString(); u.AccessFailedCount = 0; u.LockoutEnd = null; }));
        Assert.Null(Change(u => u.AccessFailedCount = 2));
        Assert.Null(Change(u => u.NotifyAboutPlugins = !u.NotifyAboutPlugins));
    }

    [Fact]
    public void ShownFieldsRenewTheCatalog()
    {
        Assert.Equal("AppUser", Change(u => u.DisplayName = "Dev Renamed"));
        Assert.Equal("AppUser", Change(u => u.ShowContactPublicly = !u.ShowContactPublicly));
        Assert.Equal("AppUser", Change(u => u.Email = "other@example.org"));
    }

    // S2.8.12: a highlight (a change to the add-on alone) must not read every version again
    [Theory]
    [InlineData("Package", true)]
    [InlineData("Category", true)]
    [InlineData("Rating", true)]
    [InlineData("AppUser", true)]
    [InlineData("PackageVersion", false)]
    [InlineData("transaction", false)]
    [InlineData("other", false)]
    public void OnlyVersionWritesRenewTheVersionRows(string reason, bool keeps) =>
        Assert.Equal(keeps, CatalogUi.KeepsVersionRows(reason));

    [Fact]
    public void A_save_with_a_version_and_its_package_counts_as_a_version_change()
    {
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Packages.Add(new Package { Id = "com.example.a", OwnerId = "u1" });
        db.PackageVersions.Add(new PackageVersion { PackageId = "com.example.a", Version = "1.0.0" });
        db.ChangeTracker.DetectChanges();
        Assert.Equal("PackageVersion", db.CatalogTouch());
    }

    [Fact]
    public void RenewalsAreCountedWithTheirCause()
    {
        CatalogUi.Invalidate("PackageVersion");
        CatalogUi.Invalidate("PackageVersion");
        var s = CatalogUi.RecentInvalidations(TimeSpan.FromMinutes(5));
        Assert.Contains("PackageVersion", s);
        Assert.NotEqual("0", s);
    }
}

using AddonStore.Web.Services;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace AddonStore.Web.Tests;

/// <summary>
/// S2.8.14: the store client's own update is not offered to a Power PDF older than the new client needs (its MSI
/// would refuse it at every attempt). Only the hotfix form of the host version counts.
/// </summary>
public class ClientOfferTests
{
    [Theory]
    [InlineData("2025.3.5", "2025.3.7", true)]     // fix pack 5: the MSI refuses it
    [InlineData("2025.3.6", "2025.3.7", true)]
    [InlineData("2025.3.7", "2025.3.7", false)]
    [InlineData("2025.3.8", "2025.3.7", false)]
    [InlineData("2025.3.10", "2025.3.7", false)]   // two-digit fix pack, compared as a number
    [InlineData("2026.4.0", "2025.3.7", false)]
    [InlineData("2025.3.0.72", "2025.3.7", false)] // file version of PowerPDF.exe: no fix pack, never blocks
    [InlineData("0", "2025.3.7", false)]           // the client knew no version
    [InlineData("", "2025.3.7", false)]
    [InlineData(null, "2025.3.7", false)]
    [InlineData("2025.3.5", "", false)]            // no minimum declared
    [InlineData("2025.3.5", null, false)]
    [InlineData("2025.3.5", "2026.4", true)]       // an admin's higher minimum counts
    public void Host_too_old(string? host, string? min, bool tooOld) => Assert.Equal(tooOld, ClientOffer.HostTooOld(host, min));

    [Theory]
    [InlineData("AddonStore-PowerPDF/2.4.0 (PowerPDF 2025.3.5; Windows 10.0.26100; x64)", "2025.3.5")]
    [InlineData("AddonStore-PowerPDF/2.4.0 (PowerPDF 2025.3.0.72; Windows 10.0.26100; x64)", "2025.3.0.72")]
    [InlineData("AddonStore-PowerPDF/0.4.2", "")]
    public void Host_version_from_the_user_agent(string ua, string host)
    {
        var ctx = new DefaultHttpContext();
        ctx.Request.Headers.UserAgent = ua;
        var c = UsageService.Classify(ctx);
        Assert.Equal("client", c.Source);
        Assert.Equal(host, c.HostVersion);
    }
}

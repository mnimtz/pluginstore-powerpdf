using System.Text.RegularExpressions;
using AddonStore.Web.Validation;

namespace AddonStore.Web.Services;

/// <summary>
/// S2.8.14: may the catalog offer the store client's own update to this caller? A client whose Power PDF is older
/// than the newest client needs (its minPowerPdfVersion, 2025.3.7 for the Plugin SDK) would download the MSI, the
/// MSI's launch condition would refuse it, Power PDF would start again and the client would offer the same update
/// at the next start, without a word about why (a colleague with client 2.4.0 "updated" again and again).
/// The client sends its Power PDF in the User-Agent ("AddonStore-PowerPDF/2.4.0 (PowerPDF 2025.3.8; ...)").
/// Only the hotfix form counts ("2025.3.8", three numbers, from Power PDF's own records): the four-part file version
/// of PowerPDF.exe ("2025.3.0.72") is the same in every 2025.3 fix pack and says nothing, so it never blocks.
/// </summary>
public static class ClientOffer
{
    private static readonly Regex HotfixForm = new(@"^\d{4}\.\d{1,2}\.\d{1,3}$", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    /// <summary>True when <paramref name="hostVersion"/> is a known hotfix level below <paramref name="minHost"/>.</summary>
    public static bool HostTooOld(string? hostVersion, string? minHost)
    {
        if (string.IsNullOrEmpty(hostVersion) || string.IsNullOrEmpty(minHost)) return false;
        bool form;
        try { form = HotfixForm.IsMatch(hostVersion); }
        catch (RegexMatchTimeoutException) { return false; }
        return form && new SemVerComparer().Compare(hostVersion, minHost) < 0;
    }
}

namespace AddonStore.Web.Api;

/// <summary>
/// S2.8.11: "Send to" (S1.17.0 to S2.8.10) is no longer part of the Add-on Store; it is not meant for the business
/// offering. Installed copies of the add-on still call /api/sendto/*: they get the answer they already know for a
/// switched-off service (503 SENDTO_DISABLED) and stay quiet instead of showing connection errors. Links from old
/// invitation mails (/sendto/invite/...) get a short page. Data of the feature is dropped once at start-up
/// (SchemaUpgrade.DropSendTo).
/// </summary>
public static class SendToRetired
{
    public static void MapSendToRetired(this WebApplication app)
    {
        app.Map("/api/sendto/{**rest}", () => Results.Json(
            new { ok = false, error = new { code = "SENDTO_DISABLED", message = "Send to is no longer offered by this server." } },
            statusCode: StatusCodes.Status503ServiceUnavailable));
        app.Map("/sendto/{**rest}", () => Results.Text(
            "Send to is no longer offered. / Senden an wird nicht mehr angeboten.", "text/plain; charset=utf-8",
            statusCode: StatusCodes.Status410Gone));
    }
}

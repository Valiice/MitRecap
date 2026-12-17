namespace MitRecap.Windows;

internal static class BrowserView
{
    public const string Site = "https://mitrecap.valiice.workers.dev/";

    private static readonly string Page = Path.Combine(Path.GetTempPath(), "MitRecap.html");

    // Windows truncates opened links near 2000 characters, so a local page forwards the code after the #, which never reaches the server.
    public static void Open(string code)
    {
        File.WriteAllText(Page, $"<!DOCTYPE html><meta charset=\"utf-8\"><title>Mit Recap</title><script>location.replace(\"{Site}#{code}\")</script>");
        Dalamud.Utility.Util.OpenLink(Page);
    }

    public static void Cleanup() => File.Delete(Page);
}

using MitRecap.Core;
using MitRecap.Windows;

namespace MitRecap;

internal static class ShareClient
{
    private const string Api = "https://mitrecap-api.valiice.workers.dev/v1/";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = ShareLink.MaxBoxBytes };

    public static async Task<string?> Upload(string code)
    {
        if (ShareLink.Seal(code) is not { } link || link.Box.Length > ShareLink.MaxBoxBytes)
        {
            Diagnostics.Event($"share upload skipped: {code.Length} chars");
            return null;
        }

        using var content = new ByteArrayContent(link.Box);
        using var response = await Http.PutAsync(Api + link.Id, content);
        Diagnostics.Event($"share upload: {link.Box.Length} bytes, status {(int)response.StatusCode}");
        return response.IsSuccessStatusCode ? $"{BrowserView.Site}#{link.Key}" : null;
    }

    public static async Task<string?> Download(string key)
    {
        using var response = await Http.GetAsync(Api + ShareLink.IdOf(key));
        Diagnostics.Event($"share download: status {(int)response.StatusCode}");
        return response.IsSuccessStatusCode ? ShareLink.Open(await response.Content.ReadAsByteArrayAsync(), key) : null;
    }
}

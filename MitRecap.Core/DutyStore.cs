using System.Globalization;

namespace MitRecap.Core;

public sealed class DutyStore(string folder)
{
    public const int MaxDuties = 30;

    private const string Extension = ".mitrecap";
    private const string NameFormat = "yyyyMMdd-HHmmss";

    public void Save(DateTime started, string code)
    {
        Directory.CreateDirectory(folder);
        var path = PathOf(started);
        var temp = path + ".tmp";
        File.WriteAllText(temp, code);
        File.Move(temp, path, overwrite: true);

        foreach (var old in this.Files().SkipLast(MaxDuties))
        {
            File.Delete(old);
        }
    }

    public IEnumerable<string> LoadCodes() => this.Files().Select(TryRead).OfType<string>();

    public void Delete(DateTime started)
    {
        var path = PathOf(started);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    public void Clear()
    {
        foreach (var file in this.Files())
        {
            File.Delete(file);
        }
    }

    private static string? TryRead(string path)
    {
        try
        {
            return File.ReadAllText(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // UTC, so a duty still finds its file after a time zone or daylight saving change.
    private string PathOf(DateTime started) =>
        Path.Combine(folder, started.ToUniversalTime().ToString(NameFormat, CultureInfo.InvariantCulture) + Extension);

    private IEnumerable<string> Files() =>
        Directory.Exists(folder) ? Directory.GetFiles(folder, "*" + Extension).Order(StringComparer.Ordinal) : [];
}

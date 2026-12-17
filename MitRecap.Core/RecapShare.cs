using System.IO.Compression;
using System.Text.Json;

namespace MitRecap.Core;

public static class RecapShare
{
    // Version 2 added the game data. Both are the same length.
    private const string Prefix = "MITRECAP2:";
    private const string PrefixWithoutGameData = "MITRECAP1:";

    // A code comes from a stranger's clipboard, so its size is capped before and after unpacking.
    private const int MaxCodeLength = 8_000_000;
    private const int MaxJsonBytes = 64_000_000;
    private const int MaxPlayers = 64;

    // Times are subtracted to show pull lengths, so an extreme value from a crafted code would overflow while drawing.
    private static readonly TimeSpan MaxTime = TimeSpan.FromDays(1);

    public static string Encode(RecapLog log, GameData game) => Encode(log.ToData(game));

    public static string Encode(LogData data)
    {
        using var packed = new MemoryStream();
        using (var gzip = new GZipStream(packed, CompressionLevel.SmallestSize))
        {
            JsonSerializer.Serialize(gzip, data);
        }

        return Pack(packed.ToArray());
    }

    public static string Pack(byte[] packed) => Prefix + Convert.ToBase64String(packed);

    public static byte[]? Unpack(string code)
    {
        code = code.Trim();
        if (!code.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            return Convert.FromBase64String(code[Prefix.Length..]);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    public static RecapLog? Decode(string code)
    {
        code = code.Trim();
        var known = code.StartsWith(Prefix, StringComparison.Ordinal) || code.StartsWith(PrefixWithoutGameData, StringComparison.Ordinal);
        if (!known || code.Length > MaxCodeLength)
        {
            return null;
        }

        try
        {
            using var gzip = new GZipStream(new MemoryStream(Convert.FromBase64String(code[Prefix.Length..])), CompressionMode.Decompress);
            using var json = new MemoryStream();
            var chunk = new byte[81920];
            for (int read; (read = gzip.Read(chunk)) > 0;)
            {
                if (json.Length + read > MaxJsonBytes)
                {
                    return null;
                }

                json.Write(chunk, 0, read);
            }

            var data = JsonSerializer.Deserialize<LogData>(json.ToArray());
            return data != null && IsValid(data) ? RecapLog.FromData(data) : null;
        }
        catch (Exception e) when (e is FormatException or InvalidDataException or JsonException or NotSupportedException)
        {
            return null;
        }
    }

    private static bool IsValid(LogData d) =>
        d is { DutyName: not null, Wipes: not null, Players: not null, Pulls: not null, Events: not null } &&
        d.Started != default &&
        d.Players.Count <= MaxPlayers &&
        d.Game is null or { Actions: not null, Statuses: not null, Cooldowns: not null, Hidden: not null, Mitigations: not null } &&
        (d.Game == null || (d.Game.Actions.Values.Concat(d.Game.Statuses.Values).All(t => t is { Name: not null, Description: not null }) &&
                            d.Game.Cooldowns.Values.All(list => list != null && list.All(c => c is { PressIds: not null })))) &&
        d.Events.Count <= RecapLog.MaxEvents &&
        d.Players.All(p => p is { Name: not null, Job: not null }) &&
        d.Players.Select(p => p.Id).Distinct().Count() == d.Players.Count &&
        d.Wipes.All(InRange) &&
        d.Pulls.Select((p, i) => p is { AutoAttacked: not null } && p.Number == i + 1 && InRange(p.Start) && (p.End is not { } end || InRange(end))).All(ok => ok) &&
        d.Events.All(e =>
            e is { Targets: not null, StatusIds: not null, LastHits: not null } &&
            e.Pull >= 0 && e.Pull <= d.Pulls.Count && InRange(e.Time) &&
            e.Targets.All(t => t.Name != null) &&
            e.LastHits.All(h => h.Source != null && InRange(h.Time)));

    // Duration() itself overflows on TimeSpan.MinValue, so both ends are compared.
    private static bool InRange(TimeSpan t) => t >= -MaxTime && t <= MaxTime;
}

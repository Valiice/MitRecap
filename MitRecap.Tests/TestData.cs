using MitRecap.Core;

namespace MitRecap.Tests;

internal static class TestData
{
    public static readonly DateTime Start = new(2026, 1, 1, 20, 0, 0);

    public static GameData NoGame => new([], [], [], [], []);

    public static DateTime At(double seconds) => Start.AddSeconds(seconds);

    public static RecapLog StartedLog()
    {
        var log = new RecapLog();
        log.StartSession(Start);
        return log;
    }
}

using MitRecap.Core;
using Xunit;
using static MitRecap.Tests.TestData;

namespace MitRecap.Tests;

public class HistoryTests
{
    [Fact]
    public void EachDutyGetsItsOwnLogAndOldOnesAreKept()
    {
        var history = new History();
        var first = history.StartNew(At(0));
        first.AddAction(At(1), 1, 10, [], []);
        first.StopSession(At(50));
        var second = history.StartNew(At(100));

        Assert.Equal([first, second], history.Logs);
        Assert.Same(second, history.Current);
        Assert.Single(first.Events);
        Assert.Empty(second.Events);

        for (var i = 0; i < History.MaxLogs + 5; i++)
        {
            history.StartNew(At(200 + i));
        }

        Assert.Equal(History.MaxLogs, history.Logs.Count);
    }

    [Fact]
    public void RestoredDutiesGoBeforeTheCurrentOneAndCanBeRemoved()
    {
        var history = new History();
        var saved = RecapShare.Decode(RecapShare.Encode(new History().StartNew(At(0)), NoGame))!;

        history.Restore(saved);

        Assert.False(saved.Imported);
        Assert.Equal([saved, history.Current], history.Logs);

        history.Remove(history.Current);
        history.Remove(saved);
        Assert.Equal([history.Current], history.Logs);
    }
}

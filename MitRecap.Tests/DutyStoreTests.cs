using MitRecap.Core;
using Xunit;

namespace MitRecap.Tests;

public sealed class DutyStoreTests : IDisposable
{
    private static readonly DateTime Start = new(2026, 12, 17, 9, 11, 30);

    private readonly string folder = Path.Combine(Path.GetTempPath(), "MitRecapTests", Guid.NewGuid().ToString());

    public void Dispose()
    {
        if (Directory.Exists(this.folder))
        {
            Directory.Delete(this.folder, recursive: true);
        }
    }

    [Fact]
    public void LoadsNothingBeforeTheFirstSave() => Assert.Empty(new DutyStore(this.folder).LoadCodes());

    [Fact]
    public void KeepsTheNewestDutiesOldestFirst()
    {
        var store = new DutyStore(this.folder);
        for (var i = 0; i < DutyStore.MaxDuties + 3; i++)
        {
            store.Save(Start.AddDays(i), $"duty {i}");
        }

        var codes = store.LoadCodes().ToList();
        Assert.Equal(DutyStore.MaxDuties, codes.Count);
        Assert.Equal("duty 3", codes[0]);
        Assert.Equal($"duty {DutyStore.MaxDuties + 2}", codes[^1]);
    }

    [Fact]
    public void SavingTheSameDutyAgainReplacesIt()
    {
        var store = new DutyStore(this.folder);
        store.Save(Start, "first");
        store.Save(Start, "second");

        Assert.Equal(["second"], store.LoadCodes());
    }

    [Fact]
    public void DeleteAndClearRemoveFiles()
    {
        var store = new DutyStore(this.folder);
        store.Save(Start, "a");
        store.Save(Start.AddHours(1), "b");
        store.Save(Start.AddHours(2), "c");

        store.Delete(Start.AddHours(1));
        Assert.Equal(["a", "c"], store.LoadCodes());

        store.Clear();
        Assert.Empty(store.LoadCodes());
    }

    [Fact]
    public void SavedCodesStillDecode()
    {
        var log = new History().StartNew(Start);
        log.Touch(1, "Some Player", "PLD");
        log.AddAction(Start.AddSeconds(5), 1, 28, [], []);
        log.StopSession(Start.AddSeconds(60));

        var store = new DutyStore(this.folder);
        store.Save(log.Started, RecapShare.Encode(log, TestData.NoGame));

        var back = RecapShare.Decode(store.LoadCodes().Single());
        Assert.NotNull(back);
        Assert.Equal(log.Started, back.Started);
        Assert.Single(back.Events);
    }
}

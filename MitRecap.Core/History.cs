namespace MitRecap.Core;

public sealed class History
{
    public const int MaxLogs = DutyStore.MaxDuties + 1;

    private readonly List<RecapLog> logs = [new RecapLog()];

    public IReadOnlyList<RecapLog> Logs => this.logs;

    public RecapLog Current => this.logs[^1];

    public RecapLog StartNew(DateTime now)
    {
        if (this.Current.Started != default)
        {
            this.logs.Add(new RecapLog());
            this.DropOldest();
        }

        this.Current.StartSession(now);
        return this.Current;
    }

    public void Remove(RecapLog log)
    {
        if (log != this.Current)
        {
            this.logs.Remove(log);
        }
    }

    public void RemoveAllButCurrent() => this.logs.RemoveRange(0, this.logs.Count - 1);

    public void Restore(RecapLog log)
    {
        log.Imported = false;
        this.Import(log);
    }

    public void Import(RecapLog log)
    {
        this.logs.Insert(this.logs.Count - 1, log);
        this.DropOldest();
    }

    private void DropOldest()
    {
        if (this.logs.Count > MaxLogs)
        {
            this.logs.RemoveAt(0);
        }
    }
}

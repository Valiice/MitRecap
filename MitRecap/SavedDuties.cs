using Dalamud.Interface.ImGuiNotification;
using MitRecap.Core;
using MitRecap.Windows;

namespace MitRecap;

internal sealed class SavedDuties(DutyStore store, History history, ActionCache actions)
{
    private static readonly TimeSpan FlushTimeout = TimeSpan.FromSeconds(10);

    // File work runs in order off the framework thread, so a delete never lands before the save it undoes.
    private Task pending = Task.CompletedTask;
    private bool forgotten;

    public void Load() => this.Queue(() =>
    {
        try
        {
            var logs = store.LoadCodes().Select(RecapShare.Decode).OfType<RecapLog>().ToList();
            Services.Framework.RunOnFrameworkThread(() =>
            {
                if (!this.forgotten)
                {
                    logs.ForEach(history.Restore);
                }
            });
            Diagnostics.Event($"loaded {logs.Count} saved duties");
        }
        catch (Exception e)
        {
            Diagnostics.Error(e, "load saved duties");
        }
    });

    public void Save(RecapLog log)
    {
        if (log.Events.Count == 0)
        {
            return;
        }

        LogData data;
        try
        {
            data = log.ToData(ShareGame.Build(log, actions));
        }
        catch (Exception e)
        {
            Diagnostics.Error(e, "build saved duty");
            return;
        }

        this.Queue(() =>
        {
            try
            {
                store.Save(data.Started, RecapShare.Encode(data));
                Diagnostics.Event($"saved {data.DutyName}: {data.Events.Count} events");
            }
            catch (Exception e)
            {
                Diagnostics.Error(e, "save duty");
            }
        });
    }

    public void Delete(RecapLog log)
    {
        if (!log.Imported)
        {
            var started = log.Started;
            this.Queue(() => TryDelete(() => store.Delete(started), "delete saved duty"));
        }

        history.Remove(log);
    }

    public void ForgetAll()
    {
        this.forgotten = true;
        this.Queue(() => TryDelete(store.Clear, "forget saved duties"));
        history.RemoveAllButCurrent();
    }

    public void Flush()
    {
        try
        {
            if (!this.pending.Wait(FlushTimeout))
            {
                Diagnostics.Event("saved duties still writing at unload");
            }
        }
        catch (AggregateException e)
        {
            Diagnostics.Error(e, "flush saved duties");
        }
    }

    private static void TryDelete(Action delete, string what)
    {
        try
        {
            delete();
            Diagnostics.Event(what);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Diagnostics.Error(e, what);
            Services.Notifications.AddNotification(new Notification
            {
                Content = "Could not delete the saved duty file. It may be open in another program.",
                Type = NotificationType.Error,
            });
        }
    }

    private void Queue(Action work) => this.pending = this.pending.ContinueWith(_ => work(), TaskScheduler.Default);
}

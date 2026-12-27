using System;
using System.Threading.Tasks;
using System.Windows.Threading;

/// <summary>
/// A time to work without being disturbed. Windows only lets chosen programs start its own focus sessions, so this
/// counts the time itself, and turns on "do not disturb" for as long.
/// </summary>
sealed class FocusTimer
{
    readonly INotices notices;
    readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
    DateTime endsAt;
    /// <summary>The last change of "do not disturb", so that they come one after the other.</summary>
    Task quiet = Task.CompletedTask;
    /// <summary>Whether it was off before, and is to be again.</summary>
    bool madeQuiet;

    public event Action Ended;

    public FocusTimer(INotices notices)
    {
        this.notices = notices;
        timer.Tick += async (s, e) =>
        {
            if (DateTime.UtcNow < endsAt) return;
            Stop();
            await quiet; // or Windows would keep back the message that it is over
            Ended?.Invoke();
        };
    }

    public bool IsRunning => timer.IsEnabled;

    public TimeSpan Left => IsRunning && endsAt > DateTime.UtcNow ? endsAt - DateTime.UtcNow : TimeSpan.Zero;

    public void Start(TimeSpan time)
    {
        endsAt = DateTime.UtcNow + time;
        timer.Start();
        Then(() =>
        {
            if (madeQuiet || notices.Read().Quiet != false) return; // on already, or not known
            notices.SetQuiet(true);
            madeQuiet = true;
        });
    }

    public void Stop()
    {
        if (!IsRunning) return;
        timer.Stop();
        Then(() =>
        {
            if (!madeQuiet) return;
            madeQuiet = false;
            notices.SetQuiet(false);
        });
    }

    /// <summary>Stops, and waits until "do not disturb" is as it was. For the end of the program.</summary>
    public void StopAtOnce()
    {
        Stop();
        quiet.Wait(TimeSpan.FromSeconds(3));
    }

    void Then(Action action)
    {
        var before = quiet;
        quiet = Task.Run(() =>
        {
            before.Wait();
            try { action(); }
            catch (Exception) { } // the time runs without it
        });
    }
}

/// <summary>
/// Tells sound from a meter that stands still. Some devices, such as virtual cables, keep reporting the last level
/// after the sound has stopped, while the level of real sound changes all the time.
/// </summary>
sealed class LiveMeter
{
    /// <summary>How long a level may stay exactly the same, in milliseconds.</summary>
    const long Patience = 500;

    float? last;
    long? changedAt;

    /// <summary>The level to show for a reading: the reading itself, or 0 if it stands still. The time is in milliseconds.</summary>
    public float Filter(float peak, long now)
    {
        if (last != null && peak != last) changedAt = now; // the first reading alone doesn't tell
        last = peak;
        return now - changedAt < Patience ? peak : 0;
    }
}

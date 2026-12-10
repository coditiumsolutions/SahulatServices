namespace HomeServicesPortal.Services.Cms;

/// <summary>
/// Short circuit breaker so a down CMS is not contacted on every page view.
/// </summary>
public sealed class CmsAvailability
{
    private long _downUntilUtcTicks;

    public bool IsDown => DateTime.UtcNow.Ticks < Volatile.Read(ref _downUntilUtcTicks);

    public void MarkDown(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
        {
            return;
        }

        var until = DateTime.UtcNow.Add(duration).Ticks;
        while (true)
        {
            var current = Volatile.Read(ref _downUntilUtcTicks);
            if (current >= until)
            {
                return;
            }

            if (Interlocked.CompareExchange(ref _downUntilUtcTicks, until, current) == current)
            {
                return;
            }
        }
    }
}

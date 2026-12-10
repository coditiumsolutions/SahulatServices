using Microsoft.Extensions.Primitives;

namespace HomeServicesPortal.Services.Cms;

/// <summary>
/// Shared generation for every CMS-derived cache entry (pages, menus, negative/not-found).
/// One <see cref="Purge"/> drops them all. The OpenID access-token cache is not attached.
/// </summary>
public sealed class CmsCacheSignal : IDisposable
{
    private readonly object _gate = new();
    private CancellationTokenSource _current = new();
    private long _generation;

    public long Generation
    {
        get
        {
            lock (_gate)
            {
                return _generation;
            }
        }
    }

    public bool IsCurrent(long generation)
    {
        lock (_gate)
        {
            return generation == _generation;
        }
    }

    /// <summary>
    /// Generation and change token taken together, so a purge that lands during a CMS
    /// call cannot be overwritten by that call's result.
    /// </summary>
    public Snapshot Capture()
    {
        lock (_gate)
        {
            return new Snapshot(_generation, new CancellationChangeToken(_current.Token));
        }
    }

    public void Purge()
    {
        CancellationTokenSource retiring;
        lock (_gate)
        {
            retiring = _current;
            _current = new CancellationTokenSource();
            _generation++;
        }

        // Cancel outside the lock. Do not dispose: an in-flight cache write may still
        // register this token, and disposing it would throw. After cancel, nothing else
        // retains the source once those writes finish.
        retiring.Cancel();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _current.Cancel();
            _current.Dispose();
            _current = new CancellationTokenSource();
            _generation++;
        }
    }

    public readonly struct Snapshot
    {
        public Snapshot(long generation, IChangeToken token)
        {
            this.Generation = generation;
            this.ChangeToken = token;
        }

        public long Generation { get; }

        public IChangeToken ChangeToken { get; }

        public bool IsCurrent(CmsCacheSignal signal) =>
            signal.IsCurrent(Generation) && !ChangeToken.HasChanged;
    }
}

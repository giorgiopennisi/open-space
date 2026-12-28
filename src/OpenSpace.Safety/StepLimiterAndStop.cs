namespace OpenSpace.Safety;

public sealed class StepLimiter
{
    private int _maxSteps;
    private int _currentSteps;
    private long _estimatedTokens;

    public StepLimiter(int maxSteps = 20)
    {
        _maxSteps = ClampMaxSteps(maxSteps);
    }

    public int MaxSteps
    {
        get => Volatile.Read(ref _maxSteps);
        set => Volatile.Write(ref _maxSteps, ClampMaxSteps(value));
    }

    public int CurrentSteps => Volatile.Read(ref _currentSteps);
    public long EstimatedTokens => Volatile.Read(ref _estimatedTokens);
    public bool IsExceeded => CurrentSteps >= MaxSteps;

    public bool TryConsumeStep(out int stepNumber)
    {
        while (true)
        {
            var current = Volatile.Read(ref _currentSteps);
            var max = Volatile.Read(ref _maxSteps);
            if (current >= max)
            {
                stepNumber = current;
                return false;
            }

            if (Interlocked.CompareExchange(ref _currentSteps, current + 1, current) == current)
            {
                stepNumber = current + 1;
                return true;
            }
        }
    }

    public void AddEstimatedTokens(long tokens)
    {
        if (tokens > 0)
            Interlocked.Add(ref _estimatedTokens, tokens);
    }

    public void Reset()
    {
        Volatile.Write(ref _currentSteps, 0);
        Volatile.Write(ref _estimatedTokens, 0);
    }

    private static int ClampMaxSteps(int value) => Math.Clamp(value, 1, 500);
}

public sealed class EmergencyStopController : IDisposable
{
    private readonly object _gate = new();
    private CancellationTokenSource _cts = new();
    private EventWaitHandle? _sharedEvent;
    private volatile bool _isStopped;
    private volatile string? _stopReason;

    public event EventHandler<string>? Stopped;

    public bool IsStopped => _isStopped;
    public string? StopReason => _stopReason;

    public CancellationToken Token
    {
        get
        {
            lock (_gate)
                return _cts.Token;
        }
    }

    public EmergencyStopController(string? sharedEventName = null)
    {
        if (OperatingSystem.IsWindows() && !string.IsNullOrWhiteSpace(sharedEventName))
        {
            try
            {
                _sharedEvent = new EventWaitHandle(false, EventResetMode.ManualReset, sharedEventName);
            }
            catch
            {
                _sharedEvent = null;
            }
        }
    }

    public bool CheckExternalStopSignal()
    {
        if (_isStopped)
            return true;

        if (_sharedEvent is not null)
        {
            try
            {
                if (_sharedEvent.WaitOne(0))
                {
                    Trigger("External emergency stop signal");
                    return true;
                }
            }
            catch
            {
                // Ignore disposed handle races
            }
        }

        return false;
    }

    public void Trigger(string reason)
    {
        CancellationTokenSource toCancel;
        var shouldRaise = false;

        lock (_gate)
        {
            if (!_isStopped)
            {
                _isStopped = true;
                _stopReason = reason;
                shouldRaise = true;
            }
            toCancel = _cts;
        }

        try { _sharedEvent?.Set(); } catch { }
        try { toCancel.Cancel(); } catch { }

        if (shouldRaise)
            Stopped?.Invoke(this, reason);
    }

    public void Reset()
    {
        lock (_gate)
        {
            _isStopped = false;
            _stopReason = null;
            var old = _cts;
            _cts = new CancellationTokenSource();
            old.Dispose();
            try { _sharedEvent?.Reset(); } catch { }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _cts.Dispose();
            _sharedEvent?.Dispose();
            _sharedEvent = null;
        }
    }
}

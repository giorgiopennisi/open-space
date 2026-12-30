using System.IO.MemoryMappedFiles;

namespace OpenSpace.Safety;

public sealed class StepLimiter : IDisposable
{
    private readonly MemoryMappedFile? _sharedFile;
    private readonly MemoryMappedViewAccessor? _sharedSteps;
    private readonly Mutex? _sharedLock;
    private int _maxSteps;
    private int _currentSteps;
    private long _estimatedTokens;

    public StepLimiter(int maxSteps = 20, string? sharedName = null)
    {
        _maxSteps = ClampMaxSteps(maxSteps);
        if (sharedName is not null)
        {
            if (!OperatingSystem.IsWindows())
                throw new PlatformNotSupportedException("Shared step limits require Windows.");
            _sharedFile = MemoryMappedFile.CreateOrOpen(sharedName, sizeof(int));
            _sharedSteps = _sharedFile.CreateViewAccessor(0, sizeof(int));
            _sharedLock = new Mutex(initiallyOwned: false, sharedName + ".lock");
        }
    }

    public int MaxSteps
    {
        get => Volatile.Read(ref _maxSteps);
        set => Volatile.Write(ref _maxSteps, ClampMaxSteps(value));
    }

    public int CurrentSteps => _sharedSteps is null ? Volatile.Read(ref _currentSteps) : UpdateSharedSteps().Current;
    public long EstimatedTokens => Volatile.Read(ref _estimatedTokens);
    public bool IsExceeded => CurrentSteps >= MaxSteps;

    public bool TryConsumeStep(out int stepNumber)
    {
        if (_sharedSteps is not null)
        {
            var (previous, current) = UpdateSharedSteps(value => value < MaxSteps ? value + 1 : value);
            stepNumber = current;
            return current > previous;
        }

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
        ResetSteps();
        Volatile.Write(ref _estimatedTokens, 0);
    }

    public void ResetSteps()
    {
        if (_sharedSteps is null)
            Volatile.Write(ref _currentSteps, 0);
        else
            UpdateSharedSteps(_ => 0);
    }

    private (int Previous, int Current) UpdateSharedSteps(Func<int, int>? update = null)
    {
        try { _sharedLock!.WaitOne(); }
        catch (AbandonedMutexException) { }
        try
        {
            var previous = _sharedSteps!.ReadInt32(0);
            if (update is null)
                return (previous, previous);

            var current = update(previous);
            _sharedSteps.Write(0, current);
            return (previous, current);
        }
        finally
        {
            _sharedLock!.ReleaseMutex();
        }
    }

    public void Dispose()
    {
        _sharedSteps?.Dispose();
        _sharedFile?.Dispose();
        _sharedLock?.Dispose();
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

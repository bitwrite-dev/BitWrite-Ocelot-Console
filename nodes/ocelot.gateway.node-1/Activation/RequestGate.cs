namespace ocelot.gateway.node1.Activation;

/// <summary>
/// Admission control for Gateway requests during release activation.
/// </summary>
/// <remarks>
/// <para>
/// While open, requests are admitted immediately and counted as in flight. To
/// activate a release the gate is closed: new requests wait in a bounded queue
/// until activation finishes (or the attempt aborts), and activation waits until
/// every previously admitted request has finished. A request therefore runs
/// entirely under one release.
/// </para>
/// <para>
/// Waiting is bounded in time and capacity; no request waits forever and none is
/// dropped silently. A lease covers the whole request, including streaming and
/// WebSocket lifetimes: those connections are never terminated, but they can
/// delay activation only up to the drain timeout, after which activation aborts
/// and the gate reopens.
/// </para>
/// </remarks>
public sealed class RequestGate
{
    /// <summary>Default maximum number of requests waiting for activation to finish.</summary>
    public const int DefaultCapacity = 100;

    /// <summary>Default maximum time a request waits for the gate to reopen.</summary>
    public static readonly TimeSpan DefaultWaitTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Default maximum time activation waits for admitted requests to finish.</summary>
    public static readonly TimeSpan DefaultDrainTimeout = TimeSpan.FromSeconds(60);

    private readonly object _sync = new();
    private readonly int _capacity;
    private readonly TimeSpan _waitTimeout;

    private int _active;
    private int _waiting;
    private bool _open = true;
    private TaskCompletionSource<bool>? _opened;
    private TaskCompletionSource<bool>? _drained;

    public RequestGate(
        int capacity = DefaultCapacity,
        TimeSpan? waitTimeout = null)
    {
        if (capacity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity));
        }

        _capacity = capacity;
        _waitTimeout = waitTimeout ?? DefaultWaitTimeout;
    }

    /// <summary>Number of admitted requests still processing.</summary>
    public int ActiveCount
    {
        get
        {
            lock (_sync)
            {
                return _active;
            }
        }
    }

    /// <summary>Number of requests waiting for activation to finish.</summary>
    public int WaitingCount
    {
        get
        {
            lock (_sync)
            {
                return _waiting;
            }
        }
    }

    /// <summary>Whether new requests are admitted immediately.</summary>
    public bool IsOpen
    {
        get
        {
            lock (_sync)
            {
                return _open;
            }
        }
    }

    /// <summary>
    /// Admits one request.
    /// </summary>
    /// <exception cref="RequestGateRejectedException">
    /// The queue is full, the wait timed out, or the request was cancelled.
    /// </exception>
    public async Task<RequestGateLease> EnterAsync(CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            if (_open)
            {
                _active++;
                return new RequestGateLease(this);
            }

            if (_waiting >= _capacity)
            {
                throw new RequestGateRejectedException(RequestGateRejection.Capacity);
            }

            _waiting++;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_waitTimeout);

        try
        {
            while (true)
            {
                Task opened;
                lock (_sync)
                {
                    if (_open)
                    {
                        _active++;
                        _waiting--;
                        return new RequestGateLease(this);
                    }

                    _opened ??= new TaskCompletionSource<bool>(
                        TaskCreationOptions.RunContinuationsAsynchronously);
                    opened = _opened.Task;
                }

                await opened.WaitAsync(timeout.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            Release();
            throw new RequestGateRejectedException(RequestGateRejection.Timeout);
        }
        catch
        {
            Release();
            throw;
        }

        void Release()
        {
            lock (_sync)
            {
                _waiting--;
            }
        }
    }

    /// <summary>
    /// Closes admission and waits for admitted requests to finish.
    /// </summary>
    /// <param name="timeout">The maximum time to wait for the drain.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><see langword="true"/> when every admitted request finished.</returns>
    public async Task<bool> DrainAsync(
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        Task drained;
        lock (_sync)
        {
            _open = false;

            if (_active == 0)
            {
                return true;
            }

            _drained ??= new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            drained = _drained.Task;
        }

        try
        {
            await drained.WaitAsync(timeout, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    /// <summary>
    /// Reopens admission and releases waiting requests.
    /// </summary>
    public void Open()
    {
        TaskCompletionSource<bool>? opened;
        lock (_sync)
        {
            _open = true;
            opened = _opened;
            _opened = null;
        }

        opened?.TrySetResult(true);
    }

    private void Exit()
    {
        TaskCompletionSource<bool>? drained = null;
        lock (_sync)
        {
            if (_active == 0)
            {
                return;
            }

            _active--;
            if (_active == 0)
            {
                drained = _drained;
                _drained = null;
            }
        }

        drained?.TrySetResult(true);
    }

    /// <summary>
    /// One admitted request. Disposing it marks the request finished.
    /// </summary>
    public sealed class RequestGateLease : IDisposable
    {
        private RequestGate? _gate;

        internal RequestGateLease(RequestGate gate) => _gate = gate;

        public void Dispose()
        {
            var gate = Interlocked.Exchange(ref _gate, null);
            gate?.Exit();
        }
    }
}

/// <summary>Why a request was not admitted.</summary>
public enum RequestGateRejection
{
    /// <summary>The waiting queue was full.</summary>
    Capacity,

    /// <summary>The request waited longer than the configured timeout.</summary>
    Timeout,
}

/// <summary>
/// Raised when a request cannot be admitted while the gate is closed.
/// </summary>
public sealed class RequestGateRejectedException : Exception
{
    public RequestGateRejectedException(RequestGateRejection rejection)
        : base(rejection == RequestGateRejection.Capacity
            ? "The Gateway activation queue is full."
            : "The Gateway did not finish activation within the permitted wait time.")
    {
        Rejection = rejection;
    }

    public RequestGateRejection Rejection { get; }
}

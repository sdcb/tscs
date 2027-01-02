// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/lsp/server.go (cancelRequest, readLoop, and dispatchLoop request tracking)
// and tsc/internal/lsp/lsproto/lsp_generated.go (CancelParams).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated pending request cancellation tracking and
// $/cancelRequest dispatch to CancellationTokenSource without running a server.

namespace TypeScriptCS.Lsp.Transport;

/// <summary>Tracks pending client requests by ID and applies $/cancelRequest notifications.</summary>
internal sealed class RequestCancellationRegistry
{
    /// <summary>Gets the LSP cancellation notification method name.</summary>
    internal const string CancelRequestMethod = "$/cancelRequest";

    private readonly object _mutex = new();
    private readonly Dictionary<ID, PendingRequest> _pending = new();

    /// <summary>Gets the number of currently tracked requests.</summary>
    internal int PendingCount
    {
        get
        {
            lock (_mutex)
            {
                return _pending.Count;
            }
        }
    }

    /// <summary>Registers a request and returns the disposable pending request handle.</summary>
    internal PendingRequest BeginRequest(ID id, CancellationToken parent = default)
    {
        ArgumentNullException.ThrowIfNull(id);
        CancellationTokenSource source = parent.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(parent)
            : new CancellationTokenSource();
        var pending = new PendingRequest(this, id, source);
        lock (_mutex)
        {
            _pending[id] = pending;
        }

        return pending;
    }

    /// <summary>Cancels and removes a tracked request, returning whether it was pending.</summary>
    internal bool Cancel(ID id)
    {
        ArgumentNullException.ThrowIfNull(id);
        lock (_mutex)
        {
            if (!_pending.TryGetValue(id, out PendingRequest? pending))
            {
                return false;
            }

            pending.CancelSource();
            _pending.Remove(id);
            return true;
        }
    }

    /// <summary>Converts an IntegerOrString ID and cancels the matching request.</summary>
    internal bool Cancel(IntegerOrString rawId) => Cancel(ID.New(rawId));

    /// <summary>
    /// Consumes a $/cancelRequest notification or request, silently ignoring malformed params.
    /// Returns true when the method matched even if cancellation params were invalid.
    /// </summary>
    internal bool HandleCancelRequest(Message message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (message.Kind == MessageKind.Response ||
            !string.Equals(message.Method, CancelRequestMethod, StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            CancelParams parameters = JsonRPCWire.ParseCancelParams(message.Params);
            Cancel(parameters.ID);
        }
        catch (JsonRpcProtocolException)
        {
            // Upstream readLoop ignores invalid cancellation params.
        }

        return true;
    }

    private void Remove(ID id)
    {
        lock (_mutex)
        {
            _pending.Remove(id);
        }
    }

    /// <summary>Disposable handle for one pending request.</summary>
    internal sealed class PendingRequest : IDisposable
    {
        private readonly RequestCancellationRegistry _owner;
        private readonly ID _id;
        private readonly CancellationTokenSource _source;
        private readonly CancellationToken _token;
        private int _disposed;

        internal PendingRequest(RequestCancellationRegistry owner, ID id, CancellationTokenSource source)
        {
            _owner = owner;
            _id = id;
            _source = source;
            _token = source.Token;
        }

        /// <summary>Gets the request ID used as the upstream map key.</summary>
        internal ID ID => _id;

        /// <summary>Gets the token cancelled by $/cancelRequest or parent cancellation.</summary>
        internal CancellationToken Token => _token;

        internal void CancelSource() => _source.Cancel();

        /// <summary>Removes the pending entry and releases upstream's deferred cancel.</summary>
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            _owner.Remove(_id);
            try
            {
                _source.Cancel();
            }
            finally
            {
                _source.Dispose();
            }
        }
    }
}

// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.JSInterop;

namespace Microsoft.AspNetCore.Components.Platform;

/// <summary>
/// Represents the system clipboard of the browser for the current page.
/// </summary>
public sealed class Clipboard : IInternalAsyncDisposal
{
    private readonly IJSRuntime _jsRuntime;
    private Task<IJSObjectReference>? _referenceTask;
    private bool _disposed;

    internal Clipboard(IJSRuntime jsRuntime)
    {
        _jsRuntime = jsRuntime;
    }

    /// <summary>
    /// Reads the text on the system clipboard.
    /// </summary>
    /// <remarks>
    /// The browser can ask the user for permission or show a paste prompt first, and fails the call if the user does not allow it.
    /// </remarks>
    /// <returns>The text on the clipboard.</returns>
    /// <exception cref="NotSupportedException">The browser does not provide the Clipboard API for the current page.</exception>
    public async ValueTask<string> ReadTextAsync()
    {
        var clipboard = await GetReferenceAsync().ConfigureAwait(false);

        return await clipboard.InvokeAsync<string>("readText").ConfigureAwait(false);
    }

    /// <summary>
    /// Writes the specified text to the system clipboard, replacing its current contents.
    /// </summary>
    /// <remarks>
    /// The browser fails the call unless the user recently interacted with the page, for example by clicking a button.
    /// </remarks>
    /// <param name="data">The text to write.</param>
    /// <returns>A <see cref="ValueTask"/> representing the completion of the operation.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="data"/> is <see langword="null"/>.</exception>
    /// <exception cref="NotSupportedException">The browser does not provide the Clipboard API for the current page.</exception>
    public async ValueTask WriteTextAsync(string data)
    {
        ArgumentNullException.ThrowIfNull(data);

        var clipboard = await GetReferenceAsync().ConfigureAwait(false);
        await clipboard.InvokeVoidAsync("writeText", data).ConfigureAwait(false);
    }

    async ValueTask IInternalAsyncDisposal.InternalDisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        // Don't wait for a pending acquisition. It could hold up scope disposal until the JS interop timeout.
        if (_referenceTask is { IsCompletedSuccessfully: true } referenceTask)
        {
            await referenceTask.Result.DisposeAsync().ConfigureAwait(false);
        }
    }

    private Task<IJSObjectReference> GetReferenceAsync()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_referenceTask is null || _referenceTask.IsFaulted || _referenceTask.IsCanceled)
        {
            _referenceTask = AcquireReferenceAsync();
        }

        return _referenceTask;
    }

    private async Task<IJSObjectReference> AcquireReferenceAsync()
    {
        const string NotAvailableMessage = "The Clipboard API is not available for the current page.";

        IJSObjectReference? reference;
        try
        {
            reference = await _jsRuntime.GetValueAsync<IJSObjectReference?>("navigator.clipboard").ConfigureAwait(false);
        }
        catch (JSException ex)
        {
            // Interop throws for a missing navigator.clipboard, such as on an insecure page.
            throw new NotSupportedException(NotAvailableMessage, ex);
        }

        return reference ?? throw new NotSupportedException(NotAvailableMessage);
    }
}

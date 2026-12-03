// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable enable

using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Xunit;

namespace Microsoft.AspNetCore.Components.Platform.Tests;

public class ClipboardTest
{
    [Fact]
    public async Task Clipboard_IsStableAndNotAcquiredBeforeUse()
    {
        var jsRuntime = new RecordingJSRuntime();
        await using var provider = CreateServiceProvider(jsRuntime);
        var navigator = provider.GetRequiredService<IBrowserPlatform>().Window.Navigator;

        Assert.Same(navigator.Clipboard, navigator.Clipboard);
        Assert.Equal(0, jsRuntime.GetValueCallCount);
    }

    [Fact]
    public async Task Clipboard_ForwardsOperationsAndAcquiresReferenceOnce()
    {
        var jsRuntime = new RecordingJSRuntime();
        await using var provider = CreateServiceProvider(jsRuntime);
        var clipboard = provider.GetRequiredService<IBrowserPlatform>().Window.Navigator.Clipboard;

        await clipboard.WriteTextAsync("copied");
        var text = await clipboard.ReadTextAsync();

        Assert.Equal("clipboard-text", text);
        Assert.Equal(1, jsRuntime.GetValueCallCount);
        Assert.Equal("navigator.clipboard", jsRuntime.RequestedProperty);
        Assert.Collection(
            jsRuntime.ObjectReference.Invocations,
            invocation => AssertInvocation(invocation, "writeText", "copied"),
            invocation => AssertInvocation(invocation, "readText"));
    }

    [Fact]
    public async Task Clipboard_SharesPendingAcquisitionBetweenCallers()
    {
        var pending = new TaskCompletionSource<IJSObjectReference>();
        var jsRuntime = new RecordingJSRuntime { PendingNextGetValue = pending };
        await using var provider = CreateServiceProvider(jsRuntime);
        var clipboard = provider.GetRequiredService<IBrowserPlatform>().Window.Navigator.Clipboard;

        var first = clipboard.ReadTextAsync().AsTask();
        var second = clipboard.WriteTextAsync("copied").AsTask();
        pending.SetResult(jsRuntime.ObjectReference);
        await Task.WhenAll(first, second);

        Assert.Equal(1, jsRuntime.GetValueCallCount);
        Assert.Equal(2, jsRuntime.ObjectReference.Invocations.Count);
    }

    [Fact]
    public async Task WriteTextAsync_RejectsNullData()
    {
        var jsRuntime = new RecordingJSRuntime();
        await using var provider = CreateServiceProvider(jsRuntime);
        var clipboard = provider.GetRequiredService<IBrowserPlatform>().Window.Navigator.Clipboard;

        await Assert.ThrowsAsync<ArgumentNullException>("data", () => clipboard.WriteTextAsync(null!).AsTask());
        Assert.Equal(0, jsRuntime.GetValueCallCount);
    }

    [Fact]
    public async Task Clipboard_ReacquiresReferenceAfterAcquisitionIsCanceled()
    {
        var jsRuntime = new RecordingJSRuntime { CancelNextGetValue = true };
        await using var provider = CreateServiceProvider(jsRuntime);
        var clipboard = provider.GetRequiredService<IBrowserPlatform>().Window.Navigator.Clipboard;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => clipboard.ReadTextAsync().AsTask());

        Assert.Equal("clipboard-text", await clipboard.ReadTextAsync());
        Assert.Equal(2, jsRuntime.GetValueCallCount);
    }

    [Fact]
    public async Task Clipboard_ThrowsNotSupportedExceptionWhenTheBrowserHasNoClipboard()
    {
        // JS interop throws this for a missing navigator.clipboard, such as on a page that is not a secure context.
        var missingProperty = new JSException("The property 'clipboard' is not defined or is not readable.");
        var jsRuntime = new RecordingJSRuntime { GetValueException = missingProperty };
        var provider = CreateServiceProvider(jsRuntime);
        var clipboard = provider.GetRequiredService<IBrowserPlatform>().Window.Navigator.Clipboard;
        Func<Task>[] members =
        [
            () => clipboard.ReadTextAsync().AsTask(),
            () => clipboard.WriteTextAsync("copied").AsTask(),
        ];

        foreach (var member in members)
        {
            var exception = await Assert.ThrowsAsync<NotSupportedException>(member);
            Assert.Same(missingProperty, exception.InnerException);
        }
        // Disposal must not throw for the failed acquisitions.
        await provider.DisposeAsync();

        Assert.Equal(members.Length, jsRuntime.GetValueCallCount);
        Assert.Empty(jsRuntime.ObjectReference.Invocations);
    }

    [Fact]
    public async Task Clipboard_ThrowsNotSupportedExceptionWhenClipboardIsNull()
    {
        var jsRuntime = new RecordingJSRuntime { ClipboardNull = true };
        var provider = CreateServiceProvider(jsRuntime);
        var clipboard = provider.GetRequiredService<IBrowserPlatform>().Window.Navigator.Clipboard;

        await Assert.ThrowsAsync<NotSupportedException>(() => clipboard.ReadTextAsync().AsTask());
        // Disposal must not throw for the failed acquisition.
        await provider.DisposeAsync();

        Assert.Empty(jsRuntime.ObjectReference.Invocations);
    }

    [Fact]
    public async Task Clipboard_PassesThroughOtherAcquisitionFailuresAndReacquires()
    {
        var disconnected = new JSDisconnectedException("The circuit is disconnected.");
        var jsRuntime = new RecordingJSRuntime { GetValueException = disconnected };
        await using var provider = CreateServiceProvider(jsRuntime);
        var clipboard = provider.GetRequiredService<IBrowserPlatform>().Window.Navigator.Clipboard;

        var exception = await Assert.ThrowsAsync<JSDisconnectedException>(() => clipboard.ReadTextAsync().AsTask());
        jsRuntime.GetValueException = null;
        var text = await clipboard.ReadTextAsync();

        Assert.Same(disconnected, exception);
        Assert.Equal("clipboard-text", text);
        Assert.Equal(2, jsRuntime.GetValueCallCount);
    }

    [Fact]
    public async Task ScopeDisposal_DisposesTheAcquiredReference()
    {
        var jsRuntime = new RecordingJSRuntime();
        var provider = CreateServiceProvider(jsRuntime);

        await using (provider)
        {
            await provider.GetRequiredService<IBrowserPlatform>().Window.Navigator.Clipboard.ReadTextAsync();
            Assert.False(jsRuntime.ObjectReference.Disposed);
        }

        Assert.True(jsRuntime.ObjectReference.Disposed);
    }

    [Fact]
    public async Task ScopeDisposal_MakesClipboardUnusable()
    {
        var jsRuntime = new RecordingJSRuntime();
        var provider = CreateServiceProvider(jsRuntime);
        var clipboard = provider.GetRequiredService<IBrowserPlatform>().Window.Navigator.Clipboard;
        await clipboard.ReadTextAsync();

        await provider.DisposeAsync();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => clipboard.ReadTextAsync().AsTask());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => clipboard.WriteTextAsync("copied").AsTask());
        Assert.Equal(1, jsRuntime.GetValueCallCount);
    }

    [Fact]
    public async Task ScopeDisposal_DoesNotWaitForPendingAcquisition()
    {
        var neverCompletes = new TaskCompletionSource<IJSObjectReference>();
        var jsRuntime = new RecordingJSRuntime { PendingNextGetValue = neverCompletes };
        var provider = CreateServiceProvider(jsRuntime);

        _ = provider.GetRequiredService<IBrowserPlatform>().Window.Navigator.Clipboard.ReadTextAsync();

        await provider.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(jsRuntime.ObjectReference.Disposed);
    }

    private static ServiceProvider CreateServiceProvider(IJSRuntime jsRuntime)
    {
        var services = new ServiceCollection();
        services.AddSingleton(jsRuntime);
        services.AddBrowserPlatform();

        return services.BuildServiceProvider();
    }

    private static void AssertInvocation(Invocation invocation, string identifier, params object?[] arguments)
    {
        Assert.Equal(identifier, invocation.Identifier);
        Assert.Equal(arguments, invocation.Arguments);
    }

    private sealed class RecordingJSRuntime : IJSRuntime
    {
        public RecordingJSObjectReference ObjectReference { get; } = new();

        public int GetValueCallCount { get; private set; }

        public string? RequestedProperty { get; private set; }

        public bool CancelNextGetValue { get; set; }

        public bool ClipboardNull { get; set; }

        public Exception? GetValueException { get; set; }

        public TaskCompletionSource<IJSObjectReference>? PendingNextGetValue { get; set; }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            throw new NotSupportedException();
        }

        public ValueTask<TValue> InvokeAsync<TValue>(
            string identifier,
            CancellationToken cancellationToken,
            object?[]? args)
        {
            throw new NotSupportedException();
        }

        public ValueTask<TValue> GetValueAsync<TValue>(string identifier)
        {
            GetValueCallCount++;
            RequestedProperty = identifier;

            if (CancelNextGetValue)
            {
                CancelNextGetValue = false;

                return ValueTask.FromCanceled<TValue>(new CancellationToken(canceled: true));
            }

            if (PendingNextGetValue is { } pending)
            {
                PendingNextGetValue = null;

                return new ValueTask<TValue>((Task<TValue>)(object)pending.Task);
            }

            if (GetValueException is { } exception)
            {
                return ValueTask.FromException<TValue>(exception);
            }

            // JS interop returns a null reference when navigator.clipboard exists and holds null or undefined.
            return ValueTask.FromResult(ClipboardNull ? default! : (TValue)(object)ObjectReference);
        }
    }

    private sealed class RecordingJSObjectReference : IJSObjectReference
    {
        // Callers can resume concurrently after the shared acquisition completes.
        public ConcurrentQueue<Invocation> Invocations { get; } = new();

        public bool Disposed { get; private set; }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            return InvokeAsync<TValue>(identifier, CancellationToken.None, args);
        }

        public ValueTask<TValue> InvokeAsync<TValue>(
            string identifier,
            CancellationToken cancellationToken,
            object?[]? args)
        {
            Invocations.Enqueue(new Invocation(identifier, args ?? []));

            object? result = identifier == "readText" ? "clipboard-text" : default(TValue);

            return ValueTask.FromResult((TValue?)result!);
        }

        public ValueTask<TValue> GetValueAsync<TValue>(string identifier)
        {
            throw new NotSupportedException();
        }

        public ValueTask<TValue> GetValueAsync<TValue>(
            string identifier,
            CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public ValueTask DisposeAsync()
        {
            Disposed = true;

            return ValueTask.CompletedTask;
        }
    }

    private sealed record Invocation(string Identifier, object?[] Arguments);
}

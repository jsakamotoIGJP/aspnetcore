// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.AspNetCore.Components.Platform;

/// <summary>
/// Provides access to the Clipboard API from a <see cref="Navigator"/>.
/// </summary>
public static class NavigatorClipboardExtensions
{
    extension(Navigator navigator)
    {
        /// <summary>
        /// Gets the system clipboard of the browser.
        /// </summary>
        public Clipboard Clipboard
            => navigator.GetOrAddFeature(static context => new Clipboard(context.JSRuntime));
    }
}

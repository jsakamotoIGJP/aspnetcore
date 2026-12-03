// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PlatformTestApp.Components;
using PlatformTestApp.E2E.Tests.Fixtures;

namespace PlatformTestApp.E2E.Tests.Tests;

[UITest]
public partial class ClipboardTests : BrowserTest
{
    private static readonly string[] ClipboardPaths = ["/clipboard-server", "/clipboard-wasm"];

    private ServerInstance _server = null!;
    private IBrowserContext _context = null!;
    private IPage _page = null!;

    protected override async Task InitializeCoreAsync()
    {
        await base.InitializeCoreAsync();
        _server = await StartServerAsync<App>(TestRoot.Servers);
        // Without these, Chromium rejects reading and shows no prompt in a headless browser.
        var options = new BrowserNewContextOptions { Permissions = ["clipboard-read", "clipboard-write"] };
        _context = await NewContext(options.WithServerRouting(_server));
        _page = await _context.NewPageAsync();
    }

    [TestMethod]
    public async Task Clipboard_WritesAndReadsTextInBothRenderModes()
    {
        foreach (var path in ClipboardPaths)
        {
            await NavigateAsync(path, "#write-text");

            var written = $"Written from {path}";
            await _page.Locator("#clipboard-text").FillAsync(written);
            await RunAsync("#write-text", $"Write text: {written}");
            Assert.AreEqual(written, await _page.EvaluateAsync<string>("navigator.clipboard.readText()"));

            var copied = $"Copied by JavaScript on {path}";
            await _page.EvaluateAsync("text => navigator.clipboard.writeText(text)", copied);
            await RunAsync("#read-text", $"Read text: {copied}");
        }
    }

    private async Task NavigateAsync(string path, string interactiveSelector)
    {
        await _page.GotoAsync($"{_server.TestUrl}{path}");
        await _page.WaitForInteractiveAsync(interactiveSelector);
    }

    private async Task RunAsync(string buttonSelector, string expectedResult)
    {
        var result = _page.Locator("#clipboard-result");
        // Waiting for the next run keeps a step from passing on the text of the previous step.
        var nextRun = int.Parse(await result.GetAttributeAsync("data-run") ?? "", CultureInfo.InvariantCulture) + 1;

        await _page.Locator(buttonSelector).ClickAsync();
        await Expect(result).ToHaveAttributeAsync("data-run", nextRun.ToString(CultureInfo.InvariantCulture));
        await Expect(result).ToHaveTextAsync(expectedResult);
    }
}

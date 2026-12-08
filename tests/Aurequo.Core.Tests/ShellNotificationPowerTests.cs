using System.IO.Pipes;
using System.Text;
using Aurequo.Core.Services;
using FluentAssertions;

namespace Aurequo.Core.Tests;

[TestClass]
public class ShellNotificationPowerTests
{
    // -------------------------------------------------------------------------
    // ShellLaunchOptions Tests
    // -------------------------------------------------------------------------

    [TestMethod]
    [DataRow("--route", "mcp", ShellRouteTarget.Mcp)]
    [DataRow("--route", "skills", ShellRouteTarget.Skills)]
    [DataRow("--route", "settings", ShellRouteTarget.Settings)]
    [DataRow("--ROUTE", "SkIlLs", ShellRouteTarget.Skills)]
    public void ShellLaunchOptions_Parse_SupportsSpaceSeparatedRoute(
        string flag,
        string value,
        ShellRouteTarget expected)
    {
        var opts = ShellLaunchOptions.Parse([flag, value]);

        opts.Route.Should().Be(expected);
        opts.ActivateWindow.Should().BeTrue();
        opts.UnrecognizedArgs.Should().BeEmpty();
    }

    [TestMethod]
    [DataRow("--route=mcp", ShellRouteTarget.Mcp)]
    [DataRow("--route=skills", ShellRouteTarget.Skills)]
    [DataRow("--route=settings", ShellRouteTarget.Settings)]
    [DataRow("--ROUTE=SeTtInGs", ShellRouteTarget.Settings)]
    public void ShellLaunchOptions_Parse_SupportsEqualsRoute(string token, ShellRouteTarget expected)
    {
        var opts = ShellLaunchOptions.Parse([token]);

        opts.Route.Should().Be(expected);
        opts.ActivateWindow.Should().BeTrue();
        opts.UnrecognizedArgs.Should().BeEmpty();
    }

    [TestMethod]
    [DataRow("invalid")]
    [DataRow("subscriptions")]
    [DataRow("0")]
    [DataRow("1")]
    [DataRow("99")]
    [DataRow("")]
    public void ShellLaunchOptions_Parse_RejectsInvalidAndNumericRoutesSafely(string badRoute)
    {
        var opts = ShellLaunchOptions.Parse(["--route", badRoute, "--rescan"]);

        opts.Route.Should().BeNull();
        opts.RescanNow.Should().BeTrue();
    }

    [TestMethod]
    public void ShellLaunchOptions_Parse_HandlesFlagsToastArgAndDanglingRoute()
    {
        var opts = ShellLaunchOptions.Parse([
            "-ToastActivated",
            "--minimized",
            "--diag",
            "--route",
            "--rescan",
            "--unknown-flag"
        ]);

        opts.Route.Should().BeNull();
        opts.RescanNow.Should().BeTrue();
        opts.StartMinimized.Should().BeTrue();
        opts.Diagnostics.Should().BeTrue();
        opts.ActivateWindow.Should().BeFalse("minimized without explicit route stays hidden");
        opts.UnrecognizedArgs.Should().Contain("--route").And.Contain("--unknown-flag");
        opts.UnrecognizedArgs.Should().NotContain("-ToastActivated");
    }

    [TestMethod]
    public void ShellLaunchOptions_Parse_MinimizedWithRoute_ActivatesWindow()
    {
        var opts = ShellLaunchOptions.Parse(["--minimized", "--route=skills"]);

        opts.StartMinimized.Should().BeTrue();
        opts.Route.Should().Be(ShellRouteTarget.Skills);
        opts.ActivateWindow.Should().BeTrue();
    }

    [TestMethod]
    public void ShellLaunchOptions_IpcRoundTrip_PreservesValidOptions()
    {
        var original = new ShellLaunchOptions(
            Route: ShellRouteTarget.Settings,
            RescanNow: true,
            StartMinimized: false,
            Diagnostics: true);

        string json = original.SerializeIpcPayload();
        json.Length.Should().BeLessThanOrEqualTo(ShellLaunchOptions.MaxIpcPayloadLength);

        bool ok = ShellLaunchOptions.TryDeserializeIpcPayload(json, out var parsed);
        ok.Should().BeTrue();
        parsed.Route.Should().Be(ShellRouteTarget.Settings);
        parsed.RescanNow.Should().BeTrue();
        parsed.StartMinimized.Should().BeFalse();
        parsed.Diagnostics.Should().BeTrue();
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("not-json")]
    [DataRow("[]")]
    [DataRow("{\"Route\":\"Admin\"}")]
    [DataRow("{\"Route\":\"Subscriptions\"}")]
    [DataRow("{\"Route\":\"0\"}")]
    [DataRow("{\"Route\":1}")]
    [DataRow("{\"RescanNow\":\"yes\"}")]
    public void ShellLaunchOptions_TryDeserializeIpcPayload_RejectsMalformedAndInvalidPayloads(string? payload)
    {
        bool ok = ShellLaunchOptions.TryDeserializeIpcPayload(payload, out _);
        ok.Should().BeFalse();
    }

    [TestMethod]
    public void ShellLaunchOptions_TryDeserializeIpcPayload_RejectsOversizedPayload()
    {
        string oversized = "{\"Route\":\"Skills\",\"Pad\":\"" + new string('a', ShellLaunchOptions.MaxIpcPayloadLength + 10) + "\"}";

        bool ok = ShellLaunchOptions.TryDeserializeIpcPayload(oversized, out _);
        ok.Should().BeFalse();
    }

    // -------------------------------------------------------------------------
    // SingleInstanceIpc Tests
    // -------------------------------------------------------------------------

    [TestMethod]
    public async Task SingleInstanceIpc_TryAcquirePrimaryMutex_EnforcesSingleOwnerAcrossThreads()
    {
        string mutexName = $"Local\\Aurequo_Test_{Guid.NewGuid():N}";
        using var acquiredEvent = new ManualResetEventSlim(false);
        using var releaseEvent = new ManualResetEventSlim(false);
        bool firstAcquired = false;

        var ownerThread = new Thread(() =>
        {
            firstAcquired = SingleInstanceIpc.TryAcquirePrimaryMutex(mutexName, out var firstMutex);
            acquiredEvent.Set();
            releaseEvent.Wait();
            if (firstAcquired)
            {
                firstMutex?.ReleaseMutex();
            }
            firstMutex?.Dispose();
        })
        { IsBackground = true };
        ownerThread.Start();

        acquiredEvent.Wait();
        firstAcquired.Should().BeTrue();

        try
        {
            bool secondAcquired = await Task.Run(() =>
            {
                bool acquired = SingleInstanceIpc.TryAcquirePrimaryMutex(mutexName, out var secondMutex);
                secondMutex?.Dispose();
                return acquired;
            });

            secondAcquired.Should().BeFalse();
        }
        finally
        {
            releaseEvent.Set();
            ownerThread.Join();
        }

        // After primary releases & disposes, another thread can acquire it.
        bool reacquired = await Task.Run(() =>
        {
            bool acquired = SingleInstanceIpc.TryAcquirePrimaryMutex(mutexName, out var thirdMutex);
            if (acquired)
            {
                thirdMutex?.ReleaseMutex();
            }
            thirdMutex?.Dispose();
            return acquired;
        });

        reacquired.Should().BeTrue();
    }

    [TestMethod]
    public async Task SingleInstanceIpc_TryAcquirePrimaryMutex_RecoversFromAbandonedMutex()
    {
        string mutexName = $"Local\\Aurequo_Abandoned_{Guid.NewGuid():N}";
        Mutex? heldByTerminatedThread = null;

        // Acquire the mutex on a dedicated thread and let that thread terminate WITHOUT releasing it.
        var t = new Thread(() =>
        {
            heldByTerminatedThread = new Mutex(initiallyOwned: true, name: mutexName, out _);
        });
        t.Start();
        t.Join();

        try
        {
            bool acquired = await Task.Run(() =>
            {
                // Allow a brief retry window for the Windows kernel to finish marking the mutex abandoned
                // immediately after managed thread Join() under parallel test load.
                for (int attempt = 0; attempt < 20; attempt++)
                {
                    bool ok = SingleInstanceIpc.TryAcquirePrimaryMutex(mutexName, out var recovered);
                    if (ok)
                    {
                        recovered?.ReleaseMutex();
                        recovered?.Dispose();
                        return true;
                    }
                    recovered?.Dispose();
                    Thread.Sleep(25);
                }

                return false;
            });

            acquired.Should().BeTrue("abandoned mutex from a dead thread/process should transfer ownership cleanly");
        }
        finally
        {
            heldByTerminatedThread?.Dispose();
        }
    }

    [TestMethod]
    public async Task SingleInstanceIpc_ServerAndClient_ForwardsMultipleActivationsAndSurvivesMalformedInput()
    {
        string pipeName = $"Aurequo_TestPipe_{Guid.NewGuid():N}";
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        var received = new List<ShellLaunchOptions>();
        var twoValidReceived = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        Task serverTask = SingleInstanceIpc.StartServerLoopAsync(
            pipeName,
            opts =>
            {
                lock (received)
                {
                    received.Add(opts);
                    if (received.Count >= 2)
                    {
                        twoValidReceived.TrySetResult(true);
                    }
                }
                return Task.CompletedTask;
            },
            cts.Token);

        // Give server loop a brief moment to open the first pipe instance
        await Task.Delay(50, cts.Token);

        bool sent1 = await SingleInstanceIpc.TrySendToPrimaryAsync(
            pipeName,
            new ShellLaunchOptions(Route: ShellRouteTarget.Skills, RescanNow: true),
            TimeSpan.FromSeconds(2),
            maxRetries: 3,
            cancellationToken: cts.Token);
        sent1.Should().BeTrue();

        // Send a malformed payload directly to verify server isolates connection error and stays alive
        using (var rawClient = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous))
        {
            await rawClient.ConnectAsync(2000, cts.Token);
            byte[] badBytes = Encoding.UTF8.GetBytes("{\"Route\":\"Bogus\"}\n");
            await rawClient.WriteAsync(badBytes, cts.Token);
            await rawClient.FlushAsync(cts.Token);
        }

        bool sent2 = await SingleInstanceIpc.TrySendToPrimaryAsync(
            pipeName,
            new ShellLaunchOptions(Route: ShellRouteTarget.Settings, RescanNow: false),
            TimeSpan.FromSeconds(2),
            maxRetries: 3,
            cancellationToken: cts.Token);
        sent2.Should().BeTrue();

        await twoValidReceived.Task.WaitAsync(cts.Token);

        lock (received)
        {
            received.Should().HaveCount(2);
            received[0].Route.Should().Be(ShellRouteTarget.Skills);
            received[0].RescanNow.Should().BeTrue();
            received[1].Route.Should().Be(ShellRouteTarget.Settings);
            received[1].RescanNow.Should().BeFalse();
        }

        cts.Cancel();
        await serverTask;
    }
}

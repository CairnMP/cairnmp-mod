using System;
using System.Threading;
using CairnMultiplayer.Api;
using CairnMultiplayerMod.Internal.Extensions;
using Xunit;

namespace CairnMultiplayerMod.Tests;

public sealed class SessionContextTests
{
    [Fact]
    public void WithNoContextHeldEveryFunctionStaysOn()
    {
        var context = SessionContext.Combine(Array.Empty<SessionContext>());

        Assert.True(context.RopeLinking);
        Assert.True(context.HeldDeaths);
        Assert.True(context.PitonSync);
    }

    [Fact]
    public void AFunctionIsOffWhileAnyHeldContextTurnsItOff()
    {
        var context = SessionContext.Combine(new[]
        {
            new SessionContext { RopeLinking = false },
            new SessionContext { PitonSync = false },
            new SessionContext(),
        });

        Assert.False(context.RopeLinking);
        Assert.True(context.HeldDeaths);
        Assert.False(context.PitonSync);
    }

    [Fact]
    public void AContextHoldsUntilItIsDisposed()
    {
        var runtime = new ExtensionRuntime();
        var gym = Register(runtime, "com.example.gym");
        var race = Register(runtime, "com.example.race");

        var gymContext = gym.RequestContext(new SessionContext { RopeLinking = false, HeldDeaths = false });
        var raceContext = race.RequestContext(new SessionContext { HeldDeaths = false });
        gymContext.Dispose();
        gymContext.Dispose();

        Assert.True(runtime.Context.RopeLinking);
        Assert.False(runtime.Context.HeldDeaths);
        raceContext.Dispose();
        Assert.True(runtime.Context.HeldDeaths);
    }

    [Fact]
    public void AContextIsRequestedAndReleasedOnTheGameThread()
    {
        var runtime = new ExtensionRuntime();
        var gym = Register(runtime, "com.example.gym");
        var context = gym.RequestContext(new SessionContext { RopeLinking = false });
        Exception requested = null, released = null;

        var thread = new Thread(() =>
        {
            try { gym.RequestContext(new SessionContext()); } catch (Exception ex) { requested = ex; }
            try { context.Dispose(); } catch (Exception ex) { released = ex; }
        });
        thread.Start();
        thread.Join();

        Assert.IsType<InvalidOperationException>(requested);
        Assert.IsType<InvalidOperationException>(released);
        Assert.False(runtime.Context.RopeLinking);
        context.Dispose();
        Assert.True(runtime.Context.RopeLinking);
    }

    private static MultiplayerExtension Register(ExtensionRuntime runtime, string id)
        => runtime.Register(new ExtensionRegistration(id, new Version(1, 0, 0)));
}

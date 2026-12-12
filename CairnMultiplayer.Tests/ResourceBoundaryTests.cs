using CairnMultiplayerMod.Internal.Diagnostics;
using CairnMultiplayerMod.Internal.Networking.Authoritative;
using Xunit;

public sealed class ResourceBoundaryTests
{
    [Fact]
    public void CreationBudgetIsIndependentPerPeerAndRefills()
    {
        double now = 0;
        var budget = new PeerBudget(2, 1, () => now);
        Assert.True(budget.Take(1));
        Assert.True(budget.Take(1));
        Assert.False(budget.Take(1));
        Assert.True(budget.Take(2));
        now = 1;
        Assert.True(budget.Take(1));
        Assert.False(budget.Take(1));
    }

    [Fact]
    public void RopeRejectsUnknownTargetsSelfLinksAndLoops()
    {
        var links = new[] { (1, 2) };
        bool Admitted(int id) => id is >= 1 and <= 4;
        Assert.False(RopeRequests.TryResolve(3, 99, true, links, Admitted, out _, out _));
        Assert.False(RopeRequests.TryResolve(3, 3, true, links, Admitted, out _, out _));
        Assert.False(RopeRequests.TryResolve(1, 2, true, links, Admitted, out _, out _));
        Assert.False(RopeRequests.TryResolve(2, 1, true, links, Admitted, out _, out _));
        Assert.False(RopeRequests.TryResolve(5, 3, true, links, Admitted, out _, out _));
    }

    [Fact]
    public void TheHostOrientsEveryTieOnTheRope()
    {
        var links = new[] { (1, 2) };
        bool Admitted(int id) => id is >= 1 and <= 4;
        Assert.True(RopeRequests.TryResolve(3, 4, true, links, Admitted, out var owner, out var next));
        Assert.Equal((3, 4), (owner, next));
        Assert.True(RopeRequests.TryResolve(3, 2, true, links, Admitted, out owner, out next));
        Assert.Equal((2, 3), (owner, next));
        Assert.True(RopeRequests.TryResolve(3, 1, true, links, Admitted, out owner, out next));
        Assert.Equal((3, 1), (owner, next));
    }

    [Fact]
    public void OnlyAClimberOnASegmentUntiesIt()
    {
        var links = new[] { (1, 2) };
        Assert.True(RopeRequests.TryResolve(2, 1, false, links, id => id == 2, out var owner, out var next));
        Assert.Equal((1, 2), (owner, next));
        Assert.True(RopeRequests.TryResolve(1, 2, false, links, id => id == 1, out owner, out next));
        Assert.Equal((1, 2), (owner, next));
        Assert.False(RopeRequests.TryResolve(3, 4, false, links, _ => true, out _, out _));
        Assert.False(RopeRequests.TryResolve(3, 1, false, links, _ => true, out _, out _));
        Assert.False(RopeRequests.TryResolve(1, 2, false, links, _ => false, out _, out _));
    }

    [Fact]
    public void RopeLinkRequiresClimbersWithinOneMeter()
    {
        Assert.Equal(1f, RopeRequests.LinkRangeMeters);
        Assert.True(RopeRequests.WithinLinkRange(0f, 0f, 0f, 0f, 0f, 0f));
        Assert.True(RopeRequests.WithinLinkRange(0f, 0f, 0f, 1f, 0f, 0f));
        Assert.False(RopeRequests.WithinLinkRange(0f, 0f, 0f, 1.01f, 0f, 0f));
        Assert.False(RopeRequests.WithinLinkRange(float.NaN, 0f, 0f, 0f, 0f, 0f));
    }

    [Fact]
    public void ArchiveCopyStopsAtSnapshotLengthEvenIfSourceHasMoreBytes()
    {
        using var source = new MemoryStream(new byte[100000]);
        using var destination = new MemoryStream();
        CrashArchiveBuilder.CopyBounded(source, destination, 1234);
        Assert.Equal(1234, destination.Length);
        Assert.Equal(1234, source.Position);
    }

    [Fact]
    public void SessionLogRotatesDuringTheSessionAndPreservesLatestMessage()
    {
        var directory = Path.Combine(Path.GetTempPath(), "cairn-log-test-" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "CairnMP-session-test.log");
            for (var i = 0; i < 55; i++) BoundedSessionLog.Append(path, new string('x', 500000));
            BoundedSessionLog.Append(path, "last-message");
            var files = new DirectoryInfo(directory).GetFiles();
            Assert.InRange(files.Length, 1, 10);
            Assert.All(files, file => Assert.True(file.Length <= BoundedSessionLog.MaxFileBytes));
            Assert.EndsWith("last-message", File.ReadAllText(path));
        }
        finally { Directory.Delete(directory, true); }
    }
}

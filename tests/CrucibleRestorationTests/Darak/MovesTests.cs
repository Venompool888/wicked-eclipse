using System.Linq;
using DarakDualBoss;
using Xunit;

namespace DarakDualBossTests;

public class MovesTests
{
    [Theory]
    [InlineData(2580130992904526229L, 1)]
    [InlineData(712435214205086985L, 2)]
    [InlineData(3852926070321289537L, 3)]
    [InlineData(1537153285862968657L, 4)]
    public void DirectionAndSharedCooldownAreRequired(long id, int axis)
    {
        Assert.True(MovesPolicy.ValidBarrel(id, axis << 24, 786432, 65280));
        Assert.False(MovesPolicy.ValidBarrel(id, 0, 786432, 65280));
        Assert.False(MovesPolicy.ValidBarrel(id, axis << 24, 0, 65280));
        Assert.False(MovesPolicy.ValidBarrel(id, axis << 24, 786432, 0));
        Assert.False(MovesPolicy.ValidBarrel(MovesPolicy.Swipe, axis << 24, 786432, 65280));
    }

    [Fact]
    public void NativeAndRestoredActionsAreUniqueAndExcludeTheIntro()
    {
        var body = MovesPolicy.Native.Concat(MovesPolicy.Throws).Concat(MovesPolicy.Turns.Select(t => t.Id)).ToArray();
        Assert.Equal(19, body.Distinct().Count());
        Assert.True(MovesPolicy.Complete(body.Reverse()));
        Assert.False(MovesPolicy.Complete(body.Skip(1)));
        Assert.False(MovesPolicy.Complete(body.Append(1932887713015578970L)));
        Assert.False(MovesPolicy.Complete(body.Skip(1).Append(MovesPolicy.TransformAttack)));
        Assert.DoesNotContain(MovesPolicy.Leap, body);
        Assert.DoesNotContain(MovesPolicy.Swipe, body);
    }

    [Theory]
    [InlineData(2718810550919937432L, 90)]
    [InlineData(987924996798515526L, -90)]
    [InlineData(4426437142534566062L, 154)]
    public void TurnsFaceTheirIntendedFlank(long id, int offset)
    {
        var turn = MovesPolicy.Turns.Single(t => t.Id == id);
        Assert.Equal(offset, turn.Offset);
        Assert.InRange(turn.Width, 45, 90);
        Assert.DoesNotContain(id, MovesPolicy.Native);
    }
}

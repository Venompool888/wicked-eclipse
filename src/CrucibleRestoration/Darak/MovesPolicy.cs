using System;
using System.Collections.Generic;

namespace DarakDualBoss;

internal static class MovesPolicy
{
    internal const long BodyAi = 3566516036419204698L;
    internal const long PlaguedAi = 3453731373754056361L;
    internal const long Swipe = 2140943383552410167L;
    internal const long Leap = 267877945282115981L;
    internal const long TransformAttack = 655807584733212514L;
    internal const long BackAttack = 1577021509582781224L;
    internal const long Retreat = 2502255694310900393L;

    // Preserve multiplayer, main, tentacle and combo conditions. These are
    // distinct entry actions, not the repeated follow-ups or debug-only group.
    internal static readonly long[] Native =
    {
        2340037538773007170L, 1077944737909933319L, // multiplayer AoE and jump chain
        BackAttack, 740461826271644184L, 2989022521730199783L, 4208534601512120577L,
        4453579955353901846L, Retreat, 4515534079262293995L, 1658283699865572079L,
        1932887713015578970L, 4431415237083293205L // ground tentacles and AoE
    };

    internal static readonly long[] Throws =
    {
        2580130992904526229L, 712435214205086985L, 3852926070321289537L, 1537153285862968657L
    };

    internal readonly record struct Turn(long Id, string Name, int Width, int Offset);

    internal static readonly Turn[] Turns =
    {
        new(2718810550919937432L, "Turn L90", 80, 90),
        new(987924996798515526L, "Turn R90", 80, -90),
        new(4426437142534566062L, "Turn L180", 55, 154)
    };

    internal static bool IsBarrel(long id) => Array.IndexOf(Throws, id) >= 0;

    internal static bool ValidBarrel(long id, int bits, long cooldown, int channels) =>
        IsBarrel(id) && bits == (Array.IndexOf(Throws, id) + 1) << 24 &&
        cooldown == 12 * 65536L && channels == 65280;

    internal static bool Complete(IEnumerable<long> entries)
    {
        var expected = new HashSet<long>(Native);
        expected.UnionWith(Throws);
        foreach (var turn in Turns) expected.Add(turn.Id);
        foreach (long id in entries)
            if (!expected.Remove(id)) return false;
        return expected.Count == 0;
    }
}

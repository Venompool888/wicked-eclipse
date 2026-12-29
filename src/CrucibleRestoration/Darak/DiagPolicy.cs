using System.Globalization;

namespace DarakDualBoss;

// Pure helpers for verified-frame diagnostic logging. Zero gameplay side effects.
internal static class DiagPolicy
{
    internal const long AbnormalProjectileAxisSpeedRaw = 500L * 65536L;
    private const ulong MaxSafeRawAxisForSquare = 3_037_000_499UL; // floor(sqrt(long.MaxValue)), ~46,340.95 m/s

    internal static bool IsAbnormalProjectileVelocity(long vxRaw, long vyRaw, long vzRaw) =>
        IsAbnormalAxis(vxRaw) || IsAbnormalAxis(vyRaw) || IsAbnormalAxis(vzRaw);

    private static bool IsAbnormalAxis(long v) =>
        v <= -AbnormalProjectileAxisSpeedRaw || v >= AbnormalProjectileAxisSpeedRaw;

    internal static bool WillSqrMagnitudeOverflow(long vxRaw, long vyRaw, long vzRaw)
    {
        ulong ax = AbsUnsigned(vxRaw);
        ulong ay = AbsUnsigned(vyRaw);
        ulong az = AbsUnsigned(vzRaw);
        if (ax > MaxSafeRawAxisForSquare || ay > MaxSafeRawAxisForSquare || az > MaxSafeRawAxisForSquare)
            return true;
        decimal sum = (decimal)ax * ax + (decimal)ay * ay + (decimal)az * az;
        return sum > long.MaxValue;
    }

    private static ulong AbsUnsigned(long v) =>
        v == long.MinValue ? (ulong)long.MaxValue + 1UL : (ulong)(v < 0 ? -v : v);

    internal static string ActionName(long id)
    {
        if (id == 0) return "none";
        if (id is 1189771447171337914L or 1834594309650242252L) return "idle";
        if (id == MovesPolicy.Swipe) return "swipe";
        if (id == MovesPolicy.Leap) return "leap";
        if (id == EncounterPolicy.Throw) return "throw";
        if (id == MovesPolicy.TransformAttack) return "transform";
        if (id == MovesPolicy.BackAttack) return "backAttack";
        if (id == MovesPolicy.Retreat) return "retreat";
        if (id == ComboPolicy.BodyLeap) return "bodyLeap";
        if (id == ComboPolicy.LeapMulti) return "leapMulti";
        if (id == ComboPolicy.BurrowAoE) return "burrowAoE";
        if (id == ComboPolicy.BurrowTentacles) return "burrowTentacles";
        if (id == ComboPolicy.BurrowAoEMulti) return "burrowMulti";
        if (id == ComboPolicy.MultiSlam) return "multiSlam";
        if (id == ComboPolicy.SlamCombo) return "slamCombo";
        if (id == BlindPolicy.FanSlam) return "fanSlam";
        if (id == BlindPolicy.PotShot) return "potShot";
        if (id == BlindPolicy.Thrust) return "thrust";
        if (id == EncounterPolicy.BodyStagger) return "stagger";
        if (id == EncounterPolicy.HeadStagger) return "heavyHit";
        if (id == EncounterPolicy.HeadMediumHit) return "medHit";
        if (id == EncounterPolicy.HeadLightHit) return "lightHit";
        if (id is EncounterPolicy.BodyDeath or EncounterPolicy.HeadDeath) return "death";

        for (int i = 0; i < MovesPolicy.Throws.Length; i++)
            if (MovesPolicy.Throws[i] == id) return "barrel" + i.ToString(CultureInfo.InvariantCulture);

        for (int i = 0; i < MovesPolicy.Turns.Length; i++)
        {
            var turn = MovesPolicy.Turns[i];
            if (turn.Id == id) return turn.Name.Replace(" ", string.Empty).ToLowerInvariant();
        }

        for (int i = 0; i < MovesPolicy.Native.Length; i++)
            if (MovesPolicy.Native[i] == id) return "native" + i.ToString(CultureInfo.InvariantCulture);

        return id.ToString(CultureInfo.InvariantCulture);
    }

    internal struct ThrottleGate
    {
        private bool _hasLast;
        private int _lastFrame;
        private long _lastKey;

        internal bool ShouldLog(int frame, long key, int interval)
        {
            if (!_hasLast || key != _lastKey || frame < _lastFrame || frame - _lastFrame >= interval)
            {
                _hasLast = true;
                _lastFrame = frame;
                _lastKey = key;
                return true;
            }
            return false;
        }

        internal void Reset()
        {
            _hasLast = false;
            _lastFrame = 0;
            _lastKey = 0;
        }
    }

    internal struct TempoLogState
    {
        private const int HeartbeatInterval = 30;
        private bool _hasLast;
        private int _lastFrame;
        private bool _lastPaired;
        private long _lastBodyAction;
        private long _lastHeadAction;
        private bool _lastBodyTarget;
        private bool _lastHeadTarget;
        private int _lastBodyGate;
        private int _lastHeadGate;

        internal static bool IsRollingHoldGate(int frame, int gate) =>
            gate > frame && gate <= frame + 3;

        private static int NormalizeGate(int frame, int gate) =>
            gate <= frame ? 0 : IsRollingHoldGate(frame, gate) ? -1 : gate;

        internal bool ShouldLog(
            int frame,
            bool paired,
            long bodyAction,
            long headAction,
            bool bodyTarget,
            bool headTarget,
            int bodyGate,
            int headGate)
        {
            int normBodyGate = NormalizeGate(frame, bodyGate);
            int normHeadGate = NormalizeGate(frame, headGate);
            bool changed = !_hasLast
                || frame < _lastFrame
                || paired != _lastPaired
                || bodyAction != _lastBodyAction
                || headAction != _lastHeadAction
                || bodyTarget != _lastBodyTarget
                || headTarget != _lastHeadTarget
                || normBodyGate != _lastBodyGate
                || normHeadGate != _lastHeadGate;

            if (!changed && frame - _lastFrame < HeartbeatInterval) return false;

            _hasLast = true;
            _lastFrame = frame;
            _lastPaired = paired;
            _lastBodyAction = bodyAction;
            _lastHeadAction = headAction;
            _lastBodyTarget = bodyTarget;
            _lastHeadTarget = headTarget;
            _lastBodyGate = normBodyGate;
            _lastHeadGate = normHeadGate;
            return true;
        }

        internal void Reset() => this = default;
    }

    internal struct IdleWatch
    {
        private bool _active;
        private int _startFrame;
        private int _lastFrame;
        private int _lastReportFrame;

        internal int Update(int frame, bool isIdle, int minIdleFrames = 60, int reportInterval = 60)
        {
            if (!isIdle)
            {
                this = default;
                return 0;
            }
            if (!_active || frame < _lastFrame || frame - _lastFrame > 2)
            {
                _active = true;
                _startFrame = frame;
                _lastFrame = frame;
                _lastReportFrame = 0;
                return 0;
            }
            _lastFrame = frame;
            int dur = frame - _startFrame;
            if (dur >= minIdleFrames && (_lastReportFrame == 0 || frame - _lastReportFrame >= reportInterval))
            {
                _lastReportFrame = frame;
                return dur;
            }
            return 0;
        }

        internal void Reset() => this = default;
    }

    internal struct StageWatch
    {
        private bool _hasStage;
        private int _enterFrame;
        private bool _finishReleased;

        internal int OnStageChange(int frame)
        {
            int prevDur = _hasStage && frame >= _enterFrame ? frame - _enterFrame : 0;
            _hasStage = true;
            _enterFrame = frame;
            _finishReleased = false;
            return prevDur;
        }

        internal bool ShouldLogFinishRelease(int frame, PairRhythmPolicy.Phase stage, bool holdHead)
        {
            if (stage != PairRhythmPolicy.Phase.Finish || holdHead || _finishReleased) return false;
            if (_hasStage && frame < _enterFrame) _enterFrame = frame;
            _finishReleased = true;
            return true;
        }

        internal int CurrentStageFrames(int frame) =>
            _hasStage && frame >= _enterFrame ? frame - _enterFrame : 0;

        internal void Reset() => this = default;
    }

    internal struct ComboDiagWatch
    {
        private bool _hasRested;
        private int _lastRestedCast;

        internal bool ShouldLogBlocked(int bodyCast)
        {
            if (_hasRested && _lastRestedCast == bodyCast) return false;
            _hasRested = true;
            _lastRestedCast = bodyCast;
            return true;
        }

        internal void Reset() => this = default;
    }
}

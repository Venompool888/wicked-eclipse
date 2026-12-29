using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
using Il2CppMoon.Wwise;
using Il2CppMoon.Wwise.MoonWwiseTypes;
using Il2CppQuantum;
using UnityEngine;
using static DarakDualBoss.DarakHeadAudioCatalog;

namespace DarakDualBoss;

// One spatial emitter per bound fighter. Audio reads the
// verified view frame, including death reactions after the coordinator ends.
// Simulation never depends on a Unity callback or the availability of Wwise.
internal sealed partial class HeadView
{
    private GameObject _child;
    private SoundHost _host;
    private readonly DarakHeadAudioScheduler _cues = new();
    private readonly HashSet<uint> _unresolved = new();
    private DarakRelayAudioGate _relayAudio;
    private DarakRelayAudioGate _noiseAudio;
    private DarakSeqObserver _counterSeq;
    private bool _roared;
    private int _lastFrame = -1;

    static partial void ResolveBodySoundEligibility(ref bool allowed) =>
        allowed = DarakMod.UseUnbound && DarakMod.HeadAudio;

    partial void ResolveSoundRetry(ref bool retry) =>
        retry = DarakMod.UseUnbound && DarakMod.HeadAudio && _host == null;

    partial void AttachSound(CharacterView view, EntityRef entity)
    {
        if (!DarakMod.UseUnbound || !DarakMod.HeadAudio) return;
        try
        {
            _child = new GameObject(_bodyAudioOnly ? "DarakBodySoundHost" : "DarakHeadSoundHost");
            _child.SetActive(false);
            _child.transform.SetParent(view.transform, false, false);
            _host = _child.AddComponent(Il2CppType.Of<SoundHost>()).Cast<SoundHost>();
            _host.SyncPosition = true;
            _host.StartEvents = new Il2CppReferenceArray<EventReference>(0);
            _host.StopFadeCurve = (AkCurveInterpolation)4;
            _host.StopFadeTime = .1f;
            _host.Offset = new Vector3(0f, .5f, 0f);
            _host.UseSpatialRoomReverb = true;
            _child.SetActive(true);
            if (DarakMod.Diagnostics)
                MelonLoader.MelonLogger.Msg($"[Darak/audio] SoundHost attached entity={entity.Raw} hostId={(_host.Id != 0 ? _host.Id : _host.GameObject)}.");
        }
        catch (Exception error)
        {
            ReleaseSound();
            DarakMod.Report("audio-bind", error);
        }
    }

    internal static void PumpSounds()
    {
        foreach (var state in Bound.Values)
        {
            try { state.PumpSound(); }
            catch (Exception error)
            {
                state.ReleaseSound();
                DarakMod.Report("audio", error);
            }
        }
    }

    private unsafe void PumpSound()
    {
        if (_host == null || !_host.IsActive || _boundView == null || _boundView.EntityRef.Raw != _entity.Raw) return;
        var frame = _boundView.VerifiedFrame;
        if (frame == null || !frame.IsVerified || frame.Number <= _lastFrame || !BattleAssets.Ready(frame)) return;
        ulong id = _host.Id != 0 ? _host.Id : _host.GameObject;
        if (id == 0 || !AkUnitySoundEngine.IsInitialized()) return;
        _lastFrame = frame.Number;
        if (_bodyAudioOnly)
        {
            // Keep polling body sequences even after enrage so Solo Frenzy
            // noise snarls and hurt alert snarls remain audible.
            var body = Components.CombatState(frame, _entity, EcsAccess.Read);
            if (body == null) return;
            if (_noiseAudio.Observe(body->NoiseSeq, frame.TimeSinceStart.RawValue))
                Post(id, EvtLeapTelegraphGrowl);
            if (_roared || !body->Enraged) return;
            int start = body->Senses.EnrageFrame;
            if (start <= 0 || start > frame.Number) return;
            _roared = true;
            if (BodyRoars.TryTake(_entity.Raw, start, frame.Number))
                foreach (uint cue in EnrageOneShotEvents) Post(id, cue);
            return;
        }
        var state = Components.CombatState(frame, _entity, EcsAccess.Read);
        if (state != null)
        {
            // Emit the Spotter relay call from Head's spatial SoundHost so it reads
            // as Head calling out the player's location to the blind Body.
            if (_relayAudio.Observe(state->RelaySeq, frame.TimeSinceStart.RawValue))
                Post(id, EvtSpitAntic);
            if (_counterSeq.Observe(state->CounterSeq))
            {
                Post(id, EvtHitHeavy);
                Post(id, EvtEruptionImpact);
            }
            if (SynapseRoars.Observe(_entity.Raw, (state->SynapseFlags & UnboundPolicy.SynapsePhase2B) != 0))
                Post(id, EvtEnrageRoar);
            if (HeadEnrageRoars.Observe(_entity.Raw, state->Enraged))
            {
                foreach (uint cue in EnrageOneShotEvents) Post(id, cue);
                foreach (uint cue in EruptionRingOneShotEvents) Post(id, cue);
            }
        }
        var action = (ActionComponent*)Components.Get<ActionComponent>(frame, _entity);
        if (action == null) return;
        long clip = action->ActionLayerData.Id.Value;
        bool upper = clip != 0;
        if (!upper) clip = action->BaseLayerData.Id.Value;
        int cast = UnboundCombat.Cast(action, upper);
        bool match = state != null && state->Clip == clip && state->Cast == cast;
        Span<uint> due = stackalloc uint[8];
        int count = _cues.EvaluateDueCues(_entity.Raw, clip, cast, action->ActionCtx.Time.RawValue / 65536f,
            match && state->Ranged, match && state->Eruption, due);
        for (int i = 0; i < count; ++i) Post(id, due[i]);
    }

    private void Post(ulong hostId, uint cue)
    {
        uint playingId = AkUnitySoundEngine.PostEvent(cue, hostId);
        if (playingId == 0)
        {
            if (_unresolved.Add(cue))
                MelonLoader.MelonLogger.Warning($"[Darak/audio] Unresolved event {cue}.");
        }
        else if (DarakMod.Diagnostics)
            MelonLoader.MelonLogger.Msg($"[Darak/audio] posted cue={cue} hostId={hostId} frame={_lastFrame}.");
    }

    partial void ReleaseSound()
    {
        try
        {
            if (_host != null && !_cues.SawDeathReaction && AkUnitySoundEngine.IsInitialized())
            {
                ulong id = _host.Id != 0 ? _host.Id : _host.GameObject;
                if (id != 0) AkUnitySoundEngine.StopAll(id);
            }
        }
        catch (Exception error) { DarakMod.Report("audio-stop", error); }
        try
        {
            if (_child != null)
            {
                _child.SetActive(false);
                UnityEngine.Object.Destroy(_child);
            }
        }
        catch (Exception error) { DarakMod.Report("audio-cleanup", error); }
        _child = null;
        _host = null;
    }
}

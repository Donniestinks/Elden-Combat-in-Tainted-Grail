using System;
using System.Collections.Generic;
using Awaken.TG.Main.Animations.FSM.Heroes.Base;
using Awaken.TG.Main.Animations.FSM.Heroes.Machines;
using Awaken.TG.Main.Character;
using Awaken.TG.Main.Heroes;
using Awaken.TG.Main.Utility.Animations;
using UnityEngine;

namespace ERCombatTG
{
    /// Spells cast with ELDEN RING's movements. The game's own cast runs on underneath and decides everything: when the spell leaves the
    /// hand, what it costs and when the next may follow. The movement is only timed so that its own release falls on that moment.
    internal static class Cast
    {
        const float Fps = 30f, Fastest = 1.7f, Handover = 0.75f;      // the game goes on from a wind-up at three quarters of its clip
        static bool _off; static int _failed; static HeroAnimatorState _state, _seen; static bool _left; static int _step, _again; static float _lastThrow = -10; static MagicFSM _fsm;
        internal static bool Ready { get { return !_off && Plugin.Casts.Value && Library.Moves.ContainsKey("KR/Bolt1") && Library.Moves.ContainsKey("KL/Flow1"); } }

        /// Whether this machine holds a spell in one hand. Those cast with both hands together stay as they are.
        internal static bool Hand(HeroAnimatorSubstateMachine m) { return m is MagicFSM g && g.CastingHand != CastingHand.BothHands && Ready; }
        static bool Light(HeroStateType t) { return t == HeroStateType.MagicLightInitial || t == HeroStateType.MagicLightFirst || t == HeroStateType.MagicLightSecond; }
        static bool End(HeroStateType t) { return t == HeroStateType.MagicHeavyEnd || t == HeroStateType.MagicHeavyEndAlternate1 || t == HeroStateType.MagicHeavyEndAlternate2 || t == HeroStateType.MagicHeavyEndAlternate3; }
        static bool Wait(HeroStateType t) { return t == HeroStateType.MagicHeavyLoop || t == HeroStateType.MagicHeavyChargeLoop || t == HeroStateType.MagicHeavyChargeIncrease || t == HeroStateType.MagicPerformMidCast; }

        internal static void None() { _state = null; }
        /// False when the state is no cast this can show.
        internal static bool Takes(HeroAnimatorSubstateMachine m, HeroAnimatorState s)
        {
            var t = s.Type; if (t == HeroStateType.MagicCancelCast) return true;
            if (t != HeroStateType.MagicHeavyStart && !Light(t) && !End(t) && !Wait(t)) return false;
            _state = s; _fsm = (MagicFSM)m; _left = _fsm.CastingHand == CastingHand.OffHand; return true;
        }

        // --- Which movement, and how far into it ---
        static string _clip, _side = "KR/", _kind = "Bolt"; static float _f, _w, _legs, _level, _mix = 1, _hold, _event, _length; static bool _tail;
        static readonly Dictionary<AnimationClip, float> Moments = new Dictionary<AnimationClip, float>(); static readonly HashSet<string> Named = new HashSet<string>();
        /// When the game's clip lets the spell go, as a share of its length.
        static float Moment(AnimationClip clip)
        {
            if (!clip) return 0.3f; if (Moments.TryGetValue(clip, out var at)) return at; at = -1;
            foreach (var e in clip.events) if (at < 0 && e.objectReferenceParameter is ARAnimationEvent a) { var kind = a.CreateData().actionType; if (kind == ARAnimationEvent.ActionType.EffectInvoke || kind == ARAnimationEvent.ActionType.MagicSubmit) at = e.time / clip.length; }
            Trace.Note("cast", clip.name, at < 0 ? "no moment of its own" : at.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture), "");
            return Moments[clip] = at <= 0.02f || at > 0.98f ? 0.3f : at;
        }
        static readonly string[] Fiery = { "fire", "flame", "ember", "blaz", "burn", "infern", "scorch", "magma", "lava" };
        static string Kind(HeroStateType t, string name)
        {
            if (name.Contains("_C_HeavyCast")) return "Flow";      // a stream that lasts as long as the button is held
            // By what the game itself calls the movement. What it names otherwise is thrown.
            foreach (var w in new[] { "Defensive", "Heal", "Buff", "Self", "Summon", "Support" }) if (name.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0) return "Pray";
            if (Light(t)) return "Bolt";
            // Fire is thrown overhand, with the whole body behind it.
            var item = _fsm?.Item; string spell = item == null ? "" : item.DisplayName + " " + (item.Template ? item.Template.name : "");
            foreach (var w in Fiery) if (spell.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0) return "Fire";
            return "Charge";
        }
        static void Play(string clip, float f)
        {
            if (clip != _clip) { if (_w > 0 && _d != null) { Array.Copy(_d, _before, _d.Length); _hipsBefore = _hips; _mix = 0; } _clip = clip; }
            _f = f;
        }
        static void Follow(float dt)
        {
            var s = _state; var t = s.Type; var now = s.CurrentState; var clip = now?.Clip; float n = Mathf.Clamp01(s.TimeElapsedNormalized);
            if (s != _seen || n < _last - 0.3f)
            {
                _seen = s; _hold = 0; string name = clip ? clip.name : ""; _side = _left ? "KL/" : "KR/";
                if (t == HeroStateType.MagicHeavyStart || Light(t)) _kind = Kind(t, name);
                _step = t == HeroStateType.MagicLightInitial || !Light(t) ? 0 : _step + 1;
                // One after another they differ: forehand, backhand, forehand.
                if (t == HeroStateType.MagicHeavyStart) { bool soon = Time.time - _lastThrow < 1.7f; _again = !soon ? 1 : _again == 2 ? 3 : 2; }
                if (End(t)) _lastThrow = Time.time; if (_again < 1) _again = 1;
                if (Named.Add(t + name + _kind)) Trace.Note("cast", t.ToString(), name, _kind + " " + _fsm?.Item?.DisplayName);
            }
            _last = n; _length = clip ? clip.length : 1; _tail = false; _level = Mathf.MoveTowards(_level, 1, dt / 0.25f);
            string wind = _side + _kind + "Wind"; float end = Library.Moves[wind].Total;
            if (t == HeroStateType.MagicHeavyStart)
            {
                if (_kind == "Charge" && _again > 1) { Play(_side + "ChargeHold" + _again, 24 * n / Handover); return; }
                float from = Mathf.Max(0, end - Fastest * Fps * Handover * _length); Play(wind, Mathf.Lerp(from, end, n / Handover));
            }
            else if (Wait(t))
            {
                // Held: a slow breath to and fro where the wind-up ended, for as long as it takes.
                _hold += dt * Fps; if (_kind == "Pray") Play(wind, end - Mathf.PingPong(_hold * 0.5f, 12)); else if (_kind == "Flow") { var m = Library.Moves[_side + "FlowHold"]; Play(m.Name, Mathf.Repeat(_hold, m.Total)); }
                else if (_kind == "Charge" && _again > 1) Play(_side + "ChargeHold" + _again, 24 + Mathf.PingPong(_hold * 0.5f, 8));
                else Play(_side + (_kind == "Fire" ? "FireHold" : "ChargeHold"), Mathf.PingPong(_hold * 0.7f, 16));
            }
            else
            {
                string cast = _side + _kind + (_kind == "Bolt" ? 1 + (_step == 0 ? 0 : 1 + (_step - 1) % 2) : _kind == "Charge" ? _again : 1); var m = Library.Moves[cast]; _event = Moment(clip);
                float before = Mathf.Min(m.HitFrom + (Light(t) && _step == 0 ? end : 0), Fastest * Fps * _event * _length);
                if (n >= _event) Play(cast, Mathf.Min(m.HitFrom + (n - _event) * _length * Fps, m.Total));
                else { float f = m.HitFrom - before * (1 - n / _event); if (f < 0) Play(wind, end + f); else Play(cast, f); }
                _tail = n >= _event;
            }
        }
        static float _last;

        // --- Over the stance: the arms and back always, the legs while he stands ---
        static Quaternion[] _d, _before; static Vector3 _hips, _hipsBefore; static bool[] _leg; static int[] _back;
        internal static void Draw(Hero hero, Quaternion[] now, ref Vector3 hips, float dt, bool moving, bool busy)
        {
            if (_off) return;
            try
            {
                if (_state != null && !busy) { Follow(dt); _w = Mathf.MoveTowards(_w, 1, dt / 0.1f); }
                else
                {
                    // The game is done sooner than the arm: it comes down in its own time, unless something else begins.
                    _seen = null; _level = Mathf.MoveTowards(_level, 0, dt / 0.3f); if (_clip == null) return;
                    var m = Library.Moves[_clip]; _f = Mathf.Min(_f + dt * Fps, m.Total); bool more = _tail && !busy && _f < m.Walk;
                    if (!more) _w = Mathf.MoveTowards(_w, 0, dt / (busy ? 0.1f : 0.3f)); if (_w <= 0) { _clip = null; _mix = 1; _tail = false; return; }
                }
                int n = now.Length;
                if (_leg == null)
                {
                    _leg = Array.ConvertAll(Library.Bones, b => b.Contains("UpLeg")); _d = new Quaternion[n]; _before = new Quaternion[n];
                    _back = new[] { Array.IndexOf(Library.Bones, "Root/Hips/Spine"), Array.IndexOf(Library.Bones, "Root/Hips/Spine/Spine1"), Array.IndexOf(Library.Bones, "Root/Hips/Spine/Spine1/Spine2") };
                }
                var move = Library.Moves[_clip]; float f = _f; int a = move.Index(ref f), b1 = Math.Min(a + 1, move.Frames - 1);
                _mix = Mathf.MoveTowards(_mix, 1, dt / 0.12f); float k = Smooth(_mix);
                for (int i = 0; i < n; i++) { var q = Quaternion.Slerp(move.Rot[a * n + i], move.Rot[b1 * n + i], f); _d[i] = k < 1 ? Quaternion.Slerp(_before[i], q, k) : q; }
                _hips = Vector3.Lerp(move.Hips[a], move.Hips[b1], f); if (k < 1) _hips = Vector3.Lerp(_hipsBefore, _hips, k);

                _legs = Mathf.MoveTowards(_legs, moving ? 1 : 0, dt / 0.15f); float w = Smooth(_w), legs = Smooth(_legs);
                var hipsNow = Quaternion.Slerp(now[0], Quaternion.Slerp(_d[0], now[0], legs), w);
                // The back keeps the line of the cast however the hips turn, and leans a little with the camera.
                var controller = hero.VHeroController; var camera = controller ? controller.HeroCamera : null;      // there is none while a place loads
                float pitch = camera == null ? 0 : Mathf.Clamp(Mathf.DeltaAngle(0, camera.CinemachineTargetPitch), -45, 45) * Smooth(_level) * (_kind == "Pray" ? 0 : 0.6f);
                Quaternion par = hipsNow, own = _d[0];
                for (int j = 0; j < 3; j++) { int bone = _back[j]; var next = own * _d[bone]; var world = Quaternion.Euler(pitch / 3 * (j + 1), 0, 0) * next; _out[j] = Quaternion.Inverse(par) * world; par = world; own = next; }
                for (int i = 1; i < n; i++)
                {
                    int at = Array.IndexOf(_back, i); var q = at >= 0 ? _out[at] : _leg[i] ? Quaternion.Slerp(_d[i], now[i], legs) : _d[i];
                    now[i] = Quaternion.Slerp(now[i], q, w);
                }
                now[0] = hipsNow; hips = Vector3.Lerp(hips, Vector3.Lerp(_hips, hips, legs), w);
            }
            catch (Exception e)
            {
                // Once can be bad luck, as when the figure is being replaced; again and again is not.
                Reset(); _state = null; if (++_failed < 5) { Plugin.Log.LogWarning("A cast was not shown: " + e); return; }
                _off = true; Plugin.Log.LogError("Casting: OFF. " + e);
            }
        }
        /// A stream leaves the hand the way the hand is turned. So while it lasts the hand is turned as the game has it, at the end of ELDEN RING's arm.
        static float _flow;
        internal static float Flow(float dt, out bool left)
        {
            left = _side == "KL/"; bool on = !_off && _state != null && _kind == "Flow" && _clip != null && _w > 0;
            _flow = Mathf.MoveTowards(_flow, on ? 1 : 0, dt / 0.15f); return _w > 0 ? Smooth(_flow) : _flow = 0;
        }
        static readonly Quaternion[] _out = new Quaternion[3];
        static float Smooth(float x) { return x * x * (3 - 2 * x); }
        internal static void Reset() { _w = 0; _clip = null; _seen = null; _mix = 1; _tail = false; }
    }
}

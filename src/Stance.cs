using System;
using System.Collections.Generic;
using Awaken.TG.Main.Animations.FSM.Heroes.Base;
using Awaken.TG.Main.Animations.FSM.Heroes.Machines;
using Awaken.TG.Main.Heroes;
using Awaken.TG.Main.Heroes.MovementSystems;
using UnityEngine;

namespace ERCombatTG
{
    /// How the hero stands and moves with a sword out: ELDEN RING's idle, walk, run, sprint and stops,
    /// laid over the game's own. The game still decides where he goes and how fast; the steps follow that.
    /// Anything else the body has to do (guard, crouch, jump, swim, drink, cast) is left to the game.
    internal static class Stance
    {
        const float Fps = 30f, FadeIn = 0.15f;
        static readonly string[] Way = { "Front", "Back", "Left", "Right" };
        static readonly float[] Angle = { 0, 180, -90, 90 };
        static readonly HashSet<HeroAnimatorSubstateMachine> Machines = new HashSet<HeroAnimatorSubstateMachine>();
        static readonly Dictionary<string, float> Native = new Dictionary<string, float>();

        internal static Quaternion[] Now; internal static Vector3 Hips;
        static Quaternion[] _from; static Vector3 _fromHips; static float _fade = 1, _fadeLen = 1;
        static float _w, _phase, _idle, _rest = -1, _ran = 1, _turn; static string _clip, _why; static int _dir; static bool _running, _sprinting, _still = true;
        static Vector2 _v;
        internal static float Weight { get { return _w * _w * (3 - 2 * _w); } }

        internal static LegsFSM Legs; static HeroStateType _legs;
        // guard: arms held up over whatever the legs do
        static bool _guardUp, _shield; static float _g, _guardT, _hit = -1; static bool[] _left, _right;
        // jump: the clip that fits how it began, then a landing
        static bool _low; static string _air; static float _airF, _landRun = -1; static string _restClip = "Idle";
        internal static IEnumerable<HeroAnimatorSubstateMachine> All { get { return Machines; } }
        internal static void Seen(HeroAnimatorSubstateMachine m, HeroStateType entered)
        {
            if (m != null) Machines.Add(m); if (m is LegsFSM l) { Legs = l; if (entered == HeroStateType.LegsJumpStart) TakeOff(); }
            if (m is MeleeFSM && entered == HeroStateType.BlockImpact) _hit = 0;
        }
        // Two-handed swords have their own stance; what it lacks (jumps, landings) is the common one with both hands kept on the grip.
        static string _held = ""; static readonly Dictionary<string, Move> Held = new Dictionary<string, Move>(); static float _carry;
        static string StanceOf(string set)
        {
            switch (set) { case "GS/": case "CS/": case "GA/": case "GH/": return "S12/"; case "PH/": case "SP/": return "S13/"; case "FS/": return "SF/"; case "S2/": case "D2/": case "X2/": case "M2/": case "W2/": return "ST/"; case "G1/": case "C1/": case "A1/": case "H1/": case "BG/": case "BC/": case "BA/": case "BH/": return "SL/"; case "P1/": case "E1/": return "SQ/"; case "PD/": case "PS/": case "PA/": case "PC/": return "SD/"; default: return ""; }
        }
        /// The weapon in the right hand keeps the game's own hold: a bow's arrow, and gauntlets, which sit on the hand.
        internal static bool HasBow { get { foreach (var m in All) if (m is BowFSM && !m.HasBeenDiscarded && m.IsLayerActive) return true; return false; } }
        internal static bool OwnGrip { get { return Bow || _held == "SF/" || _held == "SN/"; } }
        internal static bool TwoBlades { get { return _held == "SD/" || (_held == "SL/" && Pair.On); } }
        static void Hold(string stance) { if (_held == stance) return; _held = stance; Held.Clear(); _clip = Grip.Frame >= 0 ? "" : null; }      // a change of grip flows from one stance into the other
        static Move Clip(string name) { if (!Held.TryGetValue(name, out var m)) { if (!Library.Moves.TryGetValue(_held + name, out m)) m = Library.Moves[name]; Held[name] = m; } return m; }
        /// Down from a height he needs a moment before he can do anything. It ends by the clock, whatever else happens.
        static float _rootUntil; internal static bool Rooted { get { return Time.time < _rootUntil; } }
        /// Landing with no wish to go on: the last of the speed goes at once, or he would slide and then skid to a stop.
        static float _lift, _settleUntil; internal static bool Settling { get { return Time.time < _settleUntil && !Driver.Moving(); } }
        static void Settle(float at, ref float speed) { _rest = at; _restClip = "LandLight"; _landRun = -1; _ran = 1; _still = true; _v = Vector2.zero; speed = 0; _settleUntil = Time.time + 0.4f; }
        static void TakeOff()
        {
            float speed = _v.magnitude;
            _air = _sprinting && speed > 4 ? "JumpSprint" : speed < 0.5f ? "JumpStand" : (speed > 2.4f ? "JumpRun" : "JumpWalk") + Way[_dir];
            _airF = 4;      // the game leaves the ground at once, so the crouch before the leap is only hinted at
        }

        /// Null when the stance may show; otherwise what stands in its way.
        static string Blocked(Hero hero)
        {
            if (!Plugin.Stand.Value || !Plugin.Animations.Value) return "off";
            if (hero.IsCrouching && !Plugin.Crouch.Value) return "crouch";
            if (!(hero.MovementSystem is HumanoidMovementBase)) return "moved by the game";
            if (hero.IsSwimming) return "swim";
            if (hero.Mounted) return "mounted";
            Machines.RemoveWhere(m => m.HasBeenDiscarded);
            bool sword = false, magic = false; Cast.None(); _guardUp = false; _draw = null; _legs = HeroStateType.Idle;
            foreach (var m in Machines)
            {
                if (!m.IsLayerActive || m is CameraShakesFSM) continue;
                var s = m.CurrentAnimatorState; if (s == null) continue;
                var t = s.Type;
                if (m is LegsFSM)
                {
                    bool dash = t >= HeroStateType.DashFront && t <= HeroStateType.DashBackRight;
                    _legs = t;
                    if (t == HeroStateType.LegsJumpStart || t == HeroStateType.LegsJumpLoop)
                    {
                        if (_air == null || _airF > Clip(_air).Total + 6) { if (!Plugin.Falls.Value) return "falling"; if (_air != "Fall") { _air = "Fall"; _airF = 0; } }      // off a ledge, or a leap gone long
                        continue;
                    }
                    if (t == HeroStateType.LegsJumpEnd) { if (!Plugin.Falls.Value && ((LegsFSM)m).VerticalVelocityOnLand < -12f) return "hard landing"; continue; }
                    if (t != HeroStateType.Idle && t != HeroStateType.Movement && !(dash && Driver.RollWanted)) return "legs " + t;
                    continue;
                }
                if (m is BowFSM && Plugin.Bows.Value && (t == HeroStateType.Idle || t == HeroStateType.Movement || (t >= HeroStateType.BowCancelDraw && t <= HeroStateType.BowRelease)))
                {
                    Hold("S14/"); sword = true;
                    if (t != HeroStateType.Idle && t != HeroStateType.Movement) _draw = s;
                    continue;
                }
                if (m is MeleeFSM one && Driver.Wanted(one))
                {
                    Hold(StanceOf(Driver.SetOf(one)));
                    var g = s.GeneralType;
                    if (t == HeroStateType.BlockStart || t == HeroStateType.BlockLoop || t == HeroStateType.BlockImpact) { sword = _guardUp = true; _shield = one is OneHandedFSM && !one.UseBlockWithoutShield; continue; }
                    if (t == HeroStateType.BlockExit) { sword = true; continue; }
                    if (t == HeroStateType.Idle || t == HeroStateType.Movement || g == HeroGeneralStateType.LightAttack || g == HeroGeneralStateType.HeavyAttack) { sword = true; continue; }
                }
                if (Cast.Hand(m))
                {
                    if (Cast.Takes(m, s) || t == HeroStateType.Idle || t == HeroStateType.Movement) { magic = true; continue; }
                }
                if ((m is FishingFSM || m is SpyglassFSM) && !hero.IsWeaponEquipped && t != HeroStateType.None && t != HeroStateType.Empty && t != HeroStateType.Invalid) return m.GetType().Name + " " + t;
                if (t != HeroStateType.Idle && t != HeroStateType.Movement && t != HeroStateType.None && t != HeroStateType.Empty && t != HeroStateType.Invalid && t != HeroStateType.IdleAlternate && t != HeroStateType.MovementAlternate) return m.GetType().Name + " " + t;
            }
            if (sword) return null;
            // Nothing but spells in the hands.
            if (magic && hero.IsWeaponEquipped) { Hold("SN/"); return null; }
            // Weapon put away: nothing in the hands to follow, so the common stance does as it is.
            if (Plugin.Unarmed.Value && !hero.IsWeaponEquipped) { Hold("SN/"); return null; }
            return "no sword";
        }

        /// Works out this frame's pose. False when the stance has no say at all.
        internal static bool Update(Hero hero, VHero body, float dt, bool busy)
        {
            string why = Blocked(hero);
            if (why != _why) { _why = why; Trace.Note("stance", why ?? "shown", "", ""); }
            if (why != null) _rootUntil = _settleUntil = 0;
            _w = Mathf.MoveTowards(_w, why == null ? 1 : 0, dt / FadeIn);
            if (_w <= 0) { _clip = null; _still = true; _ran = 1; _rest = -1; _turn = 0; _v = Vector2.zero; _air = null; _landRun = _hit = -1; _g = 0; _aim = 0; _aimClip = null; _rootUntil = 0; Cast.Reset(); return false; }

            var world = Quaternion.Inverse(body.Rotation) * body.Velocity / body.Scale;
            bool up = _legs == HeroStateType.LegsJumpStart || _legs == HeroStateType.LegsJumpLoop;
            float height = hero.Coords.y, fallen = _lift - height; if (!up) _lift = height;      // from where he left the ground
            _v = busy || Rooted || Settling ? Vector2.zero : Vector2.Lerp(_v, new Vector2(world.x, world.z), 1 - Mathf.Exp(-15 * dt));
            float speed = _v.magnitude; string clip; float frame, fade = 0.2f; bool loop = true;
            _ran = speed > 2.4f ? 0 : _ran + dt;
            _g = Mathf.MoveTowards(_g, _guardUp ? 1 : 0, dt / 0.12f); _guardT += dt * Fps;
            // Crouched, every step has a clip of its own, by the same name with a C before it.
            bool down = hero.IsCrouching && !up; string low = down ? "C" : "";
            if (down != _low) { _low = down; if (speed < 0.2f && !up && !busy) { _rest = 0; _restClip = down ? "CDown" : "CUp"; _still = true; _ran = 1; } }
            string shield = _shield ? "Shield" : "", hit = "GuardHit" + shield;
            if (_hit >= 0 && ((_hit += dt * Fps) >= Clip(hit).Total || !_guardUp)) _hit = -1;
            if (!up && _air != null)
            {
                bool fell = _air == "Fall"; _air = null; _phase = 0; float drop = Plugin.Falls.Value && Legs != null && !Legs.HasBeenDiscarded && Legs.HeroLanded ? -Legs.VerticalVelocityOnLand : 0;
                // The game's own measure of a high fall and a very high one.
                if (drop > 12 && fallen > 2.5f && !busy && !down)      // a plain jump comes down nearly as fast
                {
                    bool hard = drop > 20; _rest = 0; _restClip = hard ? "LandHard" : "LandMedium"; _ran = 1; _still = true; _v = Vector2.zero; speed = 0;
                    _rootUntil = Time.time + (hard ? 42 : 15) / Fps;
                }
                else if (fell && fallen < 0.8f) { }      // a step or a kerb: straight on
                else if (!Driver.Moving() && !busy && !down) Settle(0, ref speed);      // the stick let go in the air: he lands to stand, whatever speed is left
                else if (speed > 2.4f && Mathf.Abs(Mathf.Atan2(_v.x, _v.y)) < 1f) _landRun = 0; else if (!busy && !down) { _rest = 0; _restClip = "LandLight"; _ran = 1; _still = true; }
            }
            if (_landRun >= 0 && !up && !busy && !down && !Driver.Moving()) Settle(_landRun, ref speed);      // or just as he touched down
            if (up && _air != null) { clip = _air; loop = _air == "Fall"; frame = loop ? _airF : Mathf.Min(_airF, Clip(_air).Total); _airF += dt * Fps; fade = loop ? 0.3f : 0.1f; _still = false; _rest = -1; }
            else if (speed < 0.2f)
            {
                if (busy) { _ran = 1; _rest = -1; }
                else if (!_still && _ran < 0.3f) { _rest = 0; _restClip = low + (_sprinting ? "StopSprint" : "Stop" + Way[_dir]); }
                _still = true; _running = false; _turn = Mathf.MoveTowards(_turn, 0, 300 * dt); _idle += dt * Fps;
                clip = low + "Idle"; frame = _idle; _landRun = -1;
                if (_guardUp && down) _rest = -1;
                else if (_guardUp)
                {
                    _rest = -1; fade = 0.12f;
                    if (_hit >= 0) { clip = hit; frame = _hit; loop = false; fade = 0.05f; } else { clip = "Guard" + shield; frame = _guardT; }
                }
                if (_rest >= 0)
                {
                    string stop = _restClip;
                    if (_rest < Clip(stop).Total) { clip = stop; frame = _rest; loop = false; fade = _restClip.StartsWith("Land") ? 0.06f : 0.1f; _rest += dt * Fps; } else _rest = -1;
                }
                if (_rest < 0) _sprinting = false;
            }
            else
            {
                float face = Aiming ? 80 : 0;      // an archer stands side-on, and steps so
                float way = Mathf.DeltaAngle(face, Mathf.Atan2(_v.x, _v.y) * Mathf.Rad2Deg), off = Mathf.Abs(Mathf.DeltaAngle(Angle[_dir], way));
                if (Facing.Free && !Aiming) { _dir = 0; way = off = 0; }      // he turns to where he goes, so his steps are always forward ones
                if (_still || off > (Aiming ? 55 : _dir < 2 ? 70 : 40)) _dir = Mathf.Abs(way) <= (Aiming ? 45 : 60) ? 0 : Mathf.Abs(way) >= (Aiming ? 135 : 120) ? 1 : way < 0 ? 2 : 3;
                if (_still) _phase = 0;
                _still = false; _rest = -1;
                _running = speed > (down ? _running ? 2f : 2.2f : _running ? 2.3f : 2.5f);
                _sprinting = _dir == 0 && !Aiming && speed > 4.3f && hero.MovementSystem is HumanoidMovementBase h && h.IsSprinting;
                clip = low + (_sprinting ? "Sprint" : (_running ? "Run" : "Walk") + Way[_dir]);
                var m = Clip(clip);
                _phase = Mathf.Repeat(_phase + speed / Speed(m) * Fps * dt / (m.Frames - 1), 1);      // feet keep pace with the ground
                frame = _phase * (m.Frames - 1);
                if (_landRun >= 0)
                {
                    if (_dir != 0 || _landRun > 14 || down) _landRun = -1;
                    else { clip = "LandRun"; frame = _landRun; loop = false; fade = 0.08f; _landRun += dt * Fps; _phase = 0; }
                }
                _turn = Mathf.MoveTowards(_turn, face + Mathf.Clamp(Mathf.DeltaAngle(Angle[_dir], way), -60, 60), 300 * dt);
            }
            if (Now == null) { Now = new Quaternion[Library.Bones.Length]; _from = new Quaternion[Now.Length]; }
            if (clip != _clip)
            {
                Trace.Note("stance", clip, speed.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), "");
                if (_clip == null) _fade = _fadeLen = 1; else { Array.Copy(Now, _from, Now.Length); _fromHips = Hips; _fade = 0; _fadeLen = fade; }
                _clip = clip;
            }
            _fade += dt; Sample(Clip(clip), frame, loop, Mathf.Clamp01(_fade / _fadeLen)); if (!busy && !Rest.On && dt > 0) Steps.Walk(Clip(clip).Name, loop ? Mathf.Repeat(frame, Clip(clip).Frames - 1) : frame, loop);
            Aim(hero, dt, speed >= 0.2f || up || down, busy);
            _carry = Mathf.MoveTowards(_carry, (_held == "S12/" || _held == "S13/" || _held == "ST/" || (Bow && down && _aim <= 0)) && Clip(clip).Name == clip ? 1 : 0, dt / 0.12f);
            if (_carry > 0) Arms("Idle", _idle, true, _carry, false);
            if (_g > 0) Arms(_hit >= 0 ? hit : "Guard" + shield, _hit >= 0 ? _hit : _guardT, _hit < 0, _g, _shield);
            Cast.Draw(hero, Now, ref Hips, dt, speed >= 0.2f || up || down, busy);
            if (Grip.Frame >= 0) Arms(Grip.Frame < 5 ? "GripA" : "GripB", Grip.Frame < 5 ? Grip.Frame : Grip.Frame - 5, false, Grip.Weight, true);      // the left hand reaches over the shoulder
            return true;
        }
        /// The melee machine in charge, if any.
        internal static MeleeFSM Melee { get { foreach (var m in Machines) if (m is MeleeFSM f && !(m is MagicMeleeOffHandFSM) && !m.HasBeenDiscarded && m.IsLayerActive) return f; return null; } }

        // --- The bow: drawing, holding and loosing over whatever the legs do
        static HeroAnimatorState _draw; static string _aimClip; static float _aimF, _aim, _stepping, _level, _holdT; static int _spine = -1; static bool[] _leg; static Quaternion[] _d;
        internal static bool Bow { get { return _held == "S14/"; } }
        internal static bool Aiming { get { return _draw != null && _draw.Type != HeroStateType.BowRelease; } }
        /// How far the arrow is on the string: it then points where the bow does.
        internal static float Nocked { get { return Bow && Aiming ? Mathf.Clamp01((_aimF - 8) / 8) * _aim : 0; } }

        static void Aim(Hero hero, float dt, bool moving, bool busy)
        {
            if (!Bow) { _aim = 0; return; }
            if (_draw != null && !busy)
            {
                var t = _draw.Type; float n = Mathf.Clamp01(_draw.TimeElapsedNormalized);
                if (t == HeroStateType.BowHold)
                {
                    if (_aimClip != "BowAim") { _aimClip = "BowAim"; _aimF = 0; _holdT = 0; }
                    _aimF = Mathf.Repeat(_aimF + dt * Fps, Clip(_aimClip).Total); _holdT += dt; _level = Mathf.MoveTowards(_level, 1, dt / 0.15f);
                    if (_holdT > 0.4f) Trace.DumpOnce("bow_draw");
                }
                else if (t == HeroStateType.BowRelease)
                {
                    if (_aimClip != "BowLoose") { _aimClip = "BowLoose"; _aimF = 0; }
                    _aimF = Mathf.Min(_aimF + dt * Fps, Clip(_aimClip).Total); if (_aimF > 14) _level = Mathf.MoveTowards(_level, 0, dt / 0.4f);
                }
                else
                {
                    // Straight on from the last shot ELDEN RING draws from where that left the arms.
                    if (_aimClip != "BowDraw" && _aimClip != "BowRedraw") _aimClip = _aim > 0.3f && _aimClip == "BowLoose" ? "BowRedraw" : "BowDraw";
                    _aimF = n * Clip(_aimClip).Total; _level = n;
                }
                _aim = Mathf.MoveTowards(_aim, 1, dt / 0.12f);
            }
            else
            {
                if (_aimClip == "BowLoose") _aimF = Mathf.Min(_aimF + dt * Fps, Clip(_aimClip).Total);
                _level = Mathf.MoveTowards(_level, 0, dt / 0.2f); _aim = Mathf.MoveTowards(_aim, 0, dt / 0.3f); if (_aim <= 0) _aimClip = null;
            }
            _stepping = Mathf.MoveTowards(_stepping, moving ? 1 : 0, dt / 0.15f);
            if (_aimClip == null) return;

            int n2 = Now.Length;
            if (_leg == null) { _leg = Array.ConvertAll(Library.Bones, b => b.Contains("UpLeg")); _spine = Array.IndexOf(Library.Bones, "Root/Hips/Spine"); _d = new Quaternion[n2]; }
            var m = Clip(_aimClip); float f = _aimF; int a = m.Index(ref f), b1 = Math.Min(a + 1, m.Frames - 1);
            for (int i = 0; i < n2; i++) _d[i] = Quaternion.Slerp(m.Rot[a * n2 + i], m.Rot[b1 * n2 + i], f);
            float w = _aim * _aim * (3 - 2 * _aim), legs = _stepping * _stepping * (3 - 2 * _stepping);
            var hipsPos = Vector3.Lerp(m.Hips[a], m.Hips[b1], f); var under = Quaternion.Slerp(_d[0], Now[0], legs);

            // The upper body keeps the archer's line to the target however the hips turn, and tilts with the camera, a third in each joint of the back.
            var camera = hero.VHeroController.HeroCamera; float pitch = Mathf.Clamp(Mathf.DeltaAngle(0, camera.CinemachineTargetPitch), -60, 60) * _level;
            var tilt = Quaternion.Euler(pitch / 3, 0, 0); var hipsNow = Quaternion.Slerp(Now[0], under, w);
            Quaternion par = hipsNow, own = _d[0];
            for (int k = 0; k < 3; k++)
            {
                int j = k == 0 ? _spine : Array.IndexOf(Library.Bones, k == 1 ? "Root/Hips/Spine/Spine1" : "Root/Hips/Spine/Spine1/Spine2");
                var world = tilt * (own * _d[j]); _d[j] = Quaternion.Inverse(par) * world; par = own = world;
            }
            for (int i = 1; i < n2; i++) Now[i] = Quaternion.Slerp(Now[i], _leg[i] ? Quaternion.Slerp(_d[i], Now[i], legs) : _d[i], w);
            Now[0] = hipsNow; Hips = Vector3.Lerp(Hips, Vector3.Lerp(hipsPos, Hips, legs), w);
        }

        /// Both hands on the sword, or the shield arm alone, as the guard holds them against the chest.
        static void Arms(string name, float f, bool loop, float g, bool leftOnly)
        {
            if (_left == null) { _left = Array.ConvertAll(Library.Bones, b => b.Contains("/LeftShoulder")); _right = Array.ConvertAll(Library.Bones, b => b.Contains("/RightShoulder")); }
            var m = Clip(name); if (loop) f = Mathf.Repeat(f, m.Frames - 1);
            int a = m.Index(ref f), b1 = Math.Min(a + 1, m.Frames - 1), n = Now.Length; g = g * g * (3 - 2 * g);
            for (int i = 0; i < n; i++)
                if (_left[i] || (_right[i] && !leftOnly)) Now[i] = Quaternion.Slerp(Now[i], Quaternion.Slerp(m.Rot[a * n + i], m.Rot[b1 * n + i], f), g);
        }
        static void Sample(Move m, float f, bool loop, float t)
        {
            if (loop) f = Mathf.Repeat(f, m.Frames - 1);
            int a = m.Index(ref f), b = Math.Min(a + 1, m.Frames - 1), n = Now.Length; t = t * t * (3 - 2 * t);
            var turn = Quaternion.Euler(0, _turn, 0);
            for (int i = 0; i < n; i++)
            {
                var q = Quaternion.Slerp(m.Rot[a * n + i], m.Rot[b * n + i], f); if (i == 0) q = turn * q;
                Now[i] = t < 1 ? Quaternion.Slerp(_from[i], q, t) : q;
            }
            var hips = turn * Vector3.Lerp(m.Hips[a], m.Hips[b], f);
            Hips = t < 1 ? Vector3.Lerp(_fromHips, hips, t) : hips;
        }
        /// The ground speed a loop was made for.
        static float Speed(Move m)
        {
            if (!Native.TryGetValue(m.Name, out var s)) Native[m.Name] = s = Mathf.Max(0.5f, (m.Travel[m.Frames - 1] - m.Travel[0]).magnitude / (m.Frames - 1) * Fps);
            return s;
        }
    }
    internal struct VHero { internal Quaternion Rotation; internal Vector3 Velocity; internal float Scale; }
}

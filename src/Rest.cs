using System;
using Awaken.TG.Main.Heroes;
using Awaken.TG.Main.Heroes.MovementSystems;
using Awaken.TG.Main.Heroes.Resting;
using Awaken.TG.Main.Locations;
using Awaken.TG.MVC;
using UnityEngine;

namespace ERCombatTG
{
    /// Resting as at a Site of Grace: he sits down, stays, and gets up again. The game only crouches him at a campfire
    /// and does nothing for a rest elsewhere. All that is only laid over the pose; the rest itself is the game's.
    internal static class Rest
    {
        const float Fps = 30f; enum State { None, Down, Sit, Up }
        static State _state; static Move _move; static float _f, _w, _yaw, _turned, _stood; static bool _atFire, _off; static Vector3 _fire;
        internal static bool On { get { return _state != State.None; } }

        static bool Can(Hero hero)
        {
            var body = hero?.VHeroController;
            return !_off && Plugin.Resting.Value && Plugin.Animations.Value && !Driver.Off && Library.Ready && body && Hero.TppActive && hero.IsAlive && !hero.Mounted && !hero.IsSwimming && (On || hero.MovementSystem is HumanoidMovementBase) && Library.Moves.ContainsKey("Rest/Down");
        }
        /// At the end the clip stays where it is while it fades out: from its beginning again he would be sitting for a moment.
        static void Go(State s) { _state = s; if (s == State.Up) _turned = _yaw; if (s != State.None) _f = 0; if (s != State.None) _move = Library.Moves[s == State.Down ? "Rest/Down" : s == State.Sit ? "Rest/Loop" : "Rest/Up"]; Trace.Note("rest", s.ToString(), _atFire ? "fire" : "", ""); }

        // --- A campfire -------------------------------------------------------
        internal static void FirePostfix(StartFireplaceBaseAction __instance, Hero hero)
        {
            try { if (!Can(hero)) return; _atFire = true; _stood = 0; _fire = __instance.ParentModel.Coords; if (!On) _yaw = 0; Go(State.Down); } catch (Exception e) { Fail(e); }
        }
        internal static void FireEndPostfix(bool instant) { if (!_atFire || !On) return; _atFire = false; if (instant) Go(State.None); else Rise(); }
        /// From wherever he is: not down yet, he simply straightens.
        static void Rise() { if (_state == State.Up) return; if (_state == State.Down && _f < 30) Go(State.None); else Go(State.Up); }
        static void Fail(Exception e) { _off = true; _state = State.None; Plugin.Log.LogError("Resting: OFF. " + e); }

        /// Once a frame, over whatever pose there is.
        internal static void Draw()
        {
            if (_off || (!On && _w <= 0 && !Plugin.Resting.Value)) return;
            try
            {
                var hero = Hero.Current; float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
                if (hero == null || Death.Playing || !Can(hero)) { _w = 0; if (On) Go(State.None); return; }
                // The rest window, opened anywhere else.
                bool window = World.Any<RestPopupUI>() != null;
                if (!_atFire && window && hero.VHeroController.Grounded && (_state == State.None || _state == State.Up)) { _yaw = 0; Go(State.Down); }
                if (!_atFire && !window && (_state == State.Down || _state == State.Sit)) Rise();
                // Should the campfire ever let go of him without a word.
                if (_atFire && On) { _stood = hero.VHeroController.StoryCrouched || hero.VHeroController.IsCrouching ? 0 : _stood + dt; if (_stood > 1f) { _atFire = false; Rise(); } }
                if (On && (Driver.Playing || (_state == State.Up && Driver.Moving()))) { _atFire = false; Go(State.None); }
                _w = Mathf.MoveTowards(_w, On ? 1 : 0, dt / (On ? 0.25f : 0.3f)); if (_w <= 0 || _move == null) return;

                float before = _f; _f += dt * Fps; int last = _move.Frames - 1;
                if (On) Steps.Move(_move.Name, before, _f, false);
                if (_state == State.Down && _f >= last) { float over = _f - last; Go(State.Sit); _f = over; last = _move.Frames - 1; }
                if (_state == State.Sit) _f = Mathf.Repeat(_f, last);
                if (_state == State.Up && _f >= last - 8) Go(State.None);
                if (_atFire)
                {
                    var t = hero.VHeroController.Transform; var to = _fire - t.position; to.y = 0;
                    if (to.sqrMagnitude > 0.05f) _yaw = Mathf.LerpAngle(_yaw, Vector3.SignedAngle(Vector3.ProjectOnPlane(t.forward, Vector3.up), to, Vector3.up), 1 - Mathf.Exp(-5 * dt));      // facing the fire
                }
                // Turned to the fire while he sat, he comes round again as he rises, when his feet are moving anyway.
                if (_state == State.Up) { float k = Mathf.Clamp01((_f - 20) / 40); _yaw = _turned * (1 - k * k * (3 - 2 * k)); }
                float f = Mathf.Min(_f, last); int a = _move.Index(ref f); Driver.Over(_move, a, Math.Min(a + 1, _move.Frames - 1), f, _w * _w * (3 - 2 * _w), Quaternion.Euler(0, _yaw, 0), !Stance.OwnGrip);
            }
            catch (Exception e) { Fail(e); }
        }
    }
}

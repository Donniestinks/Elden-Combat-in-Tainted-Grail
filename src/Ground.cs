using System;
using Rewired;
using Awaken.TG.Main.Utility.UI;
using Awaken.TG.Main.Heroes.MovementSystems;
using Awaken.TG.MVC.UI.Handlers.States;
using Awaken.TG.MVC;
using Awaken.TG.Main.Animations.FSM.Heroes.Base;
using Awaken.TG.Main.Animations.FSM.Heroes.Machines;
using Awaken.TG.Main.Heroes;
using Awaken.TG.Main.Heroes.Combat;
using Awaken.TG.Main.Utility;
using UnityEngine;

namespace ERCombatTG
{
    /// Thrown to the ground, a dodge rolls the hero out of it as in ELDEN RING, instead of lying there and getting up for close to three seconds.
    internal static class Ground
    {
        const float Remember = 0.6f;
        static bool _off; static float _asked = -10, _left = -10; static int _frame; static Transform _body; static Vector3 _slip; static float _slide;
        /// Just up from the ground: the dodge that got him up is still to come, or under way.
        internal static bool Rising { get { return Time.time - _left < 0.6f; } }

        /// The stick is read again only from the next frame on, and it decides where the roll goes.
        internal static bool Due { get { return Rising && Time.frameCount - _frame > 1; } }

        internal static void UpdatePostfix(HeroKnockdown __instance)
        {
            if (_off || !Plugin.GroundRoll.Value || __instance.HasBeenDiscarded || !Driver.RollWanted) return;
            try
            {
                // The game takes no buttons while he lies there, so this one is asked for directly.
                var player = RewiredHelper.Player; if ((player != null && player.GetButtonDown("Dash")) || (Plugin.EldenKeys.Value && Keys.Down(Plugin.DodgeKey.Value))) _asked = Time.unscaledTime;
                if (Time.unscaledTime - _asked > Remember) return;
                var hero = __instance.ParentModel; var legs = hero.TryGetElement<LegsFSM>(); var state = legs?.CurrentAnimatorState; var body = hero.VHeroController;
                if (state == null || !body || !hero.IsAlive || hero.ShouldDie || !hero.Grounded || hero.Stamina.ModifiedValue <= 0) return;
                if (state.Type != HeroStateType.KnockdownGroundLoop && state.Type != HeroStateType.KnockdownEnd) return;      // he has to have come down first
                _asked = -10; Trace.Note("ground", "rolls out of", state.Type.ToString(), "");
                legs.SetCurrentState(HeroStateType.Idle, 0.1f, null); __instance.KnockdownEnded(); _left = Time.time; _frame = Time.frameCount;

                // The game's clips carry the figure away from where the hero stands. He goes to where it lies, so that the roll starts there.
                _body = legs.HeroAnimancer ? legs.HeroAnimancer.transform : null;
                if (_body && _body.parent)
                {
                    var off = _body.parent.TransformVector(_body.localPosition); off.y = 0; var from = body.Transform.position;
                    if (off.magnitude > 0.02f && off.magnitude < 3f) { body.Controller.Move(off); var went = body.Transform.position - from; went.y = 0; _body.localPosition -= _body.parent.InverseTransformVector(went); }
                    _slip = _body.localPosition; _slide = 1; Trace.Note("ground", "lay off by", off.ToString("0.00"), _slip.ToString("0.00"));
                }
            }
            catch (Exception e) { _off = true; Plugin.Log.LogError("Rolling off the ground: OFF. " + e); }
        }
        /// What is left of that distance goes during the roll.
        internal static void Tick(float dt)
        {
            if (_slide <= 0) return; _slide -= dt / 0.2f; if (!_body) { _slide = 0; return; }
            _body.localPosition = _slip * Mathf.Clamp01(_slide);
        }
    }
}

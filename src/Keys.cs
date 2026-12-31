using Awaken.TG.Main.Animations.FSM.Heroes.Base;
using Awaken.TG.Main.Animations.FSM.Heroes.Machines;
using Awaken.TG.Main.Heroes;
using Awaken.TG.Main.Heroes.MovementSystems;
using Awaken.TG.Main.Utility;
using Awaken.TG.Main.Utility.UI;
using Awaken.TG.MVC;
using Awaken.TG.MVC.UI.Handlers.States;
using Rewired;
using UnityEngine;

namespace ERCombatTG
{
    /// ELDEN RING's keys for keyboard and mouse: one key that dodges when tapped and sprints when held,
    /// a power attack button, and guard on a key of its own. The game's own bindings are not edited;
    /// it is only given these answers when it asks about them. A gamepad works the same way, with the buttons of Pad.
    internal static class Keys
    {
        const float Late = 0.13f, Remember = 0.5f, Long = 0.25f;
        static int _frame = -1; static bool _on, _pad, _melee, _tap, _sprint, _powerHeld, _guard, _guardDown, _guardUp, _guardLongUp, _guardLong;
        static float _run = -1, _power = -1, _asked = -10, _raised = -1;

        static void Tick()
        {
            if (_frame == Time.frameCount) return; _frame = Time.frameCount;
            if (Time.unscaledTime - _last > 0.25f) _away = true; _last = Time.unscaledTime;      // nobody asks while a menu has stopped the game
            _tap = _sprint = _guardDown = _guardUp = _guardLongUp = false; float now = Time.unscaledTime;
            var hero = Hero.Current;
            _on = ReInput.isReady && hero != null && hero.IsAlive && UIStateStack.Instance.State.IsMapInteractive;
            if (_on) { bool pad = RewiredHelper.IsGamepad; if (pad) Pad.Ensure(); if (pad != _pad) { _pad = pad; _run = _power = _raised = -1; _asked = -10; } _on = pad ? Pad.Ready : Plugin.EldenKeys.Value; }
            // A key pressed in a menu does nothing when the menu closes: it has to be pressed again.
            if (!_on) { Art.Forget(); _melee = _powerHeld = _guard = _guardLong = false; _run = _power = _raised = -1; _asked = -10; _away = true; return; }
            // The press that closed the menu belongs to the menu, until the button has been let go.
            if (_away) { _away = false; _run = _power = _raised = -1; _asked = -10; for (int i = 0; i < 3; i++) _spent[i] = true; Hooks.ForgetDodge(); }
            for (int i = 0; i < 3; i++) if (_spent[i] && !HeldNow(i) && !DownNow(i)) _spent[i] = false;
            _melee = hero.IsWeaponEquipped && Melee();
            bool fighting = !hero.IsWeaponEquipped || _melee; if (fighting != Fighting) { Fighting = fighting; if (!_pad) Pad.Pictures(); }

            const int run = 0, power = 1, guard = 2;
            // The skill button. With interact held it is the Wyrd power's instead, and that is the game's own business.
            if (Art.Wanted)
            {
                var player = RewiredHelper.Player; bool wyrd = _pad && player.GetButton("Interact"), down = _pad ? player.GetButtonDown("UseWyrdSkillsSlot") : Down(Plugin.SkillKey.Value), held = _pad ? player.GetButton("UseWyrdSkillsSlot") : Held(Plugin.SkillKey.Value);
                Art.Hold(_melee && held && !wyrd); if (down && !wyrd) { if (_melee) Art.Ask(); else if (!_pad && Stance.HasBow) Art.Bow(); }
            }
            if (Down(run)) { _run = now; if (Plugin.DodgeOnPress.Value) _tap = true; }
            if (_run >= 0)
            {
                if (Held(run)) _sprint = now - _run >= Plugin.TapTime.Value;
                else { if (!Plugin.DodgeOnPress.Value) _tap = now - _run < Plugin.TapTime.Value + Late; _run = -1; }      // let go only just too late still means a dodge
            }

            // The interact button held and an attack: the other grip. Neither attack comes of it, however long the button stays down.
            var rewired = RewiredHelper.Player; bool attack = rewired.GetButton("Attack");
            if (_regrip && !attack && !rewired.GetButtonDown("Attack") && !HeldNow(power)) _regrip = false;
            if (_melee && !_regrip && Plugin.Grips.Value && Hero.TppActive && rewired.GetButton("Interact") && (rewired.GetButtonDown("Attack") || Down(power))) { _regrip = true; Grip.Ask(false); }
            // With block instead of an attack it is the second weapon that is meant. That press raises no guard and parries nothing.
            if (_melee && Plugin.Grips.Value && Hero.TppActive && rewired.GetButton("Interact") && Down(guard)) { _spent[guard] = true; _raised = -1; Grip.Ask(true); }
            if (!_melee || _regrip) { _power = -1; _asked = -10; if (!_melee && _pad && Down(power)) { if (Art.Wanted && Stance.HasBow) Art.Bow(); else Pad.TriggerPressed(); } }
            else if (Down(power)) { _power = _asked = now; Trace.Note("power", "pressed", "", ""); }
            if (_power >= 0 && !Held(power)) _power = -1;
            _powerHeld = _power >= 0;

            if (Down(guard)) { _raised = now; _guardDown = true; if (!_pad && !hero.IsWeaponEquipped && hero.VHeroController.Grounded) hero.Trigger(Hero.Events.ShowWeapons, false); }
            _guard = _raised >= 0 && Held(guard); _guardLong = _guard && now - _raised >= Long;
            if (_raised >= 0 && !_guard) { _guardUp = true; _guardLongUp = now - _raised >= Long; if (now - _raised < Tapped) _parry = now; _raised = -1; }
        }
        /// Whether the power and block keys are this mod's: not with a bow or only spells in hand.
        internal static bool Fighting { get; private set; } = true;
        /// A melee weapon in hand. With a bow or only spells the mouse buttons keep the game's own meaning.
        static bool Melee()
        {
            foreach (var m in Stance.All) if (m is MeleeFSM && !(m is MagicMeleeOffHandFSM) && !m.HasBeenDiscarded && m.IsLayerActive) return !m.InverseHands();
            return false;
        }
        static bool InverseHands(this HeroAnimatorSubstateMachine m) { return Inverse(m); }
        internal static System.Func<HeroAnimatorSubstateMachine, bool> Inverse;

        static readonly string[] Actions = { "Dash", "AttackHeavy", "Block" };      // on the pad, as Pad has bound them
        static KeyCode Key(int what) { return what == 0 ? Plugin.DodgeKey.Value : what == 1 ? Plugin.PowerKey.Value : Plugin.GuardKey.Value; }
        static bool _regrip;
        static bool _away = true; static float _last = -10; static readonly bool[] _spent = new bool[3];
        static bool Down(int what) { return !_spent[what] && DownNow(what); }
        static bool Held(int what) { return !_spent[what] && HeldNow(what); }
        static bool DownNow(int what) { return _pad ? RewiredHelper.Player.GetButtonDown(Actions[what]) : Down(Key(what)); }
        static bool HeldNow(int what) { return _pad ? RewiredHelper.Player.GetButton(Actions[what]) : Held(Key(what)); }
        static bool Mouse(KeyCode k) { return k >= KeyCode.Mouse0 && k <= KeyCode.Mouse6; }
        internal static bool Down(KeyCode k) { var c = ReInput.controllers; return k != KeyCode.None && (Mouse(k) ? c.Mouse != null && c.Mouse.GetButtonDown(k - KeyCode.Mouse0) : c.Keyboard != null && c.Keyboard.GetKeyDown(k)); }
        static bool Held(KeyCode k) { var c = ReInput.controllers; return k != KeyCode.None && (Mouse(k) ? c.Mouse != null && c.Mouse.GetButton(k - KeyCode.Mouse0) : c.Keyboard != null && c.Keyboard.GetKey(k)); }

        /// A power attack is asked for: the button is down, or was pressed a moment ago and has not come out yet.
        internal static bool Power { get { Tick(); return _on && _melee && (_powerHeld || Time.unscaledTime - _asked < Remember); } }
        /// Pressed just now, not merely held on: what a guard counter answers to.
        internal static bool PowerPressed { get { Tick(); return _on && _melee && Time.unscaledTime - _asked < Remember; } }
        /// Whether a heavy attack is still being held back. A second tap is the next attack, not a longer charge.
        internal static bool Charging(MeleeFSM fsm) { Tick(); return _on && _melee ? _powerHeld : Trace.LongHeld(fsm); }
        const float Tapped = 0.3f; static float _parry = -10;
        /// Block was tapped a moment ago, and no parry has come of it yet.
        internal static bool ParryAsked { get { Tick(); return _on && _melee && Time.unscaledTime - _parry < 0.35f; } }
        internal static void ParryDone() { _parry = -10; }
        internal static void PowerDone() { _asked = -10; }

        // --- What the game is told ------------------------------------------
        static bool Riding { get { return Hero.Current.Mounted; } }
        internal static void DownPostfix(KeyBindings keyBind, ref bool __result)
        {
            Tick(); if (!_on) return;
            if (keyBind == KeyBindings.Gameplay.Dash) __result = _tap || (__result && !_pad);                 // the game's own dodge key works as well
            else if (_melee && keyBind == KeyBindings.Gameplay.Block) __result = _guardDown && !Power;
        }
        internal static void HeldPostfix(KeyBindings keyBind, ref bool __result)
        {
            Tick(); if (!_on) return;
            if (keyBind == KeyBindings.Gameplay.Sprint) { if (!Riding) __result = _sprint; }
            else if (_melee && keyBind == KeyBindings.Gameplay.Block) __result = _guard && !Power;      // a power attack comes out of a raised guard
        }
        internal static void LongHeldPostfix(KeyBindings keyBind, ref bool __result) { Tick(); if (_on && _melee && keyBind == KeyBindings.Gameplay.Block) __result = _guardLong && !Power; }
        internal static void UpPostfix(KeyBindings keyBind, ref bool __result) { Tick(); if (_on && _melee && keyBind == KeyBindings.Gameplay.Block) __result = _guardUp; }
        internal static void LongPressUpPostfix(KeyBindings keyBind, ref bool __result) { Tick(); if (_on && _melee && keyBind == KeyBindings.Gameplay.Block) __result = _guardLongUp; }
        // To the game an attack button held long enough is a heavy attack and one let go is a light one. Here the power
        // button counts as held long at once, and the attack button as let go the moment it is pressed, so it never charges.
        static bool Mine(HeroAnimatorSubstateMachine m) { if (!(m is MeleeFSM)) return false; Tick(); return _on && _melee; }
        internal static void AttackLongPostfix(HeroAnimatorSubstateMachine __instance, ref bool __result) { if (Mine(__instance)) __result = Power; }
        internal static void AttackHeldPostfix(HeroAnimatorSubstateMachine __instance, ref bool __result) { if (Mine(__instance)) __result = false; }
        /// The game keeps an attack in mind for half a second from the press: the press that changed the grip must not count as one.
        internal static void AttackDownPostfix(HeroAnimatorSubstateMachine __instance, ref bool __result) { if (__result && Mine(__instance) && _regrip) __result = false; }
        internal static void AttackUpPostfix(HeroAnimatorSubstateMachine __instance, ref bool __result) { if (Mine(__instance)) __result = !_regrip && Hero.Current.VHeroController.Input.GetButtonDown(KeyBindings.Gameplay.Attack); }
        /// With the game's "sprint is a toggle" setting a tap would switch sprinting on; here it follows the key.
        internal static void SprintStatePrefix(ref bool ____isSprintToggled) { Tick(); if (_on && !Riding) ____isSprintToggled = _sprint; }
    }
}

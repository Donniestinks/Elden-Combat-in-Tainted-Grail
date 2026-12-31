using Awaken.TG.MVC.UI.Handlers.States;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Awaken.TG.Main.AI.Grid;
using Awaken.TG.Main.Animations.FSM.Heroes.Base;
using Awaken.TG.Main.Animations.FSM.Heroes.Machines;
using Awaken.TG.Main.Fights.Factions;
using Awaken.TG.Main.Fights.NPCs;
using Awaken.TG.Main.Heroes;
using Awaken.TG.Main.Heroes.Combat;
using Awaken.TG.Main.Heroes.MovementSystems;
using Awaken.TG.Main.Utility;
using Awaken.TG.Main.Utility.UI;
using Awaken.TG.Main.VisualGraphUtils;
using Awaken.TG.MVC;
using BepInEx;
using HarmonyLib;
using Rewired;
using UnityEngine;

namespace ERCombatTG
{
    /// Which way the hero faces, apart from where the camera looks, and the target lock.
    /// The game already walks him relative to the camera and can hold the two apart, but only lets
    /// them part while he stands still. Here they may always part: he turns to where he is going,
    /// or, locked on, to his target. In first person, on a horse and in the water nothing changes.
    internal static class Facing
    {
        internal static AccessTools.FieldRef<HeroCamera, float> TurnBy; internal static Action<HeroCamera, float> SetYaw, SetPitch; internal static Action<HeroCamera> DropAssist; internal static AccessTools.FieldRef<HeroCamera, Transform> Assisted;
        static int _frame = -100; static bool _busy, _sprint;
        static HeroCamera _camera;

        internal static bool Active { get { return Time.frameCount - _frame <= 2; } }
        /// Free to face the way he goes, rather than a target or the aim.
        internal static bool Free { get { return Active && !_busy && Plugin.Directional.Value && (Lock.Target == null || _sprint); } }

        // --- In place of the game's own "look around while standing" ---------
        internal static bool FreeLookPrefix(HeroCamera __instance, Vector2 moveInput, float deltaTime)
        {
            if (!Plugin.Directional.Value && !Plugin.LockOn.Value) return true;
            var hero = Hero.Current; var body = hero?.VHeroController;
            if (!body || !Hero.TppActive || hero.IsSwimming || hero.Mounted) { Lock.Drop("view"); return true; }
            // Time standing still for a heavy blow, or the hero thrown off his feet: the lock waits for him.
            if (deltaTime <= 0 || !(hero.MovementSystem is HumanoidMovementBase move)) { if (Lock.Target != null) _frame = Time.frameCount; return true; }
            try
            {
                _camera = __instance; _frame = Time.frameCount; _sprint = move.IsSprinting; _busy = Busy(hero);
                float root = body.Transform.eulerAngles.y, look = TurnBy(__instance), camera = root + __instance.FreeLookYaw;
                if (Plugin.LockOn.Value) Lock.Tick(hero, body, __instance, ref camera, ref look, deltaTime);
                camera += look;
                if (!Plugin.Directional.Value && Lock.Target == null) return true;

                Follow(body, __instance, moveInput, ref camera, deltaTime);
                bool going = moveInput.sqrMagnitude > 0.01f; float way = camera + Mathf.Atan2(moveInput.x, moveInput.y) * Mathf.Rad2Deg, to = root, rate = Plugin.TurnSpeed.Value;
                bool locked = Lock.Target != null && !_sprint;
                if (_busy) { to = locked ? Lock.Yaw : camera; rate = 1800; }                   // aiming and casting go where the camera looks
                else if (Crit.Yaw(out float open)) { to = open; rate = 900; }                    // a critical hit is aimed by itself
                else if (Driver.Rolling) to = locked ? Lock.Yaw : Driver.RollYaw;               // the roll's own pose keeps its course meanwhile
                else if (Driver.Playing || Swinging(hero)) { to = locked ? Lock.Yaw : going ? way : root; rate *= Driver.Turning; }
                else if (Stance.Rooted) to = root;                                               // getting up from a fall
                else if (locked) to = Lock.Yaw;
                else if (going) to = way;
                if (!body.Grounded) rate *= 0.4f;
                if (!Plugin.Directional.Value && Lock.Target == null) to = camera;

                float now = Mathf.MoveTowardsAngle(root, to, rate * deltaTime), apart = Mathf.DeltaAngle(now, camera);
                TurnBy(__instance) = Mathf.DeltaAngle(root, now);
                // Exactly nothing would hand the camera back to the game's own rules; while aiming that is wanted, for its aim assist.
                if (Mathf.Abs(apart) < 0.01f) apart = _busy ? 0f : 0.01f;
                if ((!_busy || Lock.Target != null) && Assisted(__instance)) DropAssist(__instance);      // the game's own aim assist would pull against this
                SetYaw(__instance, apart);
                return false;
            }
            catch (Exception e) { Plugin.Log.LogError("Facing: OFF. " + e); Plugin.Directional.Value = Plugin.LockOn.Value = false; Lock.Clear(); return true; }
        }

        // --- Sprinting, the camera comes round behind him by itself ----------
        static float _swing, _looked = -10; static bool _following;
        /// The further to the side he runs, the faster it turns; straight on, or straight at the camera, not at all. The stick keeps
        /// its meaning meanwhile, so holding it sideways runs a wide curve, as in ELDEN RING. Whoever moves the camera has it to himself for a moment.
        static void Follow(VHeroController body, HeroCamera camera, Vector2 stick, ref float yaw, float dt)
        {
            bool pad = RewiredHelper.IsGamepad; float now = Time.unscaledTime;
            if (body.Input.LookInput.magnitude > (pad ? 0.12f : 0.01f)) _looked = now;
            bool free = now - _looked > (pad ? 0.4f : 0.8f);
            bool on = Plugin.SprintCamera.Value && _sprint && !_busy && Lock.Target == null && stick.sqrMagnitude > 0.1f && free;
            float side = on ? Mathf.Atan2(stick.x, stick.y) : 0; if (Mathf.Abs(side) < 0.09f) side = 0;      // a thumb is never quite straight
            _swing = Mathf.Lerp(_swing, Mathf.Sin(side) * Plugin.SprintCameraSpeed.Value, 1 - Mathf.Exp((free ? -4f : -15f) * dt));
            if (on != _following) { _following = on; if (on) Trace.Note("camera", "follow", "", ""); }
            if (Lock.Target != null || _busy) { _swing = 0; return; }
            if (Mathf.Abs(_swing) > 0.05f) yaw += _swing * dt;
            if (on) { float held = Mathf.DeltaAngle(0, camera.CinemachineTargetPitch); SetPitch(camera, held + (Level - held) * (1 - Mathf.Exp(-0.9f * dt))); }      // and settles to an even height
        }
        const float Level = 9f;

        /// A drawn bow, a spell, a spyglass: anything that is pointed with the camera.
        static bool Busy(Hero hero)
        {
            foreach (var m in Stance.All)
            {
                if (m.HasBeenDiscarded || !m.IsLayerActive || m is LegsFSM || m is CameraShakesFSM || m is MeleeFSM) continue;
                var s = m.CurrentAnimatorState; if (s == null) continue; var g = s.GeneralType;
                if (g == HeroGeneralStateType.BowDraw || g == HeroGeneralStateType.MagicCastLight || g == HeroGeneralStateType.MagicCastHeavy || g == HeroGeneralStateType.Interaction) return true;
                if (m is BowFSM && s.Type == HeroStateType.BowRelease) return true;
                if ((m is SpyglassFSM || m is FishingFSM) && s.Type != HeroStateType.None && s.Type != HeroStateType.Empty) return true;
            }
            return false;
        }
        /// An attack of a weapon that has no ELDEN RING moves.
        static bool Swinging(Hero hero)
        {
            foreach (var m in Stance.All)
                if (m is MeleeFSM && !m.HasBeenDiscarded && m.IsLayerActive && m.CurrentAnimatorState is MeleeAttackAnimatorState) return true;
            return false;
        }

        // --- Speed and sprinting do not depend on which way the stick points -
        internal static void BaseSpeedPrefix(ref Vector3 inputVector) { if (Free) inputVector = new Vector3(0, inputVector.magnitude, 0); }
        internal static void SprintPrefix(ref Vector2 moveVector) { if (Active && !_busy && (Plugin.Directional.Value || Lock.Target != null)) moveVector = new Vector2(0, moveVector.magnitude); }
        internal static void InputPostfix(HumanoidMovementBase __instance, ref Vector2 __result)
        {
            if (!Active || _busy || !__instance.IsSprinting || (!Plugin.Directional.Value && Lock.Target == null)) return;
            var raw = Hero.Current.VHeroController.Input.MoveInput; __result = raw.sqrMagnitude >= 1 ? raw.normalized : raw;
        }

        /// The stick's direction as the hero sees it, for a dodge.
        internal static bool RelativeInput(out Vector2 dir)
        {
            dir = default; if (!Active || _camera == null) return false;
            var raw = Hero.Current.VHeroController.Input.MoveInput; if (raw.magnitude < 0.4f) return false;
            float a = (_camera.FreeLookYaw + Mathf.Atan2(raw.x, raw.y) * Mathf.Rad2Deg) * Mathf.Deg2Rad; dir = new Vector2(Mathf.Sin(a), Mathf.Cos(a)); return true;
        }
    }

    internal static class Lock
    {
        internal static NpcElement Target { get; private set; }
        internal static Transform Point { get; private set; }
        internal static float Yaw { get; private set; }
        static float _hidden, _flick, _switched = -10, _recenter; static bool _pushed, _told; static readonly List<NpcElement> Near = new List<NpcElement>();
        static readonly RaycastHit[] Hits = new RaycastHit[16];
        const int Solid = 33581129;      // what the game's own aim assist looks for

        internal static void Clear() { Target = null; Point = null; _hidden = _odd = 0; }
        internal static void Drop(string why) { if (Target == null) return; Trace.Note("unlock", why, "", ""); Clear(); }
        static float _odd, _again;

        internal static void Tick(Hero hero, VHeroController body, HeroCamera camera, ref float yaw, ref float look, float dt)
        {
            if (!_told) { _told = true; Buttons.Report(); }
            var eye = camera.MainCameraTransform();
            if (Buttons.Pressed())
            {
                if (Target != null) Drop("button");
                else { Take(Best(hero, eye, null, 0)); _again = Target == null && hero.HeroCombat != null && hero.HeroCombat.IsHeroInFight ? 1.5f : 0; if (Target == null) { _recenter = 0.35f; Trace.Note("lock", "nobody found", "", ""); } }
            }
            // In a fight the press is remembered: the enemy may be out of view, or not quite an enemy yet, as a boss is while he makes his entrance.
            else if (_again > 0) { _again -= dt; if (Target == null) Take(Best(hero, eye, null, 0)); if (Target != null) _again = 0; }
            if (Target != null)
            {
                bool gone = Target.HasBeenDiscarded || !Target.IsAlive || Target.IsUnconscious || Target.IsDying;
                if (!gone && !Point) Point = Spot(Target);
                // Between two phases of a fight an enemy can be nobody's enemy for a moment.
                _odd = gone || Target.IsHostileToHero() ? 0 : _odd + dt;
                bool far = !gone && (Target.Coords - hero.Coords).magnitude > Plugin.LockRange.Value * 1.4f;
                if (gone || far || !Point || _odd > 2f) { Drop(gone ? "dead" : far ? "far" : "gone"); if (gone && Plugin.LockNext.Value) Take(Best(hero, eye, null, 0)); }
            }
            if (Target == null)
            {
                // Nothing to lock on to: the camera swings round behind the hero.
                if (_recenter > 0) { _recenter -= dt; float back = Mathf.DeltaAngle(yaw, body.Transform.eulerAngles.y); if (Mathf.Abs(look) > 1f || Mathf.Abs(back) < 0.5f) _recenter = 0; else { yaw += back * (1 - Mathf.Exp(-14 * dt)); look = 0; } }
                return;
            }
            // Only real distance and a wall between them for a while lose him; in a melee nothing does.
            bool near = (Target.Coords - hero.Coords).magnitude < 12f; _hidden = near || Seen(eye, Point) ? 0 : _hidden + dt; if (_hidden > 4f) { Drop("hidden"); return; }

            // A flick of the stick or the mouse takes the next enemy on that side.
            bool pad = RewiredHelper.IsGamepad; float x = body.Input.LookInput.x; int side = 0;
            if (pad) { if (Mathf.Abs(x) < 0.3f) _pushed = false; else if (Mathf.Abs(x) > 0.7f && !_pushed) { _pushed = true; side = Math.Sign(x); } }
            else { _flick = Mathf.MoveTowards(_flick + look, 0, 60 * dt); if (Mathf.Abs(_flick) > 14) { side = Math.Sign(_flick); _flick = 0; } }
            if (side != 0 && Time.time - _switched > 0.25f) { _switched = Time.time; var next = Best(hero, eye, Target, side); if (next != null) Take(next); }

            Vector3 from = body.Transform.position, to = Point.position - from; float flat = new Vector2(to.x, to.z).magnitude;
            if (flat > 0.6f) Yaw = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
            float ease = 1 - Mathf.Exp(-9 * dt); look = 0; yaw += Mathf.DeltaAngle(yaw, Yaw) * ease;
            float rise = Point.position.y - (from.y + 2.1f), pitch = Mathf.Clamp(-Mathf.Atan2(rise, Mathf.Max(flat, 2f)) * Mathf.Rad2Deg + 7f, -25, 40);
            float held = Mathf.DeltaAngle(0, camera.CinemachineTargetPitch); Facing.SetPitch(camera, held + (pitch - held) * ease);
        }

        static void Take(NpcElement npc)
        {
            if (npc == null) return; var at = Spot(npc); if (!at) return;
            Target = npc; Point = at; _hidden = 0; _flick = 0; Trace.Note("lock", npc.ParentModel?.DisplayName ?? "", "", "");
        }
        static Transform Spot(NpcElement npc) { var t = npc.Torso ? npc.GetAimAssistTarget(npc.Torso) : null; return t && t != npc.Torso ? t : npc.Torso ? Chest(npc) : npc.Head ? npc.Head : npc.ParentTransform; }
        const string Mark = "ERCombatTG chest", Bone = "Spine"; const float Astray = 0.6f;
        /// The game's mark for the chest hangs on the upper spine. On some monsters, the ogre for one, it was left where a man's chest
        /// would be, which is between a giant's legs. Where it lies that far from its own bone, the middle between that bone and the neck is taken.
        static Transform Chest(NpcElement npc)
        {
            var mark = npc.Torso; var spine = mark.parent; if (!spine || !spine.name.StartsWith(Bone) || (mark.position - spine.position).magnitude < Astray) return mark;
            var mine = spine.Find(Mark); if (mine) return mine; var neck = spine.Find("Neck"); if (!neck || Vector3.Dot(mark.localPosition, neck.localPosition) >= 0) return mark;      // higher up is meant so
            mine = new GameObject(Mark).transform; mine.SetParent(spine, false); mine.localPosition = neck.localPosition * 0.5f;
            Trace.Note("lock", "chest set right", (mine.position.y - npc.Coords.y).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), (mark.position.y - npc.Coords.y).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)); return mine;
        }
        static bool Good(Hero hero, NpcElement n, float slack)
        {
            return n != null && !n.HasBeenDiscarded && n.IsAlive && !n.IsUnconscious && !n.IsDying && n.IsHostileToHero() && (n.Coords - hero.Coords).magnitude <= Plugin.LockRange.Value * slack ;
        }
        static bool Seen(Transform eye, Transform at)
        {
            var to = at.position - eye.position; float far = to.magnitude; if (far < 2) return true;
            int n = Physics.RaycastNonAlloc(eye.position, to / far, Hits, far - 1.2f, Solid & ~(1 << 2), QueryTriggerInteraction.Ignore);
for (int i = 0; i < n; i++) if (Wall(Hits[i].collider)) return false;
            return true;
        }

        /// Walls hide, people do not. A body's colliders answer for the place it stands for, so that has to be asked who is there.
        internal static bool Wall(Collider c)
        {
            if (c.attachedRigidbody || c is CharacterController || c.GetComponentInParent<Animator>()) return false;
            var m = VGUtils.GetModel(c.gameObject); if (m is Hero || m is NpcElement) return false;
            return m == null || m.TryGetElement<NpcElement>() == null;
        }

        /// The enemy nearest the middle of the view, or with `side` the next one that way from the present target.
        static NpcElement Best(Hero hero, Transform eye, NpcElement than, int side)
        {
            Near.Clear(); foreach (var n in World.Services.Get<NpcGrid>().GetNpcsInSphere(hero.Coords, Plugin.LockRange.Value)) Near.Add(n);
            NpcElement best = null; float low = float.MaxValue; float middle = than != null && Point ? Side(eye, Point.position) : 0;
            foreach (var n in Near)
            {
                if (n == than || !Good(hero, n, 1)) continue; var at = Spot(n); if (!at) continue;
                float angle = Side(eye, at.position), from = angle - middle, far = (n.Coords - hero.Coords).magnitude;
                if (Mathf.Abs(angle) > 65 || (side != 0 && Math.Sign(from) != side) || !Seen(eye, at)) continue;
                float score = side != 0 ? Mathf.Abs(from) + far * 0.5f : Mathf.Abs(angle) + far * 1.5f;
                if (score < low) { low = score; best = n; }
            }
            Near.Clear(); return best;
        }
        static float Side(Transform eye, Vector3 at) { var to = at - eye.position; return Mathf.DeltaAngle(eye.eulerAngles.y, Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg); }
        static Transform MainCameraTransform(this HeroCamera camera) { return Camera.main ? Camera.main.transform : Hero.Current.VHeroController.FirePoint; }
    }

    /// The lock button, read from the pad, mouse and keyboard themselves: the game has no action for it.
    internal static class Buttons
    {
        internal static bool Pressed()
        {
            if (!ReInput.isReady) return false; var c = ReInput.controllers;
            var key = Plugin.LockKey.Value;
            if (key >= KeyCode.Mouse0 && key <= KeyCode.Mouse6) { if (c.Mouse != null && c.Mouse.GetButtonDown(key - KeyCode.Mouse0)) return true; }
            else if (key != KeyCode.None && c.Keyboard != null && c.Keyboard.GetKeyDown(key)) return true;
            int id = PadId(); if (id < 0) return false;
            foreach (var j in c.Joysticks) { var b = j.GetTemplate(GamepadTemplate.typeGuid)?.GetElement<IControllerTemplateButton>(id); if (b != null && b.justPressed) return true; }
            return false;
        }
        static bool HeldNow()
        {
            int id = PadId(); if (id < 0 || !ReInput.isReady) return false;
            foreach (var j in ReInput.controllers.Joysticks) { var b = j.GetTemplate(GamepadTemplate.typeGuid)?.GetElement<IControllerTemplateButton>(id); if (b != null && b.value) return true; }
            return false;
        }
        static bool _ours, _promptOff; static float _until; static int _frame = -1;
        /// The game puts "open" for a new journal page, a picked up item or a new quest on the lock button. With a weapon out or in a fight the press is the lock's alone.
        internal static bool PromptPrefix(ref bool __result)
        {
            if (_promptOff) return true;
            try
            {
                if (_frame != Time.frameCount)
                {
                    _frame = Time.frameCount;
                    if (Pressed())
                    {
                        var hero = Hero.Current; var fight = hero?.HeroCombat;
                        _ours = Plugin.LockOn.Value && Plugin.LockFirst.Value && Hero.TppActive && hero != null && hero.IsAlive && UIStateStack.Instance.State.IsMapInteractive
                            && (Lock.Target != null || hero.IsWeaponEquipped || (fight != null && fight.IsHeroInFight));
                    }
                    if (_ours) { if (HeldNow() || Pressed()) _until = Time.unscaledTime + 0.1f; else if (Time.unscaledTime > _until) _ours = false; }
                }
                if (!_ours) return true; __result = false; return false;
            }
            catch (Exception e) { _promptOff = true; Plugin.Log.LogError("Lock before prompts: OFF. " + e); return true; }
        }
        static int PadId()
        {
            switch (Plugin.LockPad.Value)
            {
                case "RightStick": return GamepadTemplate.elementId_rightStickButton; case "LeftStick": return GamepadTemplate.elementId_leftStickButton;
                case "DPadUp": return GamepadTemplate.elementId_dPadUp; case "DPadDown": return GamepadTemplate.elementId_dPadDown;
                case "DPadLeft": return GamepadTemplate.elementId_dPadLeft; case "DPadRight": return GamepadTemplate.elementId_dPadRight;
                case "LeftBumper": return GamepadTemplate.elementId_leftBumper; default: return -1;
            }
        }
        /// Writes down what the game itself has on every button, to see what the lock button clashes with.
        internal static void Report()
        {
            try
            {
                var b = new StringBuilder("controller,button,action\n");
                foreach (var map in RewiredHelper.Player.controllers.maps.GetAllMaps())
                    foreach (var e in map.AllMaps) b.Append(map.controllerType).Append(',').Append(e.elementIdentifierName).Append(',').Append(ReInput.mapping.GetAction(e.actionId)?.name).Append('\n');
                File.WriteAllText(Path.Combine(Paths.BepInExRootPath, "ERCombatTG", "buttons.csv"), b.ToString());
            }
            catch (Exception e) { Plugin.Log.LogWarning("Buttons could not be listed: " + e.Message); }
        }
    }

    /// The small light on the locked target.
    public class LockDot : MonoBehaviour
    {
        Texture2D _dot; bool _off;
        void Update() { if (_off) return; try { Pad.Wheel(); } catch (Exception e) { _off = true; Plugin.Log.LogError("Quick wheel: " + e); } }
        void Awake()
        {
            useGUILayout = false; const int n = 48; _dot = new Texture2D(n, n, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
            {
                float r = new Vector2(x - (n - 1) / 2f, y - (n - 1) / 2f).magnitude / (n / 2f), core = Mathf.Clamp01((0.36f - r) * 12), glow = Mathf.Pow(Mathf.Clamp01(1 - r), 2) * 0.55f;
                _dot.SetPixel(x, y, new Color(1, 1, 1, Mathf.Max(core, glow)));
            }
            _dot.Apply();
        }
        void OnGUI()
        {
            if (Lock.Target == null || !Lock.Point || !Facing.Active || Event.current.type != EventType.Repaint) return;
            var camera = Camera.main; if (!camera) return; var p = camera.WorldToScreenPoint(Lock.Point.position); if (p.z <= 0) return;
            float size = Screen.height / 45f, x = Mathf.Clamp(p.x, size, Screen.width - size), y = Mathf.Clamp(Screen.height - p.y, size, Screen.height - size);      // up close a giant's chest is above the picture
            GUI.DrawTexture(new Rect(x - size / 2, y - size / 2, size, size), _dot);
        }
    }
}

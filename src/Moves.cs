using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using Awaken.TG.Main.Animations.FSM.Heroes.Base;
using Awaken.TG.Main.Animations.FSM.Heroes.Machines;
using Awaken.TG.Main.Animations.FSM.Heroes.States.Melee;
using Awaken.TG.Main.Heroes;
using Awaken.TG.Main.Heroes.Combat;
using Awaken.TG.Main.Heroes.Items;
using Awaken.TG.Main.Heroes.MovementSystems;
using Awaken.TG.Main.Heroes.Statuses.Duration;
using Awaken.TG.Main.Utility.Animations;
using Awaken.TG.MVC;
using UnityEngine;

namespace ERCombatTG
{
    /// One blow of a move struck with both hands: its frames, and the hand (1 right, 2 left, 3 both).
    internal struct Blow { internal float From, To; internal int Hand; }

    /// One converted move: 30 poses a second, plus the frames its rules hang on.
    internal sealed class Move
    {
        internal string Name;
        internal int Frames;
        internal float Total, HitFrom, HitTo, Chain, Dodge, Guard, Walk, ChargeFrom, ChargeTo, Safe;
        internal Blow[] Blows;           // only for fists and paired weapons; otherwise empty
        internal string Set;             // "GS/" and so on
        internal Vector2[] Travel;       // right, forward: metres since the start
        internal Vector3[] Hips;
        internal Quaternion[] Rot;       // Frames x bones

        internal Vector2 TravelAt(float f) { int i = Index(ref f); return Vector2.LerpUnclamped(Travel[i], Travel[Math.Min(i + 1, Frames - 1)], f); }
        internal int Index(ref float f) { f = Mathf.Clamp(f, 0, Frames - 1); int i = (int)f; f -= i; return i; }
    }

    /// The moves made on this PC by the setup, from the player's own ELDEN RING.
    internal static class Library
    {
        internal static string[] Bones = new string[0];
        internal static readonly Dictionary<string, Move> Moves = new Dictionary<string, Move>();
        /// How many light attacks a weapon's chain has.
        internal static int Lights(string set) { int n = 0; while (Moves.ContainsKey(set + "Light" + (n + 1))) n++; return Math.Max(n, 1); }
        internal static bool Ready { get { return Moves.Count > 0; } }

        internal static void Load(string path)
        {
            using (var r = new BinaryReader(File.OpenRead(path)))
            {
                if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "ERTG" || r.ReadInt32() != 3) throw new InvalidDataException("not a moves file: " + path);
                int bones = r.ReadInt32(), moves = r.ReadInt32();
                var names = new string[bones]; for (int i = 0; i < bones; i++) names[i] = Text(r);
                for (int k = 0; k < moves; k++)
                {
                    var m = new Move { Name = Text(r), Frames = r.ReadInt32(), Total = r.ReadSingle(), HitFrom = r.ReadSingle(), HitTo = r.ReadSingle(), Chain = r.ReadSingle(), Dodge = r.ReadSingle(), Guard = r.ReadSingle(), Walk = r.ReadSingle(), ChargeFrom = r.ReadSingle(), ChargeTo = r.ReadSingle(), Safe = r.ReadSingle() };
                    m.Set = m.Name.Substring(0, m.Name.IndexOf('/') + 1); m.Blows = new Blow[r.ReadByte()]; for (int i = 0; i < m.Blows.Length; i++) m.Blows[i] = new Blow { From = r.ReadSingle(), To = r.ReadSingle(), Hand = r.ReadByte() };
                    m.Travel = new Vector2[m.Frames]; m.Hips = new Vector3[m.Frames]; m.Rot = new Quaternion[m.Frames * bones];
                    for (int f = 0; f < m.Frames; f++)
                    {
                        m.Travel[f] = new Vector2(r.ReadSingle(), r.ReadSingle()); m.Hips[f] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                        for (int b = 0; b < bones; b++) m.Rot[f * bones + b] = new Quaternion(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                    }
                    Moves[m.Name] = m;
                }
                Bones = names;
            }
        }
        static string Text(BinaryReader r) { return Encoding.UTF8.GetString(r.ReadBytes(r.ReadUInt16())); }
    }

    /// Plays a move over the game's own attack. The game's attack state stays in charge of
    /// damage, sound and stamina; its clip is kept in step so its events fall on the move's frames.
    internal static class Driver
    {
        const float Fps = 30f, BlendIn = 0.1f, BlendOut = 0.2f;
        static Move _move; static float _f, _from; static bool _hold, _over;
        static float _in, _out; static int _lastFrame = -10; static float _ended = -10; static int _light = -1; static bool _afterSpecial;
        static float _release, _recovery, _length;      // the game clip's own times, seconds
        static HeroAnimatorState _state;
        static Animator _animator, _unfit; static Transform _left; static Transform[] _bones; static Quaternion[] _start; static Vector3 _startHips, _startHeld;
        static int _applied = -1, Slot = -1, LeftSlot = -1; static CharacterWeapon _swinging;
        static readonly FieldInfo LastPos = F("_lastUpdatePosition"), LastFwd = F("_lastUpdateForward"), LastRot = F("_lastUpdateRotation");
        static FieldInfo F(string n) { return typeof(CharacterWeapon).GetField(n, BindingFlags.Instance | BindingFlags.NonPublic) ?? throw new MissingFieldException("CharacterWeapon", n); }

        internal static bool Off; static bool _told;
        internal static float At { get { return _f; } }
        internal static Transform[] Bones { get { return Find() ? _bones : null; } }
        internal static Move Now { get { return _over ? null : _move; } }
        internal static bool Playing { get { return _move != null && !_over && Time.frameCount - _lastFrame <= 1; } }
        internal static bool CanChain { get { return _f >= _move.Chain; } }
        internal static bool CanDodge { get { return !_hold && _f >= _move.Dodge; } }
        internal static bool CanBlock { get { return !_hold && _f >= _move.Guard; } }
        internal static bool Rooted { get { return Playing && !_inAir && _f < _move.Walk; } }

/// Which ELDEN RING moves a weapon uses: "" straight sword, "GS/" greatsword, "CS/" colossal, "DG/" dagger, "AX/" axe, "GA/" great axe, "CL/" club, "GH/" great hammer, "PH/" halberd, "SP/" spear, "FS/" fists, "PD/" two daggers; null leaves it to the game.
        internal static string SetOf(MeleeFSM fsm) { string set = Natural(fsm); return set != null && Grip.Changed(fsm) ? Grip.Other(set) : set; }
        /// The same for the way the game itself has the weapon held.
        internal static string Natural(MeleeFSM fsm)
        {
            var item = fsm.StatsItem; if (item == null) return null;
            if (fsm is DualHandedFSM || item.IsFists)
            {
                Item main = fsm.MainHandItem, off = fsm.OffHandItem; if (main == null || !(fsm is DualHandedFSM || fsm is TwoHandedFSM)) return null;
                if (main.IsFists) return Plugin.Fists.Value && (off == null || off.IsFists || fsm is TwoHandedFSM) ? "FS/" : null;
                if (!(fsm is DualHandedFSM) || off == null || main.IsTwoHanded || off.IsTwoHanded || main.Template.IsTool || off.Template.IsTool) return null;
                Kind a = KindOf(main, null), b = KindOf(off, null); if (a == Kind.None || b == Kind.None || a == Kind.Pole || b == Kind.Pole) return null;
                if (a == Kind.Dagger && b == Kind.Dagger) return Plugin.Paired.Value ? "PD/" : null;
                // Two of a kind as in ELDEN RING. It has no moves for an unlike pair; there the right hand's weapon decides.
                return !Plugin.PairedWeapons.Value ? null : a == Kind.Axe ? "PA/" : a == Kind.Blunt ? "PC/" : a == Kind.Sword ? "PS/" : "PD/";
            }
            Kind kind = KindOf(item, fsm); if (kind == Kind.Pole) { string pole = fsm is TwoHandedFSM || fsm is OneHandedFSM ? Polearm(item) : null; return pole == null || fsm is TwoHandedFSM ? pole : pole == "SP/" ? "E1/" : "P1/"; }      // short ones are held in one hand
            // Not every weapon is marked rightly for one hand or two; the way the game holds it decides. Tools stay as they are marked.
            bool either = !item.Template.IsTool, one = fsm is OneHandedFSM && (item.IsOneHanded || either), two = fsm is TwoHandedFSM && (item.IsTwoHanded || either);
            switch (kind)
            {
                case Kind.Dagger: return one && Plugin.Daggers.Value ? "DG/" : null;
                case Kind.Axe: return !Plugin.Axes.Value ? null : one ? "AX/" : two ? "GA/" : null;
                case Kind.Blunt: return !Plugin.Blunt.Value ? null : one ? Staff(item) ? "WA/" : "CL/" : two ? "GH/" : null;
                case Kind.Sword: return one ? "" : !two ? null : Plugin.Great.Value == "Greatsword" ? "GS/" : Plugin.Great.Value == "Colossal" ? "CS/" : null;
                default: return null;
            }
        }
        /// A staff or wand, with ELDEN RING's staff moves at hand. Without them it stays a club.
        static bool Staff(Item item) { return item.Template.IsRod && !item.IsBlunt && Library.Moves.ContainsKey("WA/Light1") && Library.Moves.ContainsKey("W2/Light1"); }
        internal static bool Shafted(Item item) { var k = KindOf(item, null); return k == Kind.Axe || k == Kind.Blunt; }
        enum Kind { None, Sword, Axe, Blunt, Dagger, Pole }
        static readonly Dictionary<ItemTemplate, Kind> Kinds = new Dictionary<ItemTemplate, Kind>();
        static readonly string[][] Words =
        {
            new[] { "hammer", "mace", "maul", "club", "flail", "morningstar", "bludgeon", "cudgel", "warpick" }, new[] { "halberd", "spear", "glaive", "polearm", "trident", "scythe", "poleaxe" },
            new[] { "axe", "hatchet", "cleaver" }, new[] { "dagger", "knife", "dirk", "stiletto" }, new[] { "sword", "claymore", "sabre", "saber", "falchion", "rapier", "blade", "katana" },
        };
        static readonly Kind[] Meant = { Kind.Blunt, Kind.Pole, Kind.Axe, Kind.Dagger, Kind.Sword };
        /// What sort of weapon it is. The game's own classes come first; a melee weapon it has put in none of them goes by its name, or by how the game swings it.
        static Kind KindOf(Item item, MeleeFSM fsm)
        {
            var t = item.Template; if (!t) return Kind.None; if (Kinds.TryGetValue(t, out var kind)) return kind;
            kind = item.IsPolearm ? Kind.Pole : item.IsDagger ? Kind.Dagger : item.IsAxe ? Kind.Axe : item.IsBlunt ? Kind.Blunt : item.IsSword ? Kind.Sword : Kind.None;
            // Staves and wands are a class of their own to the game, swung in one hand. They have moves of their own, or strike as clubs do.
            if (kind == Kind.None && t.IsRod && t.IsWeapon && !t.IsTool && !t.IsMagic && Plugin.Staves.Value) { kind = Kind.Blunt; Plugin.Log.LogInfo("Staff \"" + item.DisplayName + "\" fights as a " + (Library.Moves.ContainsKey("WA/Light1") ? "staff" : "club")); }
            if (kind == Kind.None)
            {
                if (!t.IsWeapon || t.IsTool || t.IsMagic || t.IsRanged || t.IsShield || t.IsRod || t.IsFists || t.IsThrowable)
                {
                    Plugin.Log.LogInfo("Left to the game: \"" + t.name + "\"" + (t.IsWeapon ? "" : " no weapon") + (t.IsTool ? " tool" : "") + (t.IsMagic ? " magic" : "") + (t.IsRanged ? " ranged" : "") + (t.IsShield ? " shield" : "") + (t.IsRod ? " rod" : "") + (t.IsThrowable ? " thrown" : ""));
                    return Kinds[t] = Kind.None;
                }
                string name = t.name + " " + item.DisplayName, swung = fsm?.CurrentAnimatorState?.CurrentState?.Clip?.name;
                for (int i = 0; i < Words.Length && kind == Kind.None; i++) if (Array.Exists(Words[i], w => name.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0)) kind = Meant[i];
                if (kind == Kind.None)
                {
                    if (swung == null) return Kind.None;      // asked again when it moves
                    kind = swung.Contains("Axe") ? Kind.Axe : swung.Contains("Polearm") ? Kind.Pole : swung.Contains("Sword") ? Kind.Sword : Kind.None;
                }
                Plugin.Log.LogInfo("Weapon \"" + name + "\" is in none of the game's classes; it fights as: " + kind);
            }
            else if (fsm != null && !(fsm is DualHandedFSM) && (fsm is TwoHandedFSM ? !item.IsTwoHanded : !item.IsOneHanded)) Plugin.Log.LogInfo("Weapon \"" + t.name + "\" (" + kind + ") is not marked for the way it is held; the hold decides.");
            return Kinds[t] = kind;
        }
        /// The sets in which each hand has a weapon of its own.
        internal static bool Two(string set) { return set == "PD/" || set == "PS/" || set == "PA/" || set == "PC/" || Pair.Big(set); }
        /// Two weapons of one kind, the kinds that fight as a pair.
        internal static bool Alike(Item a, Item b) { var k = KindOf(a, null); return k != Kind.None && k != Kind.Pole && k != Kind.Dagger && k == KindOf(b, null); }
        static Item _pole; static bool _spear;
        /// The game has one class for every polearm; its own name for the weapon tells a spear from the rest.
        static string Polearm(Item item)
        {
            string kind = Plugin.Polearms.Value; if (kind == "Off") return null;
            if (item != _pole)
            {
                _pole = item; string name = (item.Template ? item.Template.name : "") + " " + (Hero.Current?.MainHandWeapon ? Hero.Current.MainHandWeapon.name : "");
                _spear = Array.Exists(new[] { "spear", "pike", "lance", "trident", "javelin", "partisan" }, w => name.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0);
                Plugin.Log.LogInfo("Polearm \"" + name + "\" fights as a " + (kind == "Auto" ? _spear ? "spear" : "halberd" : kind));
            }
            return kind == "Spear" || (kind == "Auto" && _spear) ? "SP/" : "PH/";
        }

        // --- Fists and paired weapons: each hand strikes on its own frames --
        static bool Twin(MeleeFSM fsm) { if (!(fsm is DualHandedFSM || fsm is TwoHandedFSM) || !Wanted(fsm)) return false; string s = SetOf(fsm); return s == "FS/" || Two(s); }
        static bool OurState(MeleeFSM fsm)
        {
            var s = fsm.CurrentAnimatorState; if (s == null) return false; var t = s.Type;
            return t == HeroStateType.LightAttackInitial || t == HeroStateType.LightAttackFirst || t == HeroStateType.LightAttackSecond || t == HeroStateType.LightAttackForward || t == HeroStateType.HeavyAttackEnd;
        }
        static bool PairedBlow(MeleeFSM fsm) { return !(fsm.CurrentAnimatorState is HeavyAttackEnd); }
        /// Both weapons take part; which one can hurt at a given moment is settled in SweepPrefix.
        internal static void RestrictionPostfix(MeleeFSM __instance, ref WeaponRestriction __result)
        {
            if (!Off && __instance is DualHandedFSM && Wanted(__instance) && Grip.Both(SetOf(__instance)) && OurState(__instance)) { __result = WeaponRestriction.MainHand; return; }
            if (Off || !Twin(__instance) || !OurState(__instance) || Pair.Big(SetOf(__instance))) return;      // for a great pair the game knows of one weapon only
            __result = Two(SetOf(__instance)) && !PairedBlow(__instance) ? WeaponRestriction.MainHand : WeaponRestriction.None;
        }
        /// Two daggers: the light chain is struck, and paid for, with both; a heavy attack with the right one, as in ELDEN RING.
        internal static void DualAttackPostfix(DualHandedFSM __instance, ref bool __result) { if (!Off && Wanted(__instance) && Grip.Both(SetOf(__instance)) && OurState(__instance)) { __result = false; return; } if (!Off && Twin(__instance) && OurState(__instance) && Two(SetOf(__instance))) __result = PairedBlow(__instance); }
        internal static void LightCostPostfix(HeroAnimatorSubstateMachine __instance, ref float __result) { if (!Off && __instance is DualHandedFSM d && Twin(d) && OurState(d) && Two(SetOf(d))) __result *= 2; else if (!Off && __instance is TwoHandedFSM w && Wanted(w) && OurState(w) && Pair.Big(SetOf(w))) __result *= Pair.Cost; }

        static bool _ours, _struck, _done; static ARAnimationEventData _strike, _finish;
        /// Both arms have clips of their own with hit events in them; for these moves the events come from the move instead.
        internal static bool EventPrefix(ref ARAnimationEventData eventData)
        {
            if (_ours || Off || !Playing) return true;
            if (Crit.Is(_move)) return false;      // its blow is not struck by the swing of the weapon
            if (_move.Blows.Length == 0) return true;
            return eventData.actionType != ARAnimationEvent.ActionType.AttackRelease && eventData.actionType != ARAnimationEvent.ActionType.AttackRecovery;
        }
        /// To the game one attack hurts a man once with each weapon. Where a hand strikes twice in one move its second blow is a new one.
        static int _begun;
        static void Again()
        {
            if (!Two(_move.Set) && !Grip.Both(_move.Set) && !Art.Is(_move)) return;
            for (int i = 0; i < _move.Blows.Length && i < 30; i++)
            {
                if ((_begun & (1 << i)) != 0 || _f < _move.Blows[i].From - 0.5f) continue; _begun |= 1 << i;
                for (int j = 0; j < i; j++) if ((_move.Blows[j].Hand & _move.Blows[i].Hand) != 0) { Hero.Current.CharacterDealingDamage?.OnAttackBegun(); break; }
            }
        }
        // The game remembers which thing has struck whom in one attack, and two of the same kind are one thing to it: the second of two like
        // maces would never count. With a weapon in each hand it is remembered for each hand.
        static int _hand; static readonly HashSet<long> Struck = new HashSet<long>(); static string _pair;
        static bool ByHand(CharacterDealingDamage who) { return !Off && Playing && _hand != 0 && Two(_move.Set) && Hero.Current != null && who == Hero.Current.CharacterDealingDamage; }
        static long Key(Awaken.TG.Main.Character.HealthElement whom) { return ((long)System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(whom) << 2) | (long)_hand; }
        internal static bool AlreadyPrefix(CharacterDealingDamage __instance, Awaken.TG.Main.Character.HealthElement healthElement, ref bool __result)
        {
            if (!ByHand(__instance)) return true; __result = Struck.Contains(Key(healthElement)); return false;
        }
        internal static void StruckPostfix(CharacterDealingDamage __instance, Awaken.TG.Main.Character.HealthElement healthElement)
        {
            if (!ByHand(__instance)) return; Struck.Add(Key(healthElement)); var hero = Hero.Current; Trace.Note("hand", _move.Name, _hand == 1 ? "right" : "left", _f.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
            string pair = hero.MainHandItem == hero.OffHandItem ? "one item in both hands" : "two items"; if (pair != _pair) { _pair = pair; Plugin.Log.LogInfo("A weapon in each hand: " + pair); }
        }
        internal static void AnewPostfix(CharacterDealingDamage __instance) { if (Hero.Current != null && __instance == Hero.Current.CharacterDealingDamage) Struck.Clear(); }
        static void Strike(MeleeFSM fsm)
        {
            if (_move.Blows.Length == 0 || _hold || Hero.Current.IsInHitStop) return;
            if (!_struck && _f >= _move.HitFrom) { _struck = true; Send(_strike); }
            if (_struck && !_done && _f >= _move.HitTo + 1) { _done = true; Send(_finish); }
        }
        static void Send(ARAnimationEventData data) { _ours = true; try { Awaken.TG.Main.Heroes.Animations.HeroWeaponEvents.Current.TriggerAnimancerEvent(data); } finally { _ours = false; } }
        static readonly Dictionary<CharacterWeapon, int> Swept = new Dictionary<CharacterWeapon, int>();
        /// Lets a hand's weapon hurt only while that hand is striking.
        internal static bool SweepPrefix(CharacterWeapon __instance, float deltaTime)
        {
            if (Pair.Inner) return true;
            if (__instance.Owner == Hero.Current) _hand = 0;
            if (Off || !Playing || _move.Blows.Length == 0 || __instance.Owner != Hero.Current) return true;
            if (Pair.Big(_move.Set)) return SweepBoth(__instance, deltaTime);
            // To the game a two-handed weapon is in both hands, so it is the off hand's weapon as well: it strikes as the right hand's all the same.
            int hand = __instance is CharacterFist fist ? fist.OffHand ? 2 : 1 : __instance == Hero.Current.OffHandWeapon && (Two(_move.Set) || __instance != Hero.Current.MainHandWeapon) ? 2 : 1; bool live = false;
            foreach (var b in _move.Blows) if ((b.Hand & hand) != 0 && _f >= b.From - 0.5f && _f <= b.To + 1) live = true;
            if (!live) return false; _hand = hand;
            if (!Swept.TryGetValue(__instance, out int last) || Time.frameCount - last > 1) { if (Swept.Count > 8) Swept.Clear(); From(__instance); }
            Swept[__instance] = Time.frameCount; return true;
        }
        /// One weapon of the game's stands for both hands: the left one's blow first, then its own.
        static bool SweepBoth(CharacterWeapon weapon, float dt)
        {
            bool left = false, right = false;
            foreach (var b in _move.Blows) if (_f >= b.From - 0.5f && _f <= b.To + 1) { if ((b.Hand & 2) != 0) left = true; if ((b.Hand & 1) != 0) right = true; }
            if (left) { _hand = 2; try { Pair.Left(weapon, dt, LastPos, LastFwd, LastRot); } catch (Exception e) { Pair.Broken(e); } }
            _hand = 1; if (!right) return false;
            if (!Swept.TryGetValue(weapon, out int last) || Time.frameCount - last > 1) { if (Swept.Count > 8) Swept.Clear(); From(weapon); }
            Swept[weapon] = Time.frameCount; return true;
        }
        static void From(CharacterWeapon weapon)
        {
            var pivot = weapon.ColliderPivot;
            if (pivot) { LastPos.SetValue(weapon, pivot.position); LastFwd.SetValue(weapon, pivot.forward); LastRot.SetValue(weapon, pivot.rotation); }
        }
        internal static bool FinisherPrefix(ref bool __result) { if (Plugin.Finishers.Value) return true; __result = false; return false; }
        static float _freeze, _frozeAt = -10; const float Freeze = 0.08f;      // ELDEN RING's own, for every weapon
        /// When a blow lands the game ends the swing there and drops the hero back to standing. ELDEN RING holds it for a
        /// moment and lets it carry through. A blow against a wall still stops, as the game has it.
        internal static bool HitStopPrefix(MeleeFSM __instance, Awaken.TG.Main.Utility.Animations.HitStops.HitStopData hitStopData)
        {
            if (Off || !Plugin.FollowThrough.Value || !Playing || _roll || _state == null || _state.ParentModel != __instance || hitStopData == null || hitStopData == Hero.Current.Data.environmentHitStopsData) return true;
            if (Time.time - _frozeAt < 0.12f) return false;      // several enemies in one blow: one stop
            _frozeAt = Time.time; _freeze = Freeze; Landed = true; Trace.Note("landed", _move.Name, _f.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture), "");
            Hero.Current.Trigger(CameraShakesFSM.Events.ShakeHeroCamera, hitStopData.CameraShakeType); return false;
        }
        internal static bool Wanted(MeleeFSM fsm) { return !Off && Library.Ready && Plugin.Animations.Value && Hero.TppActive && Swing.IsPilot(fsm); }

        // --- Rolls and the backstep. No attack state stands behind these: the hero's own movement drives them.
        const float Straighten = 21f, StraightenOver = 12f;      // frames in which a roll turns back to where the hero looks
        static bool _roll, _lunging; static MeleeFSM _melee; static float _dt, _air, _turn, _lookYaw; static Quaternion _heading = Quaternion.identity;
        internal static FieldInfo DashCooldown;
        internal static bool Rolling { get { return _roll && Playing; } }
        internal static bool RollWanted { get { return !Off && Library.Ready && Plugin.Animations.Value && Plugin.Rolls.Value && Hero.TppActive; } }

        internal static void DashPrefix(HumanoidMovementBase __instance, ref Vector2 dashInputVector)
        {
            _lunging = (bool)Hooks.InDashAttack.GetValue(__instance);
            if (!_lunging && Facing.RelativeInput(out var dir)) dashInputVector = dir;
        }
        internal static float RollYaw { get; private set; }
        /// How readily the hero still turns in the middle of a move: before the blow, not during it.
        internal static float Turning { get { if (!Playing) return 0.4f; return _hold || (Art.Is(_move) && _f < _move.ChargeTo) ? 0.35f : _f < _move.HitFrom * 0.75f ? 0.75f : _f >= _move.Chain ? 0.4f : 0f; } }
        internal static void DashPostfix(Vector2 dashInputVector)
        {
            if (_lunging || !RollWanted) return;
            try { StartRoll(dashInputVector); } catch (Exception e) { Off = true; _move = null; Plugin.Log.LogError("Animations: OFF. " + e); }
        }
        /// The camera's own dash sway belongs to the game's dash, not to a roll.
        internal static bool DashCameraPrefix() { return _lunging || !RollWanted; }

        static void StartRoll(Vector2 dir)
        {
            var hero = Hero.Current; var body = hero?.VHeroController; if (!body || !Find()) return;
            string name; float clip, angle = Mathf.Atan2(dir.x, dir.y) * Mathf.Rad2Deg;
            bool still = body.Input.MoveInput.magnitude < 0.4f; if (still && Ground.Rising) { still = false; angle = 180; }      // from the ground there is no stepping back: he rolls away
            if (still) { name = "Backstep"; clip = angle = 180; }
            else
            {
                string side; float a = Mathf.Abs(angle);
                if (a < 60 || Facing.Free) { side = "Front"; clip = 0; } else if (a > 120) { side = "Back"; clip = 180; } else if (angle < 0) { side = "Left"; clip = -90; } else { side = "Right"; clip = 90; }
                name = "Roll(" + Load(hero) + ", " + side + ")"; if (hero.IsCrouching && Plugin.Crouch.Value) name = "Crouch" + name;
            }
            string feet = Art.Stepping(); if (feet != null) name = feet + "(" + (still ? "Back" : Mathf.Abs(clip) > 120 ? "Back" : clip < 0 ? "Left" : clip > 0 ? "Right" : "Front") + ")";
            // Drop a charge, a swing or a raised guard first, or it would carry on under the roll and cut into it.
            if (_melee != null && !_melee.HasBeenDiscarded && _melee.CurrentAnimatorState != null)
            {
                var doing = _melee.CurrentAnimatorState.GeneralType;
                if (doing == HeroGeneralStateType.HeavyAttack || doing == HeroGeneralStateType.LightAttack || doing == HeroGeneralStateType.Block) _melee.SetCurrentState(HeroStateType.Idle, 0.1f);
            }
            Begin(name, 0, false, null); _roll = true; _air = 0;
            _lookYaw = body.Transform.eulerAngles.y; _turn = Mathf.DeltaAngle(clip, angle); _heading = Quaternion.Euler(0, _lookYaw + _turn, 0); RollYaw = name == "Backstep" ? _lookYaw : _lookYaw + _turn;
            // Safe for as long as in ELDEN RING, plus whatever the hero's own talents add. This only ever lengthens the game's window.
            CharacterInvulnerability.ApplyInvulnerability(hero, new TimeDuration(_move.Safe / Fps + hero.HeroStats.DashIFramesBonus.ModifiedValue, false), DamageNegateType.Dash);
        }
        static string Load(Hero hero)
        {
            var w = hero.TryGetElement<ArmorWeight>()?.ArmorWeightType;
            return w == ItemWeight.Light ? "Light" : w == ItemWeight.Heavy || w == ItemWeight.Overload ? "Heavy" : "Medium";
        }
        /// Once a frame, just before the game moves the hero.
        internal static void RollTick(HumanoidMovementBase movement, float dt)
        {
            if (!_roll || _over || _move == null) return;
            _lastFrame = Time.frameCount; if (dt <= 0) return;
            var body = Hero.Current?.VHeroController; if (!body) return;
            _dt = dt; float before = _f; _f += dt * Fps; Travel(before, dt); Sound.Roll(_move, _f); Steps.Move(_move.Name, before, _f, true);
            _air = body.Grounded ? 0 : _air + dt;
            if (_f >= _move.Dodge) DashCooldown.SetValue(movement, 0f);       // stamina, not a timer, limits rolling
            if (_f >= _move.Total || _air > 0.25f || (_f >= _move.Walk && Moving())) Stop();
        }
        static void Stop() { if (_move == null || _over) return; _over = true; _out = 0; _ended = Time.time; Trace.Move("end", _animator); }

        /// Attack and block wait until the roll allows them; the game itself remembers a press for half a second.
        internal static bool GeneralUpdatePrefix(MeleeFSM __instance) { return !(Rolling && !CanChain) && !Stance.Rooted && !Grip.Busy && !Critical(__instance) && !Skill(__instance) && !Parry(__instance) && !Special(__instance); }
        /// The game takes a tap of block for a parry only while the guard is still coming up. Here a tap is a parry whenever he is free to act.
        static bool Parry(MeleeFSM fsm)
        {
            if (Off || !Keys.ParryAsked || !Crit.Ready || !Wanted(fsm) || (Playing && (_hold || _roll || !CanChain)) || Airborne || !fsm.CanBlock) return false;
            var hero = Hero.Current; var off = hero.OffHandItem; if (off != null && off.IsMagic && !Grip.InBoth(hero)) return false;
            var now = fsm.CurrentAnimatorState; if (now == null || now.Type == HeroStateType.BlockParry || now.Type == HeroStateType.EquipWeapon || now.Type == HeroStateType.UnEquipWeapon) return false;
            Keys.ParryDone(); hero.RemoveElementsOfType<HeroBlock>(); fsm.SetCurrentState(HeroStateType.BlockParry, 0.1f, null); return true;
        }
        internal static bool BackStabPrefix(MeleeFSM __instance) { return !Critical(__instance); }
        /// Attack with an enemy open to it. A parry that has met its blow leads straight on.
        static bool Critical(MeleeFSM fsm)
        {
            if (Off || !Wanted(fsm) || (Playing && !CanChain && !(Crit.IsParry(_move) && Crit.Met)) || fsm.ParentModel.CharacterStats.Stamina.ModifiedValue <= 0 || !WantsLight(fsm)) return false;
            string name; try { name = Crit.Find(fsm); } catch (Exception e) { Crit.Fail(e); return false; }
            if (name == null) return false;
            _special = name; _specialAt = Time.time; ChargeTime?.SetValue(fsm, 0f); fsm.HeavyAttackIndex = -1; fsm.ParentModel.RemoveElementsOfType<HeroBlock>();
            fsm.SetCurrentState(HeroStateType.HeavyAttackEnd, null, null); return true;
        }
        internal static void CanJumpPostfix(ref bool __result) { if (__result && (Stance.Rooted || (Plugin.Commit.Value && Playing && !CanDodge))) __result = false; }

        // --- The game entered an attack state -----------------------------
        internal static void Entered(HeroAnimatorState state)
        {
            Art.Seen(state.Type); Stance.Seen(state.ParentModel, state.Type); bool fromRoll = Rolling; string rolled = fromRoll ? _move.Name : "";
            if (fromRoll && EndsRoll(state)) Stop();
            var fsm = state.ParentModel as MeleeFSM; if (fsm != null) _melee = fsm;
            if (fsm == null || !Wanted(fsm)) return;
            string name, set = SetOf(fsm); float start = 0; bool hold = false;
            if (state.Type == HeroStateType.BlockImpact) _guarded = Time.time;
            string special = Time.time - _specialAt < 0.5f ? _special : null; bool air = Airborne;
            bool recent = Playing || Time.time - _ended < 0.35f;
            switch (state.Type)
            {
                case HeroStateType.BlockParry: Keys.ParryDone(); name = Crit.ParryMove(); if (name == null) return; set = ""; _afterSpecial = true; break;
                case HeroStateType.LightAttackInitial:
                case HeroStateType.LightAttackFirst:
                case HeroStateType.LightAttackSecond:
                    if (air) { name = "JumpLight"; _afterSpecial = true; break; }
                    if (!fromRoll && !recent && Hero.Current.IsCrouching) { name = "RollAttack"; _afterSpecial = true; break; }      // out of a crouch: the low blow
                    if (fromRoll) { name = rolled == "Backstep" ? "BackstepAttack" : "RollAttack"; _afterSpecial = true; break; }
                    _light = !recent ? 0 : _afterSpecial ? 1 : (_light + 1) % Library.Lights(set); _afterSpecial = false; name = "Light" + (_light + 1); break;
                case HeroStateType.LightAttackForward: name = air ? "JumpLight" : "RunLight"; _afterSpecial = true; break;
                case HeroStateType.HeavyAttackStart: name = fsm.HeavyAttackIndex == 2 ? "Heavy2Charge" : "Heavy1Charge"; hold = true; _afterSpecial = true; break;
                case HeroStateType.HeavyAttackWait: if (_move != null && _hold) { _state = state; _lastFrame = Time.frameCount; } return;
                case HeroStateType.HeavyAttackEnd:
                    if (special != null) { _special = null; name = special; _afterSpecial = true; if (name.StartsWith(Art.Set)) { set = ""; break; } if (Crit.Is(Library.Moves.TryGetValue(name, out var crit) ? crit : null)) { set = ""; Crit.Begun(); break; } if (name == "RunHeavy") { set = Single(set); start = RunIn; } break; }
                    name = fsm.HeavyAttackIndex == 2 ? "Heavy2Charge" : "Heavy1Charge"; _afterSpecial = true;
                    if (_quick && _move != null && _hold && Library.Moves.ContainsKey(set + name.Substring(0, 6))) { _quick = false; name = name.Substring(0, 6); break; }      // let go early: the quick heavy
                    _quick = false;
                    if (_move != null && _hold && _move.Name == set + name) { _hold = false; _over = false; _from = _f; _state = state; Clock(state); _lastFrame = Time.frameCount; return; }
                    start = Library.Moves[set + name].ChargeFrom; break;
                default: return;
            }
            if (!Find()) return;
            Begin(set + name, start, hold, state); _inAir = name == "JumpLight" || name == "JumpHeavy"; Clock(state);
        }
        static void Begin(string name, float start, bool hold, HeroAnimatorState state)
        {
            for (int i = 0; i < _bones.Length; i++) _start[i] = _bones[i].localRotation;
            _startHips = _bones[0].localPosition; _startHeld = _bones[Slot].localPosition;
            _move = Library.Moves[name]; _f = _from = start; _hold = hold; _over = _roll = _inAir = false; _in = 0; _out = 0; _state = state; _lastFrame = Time.frameCount; _struck = _done = false; _freeze = 0; Landed = _missed = false; _begun = 0; Sound.Start(_move, false);
            Trace.Move(name, _animator);
        }
        /// Anything the arms or legs start for themselves takes over from a roll.
        static bool EndsRoll(HeroAnimatorState state)
        {
            if (state.ParentModel is LegsFSM) return state.Type == HeroStateType.LegsJumpStart || state.Type == HeroStateType.LegsSlide;
            if (state.ParentModel is CameraShakesFSM) return false;
            if (state.Type == HeroStateType.EquipWeapon && Ground.Rising) return false;      // the weapon the game hid while he was down
            return state.GeneralType != HeroGeneralStateType.General && state.GeneralType != HeroGeneralStateType.UnEquip && state.Type != HeroStateType.None;
        }

        /// When the game's own clip hits and recovers, from the events placed in it.
        static void Clock(HeroAnimatorState state)
        {
            var clip = state.CurrentState?.Clip; _length = clip ? clip.length : 1f; _release = _recovery = -1;
            var type = state.Type == HeroStateType.HeavyAttackEnd ? Awaken.TG.Main.Fights.DamageInfo.AttackType.Heavy : Awaken.TG.Main.Fights.DamageInfo.AttackType.Normal; bool strike = false, finish = false;
            if (clip)
                foreach (var e in clip.events)
                    if (e.objectReferenceParameter is ARAnimationEvent a)
                    {
                        var data = a.CreateData(); var kind = data.actionType;
                        if (kind == ARAnimationEvent.ActionType.AttackRelease && _release < 0) { _release = e.time; _strike = data; strike = true; }
                        if (kind == ARAnimationEvent.ActionType.AttackRecovery && _recovery < 0) { _recovery = e.time; _finish = data; finish = true; }
                    }
            if (!strike) _strike = new ARAnimationEventData(ARAnimationEvent.ActionType.AttackRelease, WeaponRestriction.None, type, false, 0, new Awaken.TG.Main.Utility.RichEnums.RichEnumReference[] { new Awaken.TG.Main.Utility.RichEnums.RichEnumReference(Awaken.TG.Main.Utility.Audio.ItemAudioType.MeleeSwing) });
            if (!finish) _finish = new ARAnimationEventData(ARAnimationEvent.ActionType.AttackRecovery, WeaponRestriction.None, type, true, 0, new Awaken.TG.Main.Utility.RichEnums.RichEnumReference[0]);
            if (_release <= 0) _release = _length * 0.2f;
            if (_recovery <= _release) _recovery = Mathf.Min(_release + _length * 0.1f, _length * 0.95f);
        }

        /// The game clip's time that belongs to frame `f` of the move.
        static float GameTime(float f)
        {
            float end = Mathf.Min(_move.Total, _move.Frames - 1), chain = Mathf.Max(_move.HitTo, Mathf.Min(_move.Chain, _move.HitTo + 1));
            if (f <= _move.HitFrom) return _release * Mathf.InverseLerp(_from, _move.HitFrom, f);
            if (f <= chain) return Mathf.Lerp(_release, _recovery, Mathf.InverseLerp(_move.HitFrom, chain, f));
            return Mathf.Lerp(_recovery, _length, Mathf.InverseLerp(chain, end, f));
        }

        // --- Once a frame, from the attack state's own update ---------------
        internal static void Advance(HeroAnimatorState state, float dt, float speed)
        {
            if (_move == null || _over || state != _state) return;
            _lastFrame = Time.frameCount;
            if (dt <= 0) return;
            float whole = dt;
            if (_freeze > 0) { float still = Mathf.Min(_freeze, dt); _freeze -= still; dt -= still; if (dt <= 0.0001f) { if (state.CurrentState != null) state.CurrentState.Speed = 0; return; } }
            float before = _f; _f += dt * Fps * speed; var playing = _move;
            if (state.ParentModel is MeleeFSM mine && mine.CurrentAnimatorState == state) { if (Skill(mine)) { _lastFrame = Time.frameCount; return; } Round(mine, ref before); if (_move != playing) return; }
            if (_hold) _f = Mathf.Min(_f, _move.ChargeTo - 1);
            if (_inAir) { if (Hero.Current.VHeroController.Grounded && _f > 2) Land(); }
            else if (Crit.On) StepBy(Vector3.zero);      // he stands where he is
            else Travel(before, dt);
            Steps.Move(_move.Name, before, _f, false);
            try { Crit.Tick(_move, _f); } catch (Exception e) { Crit.Fail(e); }
            Sound.Cross(_move, before, _f); Art.Cross(_move, before, _f);
            if (_hold) { LetGo(state); return; }
            Sound.Swing(_move, _f);
            Again(); Strike(state.ParentModel as MeleeFSM); Missed();
            var clip = state.CurrentState;
            if (clip != null) clip.Speed = Mathf.Clamp((Mathf.Min(GameTime(_f), _inAir && Airborne ? _length * 0.8f : float.MaxValue) - clip.Time) / whole, 0f, 20f);      // a falling blow is held until the ground
            if (_f >= _move.Walk && Moving()) state.ParentModel.SetCurrentState(HeroStateType.Idle, 0.15f);
        }
        /// Whether this swing has met anyone, and a note of where the locked enemy stood if it has not.
        internal static bool Landed { get; private set; }
        internal static bool OneBlow { get { return !Off && Playing && !_roll && !_over && _move.HitFrom > 0 && (_move.Blows.Length == 0 || _move.Set != "FS/"); } }
        /// Whether this weapon may hurt in this frame.
        internal static bool Live(CharacterWeapon weapon) { return Pair.Inner || _move.Blows.Length == 0 || (Swept.TryGetValue(weapon, out int at) && at == Time.frameCount); }
        internal static bool Striking { get { return !Off && Playing && !_roll && _move.HitFrom > 0; } }
        static bool _missed;
        static void Missed()
        {
            if (_missed || Landed || _move.HitFrom <= 0 || _f < _move.HitTo + 3) return; _missed = true;
            var npc = Lock.Target; var body = Hero.Current?.VHeroController; if (npc == null || npc.HasBeenDiscarded || !body) return;
            var to = body.Transform.InverseTransformDirection(npc.Coords - body.Transform.position); var c = System.Globalization.CultureInfo.InvariantCulture;
            Trace.Note("missed", _move.Name, new Vector2(to.x, to.z).magnitude.ToString("0.00", c), (Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg).ToString("0", c));
        }
        static bool _quick; internal static FieldInfo ChargeTime;
        /// The game winds every heavy attack up for most of a second and then holds it as long as the button is down.
        /// In ELDEN RING a tap is a quicker heavy at once, and a full charge comes down by itself.
        static void LetGo(HeroAnimatorState state)
        {
            if (!Plugin.QuickHeavy.Value || !(state.ParentModel is MeleeFSM fsm) || fsm.CurrentAnimatorState != state) return;
            bool full = _f >= _move.ChargeTo - 1.01f; if (!full && (_f < _move.ChargeFrom || Keys.Charging(fsm))) return;
            _quick = !full; ChargeTime.SetValue(fsm, full ? 3f : 0f);      // three seconds is what the game calls a full charge
            Trace.Note("heavy", full ? "full charge" : "let go", _f.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture), "");
            fsm.SetCurrentState(HeroStateType.HeavyAttackEnd, null, null); _lastFrame = Time.frameCount;
        }
        /// Touching down mid-swing finishes the swing on the ground; after it, a short recovery.
        static void Land()
        {
            bool heard = Sound.Heard, early = _f < _move.HitTo && !_done, struck = early && _struck; string name = _move.Name + (early ? "Land" : "LandShort"); float at = early ? _f : 0; var state = _state; var swinging = _swinging;
            if (!early && _struck && !_done && _move.Blows.Length > 0) Send(_finish);
            Begin(name, at, false, state); _from = 0; _swinging = swinging; _struck = struck; Sound.Start(_move, heard);
        }
        static bool _inAir; static string _special; static float _specialAt = -10, _guarded = -10;
        internal static bool AirAttack { get { return Playing && _inAir; } }
        internal static bool Airborne
        {
            get
            {
                var legs = Stance.Legs; if (legs == null || legs.HasBeenDiscarded || legs.CurrentAnimatorState == null) return false;
                var t = legs.CurrentAnimatorState.Type; var body = Hero.Current?.VHeroController;
                return body && !body.Grounded && (t == HeroStateType.LegsJumpStart || t == HeroStateType.LegsJumpLoop);
            }
        }
        internal static Func<MeleeFSM, bool> WantsLight, CanHeavy;
        const float CounterFrom = 8 / Fps, CounterTo = 1f;
        static float _sprinted = -10; const float RunIn = 4;      // he is running already: the clip's first steps are left out
        /// Two weapons have no running heavy of their own; the right hand's is used.
        static string Single(string set) { switch (set) { case "PS/": return ""; case "PA/": return "AX/"; case "PC/": return "CL/"; case "PD/": return "DG/"; case "BG/": return "G1/"; case "BC/": return "C1/"; case "BA/": return "A1/"; case "BH/": return "H1/"; default: return set; } }
        /// Attack straight after a blocked blow is a guard counter; holding attack in the air is the heavy jump attack.
        static bool Special(MeleeFSM fsm)
        {
            if (Off || !Plugin.Extra.Value || !Wanted(fsm) || fsm.ParentModel.CharacterStats.Stamina.ModifiedValue <= 0 || !CanHeavy(fsm)) return false;
            if (Hero.Current.MovementSystem is HumanoidMovementBase legs && legs.IsSprinting && Moving()) _sprinted = Time.time;
            float since = Time.time - _guarded; string name = null;
            if (since >= CounterFrom && since <= CounterTo && (WantsLight(fsm) || Keys.PowerPressed)) { name = "GuardCounter"; _guarded = -10; fsm.ParentModel.RemoveElementsOfType<HeroBlock>(); }
            else if (Airborne && !Playing && Trace.LongHeld(fsm)) name = "JumpHeavy";
            else if (Plugin.RunHeavy.Value && !Airborne && !Playing && Time.time - _sprinted < 0.2f && Keys.Power && Moving() && fsm.CurrentAnimatorState != null && fsm.CurrentAnimatorState.CanPerformNewAction && Library.Moves.ContainsKey(Single(SetOf(fsm)) + "RunHeavy"))
            {
                // Out of a sprint there is no winding up: the blow comes out of the run itself.
                name = "RunHeavy"; _sprinted = -10; ChargeTime?.SetValue(fsm, 0f); fsm.HeavyAttackIndex = -1; fsm.ParentModel.RemoveElementsOfType<HeroBlock>();
            }
            if (name == null) return false;
            _special = name; _specialAt = Time.time; fsm.SetCurrentState(HeroStateType.HeavyAttackEnd, null, null); return true;
        }
        // --- Weapon skills ---
        const float StrollSpeed = 1.7f; static float _stroll; static int _spine = -1; static bool[] _legs;
        /// A skill that goes on for as long as the button is held leaves the feet free: he walks on while he swings.
        internal static bool Strolling { get { return Playing && Art.Is(_move) && _move.ChargeTo > 0 && (_move.Name.EndsWith("Strikes") || Art.Waiting(_move)) && _f > 8 && _f < _move.ChargeTo; } }
        /// The legs of the walk under the arms and back of the move. The back keeps its line however the hips turn.
        static void Legs(float k)
        {
            if (_legs == null || _legs.Length != _bones.Length) { _legs = Array.ConvertAll(Library.Bones, b => b.Contains("UpLeg")); _spine = Array.IndexOf(Library.Bones, "Root/Hips/Spine"); }
            if (_spine < 0) return; var back = _bones[0].localRotation * _bones[_spine].localRotation;
            for (int i = 0; i < _bones.Length; i++) if (i == 0 || _legs[i]) _bones[i].localRotation = Quaternion.Slerp(_bones[i].localRotation, Stance.Now[i], k);
            _bones[_spine].localRotation = Quaternion.Inverse(_bones[0].localRotation) * back;
        }
        /// The skill button: at once from standing or guarding, else as soon as the move before it lets go.
        static bool Skill(MeleeFSM fsm)
        {
            if (Off || !Art.Asked || !Art.Wanted || !Wanted(fsm) || Airborne || Stance.Rooted || Grip.Busy || (Playing && (_hold || !CanChain))) return false;
            var hero = fsm.ParentModel; if (hero.CharacterStats.Stamina.ModifiedValue <= 0 || !CanHeavy(fsm)) return false;
            var now = fsm.CurrentAnimatorState; if (now == null || now.Type == HeroStateType.EquipWeapon || now.Type == HeroStateType.UnEquipWeapon) return false;
            string set = SetOf(fsm); if (set == null) return false;
            string name; try { name = Art.Take(set, Now); } catch (Exception e) { Art.Fail(e); return false; }
            if (name == null) return false; Perform(fsm, name); return true;
        }
        static void Perform(MeleeFSM fsm, string name)
        {
            ChargeTime?.SetValue(fsm, 0f); fsm.HeavyAttackIndex = -1; fsm.ParentModel.RemoveElementsOfType<HeroBlock>();
            var now = fsm.CurrentAnimatorState;
            if (now.Type != HeroStateType.HeavyAttackEnd) { _special = name; _specialAt = Time.time; fsm.SetCurrentState(HeroStateType.HeavyAttackEnd, null, null); return; }
            // The game's heavy attack is under way already and is not begun twice: the next move goes on within it.
            if (_move != null && _state == now && _struck && !_done && _move.Blows.Length > 0) Send(_finish);
            if (!Find()) return; Hero.Current.CharacterDealingDamage?.OnAttackBegun(); Begin(name, 0, false, now); _afterSpecial = true; Clock(now);
            Hero.Current.Stamina.DecreaseBy(8, null);
        }
        /// A skill that goes round: at either end of the round he goes on with another, or with the ending.
        static void Round(MeleeFSM fsm, ref float before)
        {
            if (!Art.Is(_move) || _move.ChargeTo <= 0) return; float a = _move.ChargeFrom, b = _move.ChargeTo;
            if (Art.Waiting(_move) && _f > 6 && _f < b)
            {
                string blow = Art.Ending(_move, WantsLight(fsm), Keys.PowerPressed); if (blow != null) { Keys.PowerDone(); Perform(fsm, blow); before = _f; return; }
                if (_f >= a && !Art.Held) { _f = before = b; return; }      // let go: he lowers the blade
            }
            bool first = before < a && _f >= a, last = before < b && _f >= b; if (!first && !last) return;
            string end = Art.Ending(_move, WantsLight(fsm), Keys.PowerPressed); if (end != null) { Keys.PowerDone(); Perform(fsm, end); before = _f; return; }
            bool more = Art.Again(_move); if (more == first) { if (more) Hero.Current.CharacterDealingDamage?.OnAttackBegun(); return; }
            float over = _f - (first ? a : b); _f = (more ? a : b) + over; before = more ? a : b;
            for (int i = 0; i < _move.Blows.Length && i < 30; i++) if (_move.Blows[i].From >= a && _move.Blows[i].From < b) { if (more) _begun &= ~(1 << i); else _begun |= 1 << i; Sound.Mark(i, !more); }
            Hero.Current.CharacterDealingDamage?.OnAttackBegun();
        }
        internal static bool BowUpdatePrefix() { return !(Rolling && !CanChain); }
        internal static bool BlockUpdatePrefix(MeleeFSM __instance) { return !Critical(__instance) && !Skill(__instance) && !Parry(__instance) && !Special(__instance); }
        internal static bool Moving() { var input = Hero.Current?.VHeroController?.Input; return input != null && input.MoveInput.magnitude > 0.3f; }

        static Vector3 _step; static int _stepTaken = -10;
        static void StepBy(Vector3 way) { if (Time.frameCount - _stepTaken > 2) _step = Vector3.zero; _step += way; }
        static void Travel(float before, float dt)
        {
            if (!Plugin.Lunge.Value && !_roll) return;
            var hero = Hero.Current?.VHeroController; if (!hero) return;
            var d = _move.TravelAt(_f) - _move.TravelAt(before); var t = hero.Transform; float scale = _animator ? _animator.transform.lossyScale.y : 1f;
            if (!_roll && d.y > 0 && Art.Is(_move) && Art.Reached(t)) d.y = 0;      // up against an enemy he does not leap past him
            if (Time.frameCount - _stepTaken > 2) _step = Vector3.zero;     // nothing was walking (a dodge, a fall): do not save it up
            _step += (_roll ? _heading * new Vector3(d.x, 0, d.y) : t.right * d.x + t.forward * d.y) * (_roll ? scale : scale * Plugin.LungeScale.Value);
        }
        /// On the ground, a move decides the hero's whole speed. The game begins each frame from the speed
        /// the hero really had, so anything merely added would be added again every frame and snowball.
        internal static void WalkPostfix(ref Vector3 velocity, float deltaTime)
        {
            _stepTaken = Time.frameCount;
            if ((Stance.Rooted || Stance.Settling) && !Playing) { velocity *= Mathf.Exp(-14 * deltaTime); _step = Vector3.zero; return; }
            if (!Playing || Off || (!Plugin.Lunge.Value && !_roll && !Crit.On) || deltaTime <= 0) { _step = Vector3.zero; return; }
            if (Strolling && Moving())
            {
                var body = Hero.Current.VHeroController; var t = body.Transform; Vector2 way; if (!Facing.RelativeInput(out way)) way = body.Input.MoveInput; way = way.normalized * Mathf.Clamp01(body.Input.MoveInput.magnitude);
                velocity = (t.right * way.x + t.forward * way.y) * (StrollSpeed * Smooth(Mathf.Max(_stroll, 0.2f)) * (_animator ? _animator.transform.lossyScale.y : 1f)); _step = Vector3.zero; return;
            }
            velocity = _step / deltaTime; _step = Vector3.zero;
        }
        /// While the game counts the hero as dashing it moves him in a straight line; the roll has its own.
        internal static void LinearPostfix(HumanoidMovementBase __instance, ref Vector3 velocity) { if (Rolling && (bool)Hooks.IsDashing.GetValue(__instance)) WalkPostfix(ref velocity, _dt); }
        /// A step or a bump mid-roll does not break it.
        internal static void AirPostfix(ref Vector3 velocity, float deltaTime) { if (Rolling) WalkPostfix(ref velocity, deltaTime); }
        /// The step of one attack must not make the next count as a running attack.
        internal static void ForwardPostfix(ref bool __result) { if (Playing) __result = false; }

        static int LeftHand = -1, RightHand = -1; static bool _streamed;
        // --- After the game has posed the hero, before anything draws or reads it
        internal static void Apply()
        {
            if (_applied == Time.frameCount) return; _applied = Time.frameCount;
            if (Off || !Library.Ready) return;
            try
            {
                try { Grip.Tick(Hero.TppActive ? Hero.Current : null, _melee != null && !_melee.HasBeenDiscarded && _melee.IsLayerActive ? _melee : Stance.Melee, Time.deltaTime); } catch (Exception e) { Plugin.Grips.Value = false; Plugin.Log.LogError("Grips: OFF. " + e); }
                Ground.Tick(Time.deltaTime);
                if (Death.Playing) { _move = null; Death.Draw(); return; }
                var hero = Hero.Current; var body = hero?.VHeroController;
                // The hero's own clock: in a killing blow the world all but stops while he goes on, and a stance fading by the world's clock would stand over it.
                float dt = Time.deltaTime; if (dt > 0 && hero != null) dt = Awaken.TG.Main.Timing.ARTime.ARTimeUtils.GetDeltaTime(hero);
                if (dt <= 0 && _move != null && !_over) _lastFrame = Time.frameCount;      // paused, not over
                if (_move != null && !Playing) Stop();
                if (_over) { _out += dt; if (!_hold) _f += dt * Fps; }
                if (_move != null && _out >= BlendOut) { _move = null; _swinging = null; }
                if (!body || !Hero.TppActive || !Find()) { _move = null; _swinging = null; return; }
                bool stand = Stance.Update(hero, new VHero { Rotation = body.Transform.rotation, Velocity = body.HorizontalVelocity, Scale = _animator.transform.lossyScale.y }, dt, Playing && !Strolling);
                _stroll = Mathf.MoveTowards(_stroll, stand && Strolling && Moving() ? 1 : 0, dt / 0.15f); if (_move == null) _stroll = 0;
                if (_move == null && !stand) return;

                // From the bottom up: the game's pose, the stance, the move.
                float w = stand ? Stance.Weight : 0f, enter = 1, show = 0, t = 0; int a = 0, b = 0, n = _bones.Length;
                if (_move != null)
                {
                    _in += dt; if (_roll) Look();
                    enter = Smooth(_in / BlendIn); show = _over ? 1f - Smooth(_out / BlendOut) : 1f;
                    t = _f; a = _move.Index(ref t); b = Math.Min(a + 1, _move.Frames - 1);
                }
                float flow = stand && _move == null ? Cast.Flow(dt, out bool leftFlow) * w : Cast.Flow(dt, out leftFlow) * 0; if (LeftHand < 0) LeftHand = Array.FindIndex(Library.Bones, p => p.EndsWith("/LeftHand")); if (RightHand < 0) RightHand = Array.FindIndex(Library.Bones, p => p.EndsWith("/RightHand"));
                int streaming = leftFlow ? LeftHand : RightHand; var turned = flow > 0 && streaming >= 0 ? _bones[streaming].rotation : Quaternion.identity;
                // The arrow in the right hand keeps the line it has to the bow in the game's own pose.
                float nocked = stand && _move == null && _left && Slot >= 0 ? Stance.Nocked * w : 0; var line = nocked > 0 ? Quaternion.Inverse(_left.rotation) * _bones[Slot].rotation : Quaternion.identity;
                for (int i = 0; i < n; i++)
                {
                    var under = _bones[i].localRotation;
                    if (w > 0f && !(i == Slot && Stance.OwnGrip) && !(i == LeftSlot && !Stance.TwoBlades)) under = w < 1f ? Quaternion.Slerp(under, Stance.Now[i], w) : Stance.Now[i];
                    if (_move != null)
                    {
                        bool grip = (i == Slot && (_roll || _move.Set == "FS/")) || (i == LeftSlot && (_roll || !Two(_move.Set)));      // any weapon can roll, so its grip stays as it was
                        var q = grip ? under : Quaternion.Slerp(_move.Rot[a * n + i], _move.Rot[b * n + i], t);
                        if (i == 0 && _roll) q = Turned() * q;
                        if (enter < 1f) q = Quaternion.Slerp(_start[i], q, enter);
                        under = show < 1f ? Quaternion.Slerp(under, q, show) : q;
                    }
                    _bones[i].localRotation = under;
                }
                var hips = Vector3.Lerp(_bones[0].localPosition, Stance.Hips, w); var walking = hips; float stroll = _stroll > 0 ? Smooth(_stroll) * w : 0;
                if (stroll > 0) Legs(stroll);
                if (_move != null)
                {
                    var h = Vector3.Lerp(_move.Hips[a], _move.Hips[b], t);
                    if (_roll) h = Turned() * h;
                    if (enter < 1f) h = Vector3.Lerp(_startHips, h, enter);
                    hips = Vector3.Lerp(hips, h, show); if (stroll > 0) hips = Vector3.Lerp(hips, walking, stroll);
                }
                _bones[0].localPosition = hips;
                Held(stand && !Stance.OwnGrip ? w : 0, a, b, t, enter, show);
                if (flow > 0 && streaming >= 0)
                {
                    if (!_streamed) { _streamed = true; Trace.Note("cast", "hand turned by", Quaternion.Angle(_bones[streaming].rotation, turned).ToString("0"), ""); }
                    _bones[streaming].rotation = Quaternion.Slerp(_bones[streaming].rotation, turned, flow);
                }
                else _streamed = false;
                if (nocked > 0) _bones[Slot].rotation = Quaternion.Slerp(_bones[Slot].rotation, _left.rotation * line, nocked);
                Grip.Hands(_animator); Grip.Second(_animator, LeftSlot >= 0 ? _bones[LeftSlot] : null, new Vector3(-Palm.x, Palm.y, Palm.z), dt); Rebase();
                if (!_told && _move != null) { _told = true; Plugin.Log.LogInfo("First move drawn: " + _move.Name); }
            }
            catch (Exception e) { Off = true; _move = null; Plugin.Log.LogError("Animations: OFF. " + e); }
        }
        // --- Where a polearm lies in the hand -------------------------------
        // The game's own clips push a polearm to and fro through the hand by moving the bone it hangs from, as much as 0.3. Under our
        // moves it stays in the palm, and slides only where ELDEN RING lets it slide.
        static readonly Vector3 Palm = new Vector3(0.019f, 0.0901f, 0.0282f);
        static readonly Dictionary<string, float[]> Slides = new Dictionary<string, float[]>(); static readonly HashSet<string> Seen = new HashSet<string>();
        /// How far the weapon has slid forward through the right hand.
        internal static float Slid;
        const float Play = 0.035f;
        static bool Pole(string set) { return set == "SP/" || set == "PH/" || set == "E1/" || set == "P1/"; }
        internal static void LoadSlides(string path)
        {
            if (!File.Exists(path)) { Plugin.Log.LogWarning("No slides_tg.txt: polearms do not slide through the hand."); return; }
            foreach (var line in File.ReadAllLines(path)) { var w = line.Split('\t'); if (w.Length == 2) Slides[w[0]] = Array.ConvertAll(w[1].Split(' '), x => int.Parse(x, System.Globalization.CultureInfo.InvariantCulture) / 1000f); }
            Plugin.Log.LogInfo("Polearms: " + Slides.Count + " moves slide through the hand");
        }
        static void Held(float stand, int a, int b, float t, float enter, float show)
        {
            Slid = 0; if (Slot < 0) return; var melee = _melee != null && !_melee.HasBeenDiscarded && _melee.IsLayerActive ? _melee : Stance.Melee;
            bool ours = _move != null && !_roll; string set = ours && _move.Set.Length > 0 && !Crit.Is(_move) && !Art.Is(_move) ? _move.Set : melee != null && !melee.HasBeenDiscarded ? SetOf(melee) : null;
            var bone = _bones[Slot]; var game = bone.localPosition;
            if (ours && !Pole(set) && set != "FS/" && (game - Palm).sqrMagnitude > 0.0025f && Seen.Add(_move.Name)) Trace.Note("slot", _move.Name, (game - Palm).ToString("0.000"), "");
            if (!Pole(set))
            {
                // The game's heavy blows, backstabs and landings do the same to every other weapon, and it hung in the air beside the open hand.
                // A little play is left as the game has it; further than that it does not get from the palm.
                if (!Plugin.HoldWeapons.Value || set == null || set == "FS/") return;
                float k = Mathf.Max(stand, ours ? enter * show : 0); if (k <= 0) return;
                bone.localPosition = Vector3.Lerp(game, Palm + Vector3.ClampMagnitude(game - Palm, Play), k);
                if (LeftSlot < 0 || !Two(set) || Pair.Shown || !_bones[LeftSlot]) return;
                var left = _bones[LeftSlot]; var palm = new Vector3(-Palm.x, Palm.y, Palm.z); var off = left.localPosition - palm;
                if (ours && off.sqrMagnitude > 0.0025f && Seen.Add(_move.Name + " left")) Trace.Note("slot", _move.Name + " left", off.ToString("0.000"), "");
                left.localPosition = Vector3.Lerp(left.localPosition, palm + Vector3.ClampMagnitude(off, Play), k); return;
            }
            if (!Plugin.HoldPolearms.Value) return;
            var at = Vector3.Lerp(game, Palm, stand);
            if (ours)
            {
                var goal = Palm;
                if (Slides.TryGetValue(_move.Name, out var s)) { Slid = Mathf.Min(Mathf.Lerp(s[Math.Min(a, s.Length - 1)], s[Math.Min(b, s.Length - 1)], t), Grip.Spare(Hero.Current.MainHandWeapon)); goal += bone.localRotation * new Vector3(0, Slid, 0); }
                if (enter < 1f) goal = Vector3.Lerp(_startHeld, goal, enter);
                at = show < 1f ? Vector3.Lerp(at, goal, show) : goal; Slid *= enter * show;
            }
            bone.localPosition = at;
        }
        // --- For a death: the bones as they are now, and a clip laid over them
        internal static float Size { get { return _animator ? _animator.transform.lossyScale.y : 1f; } }
        internal static bool Capture()
        {
            if (!Find()) return false;
            for (int i = 0; i < _bones.Length; i++) _start[i] = _bones[i].localRotation;
            _startHips = _bones[0].localPosition; _startHeld = _bones[Slot].localPosition; return true;
        }
        internal static void Lay(Move m, int a, int b, float t, float enter, Vector3 moved, bool slot, bool left)
        {
            int n = _bones.Length;
            for (int i = 0; i < n; i++)
            {
                if (!_bones[i] || (i == Slot && !slot) || (i == LeftSlot && !left)) continue;
                var q = Quaternion.Slerp(m.Rot[a * n + i], m.Rot[b * n + i], t); _bones[i].localRotation = enter < 1f ? Quaternion.Slerp(_start[i], q, enter) : q;
            }
            if (_bones[0]) _bones[0].localPosition = Vector3.Lerp(_startHips, Vector3.Lerp(m.Hips[a], m.Hips[b], t), enter) + moved;
        }
        /// A clip laid over the finished pose.
        internal static void Over(Move m, int a, int b, float t, float w, Quaternion turn, bool slot)
        {
            if (!Find()) return; int n = _bones.Length;
            for (int i = 0; i < n; i++)
            {
                if ((i == Slot && !slot) || i == LeftSlot) continue;
                var q = Quaternion.Slerp(m.Rot[a * n + i], m.Rot[b * n + i], t); if (i == 0) q = turn * q; _bones[i].localRotation = w < 1f ? Quaternion.Slerp(_bones[i].localRotation, q, w) : q;
            }
            _bones[0].localPosition = Vector3.Lerp(_bones[0].localPosition, turn * Vector3.Lerp(m.Hips[a], m.Hips[b], t), w);
        }
        /// A diagonal roll turns the body into it, keeps that course however the camera moves, then straightens.
        static void Look() { float yaw = Hero.Current.VHeroController.Transform.eulerAngles.y; _turn -= Mathf.DeltaAngle(_lookYaw, yaw); _lookYaw = yaw; }
        static Quaternion Turned() { return Quaternion.Euler(0, _turn * (1f - Smooth((_f - Straighten) / StraightenOver)), 0); }
        static float Smooth(float x) { x = Mathf.Clamp01(x); return x * x * (3 - 2 * x); }

        /// The game starts a swing's hit check from where its own clip held the weapon.
        /// Start it from where the weapon really is, or the first check cuts across the gap.
        internal static void WeaponLive(CharacterWeapon weapon) { if (Playing) _swinging = weapon; }
        static void Rebase()
        {
            if (!_swinging) return;
            From(_swinging); _swinging = null;
        }

        static bool Find()
        {
            var a = Hero.Current?.VHeroController?.HeroAnimator;
            if (!a || a == _unfit) return false;
            if (a == _animator && _bones != null && _bones[0]) return true;
            var bones = new Transform[Library.Bones.Length];
            for (int i = 0; i < bones.Length; i++)
                if (!(bones[i] = a.transform.Find(Library.Bones[i]))) { Plugin.Log.LogWarning("This body has no " + Library.Bones[i] + "; its attacks stay the game's own."); _animator = null; _bones = null; _unfit = a; return false; }
            LeftSlot = Array.FindIndex(Library.Bones, p => p.EndsWith("/LeftHandSlot")); Slot = Array.FindIndex(Library.Bones, p => p.EndsWith("/RightHandSlot")); _left = a.transform.Find("Root/Hips/Spine/Spine1/Spine2/LeftShoulder/LeftArm/LeftForeArm/LeftHand/LeftHandSlot"); _animator = a; _bones = bones; _start = new Quaternion[bones.Length]; return true;
        }

        // --- Hooks ----------------------------------------------------------
        /// The body mesh reads the skeleton here, straight after the Animator and well before
        /// LateUpdate. The pose has to be in place before that, or only the sword follows it.
        internal static void BodyReadPrefix() { if (_drawn == Time.frameCount) return; _drawn = Time.frameCount; Apply(); Rest.Draw(); Victim.Draw(); }
        static int _drawn = -1;
        internal static void MeleeUpdatePostfix(MeleeAttackAnimatorState __instance, float deltaTime) { Advance(__instance, deltaTime, __instance.ParentModel.GetAttackSpeed(__instance.Type == HeroStateType.HeavyAttackEnd)); }
        internal static void HeavyStartPostfix(HeavyAttackStart __instance, float deltaTime) { Advance(__instance, deltaTime, __instance.ParentModel.GetAttackSpeed(true)); }
        internal static void HeavyWaitPostfix(HeavyAttackWait __instance, float deltaTime) { Advance(__instance, deltaTime, 1f); }
        internal static void CanActPostfix(MeleeAttackAnimatorState __instance, ref bool __result)
        {
            if (Playing && __instance == _state && !_hold) __result = CanChain && __instance.ParentModel.CanPerformAction;
        }
        internal static void WeaponPostfix(CharacterWeapon __instance) { if (__instance.Owner == Hero.Current) WeaponLive(__instance); }
        /// The running attack brings its own travel, so the game's dash under it is left out.
        internal static bool LungePrefix() { return !(Swing.LastFsm != null && Wanted(Swing.LastFsm) && Plugin.Lunge.Value); }
    }
}

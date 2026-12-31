using System;
using System.Collections.Generic;
using System.Reflection;
using Awaken.TG.Main.AI.Combat.Attachments;
using Awaken.TG.Main.AI.Combat.Behaviours.BaseBehaviours;
using Awaken.TG.Main.AI.Grid;
using Awaken.TG.Main.Animations.FSM.Heroes.Base;
using Awaken.TG.Main.Animations.FSM.Heroes.Machines;
using Awaken.TG.Main.Animations.FSM.Heroes.States.Block;
using Awaken.TG.Main.Cameras.CameraStack;
using Awaken.TG.Main.Character;
using Awaken.TG.Main.Fights.DamageInfo;
using Awaken.TG.Main.Fights.Factions;
using Awaken.TG.Main.Fights.NPCs;
using Awaken.TG.Main.Heroes;
using Awaken.TG.Main.Heroes.Combat;
using Awaken.TG.Main.Heroes.Items;
using Awaken.TG.Main.Heroes.Statuses.Duration;
using Awaken.TG.MVC;
using Awaken.TG.MVC.Events;
using CameraShakeType = Awaken.TG.Main.Animations.FSM.Heroes.Modifiers.CameraShakeType;
using UnityEngine;

namespace ERCombatTG
{
    /// Parries, ripostes and backstabs as in ELDEN RING. What a parry stops, who can be parried or staggered and what a blow
    /// costs are the game's own rules; from ELDEN RING come the moves, their timing, when an enemy lies open, and the sounds.
    internal static class Crit
    {
        const float Fps = 30f, Reach = 2.4f, Behind = 2.1f;
        internal static MethodInfo Interrupt; internal static ConstructorInfo Make; internal static FieldInfo Left, Leaving;

        // --- Parrying ---------------------------------------------------------
        static bool _opened, _met, _swung;
        internal static bool Ready { get { return Plugin.Parries.Value && Hero.TppActive && Library.Moves.ContainsKey("Parry"); } }
        /// A shield is swept across by the left hand, a weapon thrown up by the right.
        internal static string ParryMove()
        {
            if (!Ready) return null; _opened = _met = _swung = false; var hero = Hero.Current; var off = hero.OffHandItem;
            return off != null && off.IsShield && !Grip.InBoth(hero) && Library.Moves.ContainsKey("ParryShield") ? "ParryShield" : "Parry";
        }
        internal static bool IsParry(Move m) { return m != null && (m.Name == "Parry" || m.Name == "ParryShield"); }
        /// A parry that has met its blow may go straight on to the riposte.
        internal static bool Met { get { return _met; } }
        /// The game opens its parry the moment the button is let go, for a twentieth of a second, and only for those who have learnt it.
        internal static bool ParryPrefix() { return !Ready || !IsParry(Driver.Now); }
        static void ParryTick(Move m, float f)
        {
            bool shield = m.Name == "ParryShield"; if (!_swung) { _swung = true; Sound.Critical(shield ? "parry_swing-shield" : "parry_swing-weapon", 0.9f); }
            float from = shield ? 3 : 4; if (_opened || f < from) return; _opened = true; var hero = Hero.Current;
            if (!Plugin.ParryForAll.Value && !hero.Development.CanParry) return;
            hero.RemoveElementsOfType<HeroParry>();
            hero.AddElement((HeroParry)Make.Invoke(new object[] { new TimeDuration(Plugin.ParryWindow.Value + hero.HeroStats.ParryWindowBonus.ModifiedValue, false) }));
        }
        static int _blow = -1; static bool _inside { get { return _blow == Time.frameCount; } }
        internal static void BlowPrefix() { _blow = Time.frameCount; }
        internal static void BlowPostfix() { _blow = -1; }
        /// ELDEN RING's parry does not slow the world down.
        internal static bool SlowPrefix() { return !_inside || Plugin.ParrySlow.Value; }
        internal static bool BlockAudioPrefix(bool isParry) { return !(isParry && _inside && Plugin.CritSounds.Value && Sound.Has("parry")); }
        internal static void ParriedPostfix(NpcElement __instance)
        {
            if (!_inside) return; _met = true; Trace.Note("parried", Name(__instance), Open(__instance) ? "open" : "stands firm", "");
        }
        internal static void MetPostfix(HeroParry __instance, HookResult<HealthElement, Damage> hook) { if (hook.Value.IsParried) { _met = true; Sound.Critical("parry", 1f); } }
        internal static void ParryUpdatePostfix(BlockParry __instance, float deltaTime) { if (IsParry(Driver.Now)) Driver.Advance(__instance, deltaTime, 1f); }
        internal static void ParryActPostfix(BlockParry __instance, ref bool __result) { if (Driver.Playing && IsParry(Driver.Now)) __result = Driver.CanChain; }

        // --- Who lies open ----------------------------------------------------
        static readonly List<NpcElement> Near = new List<NpcElement>();
        static string Name(NpcElement n) { return n.ParentModel?.DisplayName ?? ""; }
        /// Parried, or his guard and balance broken.
        static bool Open(NpcElement n)
        {
            var e = n.EnemyBaseClass; if (e == null) return false;
            var now = e.CurrentBehaviour.Get(); if (now is ParriedBehaviour) return true;
            // Somebody coming round, or only just back on his feet, has closed up again.
            return e.Staggered && !(now is StaggerBehaviour s && (bool)Leaving.GetValue(s)) && !Victim.JustUp(n);
        }
        static NpcElement _npc; static bool _back, _done, _stabbed, _on, _felt; internal static NpcElement Whom { get { return _npc; } } static Vector3 _way; static float _cue, _stab, _final; static int _sound; static string _end; static Item _item;
        internal static bool On { get { return _on && Driver.Playing && Is(Driver.Now); } }
        internal static bool Is(Move m) { return m != null && (m.Name.EndsWith("Riposte") || m.Name.EndsWith("Backstab")); }

        /// Attack with someone open in front of him, or with his back turned: the critical hit to play, or null.
        internal static string Find(MeleeFSM fsm)
        {
            if (!Plugin.Criticals.Value || Driver.Airborne) return null; var hero = Hero.Current; var body = hero.VHeroController; if (!body || !body.Grounded) return null;
            string kind = Kind(Driver.SetOf(fsm)); if (kind == null || !Library.Moves.ContainsKey(kind + "Riposte")) return null;
            Near.Clear(); foreach (var n in World.Services.Get<NpcGrid>().GetNpcsInSphere(hero.Coords, 5f)) Near.Add(n);
            NpcElement best = null; bool back = false; float low = float.MaxValue; var ahead = body.Transform.forward;
            foreach (var n in Near)
            {
                if (n == null || n.HasBeenDiscarded || !n.IsAlive || n.IsDying || n.IsUnconscious || n.IsInRagdoll || !n.IsHostileToHero() || n.EnemyBaseClass == null || Victim.Busy(n)) continue;
                var to = n.Coords - hero.Coords; if (Mathf.Abs(to.y) > 1f) continue; to.y = 0; float far = to.magnitude, wide = Mathf.Max(0, n.Radius - 0.4f); if (far < 0.05f || far > Reach + wide) continue;
                float turn = Vector3.Angle(ahead, to); if (turn > (n == Lock.Target ? 100 : 60)) continue;
                var face = n.ParentTransform ? n.ParentTransform.forward : Awaken.TG.Main.Grounds.GroundedExtension.Forward(n); face.y = 0;
                bool from = Vector3.Angle(face, to) < 50, open = Open(n);
                // From behind only those who can be thrown off balance, and no giants.
                if (from) { if (!Plugin.Backstabs.Value || !n.EnemyBaseClass.CanBeStaggered || n.Height > 3.2f || far > Behind + wide) continue; } else if (!open) continue;
                float score = far + turn / 60 - (n == Lock.Target ? 2 : 0); if (score < low) { low = score; best = n; back = from; }
            }
            Near.Clear(); if (best == null) return null;
            _npc = best; _back = back; _done = _stabbed = false; _on = true; _item = fsm.StatsItem;
            // Straight on, from wherever he stands: it is the other one who is turned to suit, as in ELDEN RING.
            _way = best.Coords - hero.Coords; _way.y = 0; _far = _way.magnitude; _way.Normalize();
            // The frames ELDEN RING puts them on: the blow begins, goes in, and ends it.
            bool chop = kind == "AX/" || kind == "CL/"; _cue = back ? chop ? 20 : 16 : chop ? 11 : 9; _stab = back ? 26 : 16; _final = back ? 98 : 61; _sound = 0; _end = "crit_final-" + (kind == "" ? "sword" : kind == "CS/" ? "great" : kind == "AX/" ? "axe" : kind == "CL/" ? "club" : "fist");
            Line(Library.Moves[kind + (back ? "Backstab" : "Riposte")], hero, kind == "FS/" || kind == "CL/" ? 0.12f : 0.45f);
            _felt = Victim.Begin(best, back, _way, _place, _stab); Hold(_felt ? Victim.Length : _final / Fps + 0.35f); Trace.Note("critical", back ? "backstab" : "riposte", Name(best), low.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
            return kind + (back ? "Backstab" : "Riposte");
        }
        /// ELDEN RING has one way of doing it for each sort of weapon; the ones without use the nearest.
        static string Kind(string set)
        {
            switch (set)
            {
                case null: return null; case "FS/": return "FS/"; case "GS/": case "G1/": case "CS/": case "C1/": case "BG/": case "BC/": return "CS/";
                case "AX/": case "X2/": case "PA/": case "GA/": case "A1/": case "BA/": return "AX/"; case "CL/": case "WA/": case "W2/": case "M2/": case "PC/": case "GH/": case "H1/": case "BH/": return "CL/"; default: return "";
            }
        }
        /// He is kept where he is until the blow has gone in, by the game's own stagger. Somebody who cannot be staggered is left as he is.
        static void Hold(float seconds)
        {
            var e = _npc.EnemyBaseClass; var s = e.TryGetElement<StaggerBehaviour>(); if (s == null) return;
            if (e.CurrentBehaviour.Get() == s) { if ((float)Left.GetValue(s) < seconds) Left.SetValue(s, seconds); return; }
            s.UpdateStaggerDuration(seconds); Interrupt.Invoke(e, new object[] { s, true });
        }
        internal static bool Yaw(out float yaw) { yaw = 0; if (!On) return false; yaw = Mathf.Atan2(_way.x, _way.z) * Mathf.Rad2Deg; return true; }

        // --- Once a frame while it plays --------------------------------------
        internal static void Tick(Move m, float f)
        {
            if (IsParry(m)) { ParryTick(m, f); return; }
            if (!Is(m) || !_on) return; var hero = Hero.Current;
            if (f < 3 || !_begun) { _begun = true; CharacterInvulnerability.ApplyInvulnerability(hero, new TimeDuration((m.Chain - f) / Fps, false), DamageNegateType.Dash); }
            bool gone = _npc == null || _npc.HasBeenDiscarded || !_npc.IsAlive;
            if (_sound == 0 && f >= _cue) { _sound = 1; if (!gone) Sound.Critical("crit_start", 0.8f); }
            if (!_stabbed && f >= _stab) { _stabbed = true; if (!gone) { Sound.Critical("crit_stab", 0.9f); Shake(false); } }
            if (_sound == 1 && f >= _final - 3) { _sound = 2; if (!gone) Sound.Critical(_end, 1f); }      // the recording has the hit a tenth of a second in
            if (!_done && f >= _final) { _done = true; if (!gone) { Shake(true); Deal(hero); } }
        }
        static bool _begun;
        internal static void Begun() { _begun = false; }
        static void Shake(bool strong) { Hero.Current.Trigger(CameraShakesFSM.Events.ShakeHeroCamera, strong ? CameraShakeType.StrongAllDirection : CameraShakeType.MediumAllDirection); }

        // The hero does not move: the clips are made so that his feet stay where they are, and say where the enemy has to be for the blade to
        // go through him. He turns until that place lies towards the enemy, who is drawn on to it the short way that is left.
        static Vector3 _place;
        static void Line(Move m, Hero hero, float reach)
        {
            float size = Driver.Size; var v = m.TravelAt(0) * size; var to = _way; float far = Mathf.Clamp(_far, v.magnitude - reach, v.magnitude), z = Mathf.Sqrt(Mathf.Max(far * far - v.x * v.x, 0.01f));
            _way = Quaternion.Euler(0, -Mathf.Atan2(v.x, z) * Mathf.Rad2Deg, 0) * to; _place = hero.Coords + to * far;
        }
        static float _far;

        /// One blow, dealt as the game deals its own backstab. If the weapon's own bonus for that is less than ELDEN RING's, it is made up.
        static void Deal(Hero hero)
        {
            var item = _item != null && !_item.HasBeenDiscarded ? _item : hero.MainHandItem; if (item == null || item.ItemStats == null) return;
            var p = DamageParameters.Default; p.Direction = _way; p.ForceDirection = _way; p.Position = _npc.Coords + Vector3.up * (_npc.Height * 0.6f);
            p.ForceDamage = _felt ? 0 : item.ItemStats.ForceDamage.ModifiedValue; p.RagdollForce = item.ItemStats.RagdollForce.ModifiedValue; p.IsPush = false; p.IsBackStab = true;
            var damage = Damage.CalculateDamageDealt(hero, _npc, p, item).WithItem(item); var hit = Body(); if (hit) damage = damage.WithHitCollider(hit);
            float bonus = 1 + (item.ItemStats.BackStabDamageMultiplier?.ModifiedValue ?? 0) + hero.HeroStats.BackStabDamageMultiplier.ModifiedValue, want = Plugin.CritDamage.Value;
            if (bonus > 0 && bonus < want) damage.RawData.MultiplyMultModifier(want / bonus);
            float before = _npc.Health.ModifiedValue; _npc.HealthElement.TakeDamage(damage);
            Trace.Note("critical hit", _back ? "backstab" : "riposte", (before - (_npc.HasBeenDiscarded ? 0 : _npc.Health.ModifiedValue)).ToString("0", System.Globalization.CultureInfo.InvariantCulture), bonus.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
            if (!_npc.HasBeenDiscarded && _npc.IsAlive) Trace.DumpNpc(_npc);
        }
        static readonly Collider[] Found = new Collider[48];
        static Collider Body()
        {
            int n = Physics.OverlapSphereNonAlloc(_npc.Coords + Vector3.up * (_npc.Height * 0.6f), 1f, Found, Hero.Current.Data.enemiesHitMask); Collider best = null; float low = float.MaxValue;
            for (int i = 0; i < n; i++) if (Close.Who(Found[i]) == _npc) { float d = (Found[i].bounds.center - (_npc.Coords + Vector3.up * (_npc.Height * 0.6f))).sqrMagnitude; if (d < low) { low = d; best = Found[i]; } }
            return best;
        }
        internal static void Fail(Exception e) { Plugin.Criticals.Value = Plugin.Parries.Value = false; _on = false; Plugin.Log.LogError("Criticals: OFF. " + e); }
    }
}

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Awaken.TG.Main.Fights.DamageInfo;
using Awaken.TG.Main.Heroes;
using Awaken.TG.Main.Heroes.Combat;
using Awaken.TG.Main.Heroes.MovementSystems;
using HarmonyLib;
using UnityEngine;

namespace ERCombatTG
{
    /// ELDEN RING's deaths in place of the game's ragdoll. The game does everything else about dying as before.
    /// Where a fall by clip would look wrong - in the air, in the water, on a horse - the ragdoll stays.
    internal static class Death
    {
        const float Fps = 30f, BlendIn = 0.15f; const int Solid = 33581129;
        static Hero _hero; static Move _move; static float _f, _in, _reach, _drop; static bool _slot, _left;
        static readonly RaycastHit[] Hits = new RaycastHit[24];
        internal static MethodInfo Toggle;
        internal static bool Playing { get { return _move != null && _hero != null && _hero == Hero.Current; } }

        // --- In place of the ragdoll ----------------------------------------
        internal static bool OnDeathPrefix(object __instance, DamageOutcome damageOutcome)
        {
            try
            {
                if (Playing) return false;
                if (!Begin(damageOutcome)) return true;
                Toggle.Invoke(__instance, new object[] { true }); return false;      // the game's animator rests, as it would under a ragdoll
            }
            catch (Exception e) { _move = null; Plugin.Log.LogError("Death: " + e); return true; }
        }
        /// Revived. There is no ragdoll to take apart, only the animator to wake.
        internal static bool RevivePrefix(object __instance)
        {
            if (!Playing) return true;
            _move = null; try { Toggle.Invoke(__instance, new object[] { false }); } catch (Exception e) { Plugin.Log.LogError("Death: " + e); return true; }
            return false;
        }
        /// In ELDEN RING he keeps hold of his weapon.
        internal static bool WeaponPrefix(bool areWeaponsHeld) { return areWeaponsHeld || !Playing; }

        /// Seconds from the last blow until the body lies still, give or take: the game's death screen waits that long instead of one.
        internal static float Wait()
        {
            if (!Playing) return Can() ? 3.9f : 1f;      // the screen may be asked for a frame before the fall begins
            switch (_move.Name) { case "Die/Kneel": return 4.2f; case "Die/Hard": return 3.1f; case "Die/Behind": return 3.8f; case "Die/HardBehind": case "Die/Side": return 3.6f; default: return 1.8f; }
        }
        internal static IEnumerable<CodeInstruction> ScreenLater(IEnumerable<CodeInstruction> code)
        {
            int n = 0; var list = new List<CodeInstruction>(code);
            foreach (var c in list) if (c.opcode == OpCodes.Ldc_R4 && (float)c.operand == 1f) { c.opcode = OpCodes.Call; c.operand = typeof(Death).GetMethod("Wait", BindingFlags.Static | BindingFlags.NonPublic); n++; }
            if (n != 1) throw new InvalidOperationException("death screen's wait found " + n + " times, expected 1"); return list;
        }

        static bool Can()
        {
            var hero = Hero.Current; var body = hero?.VHeroController;
            return !(!Plugin.Deaths.Value || !Plugin.Animations.Value || Driver.Off || !Library.Ready || !body || !Hero.TppActive || hero.Mounted || hero.IsSwimming || !body.Grounded || !(hero.MovementSystem is HumanoidMovementBase));
        }
        static bool Begin(DamageOutcome blow)
        {
            if (!Can()) return false; var hero = Hero.Current; var body = hero.VHeroController;
            string name = Pick(hero, body, blow); if (!Library.Moves.TryGetValue(name, out var move) || !Driver.Capture()) return false;
            _hero = hero; _move = move; _f = _in = _drop = 0; _slot = !Stance.OwnGrip; _left = Stance.TwoBlades;
            _reach = Room(body.Transform, move); Trace.Note("death", name, _reach.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), ""); return true;
        }
        /// By how hard the last blow was for him, and where it came from.
        static string Pick(Hero hero, VHeroController body, DamageOutcome blow)
        {
            if (blow.Damage != null && blow.Damage.Type == DamageType.Fall && Plugin.Falls.Value && Library.Moves.ContainsKey("Die/Fall")) return "Die/Fall";
            var by = blow.Damage?.DamageDealerPure; if (by == null || by == (object)hero) return "Die/Kneel";
            var from = body.Transform.InverseTransformDirection(by.Coords - hero.Coords); float angle = Mathf.Abs(Mathf.Atan2(from.x, from.z) * Mathf.Rad2Deg), hard = blow.FinalAmount / Mathf.Max(1f, hero.MaxHealth.ModifiedValue);
            if (hard > 0.75f)
            {
                string best = null; float most = -2; var away = new Vector2(-from.x, -from.z).normalized;
                for (int i = 0; i < 4; i++) if (Library.Moves.TryGetValue("Die/Fly" + i, out var m)) { float d = Vector2.Dot(m.Travel[m.Frames - 1].normalized, away); if (d > most) { most = d; best = m.Name; } }
                if (best != null) return best;
            }
            if (angle > 120) return hard > 0.35f ? "Die/HardBehind" : "Die/Behind";
            return hard <= 0.35f ? "Die/Kneel" : angle > 60 ? "Die/Side" : "Die/Hard";
        }
        /// How much of the clip's way there is room for before a wall, 0 to 1.
        static float Room(Transform t, Move m)
        {
            var way = m.Travel[m.Frames - 1]; var go = (t.right * way.x + t.forward * way.y) * Driver.Size; float far = go.magnitude; if (far < 0.1f) return 1;
            int n = Physics.SphereCastNonAlloc(t.position + Vector3.up * 1.2f, 0.35f, go / far, Hits, far + 0.8f, Solid & ~(1 << 2), QueryTriggerInteraction.Ignore); float free = far + 0.8f;
            for (int i = 0; i < n; i++) if (Hits[i].distance < free && Lock.Wall(Hits[i].collider)) free = Hits[i].distance;
            return Mathf.Clamp01((free - 0.8f) / far);
        }
        /// The ground there against the ground where he stood.
        static float Ground(Transform t, Vector3 at)
        {
            int n = Physics.RaycastNonAlloc(at + Vector3.up * 1.2f, Vector3.down, Hits, 4f, Solid & ~(1 << 2), QueryTriggerInteraction.Ignore); float high = float.MinValue;
            for (int i = 0; i < n; i++) if (Hits[i].point.y > high && Lock.Wall(Hits[i].collider)) high = Hits[i].point.y;
            return high == float.MinValue ? _drop : Mathf.Clamp(high - t.position.y, -2f, 0.8f);
        }

        /// The world slows to a stop around a death; he falls at his own pace.
        internal static void Draw()
        {
            var body = _hero.VHeroController; if (!body) { _move = null; return; }
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f); _in += dt; _f = Mathf.Min(_f + dt * Fps, _move.Frames - 1);
            float t = _f, enter = Mathf.Clamp01(_in / BlendIn); enter = enter * enter * (3 - 2 * enter); int a = _move.Index(ref t), b = Math.Min(a + 1, _move.Frames - 1);
            var way = Vector2.Lerp(_move.Travel[a], _move.Travel[b], t) * _reach; var root = body.Transform; float size = Driver.Size;
            _drop = Mathf.MoveTowards(_drop, Ground(root, root.position + (root.right * way.x + root.forward * way.y) * size), 4 * dt);
            Driver.Lay(_move, a, b, t, enter, new Vector3(way.x, _drop / size, way.y), _slot, _left);
        }
    }
}

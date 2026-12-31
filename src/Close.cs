using System;
using System.Reflection;
using Awaken.TG.Main.Fights.Factions;
using Awaken.TG.Main.Fights.NPCs;
using Awaken.TG.Main.Heroes;
using Awaken.TG.Main.Heroes.Combat;
using Awaken.TG.Main.VisualGraphUtils;
using UnityEngine;

namespace ERCombatTG
{
    /// The game tests a swing with the weapon alone. ELDEN RING's swings are struck with the arm stretched far out, so
    /// someone standing chest to chest is passed by the weapon on his far side, or over his head. This covers what lies
    /// between the hero and the weapon, during the same moments, for enemies only. Nobody is struck twice by one swing: the game sees to that.
    internal static class Close
    {
        internal static FieldInfo Attack; internal static MethodInfo Land;
        const float Half = 0.22f, Low = 0.3f, Bonus = 0.5f;      // the game already lets the hero's weapon reach half a metre past its end
        static readonly RaycastHit[] Hits = new RaycastHit[48];
        static bool _off;
        struct Seen { internal Vector3 Tip; internal int Frame; }
        static readonly System.Collections.Generic.Dictionary<CharacterWeapon, Seen> Right = new System.Collections.Generic.Dictionary<CharacterWeapon, Seen>(), Left = new System.Collections.Generic.Dictionary<CharacterWeapon, Seen>();

        internal static void SweepPostfix(CharacterWeapon __instance, float deltaTime)
        {
            var hero = Hero.Current; if (_off || deltaTime <= 0 || !Plugin.CloseHits.Value || hero == null || __instance.Owner != hero || !Driver.OneBlow || !Driver.Live(__instance)) return;
            try
            {
                var body = hero.VHeroController; var pivot = __instance.ColliderPivot; if (!body || !pivot || hero.IsInHitStop) return;
                var feet = body.Transform.position; var tip = pivot.position + pivot.forward * Bonus - feet;      // measured from the hero, who moves
                var Last = Pair.Inner ? Left : Right; var from = Last.TryGetValue(__instance, out var last) && Time.frameCount - last.Frame <= 1 ? last.Tip : tip;
                if (Last.Count > 8) Last.Clear(); Last[__instance] = new Seen { Tip = tip, Frame = Time.frameCount };
                int mask = hero.Data.enemiesHitMask; NpcElement met = null; RaycastHit best = default; float near = float.MaxValue;
                for (int s = 1; s <= 4; s++)
                {
                    var at = Vector3.Lerp(from, tip, s / 4f); if (at.y > 2.2f || Vector3.Dot(at, body.Transform.forward) < 0.25f) continue;      // still overhead, or behind him
                    var flat = new Vector3(at.x, 0, at.z); float far = flat.magnitude; if (far < 0.1f) continue;
                    float top = Mathf.Max(at.y, 1.3f); var middle = feet + flat / 2 + Vector3.up * (top + Low) / 2;
                    int n = Physics.BoxCastNonAlloc(middle, new Vector3(Half, (top - Low) / 2, far / 2), flat / far, Hits, Quaternion.LookRotation(flat), 0.0001f, mask);
                    for (int i = 0; i < n; i++)
                    {
                        var npc = Who(Hits[i].collider); if (npc == null || !npc.IsAlive || !npc.IsHostileTo(hero)) continue;
                        var point = Hits[i].collider.ClosestPoint(middle); float d = (point - middle).sqrMagnitude; if (d >= near || Hidden(feet + Vector3.up * 1.2f, point)) continue;
                        near = d; best = Hits[i]; best.point = point; met = npc;
                    }
                }
                if (met == null) return;
                bool before = Driver.Landed; Land.Invoke(__instance, new object[] { best, false, Attack.GetValue(__instance) });
                if (!before && Driver.Landed) Trace.Note("close", met.ParentModel?.DisplayName ?? "", "", "");
            }
            catch (Exception e) { _off = true; Plugin.Log.LogError("Close hits: OFF. " + e); }
        }
        internal static NpcElement Who(Collider c)
        {
            if (!c) return null; var m = VGUtils.GetModel(c.gameObject); return m as NpcElement ?? m?.TryGetElement<NpcElement>();
        }
        static readonly RaycastHit[] Way = new RaycastHit[16];
        static bool Hidden(Vector3 eye, Vector3 at)
        {
            var to = at - eye; float far = to.magnitude; if (far < 0.4f) return false;
            int n = Physics.RaycastNonAlloc(eye, to / far, Way, far - 0.05f, 33581129 & ~(1 << 2), QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++) if (Lock.Wall(Way[i].collider)) return true; return false;
        }
    }
}

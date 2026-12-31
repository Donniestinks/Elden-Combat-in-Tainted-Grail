using System;
using System.Collections.Generic;
using Awaken.TG.Main.AI.Grid;
using Awaken.TG.Main.Fights.DamageInfo;
using Awaken.TG.Main.Fights.Factions;
using Awaken.TG.Main.Fights.NPCs;
using Awaken.TG.Main.Heroes;
using Awaken.TG.Main.Heroes.Items;
using Awaken.TG.MVC;
using UnityEngine;

namespace ERCombatTG
{
    /// Waves of light off the blade. ELDEN RING's own effects cannot be carried over; the wave and the glow on the blade are drawn here.
    /// It flies from the hero to the locked enemy, or straight ahead, goes through whoever it meets, once each, and ends at a wall.
    public class Beam : MonoBehaviour
    {
        sealed class Wave { internal Transform Body; internal Material Look; internal Vector3 At, Way; internal float Gone, Range, Size, Power, Roll, Speed; internal Item Item; internal string Kind; internal GameObject Made; internal readonly HashSet<NpcElement> Met = new HashSet<NpcElement>(); internal float Dying = -1; }
        static readonly List<Wave> Waves = new List<Wave>(); static bool _off; static Mesh _crescent; static Shader _shader; static bool _told;
        const float Height = 1.15f, Reach = 1.25f; const int Solid = 33581129;
        static readonly RaycastHit[] Hits = new RaycastHit[24]; static readonly Collider[] Found = new Collider[48]; static readonly List<NpcElement> Near = new List<NpcElement>();

        static bool Can { get { return !_off && Plugin.Beams.Value; } }
        static void Fail(Exception e) { _off = true; Clear(); Plugin.Log.LogError("Waves of light: OFF. " + e); }
        static void Clear() { foreach (var w in Waves) Forget(w); Waves.Clear(); if (_glow) Destroy(_glow.gameObject); _glow = null; }
        static void Forget(Wave w) { if (w.Made) { w.Made.transform.SetParent(null, true); Effects.End(w.Made, 1.6f); w.Made = null; } if (w.Body) Destroy(w.Body.gameObject); if (w.Look) Destroy(w.Look); }

        /// `roll`: 0 = lying flat, 90 = upright.
        internal static void Fire(string kind, float power, float size, float range, float roll)
        {
            if (!Can) return;
            try
            {
                var hero = Hero.Current; var body = hero?.VHeroController; var item = hero?.MainHandItem; if (!body || item == null) return;
                var from = body.Transform.position + Vector3.up * Height; var way = body.Transform.forward; way.y = 0; way.Normalize();
                var foe = Lock.Target; if (foe != null && !foe.HasBeenDiscarded) { var to = foe.Coords + Vector3.up * Mathf.Min(foe.Height * 0.55f, 1.6f) - from; if (Vector3.Angle(new Vector3(to.x, 0, to.z), way) < 60 && to.magnitude > 0.5f) way = to.normalized; }
                var w = new Wave { At = from + way * 0.6f, Way = way, Range = range, Size = size, Power = power, Roll = roll, Speed = 24, Item = item, Kind = kind };
                var made = Effects.Get(kind);
                if (made)
                {
                    w.Body = new GameObject("ERCombatTG wave").transform; Place(w); w.Made = Instantiate(made, w.Body, false); w.Made.transform.localPosition = Vector3.zero; w.Made.transform.localRotation = Quaternion.identity; w.Made.transform.localScale = made.transform.localScale * 1.3f;
                    if (Mathf.Abs(roll) > 30) foreach (var mark in w.Made.GetComponentsInChildren<UnityEngine.Rendering.HighDefinition.DecalProjector>(true)) mark.enabled = false;      // the mark on the ground is for a wave lying flat
                    float bright = Mathf.Max(0, Plugin.BeamGlow.Value); if (bright != 1) foreach (var light in w.Made.GetComponentsInChildren<Light>(true)) light.intensity *= bright;
                }
                else { w.Look = Paint(); w.Body = Shape("ERCombatTG wave", _crescent != null ? _crescent : _crescent = Crescent(), w.Look); Place(w); }
                Waves.Add(w);
                Trace.Note("wave", "sent", power.ToString("0.00"), foe == null ? "" : "aimed");
            }
            catch (Exception e) { Fail(e); }
        }
        static void Place(Wave w)
        {
            float swell = w.Look ? Mathf.Clamp01(w.Gone / 1.5f) : 1; w.Body.position = w.At; w.Body.rotation = Quaternion.LookRotation(w.Way) * Quaternion.Euler(0, 0, w.Roll);
            w.Body.localScale = Vector3.one * (w.Size * Mathf.Lerp(0.55f, 1f, swell));
        }

        void Update()
        {
            if (_off) return; float dt = Time.deltaTime; if (dt <= 0) return;
            try
            {
                for (int i = Waves.Count - 1; i >= 0; i--)
                {
                    var w = Waves[i]; if (!w.Body || Hero.Current == null) { Forget(w); Waves.RemoveAt(i); continue; }
                    if (w.Dying >= 0) { w.Dying += dt; float left = 1 - w.Dying / 0.18f; if (left <= 0) { Forget(w); Waves.RemoveAt(i); continue; } w.At += w.Way * (w.Speed * 0.25f * dt); Place(w); Tint(w.Look, left); continue; }
                    float go = w.Speed * dt; go = Mathf.Min(go, 1.2f); Follow(w);
                    if (Blocked(w, go)) { w.Dying = 0; continue; }
                    w.At += w.Way * go; w.Gone += go; Meet(w, go); Place(w); Tint(w.Look, Mathf.Clamp01((w.Range - w.Gone) / 4f + 0.15f));
                    if (w.Gone >= w.Range) w.Dying = 0;
                }
            }
            catch (Exception e) { Fail(e); }
        }
        /// Up a slope with the ground, so that it does not end at every rise.
        static void Follow(Wave w)
        {
            int n = Physics.RaycastNonAlloc(w.At + Vector3.up * 0.6f, Vector3.down, Hits, 1.6f, Solid & ~(1 << 2), QueryTriggerInteraction.Ignore); float high = float.MinValue;
            for (int i = 0; i < n; i++) if (Hits[i].normal.y > 0.6f && Hits[i].point.y > high && Lock.Wall(Hits[i].collider)) high = Hits[i].point.y;
            if (high > w.At.y - 0.9f) w.At.y = Mathf.Min(high + 0.9f, w.At.y + 0.5f);
        }
        static bool Blocked(Wave w, float go)
        {
            int n = Physics.RaycastNonAlloc(w.At, w.Way, Hits, go + 0.2f, Solid & ~(1 << 2), QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++) if (Lock.Wall(Hits[i].collider) && Hits[i].normal.y < 0.6f) return true; return false;
        }
        static void Meet(Wave w, float go)
        {
            Near.Clear(); foreach (var npc in World.Services.Get<NpcGrid>().GetNpcsInSphere(w.At, 5f)) Near.Add(npc);
            var turn = Quaternion.Inverse(Quaternion.LookRotation(w.Way)); bool flat = Mathf.Abs(w.Roll) < 45;
            foreach (var npc in Near)
            {
                if (npc == null || npc.HasBeenDiscarded || !npc.IsAlive || npc.IsDying || npc.IsUnconscious || w.Met.Contains(npc) || !npc.IsHostileToHero()) continue;
                float tall = npc.Height / 2, wide = Mathf.Max(npc.Radius, 0.3f); var p = turn * (npc.Coords + Vector3.up * tall - w.At);
                if (p.z > 0.4f + wide || p.z < -go - 0.6f - wide) continue;
                if (Mathf.Abs(p.x) > wide + (flat ? Reach : 0.35f) * w.Size || Mathf.Abs(p.y) > tall + (flat ? 0.3f : Reach) * w.Size) continue;
                w.Met.Add(npc); Strike(w, npc, tall); Effects.Struck(w.Kind, npc.Coords + Vector3.up * tall, w.Way);
            }
            Near.Clear();
        }
        static void Strike(Wave w, NpcElement npc, float tall)
        {
            var hero = Hero.Current; var item = w.Item; if (item == null || item.HasBeenDiscarded || item.ItemStats == null) return; var middle = npc.Coords + Vector3.up * tall;
            var p = DamageParameters.Default; p.Direction = w.Way; p.ForceDirection = w.Way; p.Position = middle; p.IsPush = false; p.IsFromProjectile = true;
            p.ForceDamage = item.ItemStats.ForceDamage.ModifiedValue; p.RagdollForce = item.ItemStats.RagdollForce.ModifiedValue; p.PoiseDamage = item.ItemStats.PoiseDamage.ModifiedValue;
            var damage = Damage.CalculateDamageDealt(hero, npc, p, item).WithItem(item); Collider best = null; float low = float.MaxValue;
            int n = Physics.OverlapSphereNonAlloc(middle, Mathf.Max(1f, tall), Found, hero.Data.enemiesHitMask);
            for (int i = 0; i < n; i++) if (Close.Who(Found[i]) == npc) { float d = (Found[i].bounds.center - middle).sqrMagnitude; if (d < low) { low = d; best = Found[i]; } }
            if (best) damage = damage.WithHitCollider(best);
            damage.RawData.MultiplyMultModifier(w.Power * Plugin.SkillDamage.Value); float before = npc.Health.ModifiedValue; npc.HealthElement.TakeDamage(damage);
            Trace.Note("wave", "hit", (before - (npc.HasBeenDiscarded ? 0 : npc.Health.ModifiedValue)).ToString("0", System.Globalization.CultureInfo.InvariantCulture), "");
        }

        // --- The light on the blade ---------------------------------------------
        static Transform _glow; static Material _glowLook; static Awaken.TG.Main.Heroes.Combat.CharacterWeapon _on; static bool _shining;
        void LateUpdate()
        {
            if (_off) return;
            try
            {
                var hero = Hero.Current; var weapon = hero?.MainHandWeapon as Awaken.TG.Main.Heroes.Combat.CharacterWeapon;
                bool want = Can && Plugin.BladeLook.Value != "None" && hero != null && weapon && hero.IsWeaponEquipped && Art.Shining;
                if (_shining && (!want || _on != weapon))
                {
                    _shining = false; Effects.Trail(null, false);
                    if (_glow) { if (_glowLook) { Destroy(_glow.gameObject); Destroy(_glowLook); } else Effects.End(_glow.gameObject, 1.2f); } _glow = null; _glowLook = null;
                }
                if (!want) return; Effects.Get(Art.WaveOf(hero)); Effects.Trail(weapon, true); _on = weapon; _shining = true;
                if (_glow) { if (_glowLook) Tint(_glowLook, 0.9f + 0.1f * Mathf.Sin(Time.time * 2.5f), 1); return; }
                string id = Plugin.BladeLook.Value == "MagicFlames" ? Effects.MagicFlames : Plugin.BladeLook.Value == "Mist" ? Effects.Mist : null;
                if (id == null || Effects.Missing(id))
                {
                    var skin = Shine.For(hero, hero.MainHandItem, weapon); if (!skin) return;
                    _glowLook = Paint(); _glow = Shape("ERCombatTG glow", skin, _glowLook); _glow.SetParent(weapon.transform, false); return;
                }
                // It finds the weapon it hangs on and gives off its light along the whole of its shape.
                var made = Effects.Get(id); if (made) { _glow = Instantiate(made, weapon.transform, false).transform; _glow.name = "ERCombatTG glow"; }
            }
            catch (Exception e) { Fail(e); }
        }

        // --- What they are made of -----------------------------------------------
        static Material Paint()
        {
            if (!_shader) { foreach (var name in new[] { "Sprites/Default", "UI Extensions/Particles/Alpha Blended Premultiply", "Mobile/Particles/Additive" }) { _shader = Shader.Find(name); if (_shader) break; } if (!_shader) throw new Exception("no shader to draw them with"); }
            if (!_told) { _told = true; Plugin.Log.LogInfo("Waves of light are drawn with " + _shader.name); }
            return new Material(_shader) { mainTexture = Texture2D.whiteTexture, hideFlags = HideFlags.HideAndDontSave };
        }
        static void Tint(Material m, float k, float bright = -1) { if (m) { float b = bright >= 0 ? bright : Mathf.Max(0, Plugin.BeamGlow.Value); m.color = new Color(b, b, b, k); } }
        static Transform Shape(string name, Mesh mesh, Material look)
        {
            var go = new GameObject(name); go.AddComponent<MeshFilter>().sharedMesh = mesh; var r = go.AddComponent<MeshRenderer>(); r.sharedMaterial = look; Tint(look, 1);
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false; return go.transform;
        }
        // The shader multiplies the colour by its alpha and covers what is behind by the alpha alone: a strong colour with little alpha adds light.
        static readonly Color Core = new Color(2.6f, 3.6f, 5f, 0.85f), Middle = new Color(0.9f, 2f, 5f, 0.2f), Outer = new Color(0.35f, 1f, 3.4f, 0.06f);
        sealed class Build
        {
            internal readonly List<Vector3> V = new List<Vector3>(); internal readonly List<Color> C = new List<Color>(); internal readonly List<int> T = new List<int>();
            /// A tube along `line`, with a lens-shaped section: `a` along `side`, `b` along up.
            internal void Tube(Func<float, Vector3> line, Func<float, Vector3> side, Func<float, float> thick, float a, float b, Color c, int along)
            {
                const int round = 10; int first = V.Count;
                for (int i = 0; i <= along; i++)
                {
                    float k = i / (float)along, t = thick(k); var at = line(k); var s = side(k); var u = Vector3.up;
                    for (int j = 0; j < round; j++) { float g = j * Mathf.PI * 2 / round; V.Add(at + (s * (Mathf.Cos(g) * a) + u * (Mathf.Sin(g) * b)) * t); var q = c; q.a *= Mathf.Clamp01(t * 1.6f); C.Add(q); }
                }
                for (int i = 0; i < along; i++) for (int j = 0; j < round; j++) { int p = first + i * round + j, n = first + i * round + (j + 1) % round; T.AddRange(new[] { p, n, p + round, n, n + round, p + round }); }
            }
            internal Mesh Done() { var m = new Mesh { hideFlags = HideFlags.HideAndDontSave }; m.SetVertices(V); m.SetColors(C); var uv = new Vector2[V.Count]; for (int i = 0; i < uv.Length; i++) uv[i] = new Vector2(0.5f, 0.5f); m.uv = uv; m.SetTriangles(T, 0); m.RecalculateBounds(); return m; }
        }
        /// Lying flat, 2.5 m wide, the middle in front, with fading copies of itself behind.
        internal static Mesh Crescent()
        {
            var b = new Build(); const float wide = 68 * Mathf.Deg2Rad, r = 1.35f;
            Func<float, Vector3> side = k => { float g = (k * 2 - 1) * wide; return new Vector3(Mathf.Sin(g), 0, Mathf.Cos(g)); }; Func<float, float> thick = k => Mathf.Pow(Mathf.Max(0, Mathf.Sin(k * Mathf.PI)), 0.7f);
            for (int ghost = 4; ghost >= 1; ghost--) { float back = ghost * 0.3f, small = 1 - ghost * 0.05f, fade = Mathf.Pow(0.55f, ghost); var c = Middle; c.a *= fade; b.Tube(k => side(k) * (r * small) + Vector3.back * (r + back), side, thick, 0.24f, 0.05f, c, 24); }
            Func<float, Vector3> line = k => side(k) * r + Vector3.back * r;
            var o = Outer; o.a = 0.025f; b.Tube(line, side, thick, 0.62f, 0.3f, o, 28); o.a = 0.04f; b.Tube(line, side, thick, 0.48f, 0.21f, o, 28); o.a = 0.06f; b.Tube(line, side, thick, 0.35f, 0.14f, o, 28); b.Tube(line, side, thick, 0.25f, 0.09f, Middle, 28); b.Tube(line, side, thick, 0.11f, 0.03f, Core, 28); return b.Done();
        }
    }
}

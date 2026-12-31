using System;
using System.Collections.Generic;
using System.Reflection;
using Awaken.TG.Assets;
using Awaken.TG.Main.AI.Fights.Projectiles;
using Awaken.TG.Main.Heroes.Combat;
using UnityEngine;
using UnityEngine.VFX;

namespace ERCombatTG
{
    /// The game's own effects, made by its artists, asked for by the numbers it files them under. Nothing of them is copied: they are loaded from the installed game.
    internal static class Effects
    {
        internal const string TideWave = "2343edf053a1f2141a0ca457a036ca5d";      // VFX_Slash_ScourgeOfTheSeas, the wave of Tidepiercer itself
        internal const string KnightWave = "135f7983fa7216a4e94f20eac06ee4c5";    // VFX_Roundtable_Slash_Tristan, white and pale blue
        internal const string MagicFlames = "c6b6666ca19b2a144806529a27e9cfb7";   // VFX_Weapon_Flames_Magic, on the game's Magic Sword and Spectral Claymore
        internal const string Mist = "5d3c21179db186445be4d9973713a881";          // VFX_Weapon_Smoke
        internal const string BlueTrail = "ba2ea2b93438a1245ac1d802743742e6";     // VFX_WeaponTrail_Blue
        internal static FieldInfo HitEffect, TrailOf, TrailMaterial;

        sealed class Loaded { internal ARAssetReference From; internal ARAsyncOperationHandle<GameObject> Handle; internal bool Bad, Told; }
        static readonly Dictionary<string, Loaded> All = new Dictionary<string, Loaded>();
        /// The effect to make copies of, or null while it is still being read. Kept from then on: they are small.
        internal static GameObject Get(string id)
        {
            if (!All.TryGetValue(id, out var l))
            {
                All[id] = l = new Loaded();
                try { l.From = new ARAssetReference(id); l.Handle = l.From.LoadAsset<GameObject>(); } catch (Exception e) { l.Bad = true; Plugin.Log.LogWarning("Effect " + id + ": " + e.Message); }
            }
            if (l.Bad || !l.Handle.IsDone) return null; var got = l.Handle.Result;
            if (!l.Told) { l.Told = true; if (got) Plugin.Log.LogInfo("Effect ready: " + got.name); else { l.Bad = true; Plugin.Log.LogWarning("Effect " + id + " is not in this version of the game"); } }
            return got;
        }
        internal static bool Missing(string id) { return All.TryGetValue(id, out var l) && l.Bad; }

        /// Lets it fade by itself: nothing new is given off, what is in the air lives on for a moment.
        internal static void End(GameObject go, float after)
        {
            if (!go) return; foreach (var v in go.GetComponentsInChildren<VisualEffect>(true)) v.Stop();
            foreach (var light in go.GetComponentsInChildren<Light>(true)) UnityEngine.Object.Destroy(light.gameObject, after * 0.4f); UnityEngine.Object.Destroy(go, after);
        }
        /// What the game shows where such a wave strikes someone.
        internal static void Struck(string id, Vector3 at, Vector3 way)
        {
            try
            {
                var from = Get(id); var data = from ? from.GetComponent<ProjectileVisualData>() : null; var hit = data ? HitEffect?.GetValue(data) as ShareableARAssetReference : null;
                if (hit != null && hit.IsSet) PrefabPool.InstantiateAndReturn(hit, at, Quaternion.LookRotation(-way), 3f);
            }
            catch (Exception e) { HitEffect = null; Plugin.Log.LogWarning("Wave's impact: " + e.Message); }
        }

        // --- The trail behind the blade, in blue while it shines ---
        static CharacterWeapon _changed; static Material _before; static bool _noTrail;
        internal static void Trail(CharacterWeapon weapon, bool blue)
        {
            if (_noTrail) return;
            try
            {
                if (_changed && (!blue || _changed != weapon)) { if (_before) _changed.RefreshTrail(_before); _changed = null; _before = null; }
                if (!blue || _changed || !weapon) return; var mine = TrailOf.GetValue(weapon) as XftWeapon.XWeaponTrail; if (!mine) return;
                var from = Get(BlueTrail); var other = from ? from.GetComponent<XftWeapon.XWeaponTrail>() : null; if (!other) return;
                _before = TrailMaterial.GetValue(mine) as Material; var look = TrailMaterial.GetValue(other) as Material; if (!_before || !look) { _noTrail = true; return; }
                mine.ChangeMaterial(look); _changed = weapon;
            }
            catch (Exception e) { _noTrail = true; Plugin.Log.LogWarning("Blue trail: " + e.Message); }
        }
        static void RefreshTrail(this CharacterWeapon w, Material m) { var t = TrailOf.GetValue(w) as XftWeapon.XWeaponTrail; if (t) t.ChangeMaterial(m); }
    }
}

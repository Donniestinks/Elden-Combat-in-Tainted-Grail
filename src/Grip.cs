using System;
using Awaken.TG.Main.Animations.FSM.Heroes.Machines;
using Awaken.TG.Main.Heroes;
using Awaken.TG.Main.Heroes.Combat;
using Awaken.TG.Main.Heroes.Items;
using UnityEngine;

namespace ERCombatTG
{
    /// Interact held and an attack button: the weapon in the right hand changes grip, one hand or both, as in ELDEN RING.
    /// The weapon stays what it is to the game; it only gets the other grip's moves and stance. In both hands the left
    /// hand's own weapon, shield or spell is put away: it guards nothing and casts nothing until the grip changes back. A newly drawn weapon is held the usual way.
    internal static class Grip
    {
        const float Fps = 30f, Flip = 3, Free = 12, End = 22, Remember = 0.8f;
        static Item _item; static float _want = -10, _f = -1;
        static Transform _hidden; static Vector3 _size;

        /// Frame of the change of grip, or -1.
        internal static float Frame { get { return _f; } }
        internal static bool Busy { get { return _f >= 0 && _f < Free; } }
        internal static float Weight { get { return _f < 0 ? 0 : Mathf.Clamp01(_f / 3) * Mathf.Clamp01((End - _f) / 7); } }

        internal static void Ask(bool pair) { _want = Time.time; _wantPair = pair; }
        static bool _wantPair; static Item _join, _joinTo;
        static bool Allowed(Item main, Item off) { return Plugin.Grips.Value && main != null && !main.IsFists; }
        internal static bool Changed(MeleeFSM fsm) { return _item != null && fsm.MainHandItem == _item && Allowed(_item, fsm.OffHandItem); }
        /// The same weapon, held the other way.
        internal static string Other(string set)
        {
            switch (set)
            {
                case "": case "PS/": return "S2/"; case "DG/": case "PD/": return "D2/"; case "AX/": case "PA/": return "X2/"; case "CL/": case "PC/": return "M2/"; case "WA/": return "W2/";
                case "GS/": return Pair.Set(set) ?? "G1/"; case "CS/": return Pair.Set(set) ?? "C1/"; case "GA/": return Pair.Set(set) ?? "A1/"; case "GH/": return Pair.Set(set) ?? "H1/"; case "PH/": return "P1/"; case "SP/": return "E1/"; case "E1/": return "SP/"; case "P1/": return "PH/";
                default: return set;
            }
        }
        /// A one-hander in both hands.
        internal static bool Both(string set) { return set == "S2/" || set == "D2/" || set == "X2/" || set == "M2/" || set == "W2/"; }
        /// The hero holds a one-hander in both hands just now.
        internal static bool InBoth(Hero hero)
        {
            if (_item == null || hero == null || !Hero.TppActive || hero.MainHandItem != _item || !_small || !hero.IsWeaponEquipped) return false;
            return Allowed(_item, hero.OffHandItem) && Driver.RollWanted;
        }

        internal static void Tick(Hero hero, MeleeFSM fsm, float dt)
        {
            Hold(hero, dt); Pair.Tick(hero, _item); if (hero == null) { _f = -1; Show(); return; }
            if (_f >= 0) { _f += dt * Fps; if (_f >= End) _f = -1; }
            else if (Time.time - _want < Remember && !Driver.Playing && fsm != null && !fsm.HasBeenDiscarded && Allowed(fsm.MainHandItem, fsm.OffHandItem) && !Casting())
            {
                _joinTo = fsm.MainHandItem; _join = _wantPair && fsm is TwoHandedFSM && !Pair.On ? Pair.Find(hero, _joinTo) : null; string set = Driver.Natural(fsm); _want = -10;
                if (set != null && (_join != null || Other(set) != set)) { _f = 0; fsm.ResetAttackProlong(); Sound.Rustle(); }
            }
            if (_f >= Flip && !_flipped && fsm != null) { _flipped = true; _small = fsm is OneHandedFSM || Both(Other(Driver.Natural(fsm) ?? "")); if (_joinTo != fsm.MainHandItem) _join = null; _item = Changed(fsm) && _join == null ? null : fsm.MainHandItem; Pair.Take(_join); _join = null; Trace.Note("grip", Driver.SetOf(fsm) ?? "?", "", ""); }
            if (_f < 0) _flipped = false;
            var off = InBoth(hero) ? hero.OffHandWeapon : null;
            if (off && (off.Item == null || off.Item.IsFists || off == hero.MainHandWeapon)) off = null;
            if (_hidden && (!off || off.transform != _hidden)) Show();
            if (off && !_hidden) { _hidden = off.transform; _size = _hidden.localScale; _hidden.localScale = _size * 0.001f; _look = 0; }
            if (_hidden && Time.unscaledTime >= _look) { _look = Time.unscaledTime + 0.25f; Douse(); }
        }
        static bool _flipped;
        /// What the left hand held is out of sight, not gone: it is only made tiny.
        static void Show()
        {
            if (_hidden) _hidden.localScale = _size; _hidden = null;
            foreach (var r in Dark) if (r) r.enabled = true; Dark.Clear();
            foreach (var l in Out) if (l) l.enabled = true; Out.Clear();
        }
        // A spell's flames and light do not shrink with the hand that holds them, and may be lit a while after it is drawn.
        static float _look; static readonly System.Collections.Generic.List<Renderer> Dark = new System.Collections.Generic.List<Renderer>(); static readonly System.Collections.Generic.List<Light> Out = new System.Collections.Generic.List<Light>();
        static void Douse()
        {
            foreach (var r in _hidden.GetComponentsInChildren<Renderer>(true)) if (r.enabled) { r.enabled = false; Dark.Add(r); }
            foreach (var l in _hidden.GetComponentsInChildren<Light>(true)) if (l.enabled) { l.enabled = false; Out.Add(l); }
        }
        /// A spell under way is finished first.
        static bool Casting() { foreach (var m in Stance.All) if (m is MagicOffHandFSM magic && !m.HasBeenDiscarded && m.IsLayerActive && magic.IsCasting) return true; return false; }
        internal static bool CastPrefix() { return !InBoth(Hero.Current); }
        internal static void CanBlockPostfix(ref bool __result) { var hero = Hero.Current; if (!__result && InBoth(hero)) __result = hero.Stamina.ModifiedValue > 0; }

        // --- Two hands on one handle ----------------------------------------
        // ELDEN RING's left hand closes a hand's breadth below the right, exactly on the line of the weapon. Handles here can end before that.
        const float Palm = 0.128f, Half = 0.035f, Beside = 0.085f, Slide = 0.12f, Unknown = 0.11f;
        static readonly System.Collections.Generic.Dictionary<string, float> Handles = new System.Collections.Generic.Dictionary<string, float>();
        static float _on, _end; static bool _shaft, _big, _small, _long; static bool Pole(string set) { return set == "SP/" || set == "PH/"; } static Transform _held; static Vector3 _place;
        static Transform _arm, _fore, _hand, _slot; static Transform[] _mine, _model;

        /// How far a weapon reaches below the right hand. Its mesh can only be asked before it is handed over to be drawn.
        internal static void MeshPrefix(Awaken.ECS.DrakeRenderer.Authoring.DrakeLodGroup __instance)
        {
            var weapon = __instance.GetComponentInParent<CharacterWeapon>(); if (!weapon || __instance.Renderers == null) return;
            try { foreach (var r in __instance.Renderers) if (r) Measure(weapon, r); } catch (Exception e) { Plugin.Log.LogWarning("Handle of " + weapon.name + ": " + e.Message); }
        }
        internal static void LoneMeshPrefix(Awaken.ECS.DrakeRenderer.Authoring.DrakeMeshRenderer __instance)
        {
            if (__instance.Parent) return; var weapon = __instance.GetComponentInParent<CharacterWeapon>(); if (!weapon) return;
            try { Measure(weapon, __instance); } catch (Exception e) { Plugin.Log.LogWarning("Handle of " + weapon.name + ": " + e.Message); }
        }
        static void Measure(CharacterWeapon weapon, Awaken.ECS.DrakeRenderer.Authoring.DrakeMeshRenderer r)
        {
            Matrix4x4 to = weapon.transform.worldToLocalMatrix * (Matrix4x4)r.LocalToWorld; var box = r.AABB; Vector3 c = box.Center, e = box.Extents; float low = 0;
            for (int i = 0; i < 8; i++) low = Mathf.Min(low, to.MultiplyPoint3x4(c + new Vector3((i & 1) == 0 ? e.x : -e.x, (i & 2) == 0 ? e.y : -e.y, (i & 4) == 0 ? e.z : -e.z)).y);
            if (!Handles.TryGetValue(weapon.name, out float was) || -low > was) Handles[weapon.name] = -low;
        }

        static CharacterHandBase _asked; static float _spare;
        /// How much of the shaft can still slide through the right hand before its end comes to it.
        internal static float Spare(CharacterHandBase weapon)
        {
            if (!weapon) return 0; if (weapon != _asked) { _asked = weapon; _spare = Handles.TryGetValue(weapon.name, out float end) ? Mathf.Max(0, end - 0.06f) : 0; }
            return _spare;
        }

        /// A weapon made for two hands, held in two.
        static bool Large(Hero hero)
        {
            if (!Hero.TppActive || !hero.IsWeaponEquipped || !(Stance.Melee is TwoHandedFSM fsm) || !Driver.Wanted(fsm)) return false;
            switch (Driver.SetOf(fsm)) { case "GS/": case "CS/": case "GA/": case "GH/": case "PH/": case "SP/": return true; default: return false; }
        }
        /// Clubs and axes are taken a little higher up the shaft, so that there is handle for both hands.
        static void Hold(Hero hero, float dt)
        {
            bool on = hero != null && Plugin.GripHands.Value, one = on && InBoth(hero), big = on && !one && Large(hero);
            var weapon = one || big ? hero.MainHandWeapon : null; var t = weapon ? weapon.transform : null;
            if (_held != t && (t || _on <= 0 || hero == null))
            {
                if (_held) _held.localPosition = _place; _held = t; _on = 0;
                if (t)
                {
                    _long = one && Pole(Driver.SetOf(Stance.Melee)); _big = big || _long; _shaft = one && !_long && Driver.Shafted(_item); _place = t.localPosition; bool known = Handles.TryGetValue(weapon.name, out _end); if (!known) _end = Unknown;
                    Trace.Note("handle", weapon.name, known ? _end.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) : "unknown", "");
                }
            }
            if (!_held) return;
            _on = Mathf.MoveTowards(_on, t ? 1 : 0, dt / 0.15f);
            _held.localPosition = _place + new Vector3(0, -(_shaft ? Mathf.Clamp(Palm + Half - _end, 0, Slide) : 0) * _on, 0);
        }

        /// The last touch on the pose: the left hand on what handle there is, and its fingers round it. A hand that has let go is left alone.
        internal static void Hands(Animator body)
        {
            if (_on <= 0 || !_held) return;
            if (!_arm || !_arm.IsChildOf(body.transform)) Find(body);
            if (!_arm) return;
            float slid = _place.y - _held.localPosition.y, s = _on * _on * (3 - 2 * _on);
            var palm = _hand.TransformPoint(-0.0202f, 0.09f, 0.0023f); var at = _slot.InverseTransformPoint(palm); at.y += _big ? Driver.Slid : 0;      // the left hand goes along with a shaft that slides through the right
            float k = at.y > (_big ? 0.9f : 0.03f) || at.y < (_big ? -0.6f : -0.45f) ? 0 : Mathf.Clamp01((0.16f - Mathf.Sqrt(at.x * at.x + at.z * at.z)) / 0.08f); k = k * k * (3 - 2 * k) * s; if (k <= 0) return;
            float low = Mathf.Min(-(_end + slid - Half), -Beside);
            float y = _big ? Mathf.Max(at.y, low) : Mathf.Clamp(at.y, low, -Beside);      // on a long handle the hands may lie as they like, only not past its end
            var goal = _hand.position + (_slot.TransformPoint(new Vector3(0.004f, y, 0)) - palm) * k;
            Reach(goal);
            for (int i = 0; i < _mine.Length; i++) { var q = _model[i].localRotation; _mine[i].localRotation = Quaternion.Slerp(_mine[i].localRotation, new Quaternion(q.x, -q.y, -q.z, q.w), k); }      // the right hand's grip, mirrored
        }
        static float _second; static Transform _leftSlot; static Vector3 _was;
        /// A second great weapon. The game poses the left hand for the shaft of the first, so the point it is held by lies elsewhere and the
        /// fingers with it. Both are taken from the right hand, mirrored: the handle lies in the palm and the fingers close round it.
        internal static void Second(Animator body, Transform slot, Vector3 palm, float dt)
        {
            if (!slot || (_second <= 0 && !Pair.Shown)) return;
            if (_leftSlot != slot) { _leftSlot = slot; _second = 0; }
            if (_second <= 0) { _was = slot.localPosition; Trace.Note("pair", "held off by", (_was - palm).ToString("0.000"), ""); }
            _second = Mathf.MoveTowards(_second, Pair.Shown ? 1 : 0, dt / 0.1f);
            if (_second <= 0) { slot.localPosition = _was; return; }
            slot.localPosition = Vector3.Lerp(slot.localPosition, palm, _second);
            if (!_arm || !_arm.IsChildOf(body.transform)) Find(body);
            if (!_arm) return;
            for (int i = 0; i < _mine.Length; i++) { var q = _model[i].localRotation; _mine[i].localRotation = Quaternion.Slerp(_mine[i].localRotation, new Quaternion(q.x, -q.y, -q.z, q.w), _second); }
        }
        /// Bends shoulder and elbow so that the hand comes to `goal`; the hand itself keeps its turn and the elbow its side.
        static void Reach(Vector3 goal)
        {
            Vector3 a = _arm.position, f = _fore.position, h = _hand.position, d = goal - a; var turn = _hand.rotation;
            float up = (f - a).magnitude, down = (h - f).magnitude, far = Mathf.Min(d.magnitude, (up + down) * 0.998f); if (far < 0.05f) return; d.Normalize();
            float x = (up * up - down * down + far * far) / (2 * far), y = Mathf.Sqrt(Mathf.Max(up * up - x * x, 0)); var side = Vector3.ProjectOnPlane(f - a, d); if (side.sqrMagnitude < 1e-8f) return;
            var elbow = a + d * x + side.normalized * y;
            _arm.rotation = Quaternion.FromToRotation(f - a, elbow - a) * _arm.rotation;
            _fore.rotation = Quaternion.FromToRotation(_hand.position - _fore.position, a + d * far - _fore.position) * _fore.rotation;
            _hand.rotation = turn;
        }
        static void Find(Animator body)
        {
            const string S = "Root/Hips/Spine/Spine1/Spine2/"; var t = body.transform; _arm = t.Find(S + "LeftShoulder/LeftArm"); if (!_arm) return;
            _fore = _arm.Find("LeftForeArm"); _hand = _fore.Find("LeftHand"); var right = t.Find(S + "RightShoulder/RightArm/RightForeArm/RightHand"); _slot = right.Find("RightHandSlot");
            var mine = new System.Collections.Generic.List<Transform>(); var model = new System.Collections.Generic.List<Transform>();
            foreach (var finger in new[] { "Thumb", "Index", "Middle", "Ring", "Pinky" })
            {
                Transform l = _hand, r = right;
                for (int i = 1; i <= 3; i++) { l = l.Find("LeftHand" + finger + i); r = r.Find("RightHand" + finger + i); if (!l || !r) break; mine.Add(l); model.Add(r); }
            }
            _mine = mine.ToArray(); _model = model.ToArray();
        }

        // --- Both hands strike harder ---
        // ELDEN RING counts half as much strength again for whoever takes his weapon in both hands. Here it is a share of the damage,
        // for any weapon so held, large ones too, and only for blows of that weapon itself.
        static bool _harderOff; static string _told;
        internal static void HarderPrefix(Awaken.TG.Main.Fights.DamageInfo.Damage damage)
        {
            if (_harderOff || damage == null) return;
            try
            {
                float more = Plugin.TwoHandDamage.Value; var hero = Hero.Current; if (more == 1f || more <= 0 || hero == null || damage.DamageDealerPure != hero) return;
                var item = damage.Item; if (item == null || item != hero.MainHandItem || !item.IsMelee || item.IsFists || damage.IsDamageOverTime || damage.Parameters.IsFromProjectile || damage.IsPush) return;
                bool two = InBoth(hero) || Large(hero); string now = item.DisplayName + (two ? " in both hands: damage x" + more.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) : " in one hand: damage as it is");
                if (now != _told) { _told = now; Plugin.Log.LogInfo(now); }
                if (two) damage.RawData.MultiplyMultModifier(more);
            }
            catch (Exception e) { _harderOff = true; Plugin.Log.LogError("Two-handing damage: OFF. " + e); }
        }

        // --- Guarding with the weapon, not with the shield that was put away ---
        internal static void NoShieldPostfix(ref bool __result) { if (InBoth(Hero.Current)) __result = true; }
        internal static void BlockItemPostfix(Hero hero, ref Item __result) { if (InBoth(hero)) __result = hero.MainHandItem; }
        internal static void BlockWeaponPostfix(Hero hero, ref CharacterHandBase __result) { if (InBoth(hero)) __result = hero.MainHandWeapon; }
        /// With two weapons the game's light attacks go from hand to hand.
        internal static void MainHandPostfix(ref bool __result) { if (InBoth(Hero.Current)) __result = true; }
    }
}

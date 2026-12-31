using System;
using System.Reflection;
using Awaken.CommonInterfaces;
using Awaken.TG.Main.Animations.FSM.Heroes.Machines;
using Awaken.TG.Main.Character;
using Awaken.TG.Main.Heroes;
using Awaken.TG.Main.Heroes.Combat;
using Awaken.TG.Main.Heroes.Items;
using Awaken.TG.Main.Heroes.Items.Attachments;
using HarmonyLib;
using UnityEngine;

namespace ERCombatTG
{
    /// Two great weapons of a kind, one in each hand, as in ELDEN RING. The game can only equip one: the other stays where the player
    /// has put it, in another weapon slot or in the bag, and is only shown in the left hand and struck with. Nothing about it reaches a saved game.
    internal static class Pair
    {
        internal static Item Partner { get; private set; }
        internal static bool On { get; private set; }
        /// The second weapon is in the left hand to be seen.
        internal static bool Shown { get { return On && !_off && _model && _model.activeSelf; } }
        internal const float Cost = 1.5f;
        static bool _off, _vsg; static float _look; static Item _asked;

        internal static bool Big(string set) { return set == "BG/" || set == "BC/" || set == "BA/" || set == "BH/"; }
        /// The moves of the pair, for a set that is held in two hands; null when there is no second weapon.
        internal static string Set(string set)
        {
            if (Partner == null || _off) return null;
            string twin = set == "GS/" ? "BG/" : set == "CS/" ? "BC/" : set == "GA/" ? "BA/" : set == "GH/" ? "BH/" : null;
            return twin != null && Library.Moves.ContainsKey(twin + "Light1") ? twin : null;
        }

        /// Before the grip changes: is there another one like it? One laid ready in another weapon slot comes first, then one of the very same sort.
        internal static Item Find(Hero hero, Item main)
        {
            if (_off || !Plugin.GreatPairs.Value || !Library.Moves.ContainsKey("BH/Light1") || hero == null || main == null || !main.IsTwoHanded) return null;
            try
            {
                Item found = null;
                foreach (var slot in hero.HeroItems.Loadouts) { var item = slot?.PrimaryItem; if (Fits(item, main) && (found == null || (found.Template != main.Template && item.Template == main.Template))) found = item; }
                if (found == null && Plugin.PairFromBag.Value)
                    foreach (var item in hero.HeroItems.Items) if (Fits(item, main) && (found == null || (found.Template != main.Template && item.Template == main.Template))) found = item;
                if (found == null && Plugin.PairFromBag.Value && main.Quantity > 1) found = main;
                Plugin.Log.LogInfo(found == null ? "No second weapon like " + main.DisplayName + " to take in the left hand" : "A great weapon in each hand: " + main.DisplayName + " and " + found.DisplayName); return found;
            }
            catch (Exception e) { Fail(e); return null; }
        }
        /// The grip has changed: with this second weapon, or with none.
        internal static void Take(Item second) { Partner = _off ? null : second; }
        static bool Fits(Item item, Item main) { return item != null && item != main && !item.HasBeenDiscarded && !item.HiddenOnUI && item.IsTwoHanded && item.IsWeapon && Driver.Alike(item, main); }

        internal static void Tick(Hero hero, Item held)
        {
            if (_off) return;
            try
            {
                if (Partner != null && Time.unscaledTime >= _look)
                {
                    _look = Time.unscaledTime + 0.25f;
                    if (Partner.HasBeenDiscarded || (hero != null && Partner.Owner != hero) || (Partner == held && held.Quantity < 2)) Partner = null;      // sold, dropped or stored away
                }
                var melee = Stance.Melee;
                bool on = hero != null && Partner != null && held != null && hero.MainHandItem == held && Plugin.GreatPairs.Value && (melee == null || (melee is TwoHandedFSM && Big(Driver.SetOf(melee))));
                if (on != On || (on && _asked != Partner)) { On = on; _asked = Partner; Weigh(hero ?? Hero.Current); Free(); }
                Model(hero);
            }
            catch (Exception e) { Fail(e); }
        }
        static void Fail(Exception e) { _off = true; On = false; Partner = null; try { Drop(); } catch (Exception) { } Plugin.Log.LogError("Great weapons in both hands: OFF. " + e); }

        // --- What is seen ---
        static GameObject _model; static Item _shown; static Awaken.TG.Assets.ARAssetReference _asset; static bool _loading; static int _turn; static float _retry;
        static void Model(Hero hero)
        {
            var main = On ? hero.MainHandWeapon : null; bool drawn = main && hero.IsWeaponEquipped && hero.OffHand && hero.MainHand && main.gameObject.activeInHierarchy && main.transform.IsChildOf(hero.MainHand);
            if (_shown != null && (_shown != Partner || (!_model && !_loading))) Drop();
            if (!drawn) { if (_model && _model.activeSelf) _model.SetActive(false); return; }
            if (_shown == null) { if (Time.unscaledTime >= _retry) Load(hero); return; }
            if (!_model) return;
            if (_model.transform.parent != hero.OffHand) _model.transform.SetParent(hero.OffHand, false);
            if (!_model.activeSelf)
            {
                if (_shown.Template == hero.MainHandItem.Template) { var t = main.transform; _model.transform.localPosition = t.localPosition; _model.transform.localRotation = t.localRotation; _model.transform.localScale = t.localScale; }
                _model.SetActive(true); Trace.Note("pair", "left hand", _model.name, _model.transform.localPosition.ToString("0.000"));
            }
        }
        static void Load(Hero hero)
        {
            _shown = Partner; int turn = ++_turn; var asset = _asset = Partner.TryGetElement<ItemEquip>()?.GetHeroItem(hero);
            if (asset == null || !asset.IsSet) { Plugin.Log.LogWarning("No model for " + Partner.DisplayName); throw new InvalidOperationException("no model"); }
            _loading = true;
            asset.LoadAsset<GameObject>().OnComplete(h =>
            {
                if (turn != _turn) return;
                _loading = false;
                try
                {
                    var now = Hero.Current; if (!h.Result || now == null || !now.OffHand) { Drop(); _retry = Time.unscaledTime + 2; Plugin.Log.LogWarning("The left hand's weapon did not load; trying again."); return; }
                    // Made asleep inside something asleep, so that nothing in it wakes up as a weapon of its own.
                    var cot = new GameObject("ERCombatTG pair"); cot.SetActive(false);
                    var made = UnityEngine.Object.Instantiate(h.Result, cot.transform, false); made.name = "ERCombatTG_" + h.Result.name;
                    made.SetUnityRepresentation(new IWithUnityRepresentation.Options { linkedLifetime = true, movable = true });
                    made.SetActive(false);
                    foreach (var hand in made.GetComponentsInChildren<CharacterHandBase>(true)) { Gone?.SetValue(hand, true); hand.enabled = false; UnityEngine.Object.Destroy(hand); }
                    foreach (var c in made.GetComponentsInChildren<Collider>(true)) c.enabled = false;
                    foreach (var r in made.GetComponentsInChildren<Rigidbody>(true)) { r.detectCollisions = false; r.useGravity = false; r.isKinematic = true; }
                    foreach (var a in made.GetComponentsInChildren<Animator>(true)) a.enabled = false;
                    foreach (var a in made.GetComponentsInChildren<AudioSource>(true)) a.enabled = false;
                    foreach (var r in made.GetComponentsInChildren<TrailRenderer>(true)) r.enabled = false;
                    made.transform.SetParent(now.OffHand, false); UnityEngine.Object.Destroy(cot); _model = made;
                }
                catch (Exception e) { Fail(e); }
            });
        }
        static readonly FieldInfo Gone = AccessTools.Field(typeof(CharacterHandBase), "_hasBeenDiscarded");
        static void Drop()
        {
            _turn++; _loading = false; _shown = null; if (_model) UnityEngine.Object.Destroy(_model); _model = null;
            var asset = _asset; _asset = null; asset?.ReleaseAsset();
        }

        // --- Visible Sheathed Gear hangs what is in the other slots on the body; what is in the hand is not also on the back ---
        static MethodInfo _again;
        static void Free()
        {
            if (!_vsg)
            {
                _vsg = true; var filter = AccessTools.TypeByName("VSG.WeaponVisibilityFilter"); var hidden = filter == null ? null : AccessTools.Method(filter, "IsHidden"); if (hidden == null) return;
                try { new Harmony("ercombattg.pair").Patch(hidden, postfix: new HarmonyMethod(typeof(Pair).GetMethod("HiddenPostfix", BindingFlags.Static | BindingFlags.NonPublic))); _again = AccessTools.Method(AccessTools.TypeByName("VSG.QuickSlotWeaponDisplay"), "RequestRefresh"); }
                catch (Exception e) { Plugin.Log.LogWarning("The second weapon may show on the back as well: " + e.Message); }
            }
            try { _again?.Invoke(null, new object[] { 0f }); } catch (Exception) { _again = null; }
        }
        static void HiddenPostfix(Item __0, ref bool __result) { if (On && __0 != null && __0 == Partner && __0 != Hero.Current?.MainHandItem) __result = true; }

        // --- What it weighs ---
        internal static MethodInfo Recount; static bool _light;
        static void Weigh(Hero hero)
        {
            if (Recount == null || hero == null || !Plugin.PairWeight.Value) return; var load = hero.TryGetElement<ArmorWeight>(); if (load == null) return;
            Recount.Invoke(load, null); var c = System.Globalization.CultureInfo.InvariantCulture;
            Plugin.Log.LogInfo("Equipment weight " + load.EquipmentWeight.ToString("0.0", c) + " of " + load.MaxEquipmentWeight.ToString("0.0", c) + ": " + load.ArmorWeightType?.EnumName + (On ? ", both great weapons counted" : ""));
        }
        /// The game counts armour alone. Two great weapons at once count as well, both of them.
        internal static void WeightPostfix(ref float __result)
        {
            if (_light || !On || !Plugin.PairWeight.Value) return;
            try { var main = Hero.Current?.MainHandItem; if (main != null && Partner != null) __result += main.Weight + Partner.Weight; } catch (Exception e) { _light = true; Plugin.Log.LogError("Weight of a pair: OFF. " + e); }
        }

        // --- The left hand's blow ---
        // The game's own weapon does the striking for both: for the left hand it is asked again, from where the left weapon is, and with that weapon's own strength.
        internal static MethodInfo Sweeping; internal static FieldInfo Attack, Pivot; static Transform _edge; static bool _inner; static int _at = -10; static Vector3 _pos, _fwd; static Quaternion _rot;
        internal static bool Inner { get { return _inner; } }
        internal static void Left(CharacterWeapon weapon, float dt, FieldInfo pos, FieldInfo fwd, FieldInfo rot)
        {
            var hero = Hero.Current; var pivot = weapon.ColliderPivot; if (!pivot || !hero.OffHand || Partner == null || _inner) return;
            if (!_edge) _edge = new GameObject("ERCombatTG edge").transform;
            var from = weapon.transform; var to = _model && _model.activeInHierarchy ? _model.transform : hero.OffHand;
            _edge.SetPositionAndRotation(to.TransformPoint(from.InverseTransformPoint(pivot.position)), to.rotation * (Quaternion.Inverse(from.rotation) * pivot.rotation));
            if (Time.frameCount - _at > 1) { _pos = _edge.position; _fwd = _edge.forward; _rot = _edge.rotation; }
            object p = pos.GetValue(weapon), f = fwd.GetValue(weapon), r = rot.GetValue(weapon), blow = Attack.GetValue(weapon);
            _inner = true;
            try
            {
                var mine = (Awaken.TG.Main.Fights.DamageInfo.AttackParameters)blow; mine.Item = Partner; Attack.SetValue(weapon, mine);
                pos.SetValue(weapon, _pos); fwd.SetValue(weapon, _fwd); rot.SetValue(weapon, _rot); Pivot.SetValue(weapon, _edge);
                Sweeping.Invoke(weapon, new object[] { dt });
                _pos = _edge.position; _fwd = _edge.forward; _rot = _edge.rotation; _at = Time.frameCount;
            }
            finally { _inner = false; Pivot.SetValue(weapon, pivot); pos.SetValue(weapon, p); fwd.SetValue(weapon, f); rot.SetValue(weapon, r); Attack.SetValue(weapon, blow); }
        }
        internal static void Broken(Exception e) { Fail(e); }
    }
}

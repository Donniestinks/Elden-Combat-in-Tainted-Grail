using System;
using System.Collections.Generic;
using Awaken.TG.Main.AI.Combat.Behaviours.BaseBehaviours;
using Awaken.TG.Main.Fights.NPCs;
using Awaken.TG.Main.Heroes;
using UnityEngine;

namespace ERCombatTG
{
    /// What a critical hit does to the one who takes it, as in ELDEN RING: run through, thrown down, and slowly up again. For people only;
    /// beasts and monsters are put together differently and stagger the game's own way. The game holds him in its stagger all the
    /// while and moves him by its own means, so walls stop him; should he die of it, the game takes over from the pose he is in.
    internal static class Victim
    {
        const float Fps = 30f, In = 0.12f, Out = 0.35f; const int Early = 10;
        static NpcElement _npc; static Move _move; static Transform[] _bones; static float _f, _w, _start, _face, _size, _tall, _since; static bool _going, _off; static Vector3 _from, _draw; static float _until;
        static readonly List<Collider> Passed = new List<Collider>(); static Collider _hero;
        static readonly Dictionary<Animator, Transform[]> Fitted = new Dictionary<Animator, Transform[]>();

        internal static bool Going { get { return _going; } }
        static NpcElement _last; static float _lastAt = -10;
        internal static bool JustUp(NpcElement npc) { return _last == npc && Time.time - _lastAt < 1.5f; }
        internal static bool Busy(NpcElement npc) { return _npc != null && _npc == npc; }
        /// The game's stagger has steps of its own; while he goes through ELDEN RING's they would carry him off besides.
        internal static bool RootPrefix(Awaken.TG.Main.AI.Movement.Controllers.NpcController __instance) { return !_going || _npc == null || _npc.Controller != __instance; }
        /// How long he is to be held.
        internal static float Length { get { return (_move.Frames - Early) / Fps; } }

        internal static bool Begin(NpcElement npc, bool back, Vector3 way, Vector3 place, float stab)
        {
            Move move; if (_off || !Plugin.Reactions.Value || !Library.Moves.TryGetValue(back ? "Hurt/Backstab" : "Hurt/Riposte", out move) || npc.EnemyBaseClass.TryGetElement<StaggerBehaviour>() == null) return false;
            if (_npc != null) End("again");
            var bones = Fit(npc); if (bones == null) return false;
            _npc = npc; _move = move; _bones = bones; _f = _w = _since = 0; _going = true; _from = npc.Coords; _draw = place - _from; _draw.y = 0; _until = stab - 2; _size = bones[0].parent.lossyScale.y;
            _start = npc.Controller.transform.eulerAngles.y; _face = Mathf.Atan2(way.x, way.z) * Mathf.Rad2Deg + (back ? 0 : 180);
            // The two stand closer, and he falls past the hero: neither is in the other's way for that long.
            _hero = Hero.Current.VHeroController.Controller; Passed.Clear();
            if (_hero) foreach (var c in npc.Controller.GetComponentsInChildren<Collider>()) if (c.enabled && !c.isTrigger && !Physics.GetIgnoreCollision(_hero, c)) { Physics.IgnoreCollision(_hero, c, true); Passed.Add(c); }
            return true;
        }
        /// Whether his body is built like the hero's. Lengths may differ, the way the bones point may not.
        static Transform[] Fit(NpcElement npc)
        {
            var c = npc.Controller; if (!c || c.RichAI == null) return null; var a = c.Animator ? c.Animator : c.GetComponentInChildren<Animator>(); if (!a) return null;
            if (Fitted.TryGetValue(a, out var known) && (known == null || known[0])) return known;
            if (Fitted.Count > 64) Fitted.Clear(); var hero = Driver.Bones; if (hero == null) return null;
            var bones = new Transform[Library.Bones.Length]; string odd = null;
            for (int i = 0; i < bones.Length && odd == null; i++)
            {
                string path = Library.Bones[i]; if (path.EndsWith("Slot")) continue; bones[i] = a.transform.Find(path); if (path.Contains("Fix") || path.EndsWith("Wrist")) continue;
                if (!bones[i]) { odd = "no " + path; break; }
                if (i == 0) continue; Vector3 p = bones[i].localPosition, q = hero[i].localPosition; if (q.magnitude < 0.02f) continue;
                if (Vector3.Angle(p, q) > 14 || p.magnitude < q.magnitude * 0.6f || p.magnitude > q.magnitude * 1.7f) odd = path + " " + p.ToString("0.000");
            }
            Plugin.Log.LogInfo("Critical hits on " + (npc.Template ? npc.Template.name : "?") + ": " + (odd == null ? "ELDEN RING's reactions" : "the game's stagger (" + odd + ")"));
            Fitted[a] = odd == null ? bones : null; if (odd != null) return null;
            return bones;
        }
        /// His legs against the hero's: how high the hips are carried.
        static float Tall()
        {
            float his = 0, ours = 0; var hero = Driver.Bones;
            for (int i = 0; i < _bones.Length; i++) if (Library.Bones[i].EndsWith("LeftUpLeg/LeftLeg") || Library.Bones[i].EndsWith("LeftLeg/LeftFoot")) { his += _bones[i].localPosition.magnitude; ours += hero[i].localPosition.magnitude; }
            return ours > 0.1f ? his / ours : 1;
        }
        // Getting up after a riposte he turns about, a turn the clip keeps apart from the pose: radians at every eighth frame from 96 on.
        static readonly float[] Turn = { 0, -0.17f, -0.68f, -1.39f, -2.14f, -2.77f, -3.13f, -Mathf.PI };
        static float Turned(float f) { if (_move.Name != "Hurt/Riposte" || f <= 96) return 0; f = (f - 96) / 8; int i = (int)f; return (i >= Turn.Length - 1 ? Turn[Turn.Length - 1] : Mathf.Lerp(Turn[i], Turn[i + 1], f - i)) * Mathf.Rad2Deg; }

        static float Drawn(float f) { f = Mathf.Clamp01(f / _until); return f * f * (3 - 2 * f); }
        /// Once a frame, over the pose the game has given him.
        internal static void Draw()
        {
            if (_npc == null) return;
            try
            {
                if (_npc.HasBeenDiscarded || !_npc.IsAlive || _npc.IsInRagdoll || !_bones[0] || Hero.Current == null) { End("gone"); return; }
                float dt = Time.deltaTime; if (dt <= 0) return; float before = _f; _since += dt;
                if (Crit.On && Crit.Whom == _npc) _f = Mathf.Max(_f, Driver.At); else _f += dt * Fps;      // blow for blow with the hero, then by himself
                var held = _npc.EnemyBaseClass.CurrentBehaviour.Get() as StaggerBehaviour; float last = _move.Frames - Early;
                if (_going && (_f >= last || (held == null && _since > 0.3f))) { _going = false; Trace.Note("victim", _move.Name, _f >= last ? "up again" : "let go at " + _f.ToString("0"), (_npc.Coords - _from).magnitude.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)); }
                if (_going && held != null) Crit.Left.SetValue(held, (last - _f) / Fps + 0.05f);
                _w = Mathf.MoveTowards(_w, _going ? 1 : 0, dt / (_going ? In : Out)); if (_w <= 0) { End(null); return; }

                if (_going)
                {
                    var c = _npc.Controller; float yaw = Mathf.LerpAngle(_start, _face, Mathf.Clamp01(_f / 7)) + Turned(_f); c.SetRotationInstant(yaw);
                    var d = _move.TravelAt(Mathf.Min(_f, _move.Frames - 1)) - _move.TravelAt(Mathf.Min(before, _move.Frames - 1));
                    c.RichAI.Move(Quaternion.Euler(0, _face, 0) * new Vector3(d.x, 0, d.y) * _size + _draw * (Drawn(_f) - Drawn(before))); c.FinalizeMovement(true);
                }
                float t = Mathf.Min(_f, _move.Frames - 1), w = _w * _w * (3 - 2 * _w); int a = _move.Index(ref t), b = Math.Min(a + 1, _move.Frames - 1), n = _bones.Length; if (before <= 0 || _tall <= 0) _tall = Tall();
                for (int i = 0; i < n; i++)
                {
                    if (!_bones[i]) continue; var q = Quaternion.Slerp(_move.Rot[a * n + i], _move.Rot[b * n + i], t);
                    _bones[i].localRotation = w < 1 ? Quaternion.Slerp(_bones[i].localRotation, q, w) : q;
                }
                _bones[0].localPosition = Vector3.Lerp(_bones[0].localPosition, Vector3.Lerp(_move.Hips[a], _move.Hips[b], t) * _tall, w);
            }
            catch (Exception e) { _off = true; End("error"); Plugin.Log.LogError("Enemy reactions: OFF. " + e); }
        }
        static void End(string why)
        {
            if (why != null) Trace.Note("victim", _move.Name, why, _f.ToString("0"));
            foreach (var c in Passed) if (c && _hero) Physics.IgnoreCollision(_hero, c, false);
            Passed.Clear(); _last = _npc; _lastAt = Time.time; _npc = null; _going = false; _w = 0; _tall = 0;
        }
    }
}

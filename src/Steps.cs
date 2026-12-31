using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Awaken.TG.Main.Heroes;
using Awaken.TG.Main.Heroes.FootSteps;
using FMODUnity;
using UnityEngine;

namespace ERCombatTG
{
    /// ELDEN RING's footsteps, at the moments its animations set them down: walking, running, landing, in an attack and after a roll.
    /// The game is still asked for every step, for what is underfoot and for who hears it; only its sound is left out.
    internal static class Steps
    {
        struct Cue { internal float At; internal int Kind; }      // 1000 a walking step, 2000 a running one, 3000 and 3100 a landing
        static readonly Dictionary<string, Cue[]> Table = new Dictionary<string, Cue[]>(); static bool _read, _off;
        static string _ground = "dirt", _clip; static float _was, _last = -10, _asked = -10, _busy = -10; static bool _ours; static int _lastKind;

        static bool Ready
        {
            get
            {
                if (_off || !Plugin.StepSounds.Value) return false;
                if (!_read) { _read = true; try { Read(); } catch (Exception e) { Fail(e); } }
                return Table.Count > 0 && Sound.Has("step1000-dirt") && Sound.Has("step2000-dirt");
            }
        }
        static void Read()
        {
            string path = Path.Combine(BepInEx.Paths.BepInExRootPath, "ERCombatTG", "steps_tg.txt"); if (!File.Exists(path)) return;
            foreach (var line in File.ReadAllLines(path))
            {
                var w = line.Split('\t'); if (w.Length < 2) continue; var cues = new Cue[w.Length - 1];
                for (int i = 1; i < w.Length; i++) { var c = w[i].Split(':'); cues[i - 1] = new Cue { At = float.Parse(c[0], CultureInfo.InvariantCulture), Kind = int.Parse(c[1], CultureInfo.InvariantCulture) }; }
                Table[w[0]] = cues;
            }
            Plugin.Log.LogInfo("Footsteps: " + Table.Count + " animations timed");
        }
        static void Fail(Exception e) { _off = true; Plugin.Log.LogError("Footsteps: OFF. " + e); }
        /// While the hero moves in ELDEN RING's way, his steps are heard from here.
        static bool Active { get { return Ready && (Time.time - _busy < 0.25f || Stance.Weight > 0.5f); } }

        /// The legs' own clip at frame `f`.
        internal static void Walk(string clip, float f, bool loop)
        {
            if (!Ready) return;
            try { if (clip != _clip) { _clip = clip; _was = loop ? f : -1; } Pass(clip, _was, f, true, loop); _was = f; } catch (Exception e) { Fail(e); }
        }
        /// An attack, a roll or sitting down. Nobody listens for the feet of a man who is fighting.
        internal static void Move(string clip, float before, float f, bool noise)
        {
            if (!Ready) return; _busy = Time.time; _clip = null;
            try { Pass(clip, before <= 0 ? -1 : before, f, noise, false); } catch (Exception e) { Fail(e); }
        }
        static void Pass(string clip, float before, float f, bool noise, bool loop)
        {
            if (!Table.TryGetValue(clip, out var cues)) return; int kind = 0;
            foreach (var c in cues) if (loop && f < before ? c.At > before || c.At <= f : c.At > before && c.At <= f) kind = Math.Max(kind, c.Kind);
            if (kind > 0) Down(kind, noise);
        }
        static void Down(int kind, bool noise)
        {
            if (Time.time - _last < 0.12f && kind <= _lastKind) return; _last = Time.time; _lastKind = kind;
            var hero = Hero.Current; bool low = hero.IsCrouching;
            if (noise) { _asked = Time.time; _ours = true; try { Sound.GameStep(low ? 1 : 0); } finally { _ours = false; } }
            Sound.Recording("step" + kind + "-" + _ground, (kind == 1000 ? 1.5f : kind == 2000 ? 1f : 0.6f) * (low ? 0.6f : 1f) * Plugin.StepVolume.Value, true);
            if (Time.time - _told > 1f) { _told = Time.time; Trace.Note("step", kind.ToString(), _ground, ""); }
        }
        static float _told;

        // --- The game's own steps -------------------------------------------
        /// Its clips set feet down too, at their own moments: not while ours are heard.
        internal static bool FootStepPrefix() { return _ours || !Active; }
        internal static void Own(Action step) { _ours = true; try { step(); } finally { _ours = false; } }
        /// By now it has worked out the ground.
        internal static bool PlayPrefix(UnityEngine.Object __2, FMODParameter[] __3)
        {
            if (!(__2 is VHeroFootsteps) || __3 == null) return true;
            try
            {
                string best = null; float most = 0;
                foreach (var p in __3) if (p.name != null && p.name.StartsWith("FTS_", StringComparison.Ordinal) && p.value > most) { most = p.value; best = p.name; }
                if (best != null) _ground = Ground(best);
                if (!Ready || Time.time - _asked > 0.5f) return true;
                _asked = -10; return false;
            }
            catch (Exception e) { Fail(e); return true; }
        }
        static string Ground(string name)
        {
            switch (name)
            {
                case "FTS_Stone": return "rock"; case "FTS_Wood": return "wood"; case "FTS_Gravel": return "gravel"; case "FTS_Mud": return "mud"; case "FTS_Puddle": return "water";
                case "FTS_Snow": return "snow"; case "FTS_Sand": return "sand"; case "FTS_Cloth": return "cloth"; case "FTS_Metal": case "FTS_Oldsteel": return "metal"; default: return "dirt";
            }
        }
    }
}

using System;
using System.Collections.Generic;
using Awaken.ECS.DrakeRenderer.Authoring;
using Awaken.TG.Assets;
using Awaken.TG.Main.Heroes;
using Awaken.TG.Main.Heroes.Combat;
using Awaken.TG.Main.Heroes.Items;
using Awaken.TG.Main.Heroes.Items.Attachments;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.Rendering;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace ERCombatTG
{
    /// Light that lies on the blade itself: a few thin skins over the weapon's own shape, from above the guard to the point.
    /// The game's weapons are not ordinary renderers by the time they are in the hand, so the shape is read from what they are made from.
    internal static class Shine
    {
        sealed class Shape { internal Mesh Skin; internal bool Bad; internal ARAssetReference From; internal ARAsyncOperationHandle<GameObject> Prefab; internal List<AsyncOperationHandle<Mesh>> Meshes; internal List<Matrix4x4> Places; }
        static readonly Dictionary<ItemTemplate, Shape> Shapes = new Dictionary<ItemTemplate, Shape>();
        // How far from the surface each skin lies, in metres, and how much light it adds.
        static readonly float[] Off = { 0.0015f, 0.006f, 0.013f, 0.024f }, Light = { 0.10f, 0.045f, 0.022f, 0.011f };
        static readonly Color Moon = new Color(1.1f, 2.1f, 4.2f);

        /// The skins for what is in his hand, or null while they are being made or if they cannot be.
        internal static Mesh For(Hero hero, Item item, CharacterWeapon weapon)
        {
            var t = item?.Template; if (!t) return null;
            if (!Shapes.TryGetValue(t, out var s)) Shapes[t] = s = Begin(hero, item);
            if (s.Bad || s.Skin) return s.Skin;
            try { Go(s, weapon, item.DisplayName); } catch (Exception e) { s.Bad = true; Plugin.Log.LogWarning("Light on \"" + item.DisplayName + "\": " + e); Free(s); }
            return s.Skin;
        }
        static Shape Begin(Hero hero, Item item)
        {
            var s = new Shape();
            try { s.From = item.TryGetElement<ItemEquip>()?.GetHeroItem(hero)?.DeepCopy(); if (s.From == null || !s.From.IsSet) s.Bad = true; else s.Prefab = s.From.LoadAsset<GameObject>(); }
            catch (Exception e) { s.Bad = true; Plugin.Log.LogWarning("Light on \"" + item.DisplayName + "\": " + e.Message); }
            return s;
        }
        static void Free(Shape s)
        {
            try { if (s.Meshes != null) foreach (var h in s.Meshes) if (h.IsValid()) Addressables.Release(h); s.Meshes = null; if (s.From != null) s.From.ReleaseAsset(); s.From = null; } catch (Exception e) { Plugin.Log.LogWarning("Light: " + e.Message); }
        }
        static void Go(Shape s, CharacterWeapon weapon, string name)
        {
            if (s.Meshes == null)
            {
                if (!s.Prefab.IsDone) return; var prefab = s.Prefab.Result; if (!prefab) throw new Exception("its model is not there");
                var root = prefab.GetComponentInChildren<CharacterWeapon>(true); if (!root) throw new Exception("no weapon in its model");
                s.Meshes = new List<AsyncOperationHandle<Mesh>>(); s.Places = new List<Matrix4x4>(); var into = root.transform.worldToLocalMatrix;
                var all = prefab.GetComponentsInChildren<DrakeMeshRenderer>(true); bool near = Array.Exists(all, r => (r.LodMask & 1) != 0);
                foreach (var r in all) { if (near && (r.LodMask & 1) == 0) continue; if (r.MeshReference == null || !r.MeshReference.RuntimeKeyIsValid()) continue; s.Meshes.Add(Addressables.LoadAssetAsync<Mesh>(r.MeshReference.RuntimeKey)); s.Places.Add(into * (Matrix4x4)r.LocalToWorld); }
                if (s.Meshes.Count == 0) throw new Exception("no shape in its model (" + all.Length + ")");
            }
            foreach (var h in s.Meshes) if (!h.IsDone) return;
            var pivot = weapon.ColliderPivot; if (!pivot) return; var way = weapon.transform.InverseTransformPoint(pivot.position); if (way.magnitude < 0.1f) throw new Exception("its length is unknown"); way.Normalize();
            var points = new List<Vector3>(); var corners = new List<int>();
            for (int i = 0; i < s.Meshes.Count; i++) if (s.Meshes[i].Result) Read(s.Meshes[i].Result, s.Places[i], points, corners);
            s.Skin = Skin(points.ToArray(), corners.ToArray(), way, out string told); Free(s);
            Plugin.Log.LogInfo("Light on \"" + name + "\": " + told);
        }

        // --- The shape, also when the game keeps it on the graphics card only ---
        static void Read(Mesh m, Matrix4x4 place, List<Vector3> points, List<int> corners)
        {
            int first = points.Count; Vector3[] v; int[] t;
            if (m.isReadable) { v = m.vertices; t = m.triangles; }
            else
            {
                int stream = m.GetVertexAttributeStream(VertexAttribute.Position), at = m.GetVertexAttributeOffset(VertexAttribute.Position), wide = m.GetVertexBufferStride(stream); var kind = m.GetVertexAttributeFormat(VertexAttribute.Position);
                if (kind != VertexAttributeFormat.Float32 && kind != VertexAttributeFormat.Float16) throw new Exception("its points are kept as " + kind);
                var raw = new byte[m.vertexCount * wide]; using (var b = m.GetVertexBuffer(stream)) b.GetData(raw);
                v = new Vector3[m.vertexCount];
                for (int i = 0; i < v.Length; i++) { int p = i * wide + at; v[i] = kind == VertexAttributeFormat.Float32 ? new Vector3(BitConverter.ToSingle(raw, p), BitConverter.ToSingle(raw, p + 4), BitConverter.ToSingle(raw, p + 8)) : new Vector3(Mathf.HalfToFloat(BitConverter.ToUInt16(raw, p)), Mathf.HalfToFloat(BitConverter.ToUInt16(raw, p + 2)), Mathf.HalfToFloat(BitConverter.ToUInt16(raw, p + 4))); }
                var list = new List<int>(); bool small = m.indexFormat == IndexFormat.UInt16;
                using (var b = m.GetIndexBuffer())
                {
                    var data = new byte[b.count * b.stride]; b.GetData(data);
                    for (int s = 0; s < m.subMeshCount; s++) { var d = m.GetSubMesh(s); if (d.topology != MeshTopology.Triangles) continue; for (int i = d.indexStart; i < d.indexStart + d.indexCount; i++) list.Add((small ? BitConverter.ToUInt16(data, i * 2) : BitConverter.ToInt32(data, i * 4)) + d.baseVertex); }
                }
                t = list.ToArray();
            }
            foreach (var p in v) points.Add(place.MultiplyPoint3x4(p)); foreach (int i in t) corners.Add(first + i);
        }

        /// `way`: from the hand to the point. Pure sums, no engine.
        internal static void Lay(Vector3[] p, int[] t, Vector3 way, out List<Vector3> V, out List<Color> C, out List<int> T, out string told)
        {
            V = new List<Vector3>(); C = new List<Color>(); T = new List<int>(); float tip = 0; foreach (var q in p) tip = Mathf.Max(tip, Vector3.Dot(q, way));
            // The guard is where the weapon is widest, in the part nearest the hand. The blade begins just above it.
            const float bin = 0.015f; int bins = Mathf.Clamp((int)(tip * 0.4f / bin), 1, 200); var wide = new float[bins];
            foreach (var q in p) { float k = Vector3.Dot(q, way); int b = (int)(k / bin); if (k >= 0 && b < bins) wide[b] = Mathf.Max(wide[b], (q - way * k).magnitude); }
            int guard = 0; for (int b = 1; b < bins; b++) if (wide[b] > wide[guard]) guard = b; for (int b = Mathf.Min(bins - 1, guard + 4); b > guard; b--) if (wide[b] > wide[guard] * 0.8f && wide[b] > 0.05f) { guard = b; break; } float from = (guard + 1) * bin;
            // One direction outwards for every place, whichever faces meet there, so that the skins do not tear at the edges.
            var same = new Dictionary<Vector3Int, int>(); var of = new int[p.Length]; var at = new List<Vector3>(); var side = new List<Vector3>();
            for (int i = 0; i < p.Length; i++) { var key = new Vector3Int(Mathf.RoundToInt(p[i].x * 20000), Mathf.RoundToInt(p[i].y * 20000), Mathf.RoundToInt(p[i].z * 20000)); if (!same.TryGetValue(key, out int n)) { same[key] = n = at.Count; at.Add(p[i]); side.Add(Vector3.zero); } of[i] = n; }
            for (int i = 0; i + 2 < t.Length; i += 3) { int a = of[t[i]], b = of[t[i + 1]], c = of[t[i + 2]]; var n = Vector3.Cross(at[b] - at[a], at[c] - at[a]); side[a] += n; side[b] += n; side[c] += n; }
            float inside = 0; for (int i = 0; i < at.Count; i++) { var o = at[i] - way * Vector3.Dot(at[i], way); inside += Vector3.Dot(o, side[i].normalized); } float turn = inside < 0 ? -1 : 1;      // a mirrored model has its faces the other way round
            for (int skin = 0; skin < Off.Length; skin++)
            {
                var to = new int[at.Count]; for (int i = 0; i < to.Length; i++) to[i] = -1; int kept = 0;
                for (int i = 0; i + 2 < t.Length; i += 3)
                {
                    int a = of[t[i]], b = of[t[i + 1]], c = of[t[i + 2]]; if (a == b || b == c || a == c) continue;
                    if (Vector3.Dot(at[a], way) < from && Vector3.Dot(at[b], way) < from && Vector3.Dot(at[c], way) < from) continue;
                    foreach (int n in new[] { a, b, c })
                    {
                        if (to[n] < 0)
                        {
                            float k = Vector3.Dot(at[n], way), up = Mathf.Clamp01((k - from) / Mathf.Max(0.12f, (tip - from) * 0.2f)); up = up * up * (3 - 2 * up);
                            to[n] = V.Count; V.Add(at[n] + side[n].normalized * (turn * Off[skin] * (0.3f + 0.7f * up))); C.Add(new Color(Moon.r, Moon.g, Moon.b, Light[skin] * up));
                        }
                        T.Add(to[n]);
                    }
                    kept++;
                }
            }
            told = p.Length + " points, blade from " + from.ToString("0.00") + " to " + tip.ToString("0.00") + " m";
        }
        static Mesh Skin(Vector3[] p, int[] t, Vector3 way, out string told)
        {
            Lay(p, t, way, out var V, out var C, out var T, out told); if (T.Count == 0) throw new Exception("nothing of it is a blade: " + told);
            var m = new Mesh { hideFlags = HideFlags.HideAndDontSave, indexFormat = IndexFormat.UInt32 }; m.SetVertices(V); m.SetColors(C); m.uv = new Vector2[V.Count]; m.SetTriangles(T, 0); m.RecalculateBounds(); return m;
        }
    }
}

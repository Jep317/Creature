using System.Collections.Generic;
using Creature.Simulation;
using UnityEngine;

namespace Creature.Levels
{
    /// <summary>
    /// Affichage du brouillard : texture sur le sol et objets cachés ou assombris.
    /// Ne touche qu'aux rendus (jamais aux objets eux-mêmes ni à la physique) : sans effet sur les perceptions.
    /// Dans une zone découverte mais hors de vue, un objet reste dans son dernier état vu.
    /// </summary>
    public sealed class FogView
    {
        public static readonly Color32 NeverColor = new Color32(16, 18, 24, 255);
        public static readonly Color32 SeenColor = new Color32(112, 112, 118, 255);
        public static readonly Color32 VisibleColor = new Color32(255, 255, 255, 255);
        const float DimFactor = 0.45f;

        sealed class Entry
        {
            public Stimulus S;
            public Renderer[] Renderers;
            public Color[] BaseColors;
            public int[] Cells;
            public bool Remembered;        // déjà vu au moins une fois
            public bool RememberedPresent; // présent la dernière fois qu'il a été vu
            public int Shown = -1;         // 0 caché, 1 assombri, 2 normal
            public bool Moving;            // créature hostile : visible seulement là où la vue porte en ce moment
        }

        readonly FogOfWar fog;
        readonly Texture2D tex;
        readonly Color32[] pixels;
        readonly List<Entry> entries = new List<Entry>();
        readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        int version = -1;

        public FogView(World world, FogOfWar fog)
        {
            this.fog = fog;
            var g = fog.Grid;
            tex = new Texture2D(g.N, g.N, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, name = "Brouillard" };
            pixels = new Color32[g.Count];

            // Sol : un quadrilatère juste au-dessus du sol physique, dont la couleur est multipliée par le brouillard.
            var floorRenderer = world.Floor != null ? world.Floor.GetComponent<Renderer>() : null;
            if (floorRenderer != null) floorRenderer.enabled = false;
            var quad = new GameObject("Brouillard (sol)");
            quad.transform.SetParent(world.Root.transform, false);
            float h = g.Half, uvMax = 2f * h / (g.N * g.Cell);
            var mesh = new Mesh { name = "Sol brouillard" };
            mesh.vertices = new[] { new Vector3(-h, 0.003f, -h), new Vector3(h, 0.003f, -h), new Vector3(h, 0.003f, h), new Vector3(-h, 0.003f, h) };
            mesh.uv = new[] { new Vector2(0f, 0f), new Vector2(uvMax, 0f), new Vector2(uvMax, uvMax), new Vector2(0f, uvMax) };
            mesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            quad.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mat = new Material(Visuals.Mat(WorldBuilder.FloorColor)) { name = "Sol brouillard" };
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
            var mr = quad.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            // Objets : renderers propres à chaque stimulus (ceux d'un stimulus enfant, comme un fruit, lui appartiennent).
            foreach (var s in world.Stimuli)
            {
                if (s == null) continue;
                var own = new List<Renderer>();
                foreach (var r in s.GetComponentsInChildren<Renderer>(true))
                    if (r.GetComponentInParent<Stimulus>(true) == s) own.Add(r);
                if (own.Count == 0) continue;
                var e = new Entry { S = s, Renderers = own.ToArray(), BaseColors = new Color[own.Count], Moving = s.GetComponent<Hostile>() != null };
                var b = own[0].bounds;
                for (int i = 0; i < own.Count; i++)
                {
                    b.Encapsulate(own[i].bounds);
                    var m = own[i].sharedMaterial;
                    e.BaseColors[i] = m != null && m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : (m != null && m.HasProperty("_Color") ? m.color : Color.white);
                }
                // Emprise au sol : celle du volume physique (un feuillage ou des piques ne débordent pas sur les cases voisines).
                var col = s.GetComponent<Collider>();
                e.Cells = CellsOf(g, col != null ? col.bounds : b, 0.05f);
                entries.Add(e);
            }
            Refresh();
        }

        static int[] CellsOf(MapGrid g, Bounds b, float margin)
        {
            var l = new List<int>();
            int i0 = Mathf.Max(0, g.CI(b.min.x - margin)), i1 = Mathf.Min(g.N - 1, g.CI(b.max.x + margin));
            int j0 = Mathf.Max(0, g.CJ(b.min.z - margin)), j1 = Mathf.Min(g.N - 1, g.CJ(b.max.z + margin));
            for (int j = j0; j <= j1; j++)
                for (int i = i0; i <= i1; i++) l.Add(g.Index(i, j));
            return l.ToArray();
        }

        /// <summary>Met l'affichage à jour si le brouillard a changé.</summary>
        public void Refresh()
        {
            var st = fog.State;
            // Ce qui bouge n'a pas de souvenir : montré seulement si sa case est en vue maintenant.
            var g = fog.Grid;
            foreach (var e in entries)
            {
                if (!e.Moving || e.S == null) continue;
                var p = e.S.transform.position;
                int i = g.CI(p.x), j = g.CJ(p.z);
                Apply(e, g.In(i, j) && st[g.Index(i, j)] == FogOfWar.Visible ? 2 : 0);
            }

            if (fog.Version == version) return;
            version = fog.Version;
            for (int k = 0; k < st.Length; k++)
                pixels[k] = st[k] == FogOfWar.Visible ? VisibleColor : st[k] == FogOfWar.Seen ? SeenColor : NeverColor;
            tex.SetPixels32(pixels);
            tex.Apply(false);

            foreach (var e in entries)
            {
                if (e.S == null || e.Moving) continue;
                bool visible = false, discovered = false;
                foreach (int k in e.Cells)
                {
                    if (st[k] == FogOfWar.Visible) { visible = true; discovered = true; break; }
                    if (st[k] == FogOfWar.Seen) discovered = true;
                }
                int show;
                if (visible)
                {
                    e.Remembered = true;
                    e.RememberedPresent = !e.S.Consumed;
                    show = 2;
                }
                else if (e.Remembered) show = e.RememberedPresent ? 1 : 0;
                else if (discovered) show = e.S.Consumed ? 0 : 1;   // zone révélée d'un coup (règle du niveau 1)
                else show = 0;
                Apply(e, show);
            }
        }

        void Apply(Entry e, int show)
        {
            if (e.Shown == show) return;
            e.Shown = show;
            for (int i = 0; i < e.Renderers.Length; i++)
            {
                var r = e.Renderers[i];
                if (r == null) continue;
                r.enabled = show > 0;
                if (show == 1)
                {
                    r.GetPropertyBlock(block);
                    var c = e.BaseColors[i] * DimFactor;
                    c.a = 1f;
                    block.SetColor("_BaseColor", c);
                    block.SetColor("_Color", c);
                    r.SetPropertyBlock(block);
                }
                else r.SetPropertyBlock(null);
            }
        }
    }
}

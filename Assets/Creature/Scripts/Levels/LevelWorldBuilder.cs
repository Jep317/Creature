using System.Collections.Generic;
using Creature.Simulation;
using UnityEngine;

namespace Creature.Levels
{
    /// <summary>Construit dans la scène la carte générée d'un niveau (même type World que le bac à sable).</summary>
    public static class LevelWorldBuilder
    {
        public static readonly Color TrunkColor = new Color(0.45f, 0.30f, 0.18f);
        public static readonly Color LeafColor = new Color(0.22f, 0.55f, 0.24f);
        public static readonly Color FruitColor = new Color(1.0f, 0.68f, 0.12f);
        public static readonly Color HostileColor = new Color(0.30f, 0.12f, 0.28f);
        public static readonly Color HostileEyeColor = new Color(1.0f, 0.15f, 0.1f);
        public const float HostileRadius = 0.35f;

        public static World Build(LevelData level, MapLayout m, int seed, Transform parent)
        {
            var w = new World();
            w.Root = new GameObject("Monde (niveau)");
            w.Root.transform.SetParent(parent, false);
            var root = w.Root.transform;
            float h = m.Half;
            w.HalfSize = h;
            w.Spawn = new Vector3(m.Spawn.X, 0f, m.Spawn.Z);
            w.SpawnYaw = m.SpawnYaw;

            var floor = Visuals.Prim(PrimitiveType.Cube, "Sol", root, new Vector3(0f, -0.1f, 0f),
                new Vector3(2f * h + 1f, 0.2f, 2f * h + 1f), WorldBuilder.FloorColor, true);
            w.Floor = floor.GetComponent<Collider>();

            // Murs du bord, en tronçons d'environ 4 m (le brouillard les révèle par morceaux)
            float wallH = 1.5f, t = MapGenerator.WallThickness;
            int seg = Mathf.Max(1, Mathf.RoundToInt(2f * h / 4f));
            float len = 2f * h / seg;
            for (int i = 0; i < seg; i++)
            {
                float c = -h + (i + 0.5f) * len;
                float extra = (i == 0 || i == seg - 1) ? t : 0f;
                float shift = i == 0 ? -t / 2f : i == seg - 1 ? t / 2f : 0f;
                Wall(w, root, "Mur nord", new Vector3(c + shift, wallH / 2f, h + t / 2f), new Vector3(len + extra, wallH, t));
                Wall(w, root, "Mur sud", new Vector3(c + shift, wallH / 2f, -h - t / 2f), new Vector3(len + extra, wallH, t));
                Wall(w, root, "Mur est", new Vector3(h + t / 2f, wallH / 2f, c), new Vector3(t, wallH, len));
                Wall(w, root, "Mur ouest", new Vector3(-h - t / 2f, wallH / 2f, c), new Vector3(t, wallH, len));
            }

            // Obstacles
            int n = 0;
            foreach (var s in m.Obstacles)
            {
                n++;
                GameObject go;
                var pos = new Vector3(s.CX, s.Height / 2f, s.CZ);
                switch (s.Kind)
                {
                    case ShapeKind.Box:
                        go = Visuals.Prim(PrimitiveType.Cube, "Obstacle " + n, root, pos, new Vector3(s.SX, s.Height, s.SZ), WorldBuilder.ObstacleColor, true);
                        go.transform.localRotation = Quaternion.Euler(0f, s.Yaw, 0f);
                        break;
                    case ShapeKind.Cylinder:
                        go = Visuals.Prim(PrimitiveType.Cylinder, "Obstacle " + n, root, pos, new Vector3(2f * s.Radius, s.Height / 2f, 2f * s.Radius), WorldBuilder.ObstacleColor, true);
                        break;
                    default:
                        go = s.Rock ? Rock("Rochers " + n, root, s) : Prism("Obstacle " + n, root, s);
                        break;
                }
                AddStimulus(w, go, StimulusKind.Obstacle, 0f);
            }

            // Plantes et fruits
            for (int i = 0; i < m.Plants.Count; i++)
            {
                var p = m.Plants[i];
                var plant = new GameObject("Plante " + (i + 1));
                plant.transform.SetParent(root, false);
                plant.transform.localPosition = new Vector3(p.Pos.X, 0.45f, p.Pos.Z);
                var cap = plant.AddComponent<CapsuleCollider>();
                cap.radius = MapGenerator.TrunkRadius;
                cap.height = 0.9f;
                Visuals.Prim(PrimitiveType.Cylinder, "Tronc", plant.transform, Vector3.zero, new Vector3(0.24f, 0.45f, 0.24f), TrunkColor, false);
                Visuals.Prim(PrimitiveType.Sphere, "Feuillage", plant.transform, new Vector3(0f, 1.15f, 0f), new Vector3(1.0f, 0.8f, 1.0f), LeafColor, false);
                AddStimulus(w, plant, StimulusKind.Plant, MapGenerator.TrunkRadius);

                float a = p.FruitAngle * Mathf.Deg2Rad;
                var fruit = Visuals.Prim(PrimitiveType.Sphere, "Fruit", plant.transform,
                    new Vector3(Mathf.Sin(a) * MapGenerator.FruitOffset, 0.85f - 0.45f, Mathf.Cos(a) * MapGenerator.FruitOffset),
                    Vector3.one * (2f * MapGenerator.FruitRadius), FruitColor, true);
                Visuals.Prim(PrimitiveType.Cylinder, "Tige", fruit.transform, new Vector3(0f, 0.6f, 0f), new Vector3(0.12f, 0.25f, 0.12f), TrunkColor, false);
                var fs = AddStimulus(w, fruit, StimulusKind.Food, MapGenerator.FruitRadius);
                var comp = plant.AddComponent<Plant>();
                comp.Init(fs, level.plants.regrowSeconds, level.plants.regrowJitter, seed * 131 + i * 17 + 3);
                w.Plants.Add(comp);
            }

            // Dangers (objets piquants, comme dans le bac à sable)
            for (int i = 0; i < m.Dangers.Count; i++)
            {
                var p = m.Dangers[i];
                var go = Visuals.Prim(PrimitiveType.Cylinder, "Danger " + (i + 1), root, new Vector3(p.X, 0.5f, p.Z),
                    new Vector3(0.5f, 0.5f, 0.5f), WorldBuilder.DangerColor, true);
                for (int k = 0; k < 4; k++)
                {
                    var spike = Visuals.Prim(PrimitiveType.Cube, "Pique", go.transform, new Vector3(0f, 0.3f - 0.3f * k, 0f),
                        new Vector3(1.8f, 0.12f, 0.12f), WorldBuilder.DangerColor * 0.8f, false);
                    spike.transform.localRotation = Quaternion.Euler(0f, 45f * k, 0f);
                }
                AddStimulus(w, go, StimulusKind.Danger, MapGenerator.DangerRadius);
            }

            // Créatures hostiles (niveau 6) : elles se déplacent seules (scriptées), sur la grille de la carte
            for (int i = 0; i < m.Hostiles.Count; i++)
            {
                var p = m.Hostiles[i];
                var go = new GameObject("Créature hostile " + (i + 1));
                go.transform.SetParent(root, false);
                go.transform.localPosition = new Vector3(p.X, 0f, p.Z);
                var cap = go.AddComponent<CapsuleCollider>();
                cap.radius = HostileRadius;
                cap.height = 0.9f;
                cap.center = new Vector3(0f, 0.45f, 0f);
                var rb = go.AddComponent<Rigidbody>();
                rb.isKinematic = true;
                rb.useGravity = false;
                Visuals.Prim(PrimitiveType.Capsule, "Corps", go.transform, new Vector3(0f, 0.45f, 0f), new Vector3(0.7f, 0.45f, 0.8f), HostileColor, false);
                for (int k = 0; k < 5; k++)
                {
                    var spike = Visuals.Prim(PrimitiveType.Cube, "Épine", go.transform, new Vector3(0f, 0.95f, -0.25f + 0.13f * k),
                        new Vector3(0.06f, 0.22f, 0.06f), HostileColor * 0.7f, false);
                    spike.transform.localRotation = Quaternion.Euler(-20f, 0f, 45f);
                }
                Visuals.Prim(PrimitiveType.Sphere, "Œil", go.transform, new Vector3(-0.12f, 0.68f, 0.3f), Vector3.one * 0.09f, HostileEyeColor, false);
                Visuals.Prim(PrimitiveType.Sphere, "Œil", go.transform, new Vector3(0.12f, 0.68f, 0.3f), Vector3.one * 0.09f, HostileEyeColor, false);
                AddStimulus(w, go, StimulusKind.Hostile, HostileRadius);
                var hz = go.AddComponent<Hostile>();
                hz.Init(m.Grid, seed * 977 + i * 31 + 7);
                w.Hostiles.Add(hz);
            }
            return w;
        }

        static void Wall(World w, Transform root, string name, Vector3 pos, Vector3 size)
        {
            var go = Visuals.Prim(PrimitiveType.Cube, name, root, pos, size, WorldBuilder.WallColor, true);
            AddStimulus(w, go, StimulusKind.Obstacle, 0f);
        }

        static Stimulus AddStimulus(World w, GameObject go, StimulusKind kind, float radius)
        {
            var s = go.AddComponent<Stimulus>();
            s.Kind = kind;
            s.Radius = radius;
            w.Stimuli.Add(s);
            return s;
        }

        /// <summary>
        /// Amas de rochers : un gros rocher dont l'emprise au sol est exactement le polygone convexe de la carte
        /// (même volume de collision que la grille), au relief irrégulier, et quelques rochers plus petits posés
        /// à l'intérieur de cette emprise (purement visuels).
        /// </summary>
        static GameObject Rock(string name, Transform root, ShapeDef s)
        {
            var rng = new Creature.Brain.Rng(s.RockSeed);
            var go = new GameObject(name);
            go.transform.SetParent(root, false);
            go.transform.localPosition = new Vector3(s.CX, 0f, s.CZ);
            go.transform.localRotation = Quaternion.Euler(0f, s.Yaw, 0f);
            float g = rng.Range(-0.06f, 0.06f);
            var color = new Color(0.50f + g + rng.Range(-0.02f, 0.02f), 0.47f + g, 0.43f + g + rng.Range(-0.03f, 0.03f));
            var mesh = RockMesh(s.PX, s.PZ, s.Height, rng, name);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = Visuals.Mat(color);
            var col = go.AddComponent<MeshCollider>();
            col.sharedMesh = mesh;
            col.convex = true;

            // rochers secondaires, entièrement dans l'emprise (n'en changent pas la forme)
            var local = new ShapeDef { Kind = ShapeKind.Prism, PX = s.PX, PZ = s.PZ };
            int extra = 1 + (int)(rng.Next() * 3f);
            for (int k = 0; k < extra; k++)
            {
                float ang = rng.Range(0f, 2f * Mathf.PI);
                float rmax = local.BoundRadius();
                float r = rmax * rng.Range(0.18f, 0.32f);
                Vector2 c = Vector2.zero;
                bool ok = false;
                for (float t = 0.85f; t > 0.1f; t -= 0.08f)
                {
                    c = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * rmax * t;
                    if (local.Contains(c.x, c.y, -r)) { ok = true; break; }
                }
                if (!ok) continue;
                int m = 7 + (int)(rng.Next() * 4f);
                var px = new float[m];
                var pz = new float[m];
                for (int i = 0; i < m; i++)
                {
                    float a = i * 2f * Mathf.PI / m + rng.Range(-0.25f, 0.25f);
                    float rr = r * rng.Range(0.75f, 1f);
                    px[i] = Mathf.Cos(a) * rr;
                    pz[i] = Mathf.Sin(a) * rr;
                }
                var small = new GameObject("Rocher");
                small.transform.SetParent(go.transform, false);
                small.transform.localPosition = new Vector3(c.x, 0f, c.y);
                small.AddComponent<MeshFilter>().sharedMesh = RockMesh(px, pz, s.Height * rng.Range(0.35f, 0.6f), rng, "Rocher");
                var c2 = color * rng.Range(0.88f, 1.08f);
                c2.a = 1f;
                small.AddComponent<MeshRenderer>().sharedMaterial = Visuals.Mat(c2);
            }
            return go;
        }

        /// <summary>
        /// Maillage d'un rocher : la base (sommets dans le sens trigonométrique en x, z), deux couronnes resserrées
        /// et irrégulières, et un sommet. Facettes à plat (aspect taillé).
        /// </summary>
        static Mesh RockMesh(float[] px, float[] pz, float h, Creature.Brain.Rng rng, string name)
        {
            int n = px.Length;
            float cx = 0f, cz = 0f;
            for (int i = 0; i < n; i++) { cx += px[i]; cz += pz[i]; }
            cx /= n; cz /= n;
            var rings = new List<Vector3[]>();
            rings.Add(new Vector3[n]);
            for (int i = 0; i < n; i++) rings[0][i] = new Vector3(px[i], 0f, pz[i]);
            float[] heights = { rng.Range(0.45f, 0.65f), rng.Range(0.78f, 0.92f) };
            float[] scales = { rng.Range(0.82f, 0.95f), rng.Range(0.45f, 0.65f) };
            for (int r = 0; r < 2; r++)
            {
                var ring = new Vector3[n];
                for (int i = 0; i < n; i++)
                {
                    float sc = scales[r] * rng.Range(0.88f, 1.05f);
                    sc = Mathf.Min(sc, 0.98f);
                    ring[i] = new Vector3(cx + (px[i] - cx) * sc, h * heights[r] * rng.Range(0.9f, 1.1f), cz + (pz[i] - cz) * sc);
                }
                rings.Add(ring);
            }
            var top = new Vector3(cx + rng.Range(-0.1f, 0.1f), h, cz + rng.Range(-0.1f, 0.1f));
            var verts = new List<Vector3>();
            var tris = new List<int>();
            void Tri(Vector3 a, Vector3 b, Vector3 c) { int k = verts.Count; verts.Add(a); verts.Add(b); verts.Add(c); tris.Add(k); tris.Add(k + 1); tris.Add(k + 2); }
            for (int r = 0; r + 1 < rings.Count; r++)
            {
                var lo = rings[r];
                var hi = rings[r + 1];
                for (int i = 0; i < n; i++)
                {
                    int j = (i + 1) % n;
                    // vue de l'extérieur, Unity attend le sens horaire (même ordre que les côtés du prisme)
                    Tri(lo[i], hi[j], lo[j]);
                    Tri(lo[i], hi[i], hi[j]);
                }
            }
            var last = rings[rings.Count - 1];
            for (int i = 0; i < n; i++) Tri(last[i], top, last[(i + 1) % n]);
            var mesh = new Mesh { name = name };
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>Prisme droit à base polygonale convexe (sommets dans le sens trigonométrique en x, z).</summary>
        static GameObject Prism(string name, Transform root, ShapeDef s)
        {
            int n = s.PX.Length;
            var verts = new List<Vector3>();
            var tris = new List<int>();
            float hgt = s.Height;
            // dessus (vu d'en haut, Unity attend le sens horaire)
            int top = verts.Count;
            for (int k = 0; k < n; k++) verts.Add(new Vector3(s.PX[k], hgt, s.PZ[k]));
            for (int k = 1; k < n - 1; k++) { tris.Add(top); tris.Add(top + k + 1); tris.Add(top + k); }
            // côtés
            for (int k = 0; k < n; k++)
            {
                int k2 = (k + 1) % n;
                int b = verts.Count;
                verts.Add(new Vector3(s.PX[k], 0f, s.PZ[k]));
                verts.Add(new Vector3(s.PX[k2], 0f, s.PZ[k2]));
                verts.Add(new Vector3(s.PX[k2], hgt, s.PZ[k2]));
                verts.Add(new Vector3(s.PX[k], hgt, s.PZ[k]));
                tris.Add(b); tris.Add(b + 2); tris.Add(b + 1);
                tris.Add(b); tris.Add(b + 3); tris.Add(b + 2);
            }
            var mesh = new Mesh { name = name };
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            var go = new GameObject(name);
            go.transform.SetParent(root, false);
            go.transform.localPosition = new Vector3(s.CX, 0f, s.CZ);
            go.transform.localRotation = Quaternion.Euler(0f, s.Yaw, 0f);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = Visuals.Mat(WorldBuilder.ObstacleColor);
            var col = go.AddComponent<MeshCollider>();
            col.sharedMesh = mesh;
            col.convex = true;
            return go;
        }
    }
}

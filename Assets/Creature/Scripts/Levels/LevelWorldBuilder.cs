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
                        go = Prism("Obstacle " + n, root, s);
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

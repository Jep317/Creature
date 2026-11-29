using System.Collections.Generic;
using Creature.Brain;
using UnityEngine;

namespace Creature.Simulation
{

    /// <summary>L'arène de test. Entièrement déterminée par la graine : même graine, même monde.</summary>
    public sealed class World
    {
        public GameObject Root;
        public Collider Floor;
        public readonly List<Stimulus> Stimuli = new List<Stimulus>();
        public readonly List<Congener> Congeners = new List<Congener>();
        public readonly List<Levels.Plant> Plants = new List<Levels.Plant>();
        public readonly List<Levels.Hostile> Hostiles = new List<Levels.Hostile>();
        public Vector3 Spawn = new Vector3(0f, 0f, 0f);
        public float SpawnYaw = 0f;   // degrés
        public float HalfSize = 10f;

        /// <summary>Fait avancer ce qui évolue seul dans le monde (les autres individus, la repousse des fruits).</summary>
        public void Step(float dt)
        {
            foreach (var c in Congeners) if (c != null) c.Step(dt);
            foreach (var p in Plants) if (p != null) p.Step(dt);
            foreach (var hz in Hostiles) if (hz != null) hz.Step(dt);
        }

        public void Destroy()
        {
            if (Root == null) return;
            Root.SetActive(false);   // retire immédiatement les collisions et les perceptions
            Object.Destroy(Root);
            Root = null;
        }
    }

    public static class WorldBuilder
    {
        public static readonly Color FloorColor = new Color(0.82f, 0.78f, 0.68f);
        public static readonly Color WallColor = new Color(0.55f, 0.58f, 0.64f);
        public static readonly Color ObstacleColor = new Color(0.42f, 0.47f, 0.56f);
        public static readonly Color FoodColor = new Color(0.30f, 0.75f, 0.25f);
        public static readonly Color DangerColor = new Color(0.85f, 0.15f, 0.15f);
        public static readonly Color NeutralColor = new Color(0.45f, 0.70f, 0.90f);
        public static readonly Color CongenerColor = new Color(0.58f, 0.42f, 0.86f);

        public static World Build(int seed, Transform parent)
        {
            var w = new World();
            var rng = new Rng(seed);
            w.Root = new GameObject("Monde");
            w.Root.transform.SetParent(parent, false);
            var root = w.Root.transform;
            float h = w.HalfSize;

            var floor = Visuals.Prim(PrimitiveType.Cube, "Sol", root, new Vector3(0f, -0.1f, 0f),
                new Vector3(2f * h + 1f, 0.2f, 2f * h + 1f), FloorColor, true);
            w.Floor = floor.GetComponent<Collider>();

            // Murs
            float wallH = 1.5f, t = 0.4f;
            Wall(w, root, "Mur nord", new Vector3(0f, wallH / 2f, h + t / 2f), new Vector3(2f * h + 2f * t, wallH, t));
            Wall(w, root, "Mur sud", new Vector3(0f, wallH / 2f, -h - t / 2f), new Vector3(2f * h + 2f * t, wallH, t));
            Wall(w, root, "Mur est", new Vector3(h + t / 2f, wallH / 2f, 0f), new Vector3(t, wallH, 2f * h));
            Wall(w, root, "Mur ouest", new Vector3(-h - t / 2f, wallH / 2f, 0f), new Vector3(t, wallH, 2f * h));

            var placed = new List<Vector4>(); // x, z, rayon
            placed.Add(new Vector4(w.Spawn.x, w.Spawn.z, 2.5f, 0f));

            // Obstacles
            for (int i = 0; i < 3; i++)
            {
                float sx = rng.Range(1f, 2.5f), sz = rng.Range(1f, 2.5f);
                float r = 0.5f * Mathf.Sqrt(sx * sx + sz * sz);
                var p = Place(rng, placed, r, h - 1f);
                var go = Visuals.Prim(PrimitiveType.Cube, "Obstacle " + (i + 1), root, new Vector3(p.x, 0.6f, p.y),
                    new Vector3(sx, 1.2f, sz), ObstacleColor, true);
                go.transform.localRotation = Quaternion.Euler(0f, rng.Range(0f, 90f), 0f);
                Add(w, go, StimulusKind.Obstacle, r);
            }

            // Nourriture
            for (int i = 0; i < 5; i++)
            {
                var p = Place(rng, placed, 0.6f, h - 0.8f);
                var go = Visuals.Prim(PrimitiveType.Sphere, "Nourriture " + (i + 1), root, new Vector3(p.x, 0.25f, p.y),
                    Vector3.one * 0.5f, FoodColor, true);
                Add(w, go, StimulusKind.Food, 0.25f);
            }

            // Dangers (objets piquants)
            for (int i = 0; i < 3; i++)
            {
                var p = Place(rng, placed, 0.7f, h - 0.8f);
                var go = Visuals.Prim(PrimitiveType.Cylinder, "Danger " + (i + 1), root, new Vector3(p.x, 0.5f, p.y),
                    new Vector3(0.5f, 0.5f, 0.5f), DangerColor, true);
                for (int k = 0; k < 4; k++)
                {
                    var spike = Visuals.Prim(PrimitiveType.Cube, "Pique", go.transform, new Vector3(0f, 0.3f - 0.3f * k, 0f),
                        new Vector3(1.8f, 0.12f, 0.12f), DangerColor * 0.8f, false);
                    spike.transform.localRotation = Quaternion.Euler(0f, 45f * k, 0f);
                }
                Add(w, go, StimulusKind.Danger, 0.3f);
            }

            // Objets neutres (déplaçables)
            for (int i = 0; i < 2; i++)
            {
                var p = Place(rng, placed, 0.6f, h - 0.8f);
                var go = Visuals.Prim(PrimitiveType.Cube, "Neutre " + (i + 1), root, new Vector3(p.x, 0.3f, p.y),
                    Vector3.one * 0.6f, NeutralColor, true);
                var rb = go.AddComponent<Rigidbody>();
                rb.mass = 3f;
                Add(w, go, StimulusKind.Neutral, 0.35f);
            }

            // Un autre individu (provisoire : un passant scripté, pas une créature avec un cerveau).
            // Placé après le reste : les positions des autres objets ne changent pas.
            {
                var p = Place(rng, placed, 0.6f, h - 2f);
                var go = Visuals.Prim(PrimitiveType.Capsule, "Congénère", root, new Vector3(p.x, 0.45f, p.y),
                    new Vector3(0.6f, 0.45f, 0.6f), CongenerColor, true);
                foreach (float side in new[] { -0.18f, 0.18f })
                {
                    Visuals.Prim(PrimitiveType.Sphere, "Oeil", go.transform, new Vector3(side, 0.45f, 0.42f),
                        new Vector3(0.28f, 0.28f, 0.2f), Color.white, false);
                    Visuals.Prim(PrimitiveType.Sphere, "Pupille", go.transform, new Vector3(side, 0.45f, 0.52f),
                        new Vector3(0.12f, 0.12f, 0.08f), new Color(0.1f, 0.1f, 0.15f), false);
                }
                var rb = go.AddComponent<Rigidbody>();
                rb.isKinematic = true;
                rb.interpolation = RigidbodyInterpolation.None;
                Add(w, go, StimulusKind.Individual, 0.3f);
                var c = go.AddComponent<Congener>();
                c.Init(seed * 7919 + 17, h);
                w.Congeners.Add(c);
            }
            return w;
        }

        static void Wall(World w, Transform root, string name, Vector3 pos, Vector3 size)
        {
            var go = Visuals.Prim(PrimitiveType.Cube, name, root, pos, size, WallColor, true);
            Add(w, go, StimulusKind.Obstacle, 0f);
        }

        static void Add(World w, GameObject go, StimulusKind kind, float radius)
        {
            var s = go.AddComponent<Stimulus>();
            s.Kind = kind;
            s.Radius = radius;
            w.Stimuli.Add(s);
        }

        static Vector2 Place(Rng rng, List<Vector4> placed, float radius, float limit)
        {
            Vector2 best = Vector2.zero;
            float bestGap = float.MinValue;
            for (int attempt = 0; attempt < 200; attempt++)
            {
                var p = new Vector2(rng.Range(-limit, limit), rng.Range(-limit, limit));
                float gap = float.MaxValue;
                foreach (var q in placed)
                    gap = Mathf.Min(gap, Vector2.Distance(p, new Vector2(q.x, q.y)) - q.z - radius);
                if (gap > 0.8f) { best = p; bestGap = gap; break; }
                if (gap > bestGap) { bestGap = gap; best = p; }
            }
            placed.Add(new Vector4(best.x, best.y, radius, 0f));
            return best;
        }
    }
}

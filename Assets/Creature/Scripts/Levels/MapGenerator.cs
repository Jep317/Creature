// Générateur de cartes de niveau (C# pur) : même (niveau, graine) = même carte.
// Chaque essai est vérifié (départ valide, sol suffisamment atteignable, plantes atteignables,
// dangers qui ne ferment pas de passage, culs-de-sac demandés) ; sinon on recommence avec une
// sous-graine dérivée, ce qui reste déterministe.
using System;
using System.Collections.Generic;
using Creature.Brain;

namespace Creature.Levels
{
    public struct P2
    {
        public float X, Z;
        public P2(float x, float z) { X = x; Z = z; }
        public static float Dist(P2 a, P2 b) => (float)Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));
    }

    public sealed class PlantDef
    {
        public P2 Pos;
        public float FruitAngle;   // degrés : direction du fruit autour du tronc
        public P2 Fruit;
    }

    public sealed class MapLayout
    {
        public int Seed, Attempts;
        public float Half;
        public readonly List<ShapeDef> Obstacles = new List<ShapeDef>();
        public readonly List<PlantDef> Plants = new List<PlantDef>();
        public readonly List<P2> Dangers = new List<P2>();
        public readonly List<P2> DeadEnds = new List<P2>();   // fond des culs-de-sac (vérification)
        public P2 Spawn;
        public float SpawnYaw;      // degrés (Unity)
        public MapGrid Grid;
        public string Error;
    }

    public static class MapGenerator
    {
        public const float CreatureRadius = 0.45f;
        public const float TrunkRadius = 0.12f;
        public const float FruitOffset = 0.42f;      // distance du fruit à l'axe du tronc
        public const float FruitRadius = 0.15f;
        public const float DangerRadius = 0.3f;
        public const float WallThickness = 0.4f;
        public const float MinReachableShare = 0.9f;
        public const int MaxAttempts = 50;
        /// <summary>Élargissement des obstacles sur la grille : un mur fin ne laisse jamais de trou entre deux cases.</summary>
        public const float RasterInflate = 0.15f;

        /// <summary>Portées de vision par défaut (celles des sens de la créature), pour le niveau 1.</summary>
        public static float DefaultConeRange = 8f, DefaultConeHalfAngle = 70f;

        public static MapLayout Generate(LevelData level, int seed)
        {
            string lastError = "";
            for (int attempt = 0; attempt < MaxAttempts; attempt++)
            {
                var rng = new Rng(unchecked(seed * 92821 + attempt * 6151 + 7));
                var m = TryGenerate(level, rng, out string error);
                if (m != null)
                {
                    m.Seed = seed;
                    m.Attempts = attempt + 1;
                    return m;
                }
                lastError = error;
            }
            return new MapLayout { Seed = seed, Attempts = MaxAttempts, Error = "Aucune carte valide après " + MaxAttempts + " essais (" + lastError + ")" };
        }

        static MapLayout TryGenerate(LevelData L, Rng rng, out string error)
        {
            error = null;
            float side = L.size.Side;
            var m = new MapLayout { Half = side * 0.5f };
            var ob = L.obstacles;
            float cell = L.fog != null && L.fog.cell > 0.05f ? L.fog.cell : 0.5f;

            // 1. Obstacles
            if (L.layout == "convex") PlaceShapes(L, m, rng, false);
            else if (L.layout == "complex") PlaceShapes(L, m, rng, true);
            if (L.layout != "empty" && ob.count > 0 && m.Obstacles.Count == 0) { error = "aucun obstacle placé"; return null; }
            if (ob.deadEndsMin > 0 && m.DeadEnds.Count < ob.deadEndsMin) { error = "culs-de-sac manquants"; return null; }

            var grid = new MapGrid(m.Half, cell);
            foreach (var s in m.Obstacles) grid.Rasterize(s, true, true, RasterInflate);
            m.Grid = grid;

            // 2. Départ
            if (L.rules.hiddenCornerPlant)
            {
                if (!HiddenCorner(L, m, rng)) { error = "coin masqué impossible"; return null; }
            }
            else
            {
                bool found = false;
                for (int k = 0; k < 400 && !found; k++)
                {
                    var p = new P2(rng.Range(-m.Half + 1.5f, m.Half - 1.5f), rng.Range(-m.Half + 1.5f, m.Half - 1.5f));
                    if (grid.DistanceToOpaque(p.X, p.Z, L.spawn.clearance + 1f) < L.spawn.clearance) continue;
                    m.Spawn = p;
                    found = true;
                }
                if (!found) { error = "pas de départ valide"; return null; }
                m.SpawnYaw = rng.Range(0f, 360f);

                // 3. Plantes
                for (int i = 0; i < L.plants.count; i++)
                {
                    bool ok = false;
                    for (int k = 0; k < 400 && !ok; k++)
                    {
                        var p = new P2(rng.Range(-m.Half + 1.2f, m.Half - 1.2f), rng.Range(-m.Half + 1.2f, m.Half - 1.2f));
                        if (grid.DistanceToOpaque(p.X, p.Z, 2f) < 1.4f) continue;
                        if (P2.Dist(p, m.Spawn) < L.spawn.itemDistance) continue;
                        bool near = false;
                        foreach (var q in m.Plants) if (P2.Dist(p, q.Pos) < L.plants.minSpacing) near = true;
                        if (near) continue;
                        m.Plants.Add(MakePlant(p, rng.Range(0f, 360f)));
                        ok = true;
                    }
                    if (!ok) { error = "plante impossible à placer"; return null; }
                }
            }

            // 4. Dangers
            for (int i = 0; i < L.dangers.count; i++)
            {
                bool ok = false;
                for (int k = 0; k < 400 && !ok; k++)
                {
                    var p = new P2(rng.Range(-m.Half + 1f, m.Half - 1f), rng.Range(-m.Half + 1f, m.Half - 1f));
                    if (grid.DistanceToOpaque(p.X, p.Z, 2f) < 1f) continue;
                    if (P2.Dist(p, m.Spawn) < Math.Max(3f, L.spawn.itemDistance)) continue;
                    bool near = false;
                    foreach (var q in m.Dangers) if (P2.Dist(p, q) < L.dangers.minSpacing) near = true;
                    foreach (var q in m.Plants) if (P2.Dist(p, q.Pos) < 2f) near = true;
                    if (near) continue;
                    m.Dangers.Add(p);
                    ok = true;
                }
                if (!ok) { error = "danger impossible à placer"; return null; }
            }

            // 5. Vérifications : accessibilité sans puis avec les dangers
            foreach (var pl in m.Plants)
                grid.Rasterize(new ShapeDef { Kind = ShapeKind.Cylinder, CX = pl.Pos.X, CZ = pl.Pos.Z, Radius = TrunkRadius }, false, true);
            int reach = grid.ComputeReachable(m.Spawn.X, m.Spawn.Z, CreatureRadius);
            int pass = grid.PassableCount();
            if (reach == 0) { error = "départ bloqué"; return null; }
            if (reach < MinReachableShare * pass) { error = "trop de sol inaccessible"; return null; }
            foreach (var d in m.DeadEnds)
                if (grid.NearestReachable(d.X, d.Z, 1f) > 1f) { error = "cul-de-sac inaccessible"; return null; }
            if (m.Dangers.Count > 0)
            {
                foreach (var d in m.Dangers)
                    grid.Rasterize(new ShapeDef { Kind = ShapeKind.Cylinder, CX = d.X, CZ = d.Z, Radius = DangerRadius }, false, true);
                int reach2 = grid.ComputeReachable(m.Spawn.X, m.Spawn.Z, CreatureRadius);
                if (reach2 < MinReachableShare * reach) { error = "les dangers ferment des passages"; return null; }
            }
            foreach (var pl in m.Plants)
                if (grid.NearestReachable(pl.Fruit.X, pl.Fruit.Z, 0.7f) > 0.7f) { error = "fruit inaccessible"; return null; }

            grid.ComputeDiscoverable(L.fog != null ? L.fog.nearRadius : 2.5f);
            if (grid.DiscoverableCount == 0) { error = "rien à découvrir"; return null; }
            return m;
        }

        static PlantDef MakePlant(P2 p, float angle)
        {
            double a = angle * Math.PI / 180.0;
            return new PlantDef
            {
                Pos = p,
                FruitAngle = angle,
                Fruit = new P2(p.X + (float)Math.Sin(a) * FruitOffset, p.Z + (float)Math.Cos(a) * FruitOffset)
            };
        }

        /// <summary>
        /// Niveau 1 : départ près d'un coin, dos tourné ; la plante est dans ce coin, hors du cercle proche et
        /// hors du cône : elle est masquée au départ. On vérifie avec le calcul du brouillard.
        /// </summary>
        static bool HiddenCorner(LevelData L, MapLayout m, Rng rng)
        {
            float h = m.Half;
            float sx = rng.Next() < 0.5f ? -1f : 1f, sz = rng.Next() < 0.5f ? -1f : 1f;
            var corner = new P2(sx * h, sz * h);
            float inset = Math.Min(1f, h * 0.3f);
            var plant = new P2(corner.X - sx * inset, corner.Z - sz * inset);
            float back = Math.Min(h * 0.85f, (L.fog.nearRadius + 1.6f) / 1.41421f + inset);
            m.Spawn = new P2(corner.X - sx * (back + rng.Range(-0.3f, 0.3f)), corner.Z - sz * (back + rng.Range(-0.3f, 0.3f)));
            // dos tourné au coin : regarder vers le centre de la carte (± 20°)
            float yawToCorner = (float)(Math.Atan2(corner.X - m.Spawn.X, corner.Z - m.Spawn.Z) * 180.0 / Math.PI);
            m.SpawnYaw = yawToCorner + 180f + rng.Range(-20f, 20f);
            m.Plants.Add(MakePlant(plant, (float)(Math.Atan2(m.Spawn.X - plant.X, m.Spawn.Z - plant.Z) * 180.0 / Math.PI)));

            var fog = new FogOfWar(m.Grid, L.fog.nearRadius, ConeRange(L), ConeHalf(L));
            fog.Update(m.Spawn.X, m.Spawn.Z, m.SpawnYaw);
            int pi = m.Grid.CI(plant.X), pj = m.Grid.CJ(plant.Z);
            if (fog.State[m.Grid.Index(pi, pj)] != 0) return false;
            int seen = 0;
            foreach (var s in fog.State) if (s != 0) seen++;
            float share = seen / (float)m.Grid.Count;
            return share > 0.5f && share < 0.95f;
        }

        public static float ConeRange(LevelData L) => L.fog.coneRange > 0f ? L.fog.coneRange : DefaultConeRange;
        public static float ConeHalf(LevelData L) => L.fog.coneHalfAngle > 0f ? L.fog.coneHalfAngle : DefaultConeHalfAngle;

        // ---------- Obstacles ----------

        sealed class Placed { public P2 C; public float R; }

        static void PlaceShapes(LevelData L, MapLayout m, Rng rng, bool complex)
        {
            var ob = L.obstacles;
            var placed = new List<Placed>();
            float region = m.Half * Math.Max(0.2f, Math.Min(1f, ob.centerFraction));
            int deadEndsLeft = complex ? ob.deadEndsMin : 0;
            for (int n = 0; n < ob.count; n++)
            {
                for (int k = 0; k < 300; k++)
                {
                    List<ShapeDef> parts;
                    float br;
                    P2 deadEnd = default;
                    bool isDeadEnd = false;
                    if (!complex || (deadEndsLeft <= 0 && rng.Next() < ob.convexShare))
                        parts = new List<ShapeDef> { ConvexShape(ob, rng) };
                    else
                    {
                        int kind = deadEndsLeft > 0 ? (rng.Next() < 0.5f ? 1 : 4) : (int)(rng.Next() * 5f);
                        parts = ComplexShape(ob, rng, kind, out deadEnd, out isDeadEnd);
                    }
                    br = 0f;
                    foreach (var s in parts)
                        br = Math.Max(br, (float)Math.Sqrt(s.CX * s.CX + s.CZ * s.CZ) + s.BoundRadius());
                    float lim = Math.Min(region, m.Half - ob.minPassage - WallThickness) - br;
                    if (lim <= 0f) continue;
                    var c = new P2(rng.Range(-lim, lim), rng.Range(-lim, lim));
                    bool clash = false;
                    foreach (var p in placed) if (P2.Dist(c, p.C) < p.R + br + ob.minPassage) { clash = true; break; }
                    if (clash) continue;
                    float yaw = rng.Range(0f, 360f);
                    double a = yaw * Math.PI / 180.0;
                    float cs = (float)Math.Cos(a), sn = (float)Math.Sin(a);
                    int group = placed.Count;
                    foreach (var s in parts)
                    {
                        // position locale -> monde (rotation Unity autour de +Y)
                        float wx = s.CX * cs + s.CZ * sn, wz = -s.CX * sn + s.CZ * cs;
                        s.CX = c.X + wx; s.CZ = c.Z + wz;
                        s.Yaw += yaw;
                        s.Group = group;
                        s.Height = ob.height;
                        m.Obstacles.Add(s);
                    }
                    if (isDeadEnd)
                    {
                        float wx = deadEnd.X * cs + deadEnd.Z * sn, wz = -deadEnd.X * sn + deadEnd.Z * cs;
                        m.DeadEnds.Add(new P2(c.X + wx, c.Z + wz));
                        deadEndsLeft--;
                    }
                    placed.Add(new Placed { C = c, R = br });
                    break;
                }
            }
        }

        static ShapeDef ConvexShape(ObstacleParams ob, Rng rng)
        {
            float a = rng.Range(ob.sizeMin, ob.sizeMax), b = rng.Range(ob.sizeMin, ob.sizeMax);
            float r = rng.Next();
            if (r < 0.4f) return new ShapeDef { Kind = ShapeKind.Box, SX = a, SZ = b, Yaw = 0f };
            if (r < 0.65f) return new ShapeDef { Kind = ShapeKind.Cylinder, Radius = 0.5f * a };
            // prisme : enveloppe convexe de points tirés dans une ellipse
            int n = 5 + (int)(rng.Next() * 4f);
            var pts = new List<P2>();
            for (int i = 0; i < n; i++)
            {
                double t = rng.Range(0f, (float)(2.0 * Math.PI));
                float rr = 0.5f * (0.7f + 0.3f * rng.Next());
                pts.Add(new P2((float)Math.Cos(t) * a * rr, (float)Math.Sin(t) * b * rr));
            }
            var hull = ConvexHull(pts);
            if (hull.Count < 3) return new ShapeDef { Kind = ShapeKind.Box, SX = a, SZ = b };
            var s = new ShapeDef { Kind = ShapeKind.Prism, PX = new float[hull.Count], PZ = new float[hull.Count] };
            for (int i = 0; i < hull.Count; i++) { s.PX[i] = hull[i].X; s.PZ[i] = hull[i].Z; }
            return s;
        }

        /// <summary>Enveloppe convexe (chaîne monotone), sommets dans le sens trigonométrique (x, z).</summary>
        public static List<P2> ConvexHull(List<P2> pts)
        {
            pts.Sort((p, q) => p.X != q.X ? p.X.CompareTo(q.X) : p.Z.CompareTo(q.Z));
            var h = new List<P2>();
            for (int pass = 0; pass < 2; pass++)
            {
                int start = h.Count;
                for (int i = 0; i < pts.Count; i++)
                {
                    var p = pass == 0 ? pts[i] : pts[pts.Count - 1 - i];
                    while (h.Count >= start + 2 && Cross(h[h.Count - 2], h[h.Count - 1], p) <= 0f) h.RemoveAt(h.Count - 1);
                    h.Add(p);
                }
                h.RemoveAt(h.Count - 1);
            }
            return h;
        }

        static float Cross(P2 o, P2 a, P2 b) => (a.X - o.X) * (b.Z - o.Z) - (a.Z - o.Z) * (b.X - o.X);

        static ShapeDef Seg(float x0, float z0, float x1, float z1)
        {
            float dx = x1 - x0, dz = z1 - z0;
            float len = (float)Math.Sqrt(dx * dx + dz * dz);
            // un pavé long selon son axe local z, orienté de (x0,z0) vers (x1,z1)
            float yaw = (float)(Math.Atan2(dx, dz) * 180.0 / Math.PI);
            return new ShapeDef { Kind = ShapeKind.Box, CX = (x0 + x1) * 0.5f, CZ = (z0 + z1) * 0.5f, SX = WallThickness, SZ = len + WallThickness, Yaw = yaw };
        }

        /// <summary>
        /// Formes complexes faites de segments de mur (repère local, ouverture vers +z) :
        /// 0 = L, 1 = U, 2 = C (U avec rebords), 3 = peigne, 4 = couloir en impasse.
        /// deadEnd = point au fond du creux (doit être atteignable).
        /// </summary>
        static List<ShapeDef> ComplexShape(ObstacleParams ob, Rng rng, int kind, out P2 deadEnd, out bool isDeadEnd)
        {
            var l = new List<ShapeDef>();
            float open = ob.minPassage + 1f;   // largeur intérieure minimale d'un creux
            float S = Math.Max(ob.sizeMax, 3.5f);
            deadEnd = default;
            isDeadEnd = false;
            switch (kind)
            {
                case 0: // L
                {
                    float a = rng.Range(2.5f, S), b = rng.Range(2.5f, S);
                    l.Add(Seg(-a / 2, -b / 2, a / 2, -b / 2));
                    l.Add(Seg(-a / 2, -b / 2, -a / 2, b / 2));
                    break;
                }
                case 1: // U
                case 2: // C
                {
                    float w = rng.Range(open, Math.Max(open + 0.1f, S * 0.8f)), d = rng.Range(3f, Math.Max(3.1f, S));
                    l.Add(Seg(-w / 2, -d / 2, w / 2, -d / 2));
                    l.Add(Seg(-w / 2, -d / 2, -w / 2, d / 2));
                    l.Add(Seg(w / 2, -d / 2, w / 2, d / 2));
                    if (kind == 2 && w > open + 1.2f)
                    {
                        float lip = Math.Min(0.6f, (w - open) / 2f);
                        l.Add(Seg(-w / 2, d / 2, -w / 2 + lip, d / 2));
                        l.Add(Seg(w / 2, d / 2, w / 2 - lip, d / 2));
                    }
                    deadEnd = new P2(0f, -d / 2 + 1.2f);
                    isDeadEnd = d >= 3f;
                    break;
                }
                case 3: // peigne : une base et trois dents, creux entre les dents
                {
                    int teeth = 3;
                    float gap = rng.Range(open, open + 1f), d = rng.Range(2.5f, Math.Max(2.6f, S));
                    float w = gap * (teeth - 1);
                    l.Add(Seg(-w / 2, -d / 2, w / 2, -d / 2));
                    for (int t = 0; t < teeth; t++)
                    {
                        float x = -w / 2 + t * gap;
                        l.Add(Seg(x, -d / 2, x, d / 2));
                    }
                    deadEnd = new P2(-w / 2 + gap / 2, -d / 2 + 1.2f);
                    isDeadEnd = d >= 3f;
                    break;
                }
                default: // couloir en impasse, long et étroit
                {
                    float w = rng.Range(open, open + 0.6f), d = rng.Range(4f, Math.Max(4.1f, S * 1.6f));
                    l.Add(Seg(-w / 2, -d / 2, w / 2, -d / 2));
                    l.Add(Seg(-w / 2, -d / 2, -w / 2, d / 2));
                    l.Add(Seg(w / 2, -d / 2, w / 2, d / 2));
                    deadEnd = new P2(0f, -d / 2 + 1.2f);
                    isDeadEnd = true;
                    break;
                }
            }
            return l;
        }
    }
}

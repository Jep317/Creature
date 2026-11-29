// Grille d'occupation d'une carte de niveau (C# pur, sans Unity) : sert au générateur (vérifications)
// et au brouillard (lignes de vue). Carte carrée centrée sur l'origine, cases de Cell mètres.
using System;
using System.Collections.Generic;

namespace Creature.Levels
{
    public sealed class MapGrid
    {
        public readonly int N;
        public readonly float Cell, Half;
        /// <summary>Bloque la vue (murs, obstacles).</summary>
        public readonly bool[] Opaque;
        /// <summary>Bloque le passage (obstacles, dangers, troncs).</summary>
        public readonly bool[] Solid;
        /// <summary>Le centre de la créature peut s'y trouver (assez loin de tout ce qui est solide).</summary>
        public bool[] Passable;
        /// <summary>Atteignable depuis le départ.</summary>
        public bool[] Reachable;
        /// <summary>Zone qui compte pour la découverte : sol libre que la créature peut voir depuis un endroit atteignable.</summary>
        public bool[] Discoverable;
        public int DiscoverableCount;

        public MapGrid(float half, float cell)
        {
            Half = half;
            Cell = cell;
            N = Math.Max(1, (int)Math.Ceiling(2f * half / cell - 1e-4f));
            Opaque = new bool[N * N];
            Solid = new bool[N * N];
        }

        public int Count => N * N;
        public int Index(int i, int j) => j * N + i;
        public bool In(int i, int j) => i >= 0 && j >= 0 && i < N && j < N;
        public float CX(int i) => -Half + (i + 0.5f) * Cell;
        public float CZ(int j) => -Half + (j + 0.5f) * Cell;
        public int CI(float x) => (int)Math.Floor((x + Half) / Cell);
        public int CJ(float z) => (int)Math.Floor((z + Half) / Cell);

        /// <summary>Marque les cases dont le centre est dans la forme (ou la case qui contient un point si la forme est minuscule).</summary>
        public void Rasterize(ShapeDef s, bool opaque, bool solid, float inflate = 0f)
        {
            s.Bounds(out float x0, out float z0, out float x1, out float z1);
            int i0 = Math.Max(0, CI(x0 - inflate)), i1 = Math.Min(N - 1, CI(x1 + inflate));
            int j0 = Math.Max(0, CJ(z0 - inflate)), j1 = Math.Min(N - 1, CJ(z1 + inflate));
            bool any = false;
            for (int j = j0; j <= j1; j++)
                for (int i = i0; i <= i1; i++)
                    if (s.Contains(CX(i), CZ(j), inflate)) { Mark(i, j, opaque, solid); any = true; }
            if (!any) { int ci = CI(s.CX), cj = CJ(s.CZ); if (In(ci, cj)) Mark(ci, cj, opaque, solid); }
        }

        void Mark(int i, int j, bool opaque, bool solid)
        {
            int k = Index(i, j);
            if (opaque) Opaque[k] = true;
            if (solid) Solid[k] = true;
        }

        /// <summary>
        /// Vrai si la case (ti, tj) est visible depuis le point (x0, z0) : aucune case opaque avant elle sur le segment.
        /// Une case opaque est elle-même visible (on voit la face de l'obstacle).
        /// </summary>
        public bool LineClear(float x0, float z0, int ti, int tj)
        {
            float tx = CX(ti), tz = CZ(tj);
            float dx = tx - x0, dz = tz - z0;
            float len = (float)Math.Sqrt(dx * dx + dz * dz);
            int steps = (int)(len / (Cell * 0.25f)) + 1;
            int si = CI(x0), sj = CJ(z0);
            for (int s = 1; s < steps; s++)
            {
                float t = s / (float)steps;
                int i = CI(x0 + dx * t), j = CJ(z0 + dz * t);
                if (i == ti && j == tj) return true;
                if (i == si && j == sj) continue;
                if (!In(i, j) || Opaque[Index(i, j)]) return false;
            }
            return true;
        }

        /// <summary>Cases où peut se trouver le centre de la créature (rayon clearance), puis remplissage depuis le départ.</summary>
        public int ComputeReachable(float sx, float sz, float clearance)
        {
            Passable = new bool[Count];
            float lim = clearance + Cell * 0.5f;
            int r = (int)Math.Ceiling(lim / Cell);
            var offs = new List<(int, int)>();
            for (int dj = -r; dj <= r; dj++)
                for (int di = -r; di <= r; di++)
                    if (Math.Sqrt(di * di + dj * dj) * Cell < lim) offs.Add((di, dj));
            for (int j = 0; j < N; j++)
                for (int i = 0; i < N; i++)
                {
                    bool ok = true;
                    foreach (var (di, dj) in offs)
                    {
                        int a = i + di, b = j + dj;
                        if (!In(a, b) || Solid[Index(a, b)]) { ok = false; break; }
                    }
                    Passable[Index(i, j)] = ok;
                }
            Reachable = new bool[Count];
            int si = CI(sx), sj = CJ(sz);
            if (!In(si, sj) || !Passable[Index(si, sj)]) return 0;
            var q = new Queue<int>();
            q.Enqueue(Index(si, sj));
            Reachable[Index(si, sj)] = true;
            int n = 1;
            while (q.Count > 0)
            {
                int k = q.Dequeue();
                int i = k % N, j = k / N;
                for (int d = 0; d < 4; d++)
                {
                    int a = i + (d == 0 ? 1 : d == 1 ? -1 : 0), b = j + (d == 2 ? 1 : d == 3 ? -1 : 0);
                    if (!In(a, b)) continue;
                    int kk = Index(a, b);
                    if (Reachable[kk] || !Passable[kk]) continue;
                    Reachable[kk] = true;
                    n++;
                    q.Enqueue(kk);
                }
            }
            return n;
        }

        public int PassableCount()
        {
            int n = 0;
            foreach (bool p in Passable) if (p) n++;
            return n;
        }

        /// <summary>
        /// Zones découvrables : cases non opaques visibles dans le rayon proche depuis au moins une case atteignable.
        /// Le rayon proche ne dépend pas de l'orientation : toute case découvrable peut donc l'être réellement.
        /// </summary>
        public void ComputeDiscoverable(float nearRadius)
        {
            Discoverable = new bool[Count];
            DiscoverableCount = 0;
            int r = (int)Math.Ceiling(nearRadius / Cell);
            var offs = new List<(int, int)>();
            for (int dj = -r; dj <= r; dj++)
                for (int di = -r; di <= r; di++)
                    if (Math.Sqrt(di * di + dj * dj) * Cell <= nearRadius) offs.Add((di, dj));
            for (int j = 0; j < N; j++)
                for (int i = 0; i < N; i++)
                {
                    if (!Reachable[Index(i, j)]) continue;
                    float x = CX(i), z = CZ(j);
                    foreach (var (di, dj) in offs)
                    {
                        int a = i + di, b = j + dj;
                        if (!In(a, b)) continue;
                        int k = Index(a, b);
                        if (Discoverable[k] || Opaque[k]) continue;
                        if (!LineClear(x, z, a, b)) continue;
                        Discoverable[k] = true;
                        DiscoverableCount++;
                    }
                }
        }

        /// <summary>Distance (m) de la case atteignable la plus proche d'un point, ou +inf.</summary>
        public float NearestReachable(float x, float z, float maxDist)
        {
            int r = (int)Math.Ceiling(maxDist / Cell) + 1;
            int ci = CI(x), cj = CJ(z);
            float best = float.PositiveInfinity;
            for (int j = cj - r; j <= cj + r; j++)
                for (int i = ci - r; i <= ci + r; i++)
                {
                    if (!In(i, j) || !Reachable[Index(i, j)]) continue;
                    float dx = CX(i) - x, dz = CZ(j) - z;
                    float d = (float)Math.Sqrt(dx * dx + dz * dz);
                    if (d < best) best = d;
                }
            return best;
        }

        /// <summary>Distance (m) du centre de case opaque le plus proche, bornée par maxDist.</summary>
        public float DistanceToOpaque(float x, float z, float maxDist)
        {
            int r = (int)Math.Ceiling(maxDist / Cell) + 1;
            int ci = CI(x), cj = CJ(z);
            float best = maxDist;
            for (int j = cj - r; j <= cj + r; j++)
                for (int i = ci - r; i <= ci + r; i++)
                {
                    float dx = CX(i) - x, dz = CZ(j) - z;
                    float d = (float)Math.Sqrt(dx * dx + dz * dz);
                    if (d >= best) continue;
                    if (!In(i, j) || Opaque[Index(i, j)]) best = d;
                }
            // les bords de la carte sont des murs
            best = Math.Min(best, Math.Min(Half - Math.Abs(x), Half - Math.Abs(z)));
            return best;
        }
    }

    public enum ShapeKind { Box, Cylinder, Prism }

    /// <summary>Une forme d'obstacle posée au sol (coordonnées du monde, angles en degrés).</summary>
    public sealed class ShapeDef
    {
        public ShapeKind Kind;
        public float CX, CZ;
        public float SX, SZ;         // pavé : dimensions
        public float Yaw;            // degrés, sens horaire vu de dessus (comme Unity)
        public float Radius;         // cylindre
        public float[] PX, PZ;       // prisme : sommets (repère local, sens trigonométrique), polygone convexe
        public float Height = 1.2f;
        public int Group = -1;       // formes complexes : indice de la forme dont ce segment fait partie
        public bool Rock;            // prisme affiché comme un amas de rochers
        public int RockSeed;

        /// <summary>Point du monde -> repère local de la forme.</summary>
        void ToLocal(float x, float z, out float lx, out float lz)
        {
            double a = Yaw * Math.PI / 180.0;
            float c = (float)Math.Cos(a), s = (float)Math.Sin(a);
            float dx = x - CX, dz = z - CZ;
            // rotation inverse de Unity (yaw autour de +Y : x' = x cos + z sin, z' = -x sin + z cos)
            lx = dx * c - dz * s;
            lz = dx * s + dz * c;
        }

        public bool Contains(float x, float z, float inflate = 0f)
        {
            switch (Kind)
            {
                case ShapeKind.Cylinder:
                {
                    float dx = x - CX, dz = z - CZ;
                    float r = Radius + inflate;
                    return dx * dx + dz * dz <= r * r;
                }
                case ShapeKind.Box:
                {
                    ToLocal(x, z, out float lx, out float lz);
                    return Math.Abs(lx) <= SX * 0.5f + inflate && Math.Abs(lz) <= SZ * 0.5f + inflate;
                }
                default:
                {
                    ToLocal(x, z, out float lx, out float lz);
                    int n = PX.Length;
                    for (int k = 0; k < n; k++)
                    {
                        int k2 = (k + 1) % n;
                        float ex = PX[k2] - PX[k], ez = PZ[k2] - PZ[k];
                        float len = (float)Math.Sqrt(ex * ex + ez * ez);
                        if (len < 1e-5f) continue;
                        // sommets dans le sens trigonométrique : l'intérieur est à gauche de chaque arête
                        float cross = (ex * (lz - PZ[k]) - ez * (lx - PX[k])) / len;
                        if (cross < -inflate) return false;
                    }
                    return true;
                }
            }
        }

        /// <summary>Rayon du cercle englobant (depuis le centre).</summary>
        public float BoundRadius()
        {
            switch (Kind)
            {
                case ShapeKind.Cylinder: return Radius;
                case ShapeKind.Box: return 0.5f * (float)Math.Sqrt(SX * SX + SZ * SZ);
                default:
                    float r = 0f;
                    for (int k = 0; k < PX.Length; k++) r = Math.Max(r, (float)Math.Sqrt(PX[k] * PX[k] + PZ[k] * PZ[k]));
                    return r;
            }
        }

        public void Bounds(out float x0, out float z0, out float x1, out float z1)
        {
            float r = BoundRadius();
            x0 = CX - r; x1 = CX + r; z0 = CZ - r; z1 = CZ + r;
        }
    }
}

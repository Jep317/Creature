using System.Collections.Generic;
using Creature.Brain;
using Creature.Simulation;
using UnityEngine;

namespace Creature.Levels
{
    /// <summary>
    /// Créature hostile (niveau 6) : un élément de l'environnement, scripté, PAS un cerveau du joueur.
    /// Elle erre sur la carte ; quand elle voit la créature (portée, angle, ligne de vue à travers la grille),
    /// elle la prend en chasse en suivant le plus court chemin sur la grille, vers la dernière position vue ;
    /// elle abandonne après quelques secondes sans la voir. Un peu plus lente que la créature.
    /// Tout dépend de la graine et du pas de temps : le reset reste exact.
    /// </summary>
    public class Hostile : MonoBehaviour
    {
        public float Speed = 1.3f;            // m/s en chasse
        public float WanderSpeedFactor = 0.5f;
        public float TurnRate = 5f;           // rad/s
        public float VisionRange = 8f;
        public float VisionHalfAngle = 75f;   // degrés
        public float LoseSeconds = 4f;
        public float RepathInterval = 0.5f;
        /// <summary>Elle s'arrête au contact (sans pousser la créature).</summary>
        public float ContactDistance = 0.78f;

        public bool Chasing { get; private set; }

        MapGrid grid;
        Transform target;
        Rng rng;
        Rigidbody rb;
        float heading, sinceSeen, repathTimer, restTimer;
        Vector3 lastKnown;
        readonly List<int> path = new List<int>();
        int pathIdx;

        public void Init(MapGrid grid, int seed)
        {
            this.grid = grid;
            rng = new Rng(seed);
            rb = GetComponent<Rigidbody>();
            heading = rng.Range(-Mathf.PI, Mathf.PI);
            transform.rotation = Quaternion.Euler(0f, heading * Mathf.Rad2Deg, 0f);
            restTimer = rng.Range(0f, 2f);
        }

        /// <summary>Appelé par le niveau une fois la créature créée.</summary>
        public void SetTarget(Transform t, float speed, float range, float halfAngle, float loseSeconds)
        {
            target = t;
            Speed = speed;
            VisionRange = range;
            VisionHalfAngle = halfAngle;
            LoseSeconds = loseSeconds;
        }

        public void Step(float dt)
        {
            if (rb == null || grid == null || grid.Passable == null) return;
            var pos = rb.position;

            bool seen = target != null && CanSee(pos);
            if (seen)
            {
                if (!Chasing) path.Clear();
                Chasing = true;
                sinceSeen = 0f;
                lastKnown = target.position;
            }
            else if (Chasing)
            {
                sinceSeen += dt;
                if (sinceSeen > LoseSeconds) { Chasing = false; path.Clear(); restTimer = rng.Range(1f, 3f); }
            }

            repathTimer -= dt;
            if (Chasing && (repathTimer <= 0f || pathIdx >= path.Count))
            {
                repathTimer = RepathInterval;
                FindPath(pos, lastKnown.x, lastKnown.z);
            }
            else if (!Chasing && pathIdx >= path.Count)
            {
                restTimer -= dt;
                if (restTimer <= 0f)
                {
                    PickWanderGoal(pos);
                    restTimer = rng.Range(1f, 3f);
                }
            }

            // Direction voulue : le prochain point du chemin, ou la créature elle-même tout près et en vue
            Vector3 goal = pos;
            bool moving = false;
            float toTarget = target != null ? Flat(target.position - pos).magnitude : float.MaxValue;
            if (seen && toTarget < 1.5f) { goal = target.position; moving = toTarget > ContactDistance; }
            else
            {
                while (pathIdx < path.Count)
                {
                    int k = path[pathIdx];
                    var c = new Vector3(grid.CX(k % grid.N), pos.y, grid.CZ(k / grid.N));
                    if (Flat(c - pos).magnitude < 0.3f) { pathIdx++; continue; }
                    goal = c;
                    moving = true;
                    break;
                }
            }

            float speed = 0f;
            if (moving)
            {
                var to = Flat(goal - pos);
                float want = Mathf.Atan2(to.x, to.z);
                float diff = Angles.Wrap(want - heading);
                heading = Angles.Wrap(heading + Mathf.Clamp(diff, -TurnRate * dt, TurnRate * dt));
                if (Mathf.Abs(diff) < 1.2f) speed = (Chasing ? Speed : Speed * WanderSpeedFactor) * Mathf.Cos(Mathf.Min(Mathf.Abs(diff), 1.2f) * 0.5f);
            }
            var fwd = new Vector3(Mathf.Sin(heading), 0f, Mathf.Cos(heading));
            rb.MovePosition(pos + fwd * speed * dt);
            rb.MoveRotation(Quaternion.Euler(0f, heading * Mathf.Rad2Deg, 0f));
        }

        static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        bool CanSee(Vector3 pos)
        {
            var to = Flat(target.position - pos);
            float d = to.magnitude;
            if (d > VisionRange) return false;
            if (d > 1.2f)
            {
                float a = Vector3.Angle(new Vector3(Mathf.Sin(heading), 0f, Mathf.Cos(heading)), to);
                if (a > VisionHalfAngle) return false;
            }
            int ti = grid.CI(target.position.x), tj = grid.CJ(target.position.z);
            return grid.In(ti, tj) && grid.LineClear(pos.x, pos.z, ti, tj);
        }

        void PickWanderGoal(Vector3 pos)
        {
            for (int k = 0; k < 30; k++)
            {
                float a = rng.Range(-Mathf.PI, Mathf.PI), r = rng.Range(3f, 10f);
                float x = pos.x + Mathf.Sin(a) * r, z = pos.z + Mathf.Cos(a) * r;
                int i = grid.CI(x), j = grid.CJ(z);
                if (!grid.In(i, j) || !grid.Passable[grid.Index(i, j)]) continue;
                if (FindPath(pos, x, z)) return;
            }
        }

        // ---------- Plus court chemin sur la grille (A*, 8 voisins, sans couper les coins) ----------

        static readonly int[] DI = { 1, -1, 0, 0, 1, 1, -1, -1 };
        static readonly int[] DJ = { 0, 0, 1, -1, 1, -1, 1, -1 };
        float[] gCost;
        int[] parent;
        int[] stamp;
        int search;
        readonly List<(float f, int k)> heap = new List<(float, int)>();

        int NearestPassable(int i, int j)
        {
            for (int r = 0; r <= 4; r++)
                for (int dj = -r; dj <= r; dj++)
                    for (int di = -r; di <= r; di++)
                    {
                        if (Mathf.Max(Mathf.Abs(di), Mathf.Abs(dj)) != r) continue;
                        int a = i + di, b = j + dj;
                        if (grid.In(a, b) && grid.Passable[grid.Index(a, b)]) return grid.Index(a, b);
                    }
            return -1;
        }

        bool FindPath(Vector3 from, float tx, float tz)
        {
            path.Clear();
            pathIdx = 0;
            int n = grid.Count;
            if (gCost == null || gCost.Length != n) { gCost = new float[n]; parent = new int[n]; stamp = new int[n]; }
            int s = NearestPassable(grid.CI(from.x), grid.CJ(from.z));
            int t = NearestPassable(grid.CI(tx), grid.CJ(tz));
            if (s < 0 || t < 0) return false;
            search++;
            heap.Clear();
            stamp[s] = search; gCost[s] = 0f; parent[s] = -1;
            Push(H(s, t), s);
            int N = grid.N, expanded = 0;
            while (heap.Count > 0 && expanded < 6000)
            {
                var (f, k) = Pop();
                if (k == t) break;
                if (f - H(k, t) > gCost[k] + 1e-4f) continue;   // entrée périmée
                expanded++;
                int i = k % N, j = k / N;
                for (int d = 0; d < 8; d++)
                {
                    int a = i + DI[d], b = j + DJ[d];
                    if (!grid.In(a, b) || !grid.Passable[grid.Index(a, b)]) continue;
                    if (d >= 4 && (!grid.Passable[grid.Index(a, j)] || !grid.Passable[grid.Index(i, b)])) continue;
                    int kk = grid.Index(a, b);
                    float g = gCost[k] + (d >= 4 ? 1.41421f : 1f);
                    if (stamp[kk] == search && gCost[kk] <= g) continue;
                    stamp[kk] = search; gCost[kk] = g; parent[kk] = k;
                    Push(g + H(kk, t), kk);
                }
            }
            if (stamp[t] != search) return false;
            for (int k = t; k != -1; k = parent[k]) path.Add(k);
            path.Reverse();
            if (path.Count > 1) pathIdx = 1;   // la première case est celle où l'on se trouve
            return true;
        }

        float H(int a, int b)
        {
            int N = grid.N;
            int dx = Mathf.Abs(a % N - b % N), dz = Mathf.Abs(a / N - b / N);
            return Mathf.Max(dx, dz) + 0.41421f * Mathf.Min(dx, dz);
        }

        void Push(float f, int k)
        {
            heap.Add((f, k));
            int c = heap.Count - 1;
            while (c > 0)
            {
                int p = (c - 1) / 2;
                if (heap[p].f <= heap[c].f) break;
                (heap[p], heap[c]) = (heap[c], heap[p]);
                c = p;
            }
        }

        (float f, int k) Pop()
        {
            var top = heap[0];
            int last = heap.Count - 1;
            heap[0] = heap[last];
            heap.RemoveAt(last);
            int c = 0;
            while (true)
            {
                int l = 2 * c + 1, r = l + 1, m = c;
                if (l < heap.Count && heap[l].f < heap[m].f) m = l;
                if (r < heap.Count && heap[r].f < heap[m].f) m = r;
                if (m == c) break;
                (heap[m], heap[c]) = (heap[c], heap[m]);
                c = m;
            }
            return top;
        }
    }
}

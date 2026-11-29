// Brouillard de découverte (C# pur). Ne lit que la position et l'orientation du corps ;
// n'écrit RIEN sur le tableau noir du cerveau : il sert uniquement à l'affichage et à la condition de réussite.
using System;
using System.Collections.Generic;

namespace Creature.Levels
{
    public sealed class FogOfWar
    {
        public const byte Never = 0, Seen = 1, Visible = 2;

        public readonly MapGrid Grid;
        /// <summary>État de chaque case : jamais découverte, découverte hors de vue, visible maintenant.</summary>
        public readonly byte[] State;
        public int DiscoveredCount { get; private set; }
        /// <summary>Augmente à chaque changement (pour le rendu).</summary>
        public int Version { get; private set; }

        readonly float near, range, halfAngle;
        readonly List<int> visibleNow = new List<int>();

        public FogOfWar(MapGrid grid, float nearRadius, float coneRange, float coneHalfAngleDeg)
        {
            Grid = grid;
            State = new byte[grid.Count];
            near = nearRadius;
            range = coneRange;
            halfAngle = coneHalfAngleDeg;
        }

        /// <summary>Part des zones découvrables déjà découvertes (0..1).</summary>
        public float Progress => Grid.DiscoverableCount > 0 ? DiscoveredCount / (float)Grid.DiscoverableCount : 1f;

        /// <summary>Recalcule ce qui est visible depuis (x, z), orientation yawDeg (degrés, convention Unity).</summary>
        public void Update(float x, float z, float yawDeg)
        {
            foreach (int k in visibleNow) State[k] = Seen;
            visibleNow.Clear();
            double a = yawDeg * Math.PI / 180.0;
            float fx = (float)Math.Sin(a), fz = (float)Math.Cos(a);
            float cosHalf = (float)Math.Cos(halfAngle * Math.PI / 180.0);
            float reach = Math.Max(near, range);
            int r = (int)Math.Ceiling(reach / Grid.Cell) + 1;
            int ci = Grid.CI(x), cj = Grid.CJ(z);
            for (int j = cj - r; j <= cj + r; j++)
                for (int i = ci - r; i <= ci + r; i++)
                {
                    if (!Grid.In(i, j)) continue;
                    float dx = Grid.CX(i) - x, dz = Grid.CZ(j) - z;
                    float d = (float)Math.Sqrt(dx * dx + dz * dz);
                    bool inside = d <= near || d < Grid.Cell;
                    if (!inside && d <= range && d > 1e-4f) inside = (dx * fx + dz * fz) / d >= cosHalf;
                    if (!inside) continue;
                    if (!Grid.LineClear(x, z, i, j)) continue;
                    int k = Grid.Index(i, j);
                    if (State[k] == Never && Grid.Discoverable != null && Grid.Discoverable[k]) DiscoveredCount++;
                    State[k] = Visible;
                    visibleNow.Add(k);
                }
            Version++;
        }

        /// <summary>Révèle toute la carte (règle propre à un niveau, par exemple au premier repas).</summary>
        public void RevealAll()
        {
            for (int k = 0; k < State.Length; k++)
            {
                if (State[k] == Never)
                {
                    State[k] = Seen;
                    if (Grid.Discoverable != null && Grid.Discoverable[k]) DiscoveredCount++;
                }
            }
            Version++;
        }

        public bool IsDiscovered(int i, int j) => Grid.In(i, j) && State[Grid.Index(i, j)] != Never;
        public bool IsVisible(int i, int j) => Grid.In(i, j) && State[Grid.Index(i, j)] == Visible;
    }
}

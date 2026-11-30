using System.Collections.Generic;
using Creature.Brain;
using UnityEngine;

namespace Creature.Simulation
{
    /// <summary>
    /// Cibles du cerveau : un objet perçu ou un lieu, transporté dans le graphe comme un nombre (poignée).
    /// Objet : poignée &gt; 0, stable pendant toute l'expérience (attribuée à la première perception, dans l'ordre du monde : déterministe).
    /// Lieu : poignée &lt; 0 (case de la mémoire des lieux).
    /// Un objet n'est localisable que s'il est perçu à ce pas (vu ou touché) : une cible perdue de vue n'est plus suivie
    /// (la mémoire s'en chargera plus tard). Un lieu est toujours localisable.
    /// </summary>
    public sealed class TargetRegistry : ITargetLocator
    {
        readonly Dictionary<Stimulus, int> ids = new Dictionary<Stimulus, int>();
        readonly List<Stimulus> byId = new List<Stimulus>();
        readonly HashSet<int> perceived = new HashSet<int>();
        Transform body;
        float cellSize = 1f, gridHalf;
        int gridN = 1;

        public void Reset()
        {
            ids.Clear();
            byId.Clear();
            perceived.Clear();
            body = null;
        }

        /// <summary>Début d'un pas des sens : plus rien n'est perçu tant que les sens ne l'ont pas dit.</summary>
        public void BeginStep(Transform creature, float cell, float half, int n)
        {
            perceived.Clear();
            body = creature;
            cellSize = cell; gridHalf = half; gridN = Mathf.Max(1, n);
        }

        /// <summary>Un sens perçoit cet objet : renvoie sa poignée.</summary>
        public float Perceive(Stimulus s)
        {
            if (s == null) return 0f;
            if (!ids.TryGetValue(s, out int id))
            {
                byId.Add(s);
                id = byId.Count;
                ids[s] = id;
            }
            perceived.Add(id);
            return id;
        }

        /// <summary>Poignée d'un lieu (case de la mémoire des lieux).</summary>
        public float Place(int cell) => -(cell + 1);

        public Stimulus StimulusOf(float handle)
        {
            int id = Mathf.RoundToInt(handle);
            return id > 0 && id <= byId.Count ? byId[id - 1] : null;
        }

        /// <summary>Position (dans l'arène) d'une cible localisable.</summary>
        public bool WorldPosition(float handle, out Vector3 pos, out float radius)
        {
            pos = Vector3.zero; radius = 0f;
            int id = Mathf.RoundToInt(handle);
            if (id > 0)
            {
                if (!perceived.Contains(id)) return false;
                var s = StimulusOf(handle);
                if (s == null || s.Consumed) return false;
                pos = s.transform.position;
                radius = s.Radius;
                return true;
            }
            if (id < 0)
            {
                int cell = -id - 1;
                int i = cell % gridN, j = cell / gridN;
                pos = new Vector3((i + 0.5f) * cellSize - gridHalf, 0f, (j + 0.5f) * cellSize - gridHalf);
                return true;
            }
            return false;
        }

        public bool Locate(float handle, out float angle, out float distance)
        {
            angle = distance = 0f;
            if (body == null || !WorldPosition(handle, out var pos, out float radius)) return false;
            var to = pos - body.position;
            to.y = 0f;
            var fwd = new Vector3(body.forward.x, 0f, body.forward.z);
            angle = Vector3.SignedAngle(fwd, to, Vector3.up) * Mathf.Deg2Rad;
            distance = Mathf.Max(0f, to.magnitude - radius);
            return true;
        }

        public string Describe(float handle)
        {
            int id = Mathf.RoundToInt(handle);
            if (id == 0) return "aucune";
            if (id < 0) return "un lieu";
            var s = StimulusOf(handle);
            return s != null ? s.name : "?";
        }
    }
}

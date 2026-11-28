using System;
using System.Collections.Generic;

namespace Creature.Brain
{
    /// <summary>
    /// Tableau noir des perceptions : les capteurs y écrivent des signaux nommés,
    /// les comportements les lisent. C'est la seule porte d'entrée du cerveau.
    /// </summary>
    public sealed class SignalBoard
    {
        readonly Dictionary<string, float> values = new Dictionary<string, float>();
        readonly List<string> names = new List<string>();

        public IReadOnlyList<string> Names => names;

        public void Set(string name, float value)
        {
            if (!values.ContainsKey(name)) names.Add(name);
            values[name] = value;
        }

        public float Get(string name)
        {
            if (string.IsNullOrEmpty(name)) return 0f;
            return values.TryGetValue(name, out var v) ? v : 0f;
        }

        public bool Has(string name) => values.ContainsKey(name);

        public void Clear()
        {
            values.Clear();
            names.Clear();
        }
    }

    /// <summary>Générateur pseudo-aléatoire déterministe (xorshift) : même graine, même expérience.</summary>
    public sealed class Rng
    {
        uint state;

        public Rng(int seed)
        {
            state = (uint)seed * 2654435761u + 0x9E3779B9u;
            if (state == 0) state = 1;
            for (int i = 0; i < 4; i++) NextUInt();
        }

        public uint NextUInt()
        {
            uint x = state;
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            state = x;
            return x;
        }

        /// <summary>Nombre dans [0, 1[.</summary>
        public float Next() => (NextUInt() >> 8) * (1f / 16777216f);

        public float Range(float min, float max) => min + (max - min) * Next();

        public float Gaussian()
        {
            float u1 = Math.Max(1e-7f, Next());
            float u2 = Next();
            return (float)(Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2));
        }
    }

    public static class Angles
    {
        public const float Pi = (float)Math.PI;

        /// <summary>Ramène un angle dans ]-π, π].</summary>
        public static float Wrap(float a)
        {
            if (float.IsNaN(a) || float.IsInfinity(a)) return 0f;
            while (a > Pi) a -= 2f * Pi;
            while (a <= -Pi) a += 2f * Pi;
            return a;
        }
    }
}

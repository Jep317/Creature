using System;
using System.Collections.Generic;

namespace Creature.Brain
{
    /// <summary>
    /// Un canal moteur : traduit les valeurs d'une action en vecteur combinable et inversement.
    /// move : (angle, vitesse) ; look : (angle) ; turn : (vitesse de rotation) ; eat : déclencheur.
    /// </summary>
    public sealed class ChannelDef
    {
        public string Name;
        public string Label;
        public int VecSize;
        public float DominanceWeight; // importance pour déterminer le comportement dominant
        /// <summary>Des propositions de ce canal peuvent-elles être fusionnées ? (une direction oui, « manger » non)</summary>
        public bool Combinable = true;
        /// <summary>Ancien canal sans organe (regard) : gardé pour relire les anciens fichiers, caché dans l'éditeur.</summary>
        public bool Hidden;
        public Func<float[], float[]> ToVec;
        public Func<float[], float[]> FromVec;

        static readonly Dictionary<string, ChannelDef> defs = new Dictionary<string, ChannelDef>();
        public static readonly List<ChannelDef> All = new List<ChannelDef>();

        static ChannelDef()
        {
            Add(new ChannelDef
            {
                Name = "move", Label = "Déplacement", VecSize = 2, DominanceWeight = 1f,
                ToVec = v => new[] { (float)Math.Sin(v[0]) * v[1], (float)Math.Cos(v[0]) * v[1] },
                FromVec = v =>
                {
                    float speed = (float)Math.Sqrt(v[0] * v[0] + v[1] * v[1]);
                    float angle = speed < 1e-5f ? 0f : (float)Math.Atan2(v[0], v[1]);
                    return new[] { angle, Math.Min(1f, speed) };
                }
            });
            Add(new ChannelDef
            {
                Name = "turn", Label = "Orientation", VecSize = 1, DominanceWeight = 0.6f,
                ToVec = v => new[] { v[0] },
                FromVec = v => new[] { v[0] }
            });
            Add(new ChannelDef
            {
                Name = "look", Label = "Regard (ancien)", VecSize = 2, DominanceWeight = 0.3f, Hidden = true,
                ToVec = v => new[] { (float)Math.Sin(v[0]), (float)Math.Cos(v[0]) },
                FromVec = v => new[] { (float)Math.Atan2(v[0], v[1]) }
            });
            Add(new ChannelDef
            {
                Name = "eat", Label = "Manger", VecSize = 1, DominanceWeight = 1f, Combinable = false,
                ToVec = v => new[] { 1f },
                FromVec = v => new float[0]
            });
            Add(new ChannelDef
            {
                Name = "sleep", Label = "Dormir", VecSize = 1, DominanceWeight = 1f, Combinable = false,
                ToVec = v => new[] { 1f },
                FromVec = v => new float[0]
            });
        }

        static void Add(ChannelDef d)
        {
            defs[d.Name] = d;
            All.Add(d);
        }

        public static ChannelDef Get(string name) => name != null && defs.TryGetValue(name, out var d) ? d : null;
    }

    /// <summary>Intention émise par une action d'un comportement.</summary>
    public sealed class Proposal
    {
        public BehaviorRuntime Behavior;
        public NodeRuntime Node;
        public LinkRuntime Link;      // câble qui porte cette commande vers la couche motrice
        public string Channel;
        public float Weight;          // activation effective
        public float[] Values;        // paramètres de l'action (angle, vitesse...)
        public float Target;          // cible visée (0 = aucune)
        public BlockState Blocked;    // inhibée ou supprimée par un lien
        public float Contribution;    // part dans la commande finale (0..1), calculée par la fusion
        public ResolverRuntime FromResolver; // proposition émise par un sélecteur / combinateur (sinon par un comportement)
        public ResolverRuntime To;    // sélecteur / combinateur qui la reçoit (null = couche motrice)
        public bool Rejected;         // reçue par un sélecteur / combinateur mais non retenue
        /// <summary>Pour une proposition de sélecteur / combinateur : les propositions d'origine et leur part.</summary>
        public readonly List<(Proposal p, float share)> Origins = new List<(Proposal p, float share)>();
    }

    /// <summary>Commande finale d'un canal, envoyée à la couche motrice.</summary>
    public sealed class ChannelCommand
    {
        public string Channel;
        public bool Active;
        public float[] Values = new float[0];
        public float Strength;
        public float Target;          // cible de la proposition qui contribue le plus (0 = aucune)
    }

    /// <summary>
    /// Règle locale de combinaison des actions arrivant sur un canal.
    /// Ce n'est pas un arbitre central : chaque canal a sa règle, réglable,
    /// et la règle "direct" laisse simplement passer ce que le câblage n'a pas bloqué.
    /// Ajouter une forme de combinaison = ajouter une classe ici et l'enregistrer.
    /// </summary>
    public interface ICombiner
    {
        string Id { get; }
        string Label { get; }
        /// <summary>Remplit Contribution de chaque proposition ; renvoie le vecteur combiné et l'intensité.</summary>
        float[] Combine(List<Proposal> props, List<float[]> vecs, int size, out float strength);
    }

    public static class Combiners
    {
        static readonly List<ICombiner> all = new List<ICombiner>
        {
            new DirectCombiner(), new WeightedSumCombiner(), new WeightedAverageCombiner(),
            new WinnerCombiner(), new SoftmaxCombiner()
        };

        public static IReadOnlyList<ICombiner> All => all;

        public static ICombiner Get(string id)
        {
            foreach (var c in all) if (c.Id == id) return c;
            return all[0];
        }

        public static void Register(ICombiner c)
        {
            all.RemoveAll(x => x.Id == c.Id);
            all.Add(c);
        }
    }

    /// <summary>
    /// Câblage direct : les signaux qui arrivent sur le fil s'additionnent tels quels,
    /// sans pondération par l'activation (l'activation sert seulement de porte, au-dessus de 0,05).
    /// Avec la subsomption, en général un seul signal arrive : celui que le câblage a laissé passer.
    /// </summary>
    sealed class DirectCombiner : ICombiner
    {
        public string Id => "direct";
        public string Label => "Câblage direct";
        public float[] Combine(List<Proposal> props, List<float[]> vecs, int size, out float strength)
        {
            var r = new float[size];
            float total = 0f;
            strength = 0f;
            foreach (var p in props) if (p.Weight > 0.05f) total += p.Weight;
            for (int i = 0; i < props.Count; i++)
            {
                var p = props[i];
                if (p.Weight <= 0.05f) { p.Contribution = 0f; continue; }
                for (int k = 0; k < size; k++) r[k] += vecs[i][k];
                p.Contribution = p.Weight / total;
                strength = Math.Max(strength, p.Weight);
            }
            return r;
        }
    }

    sealed class WeightedSumCombiner : ICombiner
    {
        public string Id => "sum";
        public string Label => "Somme pondérée";
        public float[] Combine(List<Proposal> props, List<float[]> vecs, int size, out float strength)
        {
            var r = new float[size];
            float total = 0f;
            foreach (var p in props) total += p.Weight;
            for (int i = 0; i < props.Count; i++)
            {
                for (int k = 0; k < size; k++) r[k] += vecs[i][k] * props[i].Weight;
                props[i].Contribution = total > 0f ? props[i].Weight / total : 0f;
            }
            strength = total;
            return r;
        }
    }

    sealed class WeightedAverageCombiner : ICombiner
    {
        public string Id => "average";
        public string Label => "Moyenne pondérée";
        public float[] Combine(List<Proposal> props, List<float[]> vecs, int size, out float strength)
        {
            var r = new float[size];
            float total = 0f;
            strength = 0f;
            foreach (var p in props) { total += p.Weight; strength = Math.Max(strength, p.Weight); }
            if (total <= 0f) return r;
            for (int i = 0; i < props.Count; i++)
            {
                float w = props[i].Weight / total;
                for (int k = 0; k < size; k++) r[k] += vecs[i][k] * w;
                props[i].Contribution = w;
            }
            return r;
        }
    }

    sealed class WinnerCombiner : ICombiner
    {
        public string Id => "max";
        public string Label => "Plus forte activation";
        public float[] Combine(List<Proposal> props, List<float[]> vecs, int size, out float strength)
        {
            int best = 0;
            for (int i = 1; i < props.Count; i++) if (props[i].Weight > props[best].Weight) best = i;
            for (int i = 0; i < props.Count; i++) props[i].Contribution = i == best ? 1f : 0f;
            strength = props[best].Weight;
            return (float[])vecs[best].Clone();
        }
    }

    /// <summary>Vote doux : entre la moyenne et le vainqueur unique (les plus actifs pèsent beaucoup plus).</summary>
    sealed class SoftmaxCombiner : ICombiner
    {
        public string Id => "softmax";
        public string Label => "Vote doux";
        const float Sharpness = 8f;
        public float[] Combine(List<Proposal> props, List<float[]> vecs, int size, out float strength)
        {
            var r = new float[size];
            var e = new float[props.Count];
            float total = 0f, maxW = 0f;
            foreach (var p in props) maxW = Math.Max(maxW, p.Weight);
            for (int i = 0; i < props.Count; i++) { e[i] = (float)Math.Exp(Sharpness * (props[i].Weight - maxW)); total += e[i]; }
            strength = 0f;
            for (int i = 0; i < props.Count; i++)
            {
                float w = e[i] / total;
                for (int k = 0; k < size; k++) r[k] += vecs[i][k] * w;
                props[i].Contribution = w;
                strength += w * props[i].Weight;
            }
            return r;
        }
    }
}

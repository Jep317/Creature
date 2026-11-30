// Sélecteurs et combinateurs : blocs posés par le joueur sur UN canal moteur.
// Ils reçoivent les propositions qu'on leur câble et en transmettent une seule (sélecteur)
// ou une fusion (combinateur). Ce ne sont pas des arbitres centraux : chacun ne voit que ses câbles,
// et chaque canal peut avoir le sien (ou aucun : la règle du canal de la couche motrice s'applique alors).
using System;
using System.Collections.Generic;

namespace Creature.Brain
{
    public static class ResolverModes
    {
        public static readonly string[] SelectorModes = { "max", "proba" };
        public static readonly string[] SelectorLabels = { "Poids maximal", "Tirage selon les poids" };
        public static readonly string[] CombinerModes = { "average", "sum", "softmax", "direct" };

        public static string Label(string kind, string mode)
        {
            if (kind == "selector")
            {
                int i = Array.IndexOf(SelectorModes, mode);
                return i >= 0 ? SelectorLabels[i] : mode;
            }
            return Combiners.Get(mode).Label;
        }
    }

    public sealed class ResolverRuntime
    {
        public readonly ResolverData Data;
        public readonly List<Proposal> Inputs = new List<Proposal>();
        public Proposal Output;              // proposition transmise (null = rien)
        public Proposal LastOutput;          // celle du pas précédent (pour les boucles entre blocs)
        public BlockState Blocked;           // sortie inhibée ce pas-ci
        public float LastReset = -10f;
        public string Error;

        // Mémoire du sélecteur (inertie, durée minimale)
        public NodeRuntime Chosen;           // action retenue
        public float ChosenSince = -10f;

        public ResolverRuntime(ResolverData d) { Data = d; }
        public string Id => Data.id;
        public bool IsSelector => Data.kind != "combiner";
        public string Name => !string.IsNullOrEmpty(Data.name) ? Data.name
            : (IsSelector ? "Sélecteur" : "Combinateur") + " · " + (ChannelDef.Get(Data.channel)?.Label ?? Data.channel);

        public void ResetMemory()
        {
            Chosen = null;
            ChosenSince = -10f;
        }

        /// <summary>Résout les propositions reçues. Remplit Output (ou null) et marque les propositions rejetées.</summary>
        public void Resolve(EvalContext ctx, ChannelDef ch)
        {
            LastOutput = Output;
            Output = null;
            var cands = new List<Proposal>();
            foreach (var p in Inputs)
            {
                p.Rejected = true;
                p.Contribution = 0f;
                if (p.Blocked == BlockState.None && p.Weight >= Math.Max(0.001f, Data.threshold)) cands.Add(p);
            }
            if (cands.Count == 0 || ch == null) { if (cands.Count == 0) Chosen = null; return; }
            if (IsSelector) Select(ctx, ch, cands);
            else Combine(ch, cands);
        }

        void Select(EvalContext ctx, ChannelDef ch, List<Proposal> cands)
        {
            Proposal current = null;
            foreach (var p in cands) if (p.Node == Chosen && Chosen != null) current = p;
            Proposal pick = null;
            bool keep = current != null && ctx.Time - ChosenSince < Data.hold;
            if (keep) pick = current;
            else
            {
                // Poids effectifs : inertie pour la proposition déjà retenue.
                var w = new float[cands.Count];
                for (int i = 0; i < cands.Count; i++) w[i] = cands[i].Weight * (cands[i] == current ? 1f + Math.Max(0f, Data.inertia) : 1f);
                int k;
                if (Data.randomness > 0f && ctx.Rng != null && ctx.Rng.Next() < Data.randomness)
                    k = (int)(ctx.Rng.Next() * cands.Count) % cands.Count;   // part d'aléatoire : n'importe quel candidat
                else if (Data.mode == "proba" && ctx.Rng != null)
                {
                    float total = 0f;
                    foreach (var x in w) total += x;
                    float r = ctx.Rng.Next() * total;
                    k = cands.Count - 1;
                    for (int i = 0; i < cands.Count; i++) { r -= w[i]; if (r < 0f) { k = i; break; } }
                }
                else
                {
                    k = 0;
                    for (int i = 1; i < cands.Count; i++) if (w[i] > w[k]) k = i;
                }
                pick = cands[k];
            }
            if (pick.Node != Chosen) { Chosen = pick.Node; ChosenSince = ctx.Time; }
            pick.Rejected = false;
            pick.Contribution = 1f;
            Output = new Proposal
            {
                Behavior = pick.Behavior, Node = pick.Node, FromResolver = this, Channel = ch.Name, Weight = pick.Weight,
                Values = (float[])pick.Values.Clone(), Blocked = Blocked, Target = pick.Target
            };
            Output.Origins.Add((pick, 1f));
        }

        void Combine(ChannelDef ch, List<Proposal> cands)
        {
            var vecs = new List<float[]>();
            foreach (var p in cands) vecs.Add(ch.ToVec(p.Values));
            var c = Combiners.Get(Data.mode).Combine(cands, vecs, ch.VecSize, out float strength);
            Proposal top = null;
            foreach (var p in cands)
            {
                p.Rejected = p.Contribution <= 0.001f;
                if (top == null || p.Contribution > top.Contribution) top = p;
            }
            Output = new Proposal
            {
                Behavior = top.Behavior, Node = top.Node, FromResolver = this, Channel = ch.Name,
                Weight = Math.Min(1f, strength), Values = ch.FromVec(c), Blocked = Blocked, Target = top.Target
            };
            foreach (var p in cands) if (p.Contribution > 0.001f) Output.Origins.Add((p, p.Contribution));
        }
    }
}

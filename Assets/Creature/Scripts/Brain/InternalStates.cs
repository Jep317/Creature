// États internes : sensations physiologiques et états émotionnels.
// Un état n'est PAS un comportement : il ne propose aucune action. Il a une valeur graduelle,
// une dynamique temporelle propre, reçoit des influences (câbles ↑) et transmet sa valeur.
using System;
using System.Collections.Generic;

namespace Creature.Brain
{
    /// <summary>
    /// Une variable d'état et sa dynamique simple (indépendante des images par seconde : tout est par seconde × dt).
    /// Utilisée par le corps (faim, fatigue, douleur, soif) et par les blocs d'état du cerveau.
    /// </summary>
    public sealed class StateVariable
    {
        public string Kind;
        public float Value;
        public float Initial, Min, Max = 1f, Rate, Decay, Baseline, Sensitivity = 1f, High = 0.7f;
        /// <summary>Somme des influences reçues par câble ce pas-ci (par seconde). Remise à zéro par le cerveau à chaque pas.</summary>
        public float Influence;
        /// <summary>Variation observée au dernier pas (par seconde), pour afficher « monte / descend ».</summary>
        public float Trend;

        /// <summary>Dynamique générique : valeur += (rate + sensibilité × influences) × dt, puis retour vers baseline.</summary>
        public void Integrate(float dt)
        {
            float before = Value;
            Value += (Rate + Sensitivity * Influence) * dt;
            Relax(dt);
            Clamp();
            Trend = dt > 0f ? (Value - before) / dt : 0f;
        }

        /// <summary>Retour linéaire vers baseline à la vitesse Decay (par seconde).</summary>
        public void Relax(float dt)
        {
            if (Decay <= 0f) return;
            float d = Baseline - Value;
            float step = Decay * dt;
            Value += Math.Abs(d) <= step ? d : Math.Sign(d) * step;
        }

        public void Clamp()
        {
            float lo = Math.Min(Min, Max), hi = Math.Max(Min, Max);
            if (Value < lo) Value = lo;
            if (Value > hi) Value = hi;
        }

        public void CopyParams(StateData d)
        {
            Initial = d.initial; Min = d.min; Max = d.max; Rate = d.rate; Decay = d.decay;
            Baseline = d.baseline; Sensitivity = d.sensitivity; High = d.high;
        }
    }

    public enum StateFamily { Sensation, Emotion }

    /// <summary>Modèle d'état proposé dans la banque. Ajouter un état = ajouter une ligne dans StateLibrary.</summary>
    public sealed class StateDef
    {
        public string Kind;
        public string Label;
        public StateFamily Family;
        public bool Body;            // sensation liée au corps : c'est le corps qui la fait évoluer
        public bool Hidden;          // absente de la banque (soif : pas encore d'eau)
        public string Description;
        public string Dynamics;      // phrase qui décrit la dynamique préconfigurée
        public float Initial, Min, Max = 1f, Rate, Decay, Baseline, Sensitivity = 1f, High = 0.7f;

        public StateData NewData(string id) => new StateData
        {
            id = id, kind = Kind, name = Label, initial = Initial, min = Min, max = Max, rate = Rate,
            decay = Decay, baseline = Baseline, sensitivity = Sensitivity, high = High
        };

        public StateVariable NewVariable()
        {
            var v = new StateVariable { Kind = Kind };
            v.CopyParams(NewData(Kind));
            v.Value = Initial;
            return v;
        }
    }

    public static class StateLibrary
    {
        static readonly List<StateDef> all = new List<StateDef>();
        static readonly Dictionary<string, StateDef> byKind = new Dictionary<string, StateDef>();
        public static IReadOnlyList<StateDef> All => all;
        public static StateDef Get(string kind) => kind != null && byKind.TryGetValue(kind, out var d) ? d : null;

        static StateLibrary()
        {
            // Sensations liées au corps : mêmes valeurs que le corps utilisait déjà (rien ne change sans bloc).
            Add(new StateDef { Kind = "faim", Label = "Faim", Family = StateFamily.Sensation, Body = true, Initial = 0.5f, Rate = 0.02f,
                Description = "Besoin de manger de l'individu.",
                Dynamics = "Augmente avec le temps (vitesse). Chaque repas la fait baisser." });
            Add(new StateDef { Kind = "fatigue", Label = "Fatigue", Family = StateFamily.Sensation, Body = true, Initial = 0.1f, Rate = 0.02f, Decay = 0.04f,
                Description = "Sensation du manque de vigueur de l'individu.",
                Dynamics = "La vigueur baisse en se déplaçant (vitesse : à la course ; moitié en marchant, triple en sprint), remonte un peu à l'arrêt et vite en dormant (retour). À zéro : sommeil forcé, puis mort si cela recommence sans vrai sommeil." });
            Add(new StateDef { Kind = "douleur", Label = "Douleur", Family = StateFamily.Sensation, Body = true, Decay = 0.6f,
                Description = "Douleur ressentie par le corps.",
                Dynamics = "Monte au maximum au contact d'un danger, redescend ensuite (retour)." });
            Add(new StateDef { Kind = "soif", Label = "Soif", Family = StateFamily.Sensation, Body = true, Hidden = true, Initial = 0.3f, Rate = 0.01f,
                Description = "Besoin de boire de l'individu. Il n'y a pas encore d'eau dans l'arène : rien ne la fait baisser, sauf un câble ou un reset.",
                Dynamics = "Augmente avec le temps (vitesse)." });
            // États émotionnels : propres au cerveau.
            Add(new StateDef { Kind = "stress", Label = "Stress", Family = StateFamily.Emotion, Decay = 0.05f,
                Description = "État de tension. Il ne décide rien : il influence les comportements qu'on lui relie.",
                Dynamics = "Redescend progressivement vers son repos sans nouvelle influence." });
            Add(new StateDef { Kind = "peur", Label = "Peur", Family = StateFamily.Emotion, Decay = 0.1f,
                Description = "Peur ressentie face à une menace.", Dynamics = "Redescend progressivement." });
            Add(new StateDef { Kind = "colere", Label = "Colère", Family = StateFamily.Emotion, Decay = 0.05f,
                Description = "Colère.", Dynamics = "Redescend progressivement." });
            Add(new StateDef { Kind = "joie", Label = "Joie", Family = StateFamily.Emotion, Decay = 0.03f,
                Description = "Joie, contentement.", Dynamics = "Redescend progressivement." });
            Add(new StateDef { Kind = "curiosite", Label = "Curiosité", Family = StateFamily.Emotion, Initial = 0.5f, Baseline = 0.5f, Decay = 0.02f,
                Description = "Envie de découvrir (état interne, distinct du comportement Curiosité).",
                Dynamics = "Revient lentement vers son niveau de repos (0,5)." });
            Add(new StateDef { Kind = "libre", Label = "État libre", Family = StateFamily.Emotion,
                Description = "État vierge à renommer et régler soi-même.", Dynamics = "Aucune : ne change que par ses influences." });
        }

        static void Add(StateDef d) { all.Add(d); byKind[d.Kind] = d; }

        public static string FamilyLabel(StateFamily f) => f == StateFamily.Sensation ? "Sensation interne" : "État émotionnel";
    }

    /// <summary>Un bloc d'état dans le cerveau en cours d'exécution.</summary>
    public sealed class StateRuntime
    {
        public readonly StateData Data;
        public readonly StateDef Def;
        public StateVariable Var;      // celle du corps (sensation liée) ou la sienne
        public bool BoundToBody;
        public bool ValueBlocked, HighBlocked;   // sorties inhibées ce pas-ci
        public float LastReset = -10f;
        public float Exported, ExportedHigh;     // ce que les câbles liront (pas précédent)

        public const string ValueOut = "valeur";
        public const string HighOut = "eleve";

        public StateRuntime(StateData data, StateDef def) { Data = data; Def = def; }

        public string Id => Data.id;
        public string Name => string.IsNullOrEmpty(Data.name) ? (Def != null ? Def.Label : Data.kind) : Data.name;
        public float Value => Var != null ? Var.Value : 0f;
        public bool High => Value >= Data.high;
    }
}

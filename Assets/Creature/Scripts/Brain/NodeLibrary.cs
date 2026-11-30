using System;
using System.Collections.Generic;

namespace Creature.Brain
{
    public enum NodeCategory { Perception, Source, Condition, Logic, Action, Port }

    /// <summary>Contexte d'évaluation d'un pas de simulation.</summary>
    public sealed class EvalContext
    {
        public SignalBoard Board;
        public float Dt;
        public float Time;
        public Rng Rng;
        /// <summary>Localise les cibles (objets perçus, lieux). null : aucune cible n'est localisable (tests).</summary>
        public ITargetLocator Targets;
        /// <summary>Vitesse de rotation du corps (rad/s) : sert aux nœuds qui gardent un cap fixe dans le monde.</summary>
        public float YawRate;
    }

    /// <summary>
    /// Définition d'un type de nœud. Ajouter un type = ajouter une entrée dans NodeLibrary.
    /// Les entrées non reliées prennent la valeur du paramètre de même nom, sinon la valeur par défaut.
    /// </summary>
    public sealed class NodeDef
    {
        public string Type;
        public string Label;
        public NodeCategory Category;
        public string[] Inputs = new string[0];
        public float[] Defaults = new float[0];
        public string[] Params = new string[0];
        public float[] ParamDefaults = new float[0];
        public Func<NodeRuntime, EvalContext, float> Eval;
        /// <summary>Pour les actions : canal moteur visé (move, turn, eat, sleep).</summary>
        public string Channel;
        /// <summary>Ancien type, gardé pour relire les anciens fichiers : absent des listes d'ajout.</summary>
        public bool Hidden;

        public bool IsAction => Category == NodeCategory.Action;
        public bool IsPortIn => Type == "port_in";
        public bool IsPortOut => Type == "port_out";

        public int InputIndex(string port)
        {
            for (int i = 0; i < Inputs.Length; i++) if (Inputs[i] == port) return i;
            return -1;
        }

        public float ParamDefault(string key)
        {
            for (int i = 0; i < Params.Length; i++) if (Params[i] == key) return ParamDefaults[i];
            for (int i = 0; i < Inputs.Length; i++) if (Inputs[i] == key) return Defaults[i];
            return 0f;
        }
    }

    public static class NodeLibrary
    {
        static readonly Dictionary<string, NodeDef> defs = new Dictionary<string, NodeDef>();
        static readonly List<NodeDef> ordered = new List<NodeDef>();

        public static IReadOnlyList<NodeDef> All { get { Init(); return ordered; } }

        public static NodeDef Get(string type)
        {
            Init();
            return type != null && defs.TryGetValue(type, out var d) ? d : null;
        }

        static void Add(NodeDef d)
        {
            defs[d.Type] = d;
            ordered.Add(d);
        }

        static NodeDef Def(string type, string label, NodeCategory cat, string[] inputs, float[] defaults,
            Func<NodeRuntime, EvalContext, float> eval, string[] prms = null, float[] prmDefaults = null)
        {
            return new NodeDef
            {
                Type = type, Label = label, Category = cat,
                Inputs = inputs ?? new string[0], Defaults = defaults ?? new float[0],
                Params = prms ?? new string[0], ParamDefaults = prmDefaults ?? new float[0],
                Eval = eval
            };
        }

        static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);

        static bool initialized;

        static void Init()
        {
            if (initialized) return;
            initialized = true;
            var none = new string[0];
            var noneF = new float[0];

            // --- Perceptions et sources ---
            // Une lecture est une entrée du comportement : une suppression peut remplacer sa valeur
            // (pour ce comportement seulement ; le signal lui-même ne change pas).
            Add(Def("sense", "Perception", NodeCategory.Perception, none, noneF, (n, c) =>
            {
                n.InternalValue = c.Board.Get(n.Data.signal);
                return n.ExternalSuppressed ? n.ExternalValue : n.InternalValue;
            }));
            // Pertinence du comportement lui-même (activation graduelle reçue par les câbles ↑ ; 1 sans influence).
            Add(Def("pertinence", "Pertinence du comportement", NodeCategory.Source, none, noneF,
                (n, c) => n.Behavior.Pertinence));
            Add(Def("constant", "Constante", NodeCategory.Source, none, noneF,
                (n, c) => n.P("value"), new[] { "value" }, new[] { 1f }));
            Add(Def("noise", "Bruit", NodeCategory.Source, none, noneF, (n, c) =>
            {
                // Processus d'Ornstein-Uhlenbeck : une valeur aléatoire qui dérive doucement autour de 0.
                float rate = Math.Max(0.01f, n.P("rate"));
                float x = n.State0;
                x += -rate * x * c.Dt + (float)Math.Sqrt(2f * rate * c.Dt) * 0.6f * c.Rng.Gaussian();
                x = Math.Max(-1f, Math.Min(1f, x));
                n.State0 = x;
                return x;
            }, new[] { "rate" }, new[] { 1f }));

            // --- Conditions ---
            Add(Def("threshold", "Seuil", NodeCategory.Condition, new[] { "in" }, new[] { 0f }, (n, c) =>
            {
                float v = n.In(0);
                float t = n.P("threshold");
                float h = n.P("hysteresis");
                bool below = n.P("below") > 0.5f;
                bool wasOn = n.State0 > 0.5f;
                bool on = below
                    ? (wasOn ? v < t + h : v < t)
                    : (wasOn ? v > t - h : v > t);
                n.State0 = on ? 1f : 0f;
                return n.State0;
            }, new[] { "threshold", "hysteresis", "below" }, new[] { 0.5f, 0f, 0f }));
            Add(Def("compare", "Comparer (a > b)", NodeCategory.Condition, new[] { "a", "b" }, new[] { 0f, 0f },
                (n, c) => n.In(0) > n.In(1) ? 1f : 0f));

            // --- Logique et calcul ---
            Add(Def("and", "ET", NodeCategory.Logic, new[] { "a", "b" }, new[] { 1f, 1f },
                (n, c) => Math.Min(Clamp01(n.In(0)), Clamp01(n.In(1)))));
            Add(Def("or", "OU", NodeCategory.Logic, new[] { "a", "b" }, new[] { 0f, 0f },
                (n, c) => Math.Max(Clamp01(n.In(0)), Clamp01(n.In(1)))));
            Add(Def("not", "NON", NodeCategory.Logic, new[] { "in" }, new[] { 0f },
                (n, c) => 1f - Clamp01(n.In(0))));
            Add(Def("add", "Addition", NodeCategory.Logic, new[] { "a", "b" }, new[] { 0f, 0f },
                (n, c) => n.In(0) + n.In(1)));
            Add(Def("subtract", "Soustraction", NodeCategory.Logic, new[] { "a", "b" }, new[] { 0f, 0f },
                (n, c) => n.In(0) - n.In(1)));
            Add(Def("multiply", "Multiplication", NodeCategory.Logic, new[] { "a", "b" }, new[] { 1f, 1f },
                (n, c) => n.In(0) * n.In(1)));
            Add(Def("max", "Maximum", NodeCategory.Logic, new[] { "a", "b" }, new[] { 0f, 0f },
                (n, c) => Math.Max(n.In(0), n.In(1))));
            Add(Def("min", "Minimum", NodeCategory.Logic, new[] { "a", "b" }, new[] { 0f, 0f },
                (n, c) => Math.Min(n.In(0), n.In(1))));
            Add(Def("abs", "Valeur absolue", NodeCategory.Logic, new[] { "in" }, new[] { 0f },
                (n, c) => Math.Abs(n.In(0))));
            Add(Def("sign", "Signe", NodeCategory.Logic, new[] { "in" }, new[] { 0f },
                (n, c) => n.In(0) >= 0f ? 1f : -1f));
            Add(Def("map", "Remappage", NodeCategory.Logic, new[] { "in" }, new[] { 0f }, (n, c) =>
            {
                float a = n.P("inMin"), b = n.P("inMax");
                float t = Math.Abs(b - a) < 1e-6f ? 0f : Clamp01((n.In(0) - a) / (b - a));
                return n.P("outMin") + (n.P("outMax") - n.P("outMin")) * t;
            }, new[] { "inMin", "inMax", "outMin", "outMax" }, new[] { 0f, 1f, 0f, 1f }));
            Add(Def("opposite", "Direction opposée", NodeCategory.Logic, new[] { "angle" }, new[] { 0f },
                (n, c) => Angles.Wrap(n.In(0) + Angles.Pi)));
            Add(Def("wrap", "Normaliser angle", NodeCategory.Logic, new[] { "angle" }, new[] { 0f },
                (n, c) => Angles.Wrap(n.In(0))));
            // Mémoire : suit son entrée ; tant que "garder" est actif, garde la dernière valeur d'avant.
            Add(Def("hold", "Mémoire", NodeCategory.Logic, new[] { "in", "garder" }, new[] { 0f, 0f }, (n, c) =>
            {
                if (n.In(1) > 0.5f) return n.State0;
                n.State0 = n.In(0);
                return n.State0;
            }));

            // Mémoire de direction : comme Mémoire, mais pour un angle relatif à la créature. Pendant "garder",
            // l'angle gardé est corrigé de la rotation de la créature (entrée "rotation" en rad/s ; non reliée :
            // la rotation du corps) : la direction mémorisée reste fixe dans le monde au lieu de tourner avec le corps.
            Add(Def("dir_hold", "Mémoire de direction", NodeCategory.Logic, new[] { "angle", "garder", "rotation" }, new[] { 0f, 0f, 0f }, (n, c) =>
            {
                float rot = n.Sources[2] != null ? n.In(2) : c.YawRate;   // non reliée : la rotation du corps
                if (n.In(1) > 0.5f) n.State0 = Angles.Wrap(n.State0 - rot * c.Dt);
                else n.State0 = n.In(0);
                return n.State0;
            }));
            // Cap de promenade : garde un cap (fixe dans le monde, corrigé de la rotation du corps) pendant une durée
            // tirée au hasard entre dureeMin et dureeMax, puis vire d'un angle tiré entre virageMin et virageMax (rad), à gauche ou à droite.
            // Sortie : angle du cap par rapport au corps. Donne des trajets droits ponctués de virages, comme une promenade.
            Add(Def("wander", "Cap de promenade", NodeCategory.Source, new[] { "rotation" }, new[] { 0f }, (n, c) =>
            {
                float rot = n.Sources[0] != null ? n.In(0) : c.YawRate;   // non reliée : la rotation du corps
                n.State0 = Angles.Wrap(n.State0 - rot * c.Dt);
                n.State1 -= c.Dt;
                if (n.State1 <= 0f)
                {
                    float lo = Math.Max(0f, n.P("virageMin")), hi = Math.Max(lo, n.P("virageMax"));
                    float turn = lo + (hi - lo) * c.Rng.Next();
                    if (c.Rng.Next() < 0.5f) turn = -turn;
                    n.State0 = Angles.Wrap(n.State0 + turn);
                    float dmin = Math.Max(0.1f, n.P("dureeMin")), dmax = Math.Max(dmin, n.P("dureeMax"));
                    n.State1 = dmin + (dmax - dmin) * c.Rng.Next();
                }
                return n.State0;
            }, new[] { "dureeMin", "dureeMax", "virageMin", "virageMax" }, new[] { 3f, 8f, 0.3f, 1.6f }));
            // Prolonger : vaut 1 tant que l'entrée est active (> 0,5), puis reste à 1 encore "duree" secondes.
            Add(Def("sustain", "Prolonger", NodeCategory.Logic, new[] { "in" }, new[] { 0f }, (n, c) =>
            {
                if (n.In(0) > 0.5f) n.State0 = Math.Max(0f, n.P("duree"));
                else n.State0 = Math.Max(0f, n.State0 - c.Dt);
                return n.State0 > 0f ? 1f : 0f;
            }, new[] { "duree" }, new[] { 2f }));

            // Direction d'une cible (rad, relative à l'avant) : sert à publier une direction vers un autre comportement.
            Add(Def("target_dir", "Direction de la cible", NodeCategory.Logic, new[] { "cible" }, new[] { 0f }, (n, c) =>
                Locate(c, n.In(0), out float a, out _) ? a : 0f));

            // --- Actions (intentions motrices, jamais des forces) ---
            // Le cerveau désigne des cibles et des allures ; l'organe Se déplacer s'occupe des angles et des obstacles.
            // allure : 0 marcher, 1 courir, 2 sprinter.
            Add(Action("goto", "Aller vers", "move", new[] { "activation", "cible", "allure", "arret" }, new[] { 0f, 0f, 0f, 0f }, (n, c) =>
            {
                float target = n.In(1);
                if (!Locate(c, target, out float angle, out float dist)) return n.SetAction(0f, 0f, 0f, 0f);
                float stop = Math.Max(0f, n.In(3));
                float speed = Gaits.Speed(n.In(2)) * Clamp01((dist - stop) / 0.8f);   // ralentit sur le dernier mètre
                return n.SetAction(n.In(0), target, angle, speed);
            }));
            Add(Action("flee", "S'éloigner de", "move", new[] { "activation", "cible", "allure" }, new[] { 0f, 0f, 1f }, (n, c) =>
            {
                float target = n.In(1);
                // cible non perçue : demi-tour (on fuit ce qu'on ne voit plus, ou une douleur sans cause visible)
                float angle = Locate(c, target, out float a, out _) ? Angles.Wrap(a + Angles.Pi) : Angles.Pi;
                return n.SetAction(n.In(0), target, angle, Gaits.Speed(n.In(2)));
            }));
            Add(Action("forward", "Avancer", "move", new[] { "activation", "cap", "allure" }, new[] { 0f, 0f, 0f }, (n, c) =>
                n.SetAction(n.In(0), 0f, Angles.Wrap(n.In(1)), Gaits.Speed(n.In(2)))));
            Add(Action("stop", "S'arrêter", "move", new[] { "activation" }, new[] { 0f }, (n, c) =>
                n.SetAction(n.In(0), 0f, 0f, 0f)));
            Add(Action("orient", "S'orienter vers", "turn", new[] { "activation", "cible" }, new[] { 0f, 0f }, (n, c) =>
            {
                float target = n.In(1);
                if (!Locate(c, target, out float angle, out _)) return n.SetAction(0f, 0f, 0f);
                float rate = Math.Max(-3f, Math.Min(3f, angle * 4f));
                return n.SetAction(n.In(0), target, rate);
            }));
            Add(Action("eat", "Manger", "eat", new[] { "activation" }, new[] { 0f }));
            Add(Action("sleep", "Dormir", "sleep", new[] { "activation" }, new[] { 0f }));
            // Anciennes actions en angles : gardées pour relire les anciens fichiers, absentes des listes d'ajout.
            var oldMove = Action("move", "Se déplacer (ancien, angle)", "move", new[] { "activation", "angle", "speed" }, new[] { 0f, 0f, 0.5f }); oldMove.Hidden = true; Add(oldMove);
            var oldTurn = Action("turn", "Tourner (ancien)", "turn", new[] { "activation", "rate" }, new[] { 0f, 0f }); oldTurn.Hidden = true; Add(oldTurn);
            var oldLook = Action("look", "Regarder vers (ancien, sans effet)", "look", new[] { "activation", "angle" }, new[] { 0f, 0f }); oldLook.Hidden = true; Add(oldLook);

            // --- Connecteurs du comportement (visibles comme prises dans la vue générale du cerveau) ---
            // Entrée : reçoit un signal d'un autre comportement (câble normal) ou est remplacée (suppression).
            // Sans câble actif, elle laisse passer sa valeur "defaut" (la logique interne).
            Add(Def("port_in", "Entrée du comportement", NodeCategory.Port, new[] { "defaut" }, new[] { 0f }, (n, c) =>
            {
                n.InternalValue = n.In(0);
                n.Strength = n.ExternalSet ? n.ExternalStrength : 1f;
                return n.ExternalSet ? n.ExternalValue : n.InternalValue;
            }));
            // Sortie : publie une valeur vers d'autres comportements, avec une intensité
            // (entrée "intensite" non reliée = activation du comportement).
            Add(Def("port_out", "Sortie du comportement", NodeCategory.Port, new[] { "valeur", "intensite" }, new[] { 0f, 1f }, (n, c) =>
            {
                n.Strength = n.Sources[1] != null ? Clamp01(n.In(1)) : -1f;
                return n.In(0);
            }));
        }

        /// <summary>Type de signal d'un connecteur : "act", "val", "dir" ou "cible".</summary>
        public static string PortType(NodeData d) =>
            d != null && (d.portType == "act" || d.portType == "dir" || d.portType == "val" || d.portType == "cible") ? d.portType : "val";

        static NodeDef Action(string type, string label, string channel, string[] inputs, float[] defaults,
            Func<NodeRuntime, EvalContext, float> eval = null)
        {
            var d = Def(type, label, NodeCategory.Action, inputs, defaults, eval ?? ((n, c) => n.EvalAction()));
            d.Channel = channel;
            return d;
        }

        static bool Locate(EvalContext c, float target, out float angle, out float distance)
        {
            angle = distance = 0f;
            if (c.Targets == null || Math.Abs(target) < 0.5f) return false;
            return c.Targets.Locate(target, out angle, out distance);
        }
    }
}

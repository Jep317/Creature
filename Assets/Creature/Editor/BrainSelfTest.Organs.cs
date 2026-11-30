// Tests des organes (sens et actions en blocs) et des cibles.
using System;
using System.Collections.Generic;
using Creature.Brain;

namespace Creature.EditorTools
{
    static partial class BrainSelfTest
    {
        static void RunOrganTests()
        {
            Try("Aller vers : la cible localisée donne la direction et l'allure", GotoTarget);
            Try("S'éloigner de : direction opposée ; sans cible perçue, demi-tour", FleeTarget);
            Try("S'orienter vers : commande d'orientation vers la cible", OrientTarget);
            Try("Organe absent : la commande n'a pas d'effet (câble en erreur)", MissingOrgan);
            Try("Migration v4 : tous les organes, sensations lues ajoutées, regard retiré", OrganMigration);
            Try("La cible de la commande retenue arrive au corps", CommandTarget);
        }

        /// <summary>Localisateur de test : chaque poignée a un angle et une distance fixes.</summary>
        sealed class FakeTargets : ITargetLocator
        {
            public readonly Dictionary<int, (float a, float d)> At = new Dictionary<int, (float a, float d)>();
            public bool Locate(float handle, out float angle, out float distance)
            {
                angle = distance = 0f;
                if (!At.TryGetValue((int)Math.Round(handle), out var v)) return false;
                angle = v.a; distance = v.d;
                return true;
            }
            public string Describe(float handle) => "t" + handle;
        }

        static BehaviorData Act(string id, string type, float target, params (string k, float v)[] prm)
        {
            var list = new List<(string, float)>(prm) { ("activation", 1f) };
            return new BehaviorData
            {
                id = id, name = id,
                nodes = new[] { N("c", "constant", ("value", target)), N("act", type, list.ToArray()) },
                wires = new[] { W("c", "act", "cible") }
            };
        }

        static BrainRuntime OrganBrain(FakeTargets t, params BehaviorData[] bs)
        {
            var data = Data(bs, out var lib);
            foreach (var b in bs) BrainMigration.AddMotorLinks(data, b.id, b);
            var brain = new BrainRuntime(data, lib, 1) { Targets = t };
            Check(brain.Errors.Count == 0, "erreurs : " + string.Join(" ; ", brain.Errors));
            return brain;
        }

        static void GotoTarget()
        {
            var t = new FakeTargets();
            t.At[7] = (0.4f, 3f);
            var b = OrganBrain(t, Act("a", "goto", 7f, ("allure", 1f), ("arret", 0.5f)));
            Steps(b, 2);
            var m = b.Commands["move"];
            Check(m.Active, "commande de déplacement");
            Near(m.Values[0], 0.4f, "direction de la cible");
            Near(m.Values[1], Gaits.Speed(1f), "allure course");
            t.At[7] = (0.4f, 0.2f);
            Steps(b, 2);
            Near(b.Commands["move"].Values[1], 0f, "arrivée : vitesse nulle");
            t.At.Clear();
            Steps(b, 2);
            Check(!b.Commands["move"].Active, "cible non perçue : rien");
        }

        static void FleeTarget()
        {
            var t = new FakeTargets();
            t.At[3] = (0.5f, 2f);
            var b = OrganBrain(t, Act("f", "flee", 3f, ("allure", 2f)));
            Steps(b, 2);
            Near(b.Commands["move"].Values[0], Angles.Wrap(0.5f + Angles.Pi), "opposé");
            Near(b.Commands["move"].Values[1], 1f, "sprint");
            t.At.Clear();
            Steps(b, 2);
            Near(Math.Abs(b.Commands["move"].Values[0]), Angles.Pi, "demi-tour");
        }

        static void OrientTarget()
        {
            var t = new FakeTargets();
            t.At[2] = (-0.25f, 5f);
            var b = OrganBrain(t, Act("o", "orient", 2f));
            Steps(b, 2);
            var c = b.Commands["turn"];
            Check(c.Active && c.Values[0] < 0f, "tourne vers la gauche");
            Check(!b.Commands["move"].Active, "ne se déplace pas");
        }

        static void MissingOrgan()
        {
            var t = new FakeTargets();
            t.At[1] = (0f, 3f);
            var a = Act("a", "goto", 1f);
            var data = Data(new[] { a }, out var lib);
            data.organs = new[] { "vue" };
            BrainMigration.AddMotorLinks(data, "a", a);
            var b = new BrainRuntime(data, lib, 1) { Targets = t };
            Check(b.Errors.Count == 1, "un câble en erreur (" + b.Errors.Count + ")");
            Steps(b, 2);
            Check(!b.Commands["move"].Active, "sans jambes, pas de déplacement");
            OrganLibrary.Add(data, "deplacer");
            b.Build();
            Steps(b, 2);
            Check(b.Errors.Count == 0 && b.Commands["move"].Active, "avec jambes, déplacement");
        }

        static void OrganMigration()
        {
            var reader = new BehaviorData
            {
                id = "r", name = "r",
                nodes = new[] { new NodeData { id = "f", type = "sense", signal = "interne.faim" }, N("move", "move", ("activation", 1f)) },
                wires = new[] { W("f", "move", "speed") }
            };
            var data = new BrainData
            {
                id = "old", version = 3, behaviors = new[] { new BehaviorRef { behavior = "r", instance = "r" } },
                links = new[] { new LinkData { id = "l", type = "normal", source = "r", sourceNode = "move", target = BrainRuntime.MotorId, targetPort = "look" } },
                resolvers = new[] { new ResolverData { id = "sel", kind = "selector", channel = "look" } }
            };
            var b = new BrainRuntime(data, id => id == "r" ? reader : null, 1);
            Check(data.version == BrainMigration.CurrentVersion, "version");
            foreach (var o in OrganLibrary.Physical) Check(OrganLibrary.Has(data, o.Id), "organe " + o.Id);
            Check(OrganLibrary.Has(data, "faim"), "sensation Faim ajoutée (lue)");
            Check(!OrganLibrary.Has(data, "douleur"), "Douleur non ajoutée (pas lue)");
            Check(data.resolvers.Length == 0, "sélecteur de regard retiré");
            foreach (var l in data.links) Check(l.targetPort != "look", "câble vers le regard retiré");
            Check(b.Errors.Count == 0, "erreurs : " + string.Join(" ; ", b.Errors));
        }

        static void CommandTarget()
        {
            var t = new FakeTargets();
            t.At[4] = (0.1f, 3f);
            t.At[9] = (-0.1f, 3f);
            var strong = Act("s", "goto", 4f);
            var weak = Act("w", "goto", 9f);
            weak.nodes[1] = N("act", "goto", ("activation", 0.3f));
            var b = OrganBrain(t, strong, weak);
            b.SetRule("move", "max");
            Steps(b, 2);
            Near(b.Commands["move"].Target, 4f, "cible de la proposition la plus forte");
        }
    }
}

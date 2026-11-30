using System;
using System.Collections.Generic;
using Creature.Brain;
using Creature.Simulation;
using UnityEditor;
using UnityEngine;

namespace Creature.EditorTools
{
    /// <summary>
    /// Vérifie, sans lancer la simulation, que chaque type de câble produit bien à l'exécution
    /// l'effet que la vue générale affiche. Menu : Creature > Tester le moteur du cerveau.
    /// </summary>
    static partial class BrainSelfTest
    {
        static int passed, failed;
        static readonly List<string> report = new List<string>();

        [MenuItem("Creature/Tester le moteur du cerveau")]
        public static void Run()
        {
            passed = failed = 0;
            report.Clear();
            Try("Câble normal : la valeur arrive sur l'entrée", NormalCable);
            Try("Suppression : remplace l'entrée et passe avant un câble normal", Suppression);
            Try("Entrée sans câble : valeur interne", InternalDefault);
            Try("Suppression d'une lecture de capteur : la valeur reçue remplace la lecture", SuppressReading);
            Try("Inhibition : bloque la sortie, ne remplace rien", Inhibition);
            Try("Inhibition de la sortie Activation", InhibitActivation);
            Try("Inhibition par la commande d'un autre comportement", InhibitByCommand);
            Try("Reset : déclenché une fois par franchissement du seuil", ResetOnRisingEdge);
            Try("Couche motrice : une action non câblée n'agit pas", MotorWiring);
            Try("Migration : ancien format, même fonctionnement", Migration);
            Try("Migration : évitement moteur coupé si la composition contient Éviter", MotorMigration);
            Try("Compatibilité des connecteurs", Compatibility);
            Try("Enregistrement puis rechargement identiques", RoundTrip);
            Try("Préréglages fournis : aucun câble en erreur", Presets);
            Try("Cerveau vide : se construit et tourne sans rien commander", EmptyBrain);
            Try("Banque : chaque comportement fourni se construit seul, sans erreur", BankBehaviors);
            Try("Mémoire de direction : compense la rotation du corps", DirectionMemory);
            Try("Prolonger : reste allumé la durée prévue", Sustain);
            Try("Cap de promenade : ligne droite, puis virage", Wander);
            RunInternalStateTests();
            RunOrganTests();
            string head = $"[Creature] Test du moteur : {passed} réussi(s), {failed} échec(s).";
            if (failed == 0) Debug.Log(head + "\n" + string.Join("\n", report));
            else Debug.LogError(head + "\n" + string.Join("\n", report));
        }

        static void Try(string name, Action test)
        {
            try { test(); passed++; report.Add("OK    " + name); }
            catch (Exception e) { failed++; report.Add("ÉCHEC " + name + " : " + e.Message); }
        }

        static void Check(bool ok, string what) { if (!ok) throw new Exception(what); }
        static void Near(float a, float b, string what) { if (Math.Abs(a - b) > 1e-3f) throw new Exception($"{what} : {a} au lieu de {b}"); }

        // ---------- Petits comportements de test ----------

        static NodeData N(string id, string type, params (string k, float v)[] prm)
        {
            var list = new List<ParamData>();
            foreach (var (k, v) in prm) list.Add(new ParamData { key = k, value = v });
            return new NodeData { id = id, type = type, label = id, parameters = list.ToArray() };
        }

        static WireData W(string from, string to, string port) => new WireData { from = from, to = to, toPort = port };

        /// <summary>Émetteur : publie "value" sur une sortie Direction, intensité "strength", et une action move.</summary>
        static BehaviorData Emitter(string id, float value, float strength)
        {
            var o = N("out", "port_out", ("intensite", strength));
            o.portType = "dir";
            return new BehaviorData
            {
                id = id, name = id,
                nodes = new[] { N("v", "constant", ("value", value)), N("s", "constant", ("value", strength)), o,
                                N("move", "move", ("activation", strength), ("speed", 1f)) },
                wires = new[] { W("v", "out", "valeur"), W("s", "out", "intensite"), W("v", "move", "angle") }
            };
        }

        /// <summary>Récepteur : entrée Direction (défaut = constante interne) vers une action move.</summary>
        static BehaviorData Receiver(string id, float internalValue)
        {
            var i = N("in", "port_in");
            i.portType = "dir";
            return new BehaviorData
            {
                id = id, name = id,
                nodes = new[] { N("k", "constant", ("value", internalValue)), i, N("move", "move", ("activation", 0.5f), ("speed", 1f)) },
                wires = new[] { W("k", "in", "defaut"), W("in", "move", "angle") }
            };
        }

        static BrainRuntime Brain(BehaviorData[] behaviors, params LinkData[] links)
        {
            var map = new Dictionary<string, BehaviorData>();
            var refs = new List<BehaviorRef>();
            foreach (var b in behaviors) { map[b.id] = b; refs.Add(new BehaviorRef { behavior = b.id, instance = b.id }); }
            var data = new BrainData { id = "test", behaviors = refs.ToArray(), links = links, channels = new[] { new ChannelRule { channel = "move", rule = "direct" } } };
            var brain = new BrainRuntime(data, id => map.TryGetValue(id ?? "", out var b) ? b : null, 1);
            Check(brain.Errors.Count == 0, "erreurs de construction : " + string.Join(" ; ", brain.Errors));
            return brain;
        }

        static LinkData L(string type, string src, string srcNode, string tgt, string tgtNode, float thr = 0.1f, float hold = 0f) =>
            new LinkData { id = type + src + tgt + tgtNode, type = type, source = src, sourceNode = srcNode, target = tgt, targetNode = tgtNode, targetPort = "", threshold = thr, hold = hold };

        static void EmptyBrain()
        {
            var data = new BrainData { id = "vide", name = "Vide", version = BrainMigration.CurrentVersion };
            var b = new BrainRuntime(data, id => null, 1);
            Check(b.Errors.Count == 0, "erreurs : " + string.Join(" ; ", b.Errors));
            Steps(b, 10);
            Check(b.Proposals.Count == 0 && b.Dominant == null, "un cerveau vide ne doit rien proposer");
            var back = JsonUtility.FromJson<BrainData>(JsonUtility.ToJson(data));
            Check(back.behaviors != null && back.behaviors.Length == 0, "rechargement du cerveau vide");
        }

        static void Steps(BrainRuntime b, int n) { var board = new SignalBoard(); for (int i = 0; i < n; i++) b.Step(board, 0.02f, i * 0.02f); }

        static Proposal Prop(BrainRuntime b, string inst)
        {
            foreach (var p in b.Proposals) if (p.Behavior.Instance == inst) return p;
            return null;
        }

        // ---------- Tests ----------

        static void NormalCable()
        {
            var b = Brain(new[] { Emitter("a", 1.2f, 1f), Receiver("r", 0.3f) }, L("normal", "a", "out", "r", "in"));
            Steps(b, 3);
            var p = Prop(b, "r");
            Check(p != null, "pas de commande du récepteur");
            Near(p.Values[0], 1.2f, "angle reçu");
            Check(b.Find("r").Node("in").ExternalBy != null && !b.Find("r").Node("in").ExternalSuppressed, "état de l'entrée");
        }

        static void Suppression()
        {
            var b = Brain(new[] { Emitter("a", 1.2f, 1f), Emitter("s", -2f, 0.8f), Receiver("r", 0.3f) },
                L("normal", "a", "out", "r", "in"), L("suppress", "s", "out", "r", "in", 0.15f, 0.3f));
            Steps(b, 3);
            Near(Prop(b, "r").Values[0], -2f, "angle imposé par la suppression");
            var inNode = b.Find("r").Node("in");
            Check(inNode.ExternalSuppressed, "entrée marquée supprimée");
            Check(Prop(b, "r").Blocked == BlockState.None, "la suppression ne doit pas bloquer la sortie");
        }

        static void SuppressReading()
        {
            var reader = new BehaviorData
            {
                id = "lect", name = "lect",
                nodes = new[] { new NodeData { id = "angle", type = "sense", label = "angle", signal = "test.angle" },
                                N("move", "move", ("activation", 0.5f), ("speed", 1f)) },
                wires = new[] { W("angle", "move", "angle") }
            };
            var b = Brain(new[] { Emitter("s", -2f, 0.8f), reader }, L("suppress", "s", "out", "lect", "angle", 0.15f, 0.3f));
            Steps(b, 3);
            Near(Prop(b, "lect").Values[0], -2f, "angle imposé par la suppression de la lecture");
            Check(b.Find("lect").Node("angle").ExternalSuppressed, "lecture marquée supprimée");
            Check(Prop(b, "lect").Blocked == BlockState.None, "la suppression ne doit pas bloquer la sortie");
            var free = Brain(new[] { Emitter("s", -2f, 0f), reader }, L("suppress", "s", "out", "lect", "angle", 0.15f, 0.3f));
            Steps(free, 3);
            Near(Prop(free, "lect").Values[0], 0f, "sous le seuil : la lecture n'est pas remplacée");
        }

        static void InternalDefault()
        {
            var b = Brain(new[] { Emitter("a", 1.2f, 0f), Receiver("r", 0.3f) }, L("normal", "a", "out", "r", "in"));
            Steps(b, 3);
            Near(Prop(b, "r").Values[0], 0.3f, "angle interne (source sans intensité)");
        }

        static void Inhibition()
        {
            var b = Brain(new[] { Emitter("a", 1.2f, 1f), Receiver("r", 0.3f) }, L("inhibit", "a", "", "r", "move", 0.15f, 0.3f));
            Steps(b, 3);
            var p = Prop(b, "r");
            Check(p != null && p.Blocked == BlockState.Inhibited, "la commande du récepteur doit être bloquée");
            Near(p.Values[0], 0.3f, "l'inhibition ne remplace pas la valeur");
            Check(b.Commands["move"].Active, "la commande de l'émetteur passe toujours");
        }

        static void InhibitByCommand()
        {
            var b = Brain(new[] { Emitter("a", 1.2f, 1f), Receiver("r", 0.3f) });
            var E = new Func<string, string, GraphEditing.Endpoint>((i, n) => new GraphEditing.Endpoint(i, n));
            Check(GraphEditing.CanConnect(b, E("a", "move"), E("r", "move"), GraphEditing.TargetKind.InhibitOutput) == null, "une commande peut inhiber la sortie d'un autre comportement");
            var d = GraphEditing.AddCable(b, E("a", "move"), E("r", "move"), GraphEditing.TargetKind.InhibitOutput, out string err);
            Check(d != null, "câble créé : " + err);
            b = new BrainRuntime(b.Data, id => id == "a" ? Emitter("a", 1.2f, 1f) : id == "r" ? Receiver("r", 0.3f) : null, 1);
            Check(b.Errors.Count == 0, "erreurs : " + string.Join(" ; ", b.Errors));
            Steps(b, 3);
            var p = Prop(b, "r");
            Check(p != null && p.Blocked == BlockState.Inhibited, "la commande du récepteur doit être bloquée par la commande de l'émetteur");
        }

        static void InhibitActivation()
        {
            // a inhibe l'activation de r ; r inhibe la commande de x par son activation : x doit donc passer.
            var b = Brain(new[] { Emitter("a", 0f, 1f), Receiver("r", 0.3f), Receiver("x", 0.1f) },
                L("inhibit", "a", "", "r", BrainRuntime.ActivationNode, 0.15f, 0f), L("inhibit", "r", "", "x", "move", 0.15f, 0f));
            Steps(b, 4);
            Check(b.Find("r").ExportedActivation == 0f, "activation de r vue comme 0");
            Check(Prop(b, "x").Blocked == BlockState.None, "x ne doit pas être inhibé");
        }

        static void ResetOnRisingEdge()
        {
            var b = Brain(new[] { Emitter("a", 0f, 1f), Receiver("r", 0.3f) }, L("reset", "a", "", "r", "", 0.15f));
            Steps(b, 2);
            float first = b.Find("r").LastReset;
            Check(first >= 0f, "reset déclenché");
            Steps(b, 5);
            Near(b.Find("r").LastReset, first, "pas de nouveau reset tant que la source reste haute");
        }

        static void MotorWiring()
        {
            var e = Emitter("a", 0.5f, 1f);
            var data = new BrainData { id = "t", version = BrainMigration.CurrentVersion, organs = OrganLibrary.AllPhysicalIds(), behaviors = new[] { new BehaviorRef { behavior = "a", instance = "a" } } };
            var b = new BrainRuntime(data, id => id == "a" ? e : null, 1);
            Steps(b, 2);
            Check(b.Proposals.Count == 0 && !b.Commands["move"].Active, "action non câblée transmise");
            BrainMigration.AddMotorLinks(data, "a", e);
            b.Build();
            Steps(b, 2);
            Check(b.Commands["move"].Active, "action câblée non transmise");
        }

        static void MotorMigration()
        {
            var e = Emitter("a", 0f, 1f);
            var ev = Emitter("eviter", 0f, 1f);
            var vari = Emitter("eviter-variante", 0f, 1f);
            vari.basedOn = "eviter";
            System.Func<string, BehaviorData> lib = id => id == "a" ? e : id == "eviter" ? ev : id == "eviter-variante" ? vari : null;
            BrainData Old(params string[] ids)
            {
                var refs = new BehaviorRef[ids.Length];
                for (int i = 0; i < ids.Length; i++) refs[i] = new BehaviorRef { behavior = ids[i], instance = ids[i] };
                return new BrainData { id = "old", version = 2, behaviors = refs };
            }
            var without = Old("a");
            new BrainRuntime(without, lib, 1);
            Check(without.version == BrainMigration.CurrentVersion && without.motor.localAvoidance, "sans Éviter : évitement moteur actif");
            var withAvoid = Old("a", "eviter");
            new BrainRuntime(withAvoid, lib, 1);
            Check(!withAvoid.motor.localAvoidance, "avec Éviter : évitement moteur coupé");
            var variant = Old("eviter-variante");
            new BrainRuntime(variant, lib, 1);
            Check(!variant.motor.localAvoidance, "avec une variante d'Éviter : coupé");
            var back = UnityEngine.JsonUtility.FromJson<BrainData>(UnityEngine.JsonUtility.ToJson(withAvoid));
            Check(back.motor != null && !back.motor.localAvoidance, "réglage moteur enregistré");
        }

        static void Migration()
        {
            // Ancien format : "suppress" sur la sortie move = blocage. Après migration : "inhibit", même effet.
            var a = Emitter("a", 0f, 1f);
            var r = Receiver("r", 0.3f);
            var data = new BrainData
            {
                id = "old",
                behaviors = new[] { new BehaviorRef { behavior = "a", instance = "a" }, new BehaviorRef { behavior = "r", instance = "r" } },
                links = new[] { L("suppress", "a", "move", "r", "move", 0.15f, 0.3f) }
            };
            var b = new BrainRuntime(data, id => id == "a" ? a : id == "r" ? r : null, 1);
            Check(data.version == BrainMigration.CurrentVersion, "version");
            Check(data.links[0].type == "inhibit", "suppress sur sortie renommé en inhibit");
            int motor = 0;
            foreach (var l in data.links) if (l.target == BrainRuntime.MotorId) motor++;
            Check(motor == 2, "un câble moteur par action (" + motor + ")");
            Steps(b, 3);
            Check(Prop(b, "r").Blocked != BlockState.None, "r bloqué comme avant");
            Check(Prop(b, "a").Blocked == BlockState.None, "a transmis comme avant");
        }

        static void Compatibility()
        {
            var b = Brain(new[] { Emitter("a", 0f, 1f), Receiver("r", 0.3f) });
            var E = new Func<string, string, GraphEditing.Endpoint>((i, n) => new GraphEditing.Endpoint(i, n));
            Check(GraphEditing.CanConnect(b, E("a", "out"), E("r", "in"), GraphEditing.TargetKind.Input) == null, "direction -> direction");
            Check(GraphEditing.CanConnect(b, E("a", "move"), E("r", "in"), GraphEditing.TargetKind.Input) != null, "commande -> direction refusée");
            Check(GraphEditing.CanConnect(b, E("a", "out"), E("r", "move"), GraphEditing.TargetKind.InhibitOutput) != null, "direction ne peut pas inhiber");
            Check(GraphEditing.CanConnect(b, E("a", ""), E("r", "move"), GraphEditing.TargetKind.InhibitOutput) == null, "activation inhibe une sortie");
            Check(GraphEditing.CanConnect(b, E("a", "move"), E("motor", "look"), GraphEditing.TargetKind.Motor) != null, "mauvais canal refusé");
            Check(GraphEditing.CanConnect(b, E("a", "move"), E("motor", "move"), GraphEditing.TargetKind.Motor) == "Ce câble existe déjà.", "bon canal : déjà câblé par la migration");
            var d = GraphEditing.AddCable(b, E("a", "out"), E("r", "in"), GraphEditing.TargetKind.SuppressInput, out string err);
            Check(d != null && d.type == "suppress", "création d'une suppression : " + err);
            Check(GraphEditing.CanConnect(b, E("a", "out"), E("r", "in"), GraphEditing.TargetKind.SuppressInput) != null, "doublon refusé");
            b.Build();
            Check(b.Errors.Count == 0, "câble créé valide pour le moteur");
        }

        static void RoundTrip()
        {
            var data = new BrainData
            {
                id = "rt", version = 2,
                links = new[] { L("reset", "a", "", "r", "") },
                groups = new[] { new GroupData { id = "g", name = "Survie", color = "#C98A1B", members = new[] { "a" } } },
                layout = new[] { new BlockLayout { id = "a", x = 10, y = 20 } }
            };
            var back = JsonUtility.FromJson<BrainData>(JsonUtility.ToJson(data));
            Check(back.links.Length == 1 && back.links[0].type == "reset", "liens");
            Check(back.groups.Length == 1 && back.groups[0].members[0] == "a", "catégories");
            Check(back.layout.Length == 1 && back.layout[0].y == 20, "positions");
        }

        static void Presets()
        {
            var lib = BrainLibrary.Load();
            Check(lib.Presets.Count > 0, "aucun préréglage chargé");
            foreach (var p in lib.Presets)
            {
                var data = BrainLibrary.Clone(p);
                var b = new BrainRuntime(data, lib.GetBehavior, 1);
                Check(b.Errors.Count == 0, p.name + " : " + string.Join(" ; ", b.Errors));
                Steps(b, 10);
            }
        }

        static void BankBehaviors()
        {
            var lib = BrainLibrary.Load();
            var known = new HashSet<string>(Senses.SignalNames());
            foreach (var bd in lib.Behaviors)
            {
                if (!lib.IsBuiltin(bd.id)) continue;
                var data = new BrainData { id = "banque", version = BrainMigration.CurrentVersion, organs = OrganLibrary.AllPhysicalIds(),
                    behaviors = new[] { new BehaviorRef { behavior = bd.id, instance = bd.id } } };
                BrainMigration.AddMotorLinks(data, bd.id, bd);
                var b = new BrainRuntime(data, lib.GetBehavior, 1);
                Check(b.Errors.Count == 0, bd.id + " : " + string.Join(" ; ", b.Errors));
                foreach (var n in bd.nodes)
                    if (n.type == "sense") Check(known.Contains(n.signal), bd.id + " : perception inconnue " + n.signal);
                if (bd.exposed != null)
                    foreach (var e in bd.exposed) Check(GraphEditing.FindNode(bd, e.node) != null, bd.id + " : curseur sur un nœud absent " + e.node);
                Steps(b, 10);
            }
        }

        static void DirectionMemory()
        {
            var g = N("garder", "constant", ("value", 0f));
            var bd = new BehaviorData
            {
                id = "memdir", name = "memdir",
                nodes = new[] { N("a", "constant", ("value", 0.5f)), g, N("r", "constant", ("value", 1f)),
                                N("m", "dir_hold"), N("move", "move", ("activation", 1f)) },
                wires = new[] { W("a", "m", "angle"), W("garder", "m", "garder"), W("r", "m", "rotation"), W("m", "move", "angle") }
            };
            var brain = Brain(new[] { bd });
            Steps(brain, 1);
            Near(brain.Find("memdir").Node("m").Output, 0.5f, "sans garder, suit l'entrée");
            brain.Find("memdir").Node("garder").SetParam("value", 1f);
            Steps(brain, 10); // 10 pas de 0,02 s à 1 rad/s vers la droite : -0,2 rad
            Near(brain.Find("memdir").Node("m").Output, 0.3f, "angle corrigé de la rotation");
        }

        static void Sustain()
        {
            var bd = new BehaviorData
            {
                id = "prolonger", name = "prolonger",
                nodes = new[] { N("i", "constant", ("value", 1f)), N("p", "sustain", ("duree", 0.1f)), N("move", "move") },
                wires = new[] { W("i", "p", "in"), W("p", "move", "activation") }
            };
            var brain = Brain(new[] { bd });
            Steps(brain, 2);
            var p = brain.Find("prolonger").Node("p");
            Near(p.Output, 1f, "allumé tant que l'entrée l'est");
            brain.Find("prolonger").Node("i").SetParam("value", 0f);
            Steps(brain, 4);   // 0,08 s < 0,1 s
            Near(p.Output, 1f, "encore allumé juste après");
            Steps(brain, 3);   // 0,14 s > 0,1 s
            Near(p.Output, 0f, "éteint après la durée");
        }

        static void Wander()
        {
            var bd = new BehaviorData
            {
                id = "promenade", name = "promenade",
                nodes = new[] { N("cap", "wander", ("dureeMin", 1f), ("dureeMax", 1f), ("virageMin", 0.5f), ("virageMax", 0.5f)), N("move", "move", ("activation", 1f)) },
                wires = new[] { W("cap", "move", "angle") }
            };
            var brain = Brain(new[] { bd });
            Steps(brain, 2);
            var cap = brain.Find("promenade").Node("cap");
            float first = cap.Output;
            Near(Math.Abs(first), 0.5f, "premier virage de 0,5 rad");
            Steps(brain, 30);   // 0,6 s < 1 s
            Near(cap.Output, first, "cap gardé pendant la ligne droite");
            Steps(brain, 30);   // 1,2 s > 1 s
            Check(Math.Abs(cap.Output - first) > 0.4f, "nouveau virage après la durée");
        }
    }
}

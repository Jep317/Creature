// Opérations d'édition du graphe (P0b). Elles ne touchent que les données (BehaviorData, BrainData) ;
// le moteur est ensuite reconstruit avec BrainRuntime.Build(), qui garde l'état interne
// des nœuds et des comportements inchangés. C'est donc exactement le même moteur qu'en P0a.
using System;
using System.Collections.Generic;

namespace Creature.Brain
{
    public static class GraphEditing
    {
        // ---------- Nœuds ----------

        /// <summary>Ajoute un nœud du type donné. Renvoie ses données (id unique dans le comportement).</summary>
        public static NodeData AddNode(BehaviorData b, string type, float x, float y, string signal = null)
        {
            var def = NodeLibrary.Get(type);
            if (def == null) return null;
            var n = new NodeData
            {
                id = UniqueNodeId(b, type),
                type = type,
                label = def.Label,
                signal = def.Type == "sense" ? signal : null,
                x = x,
                y = y,
                parameters = new ParamData[0]
            };
            if (def.Type == "sense" && !string.IsNullOrEmpty(signal)) n.label = signal;
            var list = new List<NodeData>(b.nodes ?? new NodeData[0]) { n };
            b.nodes = list.ToArray();
            return n;
        }

        public static string UniqueNodeId(BehaviorData b, string baseId)
        {
            string id = baseId;
            int k = 2;
            while (FindNode(b, id) != null) id = baseId + k++;
            return id;
        }

        public static NodeData FindNode(BehaviorData b, string id)
        {
            if (b.nodes == null || id == null) return null;
            foreach (var n in b.nodes) if (n != null && n.id == id) return n;
            return null;
        }

        /// <summary>
        /// Supprime un nœud, ses connexions et ses curseurs exposés. Si un cerveau est donné,
        /// retire aussi les liens entre comportements qui visaient ce nœud. Renvoie le nombre de liens retirés.
        /// </summary>
        public static int RemoveNode(BehaviorData b, string id, BrainData brain = null)
        {
            var nodes = new List<NodeData>(b.nodes ?? new NodeData[0]);
            nodes.RemoveAll(n => n.id == id);
            b.nodes = nodes.ToArray();
            var wires = new List<WireData>(b.wires ?? new WireData[0]);
            wires.RemoveAll(w => w.from == id || w.to == id);
            b.wires = wires.ToArray();
            var exp = new List<ExposedParam>(b.exposed ?? new ExposedParam[0]);
            exp.RemoveAll(e => e.node == id);
            b.exposed = exp.ToArray();
            if (brain == null || brain.links == null) return 0;

            var instances = new HashSet<string>();
            if (brain.behaviors != null)
                foreach (var r in brain.behaviors)
                    if (r != null && r.behavior == b.id) instances.Add(string.IsNullOrEmpty(r.instance) ? r.behavior : r.instance);
            var links = new List<LinkData>(brain.links);
            int removed = links.RemoveAll(l =>
                (instances.Contains(l.source) && l.sourceNode == id) ||
                (instances.Contains(l.target) && l.targetNode == id));
            brain.links = links.ToArray();
            return removed;
        }

        /// <summary>
        /// Relie la sortie de "from" à l'entrée "port" de "to". Une entrée n'a qu'une source :
        /// l'ancienne connexion éventuelle est remplacée. Les boucles sont permises (valeur du pas précédent).
        /// </summary>
        public static bool Connect(BehaviorData b, string from, string to, string port)
        {
            var src = FindNode(b, from);
            var dst = FindNode(b, to);
            if (src == null || dst == null) return false;
            var def = NodeLibrary.Get(dst.type);
            if (def == null || def.InputIndex(port) < 0) return false;
            var wires = new List<WireData>(b.wires ?? new WireData[0]);
            wires.RemoveAll(w => w.to == to && w.toPort == port);
            wires.Add(new WireData { from = from, to = to, toPort = port });
            b.wires = wires.ToArray();
            return true;
        }

        public static bool Disconnect(BehaviorData b, string to, string port)
        {
            var wires = new List<WireData>(b.wires ?? new WireData[0]);
            int n = wires.RemoveAll(w => w.to == to && w.toPort == port);
            b.wires = wires.ToArray();
            return n > 0;
        }

        public static string SourceOf(BehaviorData b, string to, string port)
        {
            if (b.wires == null) return null;
            foreach (var w in b.wires) if (w.to == to && w.toPort == port) return w.from;
            return null;
        }

        public static void SetParam(NodeData n, string key, float value)
        {
            var list = new List<ParamData>(n.parameters ?? new ParamData[0]);
            var p = list.Find(x => x.key == key);
            if (p != null) p.value = value;
            else list.Add(new ParamData { key = key, value = value });
            n.parameters = list.ToArray();
        }

        public static float GetParam(NodeData n, string key)
        {
            if (n.parameters != null)
                foreach (var p in n.parameters) if (p.key == key) return p.value;
            var def = NodeLibrary.Get(n.type);
            return def != null ? def.ParamDefault(key) : 0f;
        }

        // ---------- Curseurs exposés au joueur ----------

        public static ExposedParam FindExposed(BehaviorData b, string node, string key)
        {
            if (b.exposed == null) return null;
            foreach (var e in b.exposed) if (e.node == node && e.key == key) return e;
            return null;
        }

        public static void SetExposed(BehaviorData b, NodeData n, string key, bool exposed)
        {
            var list = new List<ExposedParam>(b.exposed ?? new ExposedParam[0]);
            list.RemoveAll(e => e.node == n.id && e.key == key);
            if (exposed)
            {
                float v = GetParam(n, key);
                float max = Math.Max(1f, Math.Abs(v) * 2f);
                float min = v < 0f ? -max : 0f;
                list.Add(new ExposedParam { label = (string.IsNullOrEmpty(n.label) ? n.id : n.label) + " · " + key, node = n.id, key = key, min = min, max = max });
            }
            b.exposed = list.ToArray();
        }

        // ---------- Comportements ----------

        /// <summary>Crée un comportement vide avec un id unique (non encore présent dans exists).</summary>
        public static BehaviorData NewBehavior(Func<string, bool> exists, string name = "Nouveau comportement")
        {
            int k = 1;
            string id = "perso" + k;
            while (exists(id)) id = "perso" + ++k;
            return new BehaviorData
            {
                id = id,
                name = k == 1 ? name : name + " " + k,
                icon = "*",
                color = Palette[(k - 1) % Palette.Length],
                description = "Comportement créé dans l'éditeur.",
                nodes = new NodeData[0],
                wires = new WireData[0],
                exposed = new ExposedParam[0]
            };
        }

        public static readonly string[] Palette =
        {
            "#4A90D9", "#7ED321", "#F5A623", "#D0021B", "#9013FE", "#50E3C2", "#B8E986", "#F8E71C", "#BD10E0", "#8B572A"
        };

        // ---------- Liens entre comportements ----------

        public static LinkData AddLink(BrainData brain, string type, string source, string target)
        {
            var list = new List<LinkData>(brain.links ?? new LinkData[0]);
            int k = list.Count + 1;
            string id = "lien" + k;
            while (list.Exists(l => l.id == id)) id = "lien" + ++k;
            var d = new LinkData { id = id, type = type, source = source, target = target, threshold = 0.1f, hold = 0f, gain = type == "modulate" ? -1f : 1f };
            list.Add(d);
            brain.links = list.ToArray();
            return d;
        }

        public static void RemoveLink(BrainData brain, LinkData link)
        {
            var list = new List<LinkData>(brain.links ?? new LinkData[0]);
            list.Remove(link);
            brain.links = list.ToArray();
        }

        public static string UniqueLinkId(List<LinkData> links, string baseId)
        {
            string id = baseId;
            int k = 2;
            while (links.Exists(l => l != null && l.id == id)) id = baseId + "#" + k++;
            return id;
        }

        // ---------- Câbles de la vue générale ----------
        // Une seule règle de compatibilité, utilisée par le glisser-déposer ET par la validation :
        // ce que l'interface laisse brancher est exactement ce que le moteur sait exécuter.

        /// <summary>Où arrive un câble.</summary>
        public enum TargetKind { Input, SuppressInput, InhibitOutput, Reset, Modulate, Motor, Excite, Proposal }

        /// <summary>Nom de la sortie (et de l'entrée) d'un sélecteur / combinateur dans la vue générale.</summary>
        public const string ResolverOut = "sortie";
        public const string ResolverIn = "propositions";

        /// <summary>Sortie d'où part un câble : instance + nœud (vide = activation), ou "perception" + signal.</summary>
        public struct Endpoint
        {
            public string Instance;
            public string Node;
            public Endpoint(string instance, string node) { Instance = instance; Node = node; }
        }

        /// <summary>Type de signal d'une sortie : "act", "val", "dir" ou "cmd:canal". Null si ce n'est pas une sortie.</summary>
        public static string OutputType(BrainRuntime brain, Endpoint e)
        {
            if (e.Instance == BrainRuntime.PerceptionId) return SenseType(e.Node);
            if (brain.FindState(e.Instance) != null)
                return e.Node == StateRuntime.HighOut ? "act" : string.IsNullOrEmpty(e.Node) || e.Node == StateRuntime.ValueOut ? "val" : null;
            var rs = brain.FindResolver(e.Instance);
            if (rs != null) return string.IsNullOrEmpty(e.Node) || e.Node == ResolverOut ? "cmd:" + rs.Data.channel : null;
            var b = brain.Find(e.Instance);
            if (b == null) return null;
            if (string.IsNullOrEmpty(e.Node)) return "act";
            var n = b.Node(e.Node);
            if (n == null) return null;
            if (n.Def.IsAction) return "cmd:" + n.Def.Channel;
            if (n.Def.IsPortOut) return NodeLibrary.PortType(n.Data);
            return null;
        }

        /// <summary>Type d'un signal de perception : une direction si son nom contient "angle", sinon une valeur.</summary>
        public static string SenseType(string signal) => signal == null ? "val" : signal.EndsWith(".cible") ? "cible" : signal.Contains("angle") ? "dir" : "val";

        /// <summary>Type attendu par une entrée (nœud port_in, ou lecture de capteur, que seule une suppression peut viser).</summary>
        public static string InputType(BrainRuntime brain, Endpoint e)
        {
            var b = brain.Find(e.Instance);
            var n = b?.Node(e.Node);
            if (n == null) return null;
            if (n.Def.IsPortIn) return NodeLibrary.PortType(n.Data);
            if (n.Def.Type == "sense") return SenseType(n.Data.signal);
            return null;
        }

        static bool IsReading(BrainRuntime brain, Endpoint e) => brain.Find(e.Instance)?.Node(e.Node)?.Def.Type == "sense";

        static bool Compatible(string src, string dst) => src == dst || (dst == "val" && src == "act");

        public static string TypeLabel(string t)
        {
            switch (t)
            {
                case "act": return "Activation";
                case "val": return "Valeur";
                case "dir": return "Direction";
                case "cmd:move": return "Commande Déplacement";
                case "cible": return "Cible";
                case "cmd:look": return "Commande Regard (ancien)";
                case "cmd:turn": return "Commande Orientation";
                case "cmd:eat": return "Commande Manger";
                case "cmd:sleep": return "Commande Dormir";
                case "cmd": return "Commande";
            }
            return t ?? "?";
        }

        /// <summary>
        /// Peut-on brancher "from" sur "to" ? to.Node = nœud visé (entrée, sortie, "@activation"),
        /// ou canal moteur pour TargetKind.Motor. Renvoie null si oui, sinon la raison du refus.
        /// </summary>
        public static string CanConnect(BrainRuntime brain, Endpoint from, Endpoint to, TargetKind kind)
        {
            string st = OutputType(brain, from);
            if (st == null) return "La source doit être une sortie.";
            bool intensity = st == "act" || st == "val";
            switch (kind)
            {
                case TargetKind.Motor:
                    if (!st.StartsWith("cmd:")) return "La couche motrice reçoit des commandes, pas " + TypeLabel(st) + ".";
                    if (st != "cmd:" + to.Node) return "Ce canal attend " + TypeLabel("cmd:" + to.Node) + ", la sortie donne " + TypeLabel(st) + ".";
                    break;
                case TargetKind.Proposal:
                {
                    var rs = brain.FindResolver(to.Instance);
                    if (rs == null) return "Seul un sélecteur ou un combinateur reçoit des propositions.";
                    if (from.Instance == to.Instance) return "Un bloc ne peut pas se recevoir lui-même.";
                    if (st != "cmd:" + rs.Data.channel) return "Ce bloc résout " + TypeLabel("cmd:" + rs.Data.channel) + ", la sortie donne " + TypeLabel(st) + ".";
                    break;
                }
                case TargetKind.Excite:
                    if (!intensity) return "Une influence d'activation part d'une intensité ou d'une valeur, pas de " + TypeLabel(st) + ".";
                    if (brain.Find(to.Instance) == null && brain.FindState(to.Instance) == null) return "Une influence vise un comportement (sa pertinence) ou un état interne.";
                    break;
                case TargetKind.Input:
                case TargetKind.SuppressInput:
                {
                    string dt = InputType(brain, to);
                    if (dt == null) return "Ce connecteur n'est pas une entrée.";
                    if (kind == TargetKind.Input && IsReading(brain, to))
                        return "Cette lecture reçoit déjà sa perception. Pour remplacer sa valeur, relâcher sur son losange S (suppression).";
                    if (!Compatible(st, dt)) return "Types incompatibles : l'entrée attend " + TypeLabel(dt) + ", la sortie donne " + TypeLabel(st) + ".";
                    break;
                }
                case TargetKind.InhibitOutput:
                {
                    // Une commande (sortie d'action d'un comportement) peut inhiber la sortie d'un autre comportement,
                    // comme dans la subsomption : « quand Éviter veut se déplacer, Explorer ne se déplace pas ».
                    // Son intensité est alors l'activation de l'action. Le moteur sait l'exécuter vers un comportement,
                    // pas (encore) vers un état interne ni un sélecteur / combinateur.
                    bool actionCmd = st.StartsWith("cmd:") && brain.FindResolver(from.Instance) == null;
                    if (!intensity && !actionCmd) return "L'inhibition attend une intensité (Activation ou Valeur) ou la commande d'un comportement, pas " + TypeLabel(st) + ".";
                    if (brain.FindState(to.Instance) != null)
                    {
                        if (!intensity) return "Un état interne ne peut être inhibé que par une intensité (Activation ou Valeur).";
                        if (to.Node != StateRuntime.ValueOut && to.Node != StateRuntime.HighOut) return "L'inhibition agit sur une sortie.";
                        break;
                    }
                    if (brain.FindResolver(to.Instance) != null)
                    {
                        if (!intensity) return "Un sélecteur / combinateur ne peut être inhibé que par une intensité (Activation ou Valeur).";
                        break;
                    }
                    var tb = brain.Find(to.Instance);
                    if (tb == null) return "Cible inconnue.";
                    if (to.Node != BrainRuntime.ActivationNode)
                    {
                        var n = tb.Node(to.Node);
                        if (n == null || !(n.Def.IsAction || n.Def.IsPortOut)) return "L'inhibition agit sur une sortie.";
                    }
                    break;
                }
                case TargetKind.Reset:
                case TargetKind.Modulate:
                    if (!intensity) return (kind == TargetKind.Reset ? "Un reset" : "Une modulation") + " se déclenche sur une intensité (Activation ou Valeur), pas " + TypeLabel(st) + ".";
                    if (kind == TargetKind.Reset && (brain.FindState(to.Instance) != null || brain.FindResolver(to.Instance) != null)) break;
                    if (brain.Find(to.Instance) == null) return "Seul un comportement peut être visé.";
                    break;
            }
            var d = Describe(brain, from, to, kind);
            if (brain.Data.links != null)
                foreach (var l in brain.Data.links)
                    if (l != null && l.type == d.type && l.source == d.source && (l.sourceNode ?? "") == (d.sourceNode ?? "") &&
                        l.target == d.target && (l.targetNode ?? "") == (d.targetNode ?? "") && (l.targetPort ?? "") == (d.targetPort ?? ""))
                        return "Ce câble existe déjà.";
            return null;
        }

        static LinkData Describe(BrainRuntime brain, Endpoint from, Endpoint to, TargetKind kind)
        {
            string srcNode = from.Node ?? "";
            if (brain.FindResolver(from.Instance) != null) srcNode = "";
            var d = new LinkData { source = from.Instance, sourceNode = srcNode, target = to.Instance, targetNode = to.Node ?? "", targetPort = "", threshold = 0.15f, hold = 0.3f, gain = 1f };
            if (brain.FindResolver(to.Instance) != null) d.targetNode = "";
            switch (kind)
            {
                case TargetKind.Motor: d.type = "normal"; d.target = BrainRuntime.MotorId; d.targetNode = ""; d.targetPort = to.Node; d.threshold = 0f; d.hold = 0f; break;
                case TargetKind.Input: d.type = "normal"; d.threshold = 0f; d.hold = 0f; break;
                case TargetKind.SuppressInput: d.type = "suppress"; break;
                case TargetKind.InhibitOutput: d.type = "inhibit"; break;
                case TargetKind.Reset: d.type = "reset"; d.targetNode = ""; d.hold = 0f; break;
                case TargetKind.Modulate: d.type = "modulate"; d.targetNode = ""; d.gain = -1f; d.threshold = 0f; d.hold = 0f; break;
                case TargetKind.Excite: d.type = "excite"; d.targetNode = ""; d.threshold = 0f; d.hold = 0f; d.gain = brain.FindState(to.Instance) != null ? 0.5f : 1f; break;
                case TargetKind.Proposal: d.type = "normal"; d.targetNode = ""; d.threshold = 0f; d.hold = 0f; break;
            }
            return d;
        }

        /// <summary>Crée le câble s'il est permis (sinon null, et "error" dit pourquoi).</summary>
        public static LinkData AddCable(BrainRuntime brain, Endpoint from, Endpoint to, TargetKind kind, out string error)
        {
            error = CanConnect(brain, from, to, kind);
            if (error != null) return null;
            var d = Describe(brain, from, to, kind);
            var list = new List<LinkData>(brain.Data.links ?? new LinkData[0]);
            string tgt = kind == TargetKind.Motor ? "motor." + to.Node : to.Instance + (string.IsNullOrEmpty(d.targetNode) ? "" : "." + d.targetNode);
            d.id = UniqueLinkId(list, d.type + ":" + from.Instance + (string.IsNullOrEmpty(from.Node) ? "" : "." + from.Node) + ">" + tgt);
            list.Add(d);
            brain.Data.links = list.ToArray();
            return d;
        }

        // ---------- Blocs d'état interne, sélecteurs et combinateurs ----------

        /// <summary>Un id est-il déjà pris par un bloc du cerveau (comportement, état, sélecteur / combinateur) ?</summary>
        public static bool IdTaken(BrainData brain, string id)
        {
            if (id == BrainRuntime.MotorId || id == BrainRuntime.PerceptionId) return true;
            if (brain.behaviors != null) foreach (var r in brain.behaviors) if (r != null && (r.instance == id || (string.IsNullOrEmpty(r.instance) && r.behavior == id))) return true;
            if (brain.states != null) foreach (var s in brain.states) if (s != null && s.id == id) return true;
            if (brain.resolvers != null) foreach (var r in brain.resolvers) if (r != null && r.id == id) return true;
            return false;
        }

        static string UniqueBlockId(BrainData brain, string baseId)
        {
            string id = baseId;
            int k = 2;
            while (IdTaken(brain, id)) id = baseId + "_" + k++;
            return id;
        }

        /// <summary>Ajoute un bloc d'état (modèle StateLibrary). Une sensation du corps n'a qu'un bloc.</summary>
        public static StateData AddState(BrainData brain, string kind, out string error)
        {
            error = null;
            var def = StateLibrary.Get(kind);
            if (def == null) { error = "état inconnu : " + kind; return null; }
            if (def.Body && brain.states != null)
                foreach (var s in brain.states)
                    if (s != null && s.kind == kind) { error = "« " + def.Label + " » est déjà dans ce cerveau (une seule par corps)."; return null; }
            var d = def.NewData(UniqueBlockId(brain, "etat_" + kind));
            var list = new List<StateData>(brain.states ?? new StateData[0]) { d };
            brain.states = list.ToArray();
            return d;
        }

        /// <summary>Ajoute un sélecteur (kind "selector") ou un combinateur ("combiner") pour un canal.</summary>
        public static ResolverData AddResolver(BrainData brain, string kind, string channel, out string error)
        {
            error = null;
            var ch = ChannelDef.Get(channel);
            if (ch == null) { error = "canal inconnu : " + channel; return null; }
            bool sel = kind != "combiner";
            if (!sel && !ch.Combinable) { error = "les commandes « " + ch.Label + " » ne se combinent pas : utilise un sélecteur."; return null; }
            var d = new ResolverData
            {
                id = UniqueBlockId(brain, (sel ? "selecteur_" : "combinateur_") + channel),
                kind = sel ? "selector" : "combiner", channel = channel,
                mode = sel ? "max" : "average", threshold = 0.05f
            };
            var list = new List<ResolverData>(brain.resolvers ?? new ResolverData[0]) { d };
            brain.resolvers = list.ToArray();
            return d;
        }

        /// <summary>Retire un bloc d'état ou un sélecteur / combinateur, ses câbles et sa position. Renvoie le nombre de câbles retirés.</summary>
        public static int RemoveBlock(BrainData brain, string id)
        {
            if (brain.states != null) brain.states = Array.FindAll(brain.states, s => s != null && s.id != id);
            if (brain.resolvers != null) brain.resolvers = Array.FindAll(brain.resolvers, r => r != null && r.id != id);
            if (brain.layout != null) brain.layout = Array.FindAll(brain.layout, p => p != null && p.id != id);
            var links = new List<LinkData>(brain.links ?? new LinkData[0]);
            int removed = links.RemoveAll(l => l != null && (l.source == id || l.target == id));
            brain.links = links.ToArray();
            return removed;
        }

        // ---------- Catégories (organisation seulement) ----------

        public static GroupData GroupOf(BrainData brain, string instance)
        {
            if (brain.groups == null) return null;
            foreach (var g in brain.groups)
                if (g != null && g.members != null && Array.IndexOf(g.members, instance) >= 0) return g;
            return null;
        }

        /// <summary>Range un comportement dans une catégorie (null = sans catégorie). Un comportement n'est que dans une catégorie.</summary>
        public static void SetGroup(BrainData brain, string instance, GroupData group)
        {
            if (brain.groups != null)
                foreach (var g in brain.groups)
                    if (g != null && g.members != null) g.members = Array.FindAll(g.members, m => m != instance);
            if (group == null) return;
            var list = new List<string>(group.members ?? new string[0]) { instance };
            group.members = list.ToArray();
        }

        public static GroupData AddGroup(BrainData brain, string name, string color)
        {
            var list = new List<GroupData>(brain.groups ?? new GroupData[0]);
            int k = list.Count + 1;
            string id = "cat" + k;
            while (list.Exists(g => g.id == id)) id = "cat" + ++k;
            var g2 = new GroupData { id = id, name = name, color = color, members = new string[0] };
            list.Add(g2);
            brain.groups = list.ToArray();
            return g2;
        }

        public static void RemoveGroup(BrainData brain, GroupData group)
        {
            var list = new List<GroupData>(brain.groups ?? new GroupData[0]);
            list.Remove(group);
            brain.groups = list.ToArray();
        }

        public static BlockLayout FindLayout(BrainData brain, string id)
        {
            if (brain.layout == null) return null;
            foreach (var p in brain.layout) if (p != null && p.id == id) return p;
            return null;
        }

        public static void SetLayout(BrainData brain, string id, float x, float y)
        {
            var p = FindLayout(brain, id);
            if (p == null)
            {
                var list = new List<BlockLayout>(brain.layout ?? new BlockLayout[0]);
                p = new BlockLayout { id = id };
                list.Add(p);
                brain.layout = list.ToArray();
            }
            p.x = x; p.y = y;
        }
    }
}

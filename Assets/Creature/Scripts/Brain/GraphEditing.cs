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
    }
}

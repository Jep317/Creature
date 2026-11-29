using System.Collections.Generic;
using Creature.Brain;
using UnityEngine;
using UnityEngine.UIElements;

namespace Creature.UI
{
    /// <summary>Graphe d'un comportement : affichage en temps réel et édition directe.</summary>
    public sealed partial class GraphView
    {
        const float NodeW = 170f;
        const float HeaderH = 34f;
        const float PortH = 16f;
        const float Margin = 20f;
        const float PortSize = 12f;

        string selectedNode;     // id du nœud sélectionné
        string pendingFrom;      // id du nœud dont on a cliqué la sortie (liaison en cours)
        readonly Dictionary<string, Vector2> nodePos = new Dictionary<string, Vector2>();
        readonly Dictionary<string, VisualElement> nodeBoxes = new Dictionary<string, VisualElement>();

        // Déplacement d'un nœud
        VisualElement dragBox;
        Vector2 dragStartPointer, dragStartPos;
        bool dragMoved;

        static float NodeH(NodeRuntime n) => HeaderH + PortH * n.Def.Inputs.Length + (n.Def.IsAction ? 18f : 4f);

        static Vector2 OutPortPos(Vector2 p) => p + new Vector2(NodeW, 15f);
        static Vector2 InPortPos(Vector2 p, int i) => p + new Vector2(0f, HeaderH + PortH * i + 8f);

        void BuildBehavior(BehaviorRuntime b)
        {
            hint.text = (string.IsNullOrEmpty(b.Data.description) ? "" : b.Data.description + "\n") +
                "Glisser un nœud pour le déplacer. Relier : clic sur le rond de sortie (à droite d'un nœud), puis sur une entrée (à gauche). " +
                "Clic sur une entrée reliée : la débrancher. Les entrées touchées par un lien d'un autre comportement sont en orange.";
            nodePos.Clear();
            float maxX = 0f, maxY = 0f;
            foreach (var n in b.Nodes)
            {
                var p = new Vector2(n.Data.x + Margin, n.Data.y + Margin);
                nodePos[n.Id] = p;
                maxX = Mathf.Max(maxX, p.x + NodeW);
                maxY = Mathf.Max(maxY, p.y + NodeH(n));
            }
            SetCanvasSize(maxX + 400f, maxY + 300f);
            DrawWires(b);
            foreach (var n in b.Nodes) BuildNode(b, n, nodePos[n.Id]);
        }

        /// <summary>Connexions du comportement (redessinées pendant le déplacement d'un nœud).</summary>
        void DrawWires(BehaviorRuntime b)
        {
            wireLayer.Clear();
            wireUpdaters.Clear();
            foreach (var n in b.Nodes)
                for (int i = 0; i < n.Sources.Length; i++)
                {
                    var s = n.Sources[i];
                    if (s == null || !nodePos.ContainsKey(s.Id) || !nodePos.ContainsKey(n.Id)) continue;
                    var line = AddLine(wireLayer, wireUpdaters, OutPortPos(nodePos[s.Id]), InPortPos(nodePos[n.Id], i));
                    var src = s;
                    var col = CategoryColor(s.Def.Category);
                    wireUpdaters.Add(() =>
                    {
                        float v = Mathf.Abs(src.Def.IsAction ? src.RawActivation : src.Output);
                        SetLine(line, v > 0.001f ? col : Off, 1.5f + Mathf.Clamp01(v) * 3f);
                    });
                }
        }

        VisualElement Port(VisualElement box, Vector2 localCenter, Color c)
        {
            var port = new VisualElement();
            port.style.position = Position.Absolute;
            // Les positions absolues sont relatives à l'intérieur de la bordure (1,5 px).
            port.style.left = localCenter.x - 1.5f - PortSize / 2f;
            port.style.top = localCenter.y - 1.5f - PortSize / 2f;
            port.style.width = PortSize;
            port.style.height = PortSize;
            HudView.Radius(port, PortSize / 2f);
            port.style.borderTopWidth = port.style.borderBottomWidth = port.style.borderLeftWidth = port.style.borderRightWidth = 1.5f;
            SetBorder(port, c);
            port.style.backgroundColor = NodeBg;
            box.Add(port);
            return port;
        }

        void BuildNode(BehaviorRuntime b, NodeRuntime n, Vector2 p)
        {
            var box = Box(p.x, p.y, NodeW, NodeH(n));
            nodeBoxes[n.Id] = box;
            var cat = CategoryColor(n.Def.Category);
            // Tout est placé en absolu pour que les textes soient alignés exactement sur les ports
            // (positions mesurées depuis l'intérieur de la bordure, comme les ports).
            var title = Place(HudView.Text(string.IsNullOrEmpty(n.Data.label) ? n.Def.Label : n.Data.label, 12, true), box, 4.5f, 48f, 1f, 16f);
            var outVal = Place(HudView.Text("", 12, true, cat), box, NodeW - 52f, 10f, 1f, 16f);
            outVal.style.unityTextAlign = TextAnchor.MiddleRight;
            string sub = n.Def.Label + (n.Def.Type == "sense" ? " · " + n.Data.signal : n.Def.IsAction ? " · canal " + n.Def.Channel : "");
            Place(HudView.Text(sub, 10, false, cat), box, 4.5f, 8f, 17f, 14f);

            var inputs = new Label[n.Def.Inputs.Length];
            for (int i = 0; i < inputs.Length; i++)
                inputs[i] = Place(HudView.Text("", 11, false, HudView.DimText), box, 10f, 4f, HeaderH + PortH * i - 1.5f, PortH);
            Label status = null;
            if (n.Def.IsAction)
                status = Place(HudView.Text("", 11, true), box, 4.5f, 4f, HeaderH + PortH * inputs.Length, 16f);

            // --- Ports ---
            string id = n.Id;
            var outPort = Port(box, new Vector2(NodeW, 15f), cat);
            outPort.tooltip = "Sortie : cliquer ici puis sur une entrée pour relier";
            outPort.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 0) return;
                e.StopPropagation();
                pendingFrom = pendingFrom == id ? null : id;
                Show(pendingFrom != null
                    ? "Liaison depuis « " + NodeTitle(n) + " » : clique sur une entrée (rond à gauche) d'un nœud. Clic dans le vide pour annuler."
                    : "Liaison annulée.");
            });
            var inPorts = new VisualElement[inputs.Length];
            for (int i = 0; i < inputs.Length; i++)
            {
                string port = n.Def.Inputs[i];
                var ip = Port(box, new Vector2(0f, HeaderH + PortH * i + 8f), cat);
                ip.tooltip = "Entrée « " + port + " »";
                ip.RegisterCallback<PointerDownEvent>(e =>
                {
                    if (e.button != 0) return;
                    e.StopPropagation();
                    OnInputPortClicked(b, n, port);
                });
                inPorts[i] = ip;
            }

            // --- Sélection et déplacement ---
            box.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 0) return;
                e.StopPropagation();
                dragBox = box;
                dragStartPointer = e.position;
                dragStartPos = nodePos[id];
                dragMoved = false;
                box.CapturePointer(e.pointerId);
            });
            box.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (dragBox != box || !box.HasPointerCapture(e.pointerId)) return;
                var d = (Vector2)e.position - dragStartPointer;
                if (!dragMoved && d.magnitude < 4f) return;
                dragMoved = true;
                var np = Vector2.Max(new Vector2(Margin, Margin) * 0.25f, dragStartPos + d);
                box.style.left = np.x;
                box.style.top = np.y;
                nodePos[id] = np;
                n.Data.x = Mathf.Round(np.x - Margin);
                n.Data.y = Mathf.Round(np.y - Margin);
                DrawWires(b);
            });
            box.RegisterCallback<PointerUpEvent>(e =>
            {
                if (dragBox != box) return;
                if (box.HasPointerCapture(e.pointerId)) box.ReleasePointer(e.pointerId);
                dragBox = null;
                if (dragMoved)
                {
                    Touched(b.Data);
                    float w = 0f, h = 0f;
                    foreach (var kv in nodePos) { w = Mathf.Max(w, kv.Value.x + NodeW); h = Mathf.Max(h, kv.Value.y + 200f); }
                    SetCanvasSize(w + 400f, h + 300f);
                }
                else if (pendingFrom != null && pendingFrom != id)
                {
                    Show("Choisis une entrée précise (rond à gauche du nœud).");
                }
                else
                {
                    selectedNode = id;
                    BuildInspector();
                }
            });

            updaters.Add(() =>
            {
                bool active = n.IsActive && n.Behavior.Enabled;
                SetBorder(box, id == selectedNode ? Selected : active ? cat : Off);
                box.style.backgroundColor = active ? new Color(cat.r * 0.25f, cat.g * 0.25f, cat.b * 0.25f, 0.98f) : NodeBg;
                outPort.style.backgroundColor = id == pendingFrom ? cat : NodeBg;
                outVal.text = F(n.Def.IsAction ? n.RawActivation : n.Output);
                for (int i = 0; i < inputs.Length; i++)
                {
                    string name = n.Def.Inputs[i];
                    bool linked = n.Sources[i] != null;
                    var blk = n.InputBlock[i];
                    inputs[i].text = name + " = " + F(n.InputValues[i]) +
                                     (blk != BlockState.None ? "  (" + (blk == BlockState.Suppressed ? "supprimée" : "inhibée") + ")" :
                                      Mathf.Abs(n.InputMult[i] - 1f) > 0.01f ? "  (modulée x" + F(n.InputMult[i]) + ")" : "");
                    inputs[i].style.color = blk != BlockState.None || Mathf.Abs(n.InputMult[i] - 1f) > 0.01f ? Warn
                        : linked ? HudView.TextColor : HudView.DimText;
                    inPorts[i].style.backgroundColor = linked ? cat : pendingFrom != null ? new Color(0.35f, 0.37f, 0.42f) : NodeBg;
                }
                if (status != null)
                {
                    var blk = n.Behavior.Blocked != BlockState.None ? n.Behavior.Blocked : n.OutputBlock;
                    float contrib = 0f;
                    foreach (var pr in sim.Brain.Proposals) if (pr.Node == n && pr.FromResolver == null) contrib = Mathf.Max(contrib, pr.Contribution);
                    if (n.RawActivation <= 0.001f) { status.text = "au repos"; status.style.color = HudView.DimText; }
                    else if (blk != BlockState.None) { status.text = "action " + BlockText(blk); status.style.color = Warn; }
                    else if (contrib > 0.01f) { status.text = "transmise · part " + Mathf.RoundToInt(contrib * 100f) + " %"; status.style.color = cat; }
                    else { status.text = "émise, non retenue"; status.style.color = HudView.DimText; }
                }
            });
        }

        /// <summary>Place un texte en position absolue dans un nœud (une ligne, coupée si trop longue).</summary>
        static Label Place(Label l, VisualElement box, float left, float right, float top, float height)
        {
            l.pickingMode = PickingMode.Ignore;
            l.style.position = Position.Absolute;
            l.style.left = left;
            l.style.right = right;
            l.style.top = top;
            l.style.height = height;
            l.style.marginTop = l.style.marginBottom = l.style.marginLeft = l.style.marginRight = 0;
            l.style.paddingTop = l.style.paddingBottom = l.style.paddingLeft = l.style.paddingRight = 0;
            l.style.unityTextAlign = TextAnchor.MiddleLeft;
            l.style.overflow = Overflow.Hidden;
            l.style.whiteSpace = WhiteSpace.NoWrap;
            box.Add(l);
            return l;
        }

        static string NodeTitle(NodeRuntime n) => string.IsNullOrEmpty(n.Data.label) ? n.Def.Label : n.Data.label;

        void OnInputPortClicked(BehaviorRuntime b, NodeRuntime n, string port)
        {
            if (pendingFrom != null)
            {
                var from = b.Node(pendingFrom);
                pendingFrom = null;
                if (from != null && GraphEditing.Connect(b.Data, from.Id, n.Id, port))
                {
                    Show("Relié : « " + NodeTitle(from) + " » → « " + NodeTitle(n) + " »." + port +
                         (from == n ? " (boucle : la valeur du pas précédent est utilisée)" : ""));
                    CommitStructure(b);
                }
                return;
            }
            string src = GraphEditing.SourceOf(b.Data, n.Id, port);
            if (src != null)
            {
                GraphEditing.Disconnect(b.Data, n.Id, port);
                Show("Entrée « " + port + " » débranchée : elle reprend sa valeur fixe (réglable dans l'inspecteur).");
                CommitStructure(b);
            }
            else
            {
                selectedNode = n.Id;
                BuildInspector();
                Show("Pour relier, clique d'abord sur la sortie (rond à droite) du nœud source.");
            }
        }

        /// <summary>Modification de structure : le moteur est reconstruit (état conservé) et les vues redessinées.</summary>
        void CommitStructure(BehaviorRuntime b)
        {
            Touched(b.Data);
            sim.ApplyEdit(true);
        }

        /// <summary>Change un paramètre dans toutes les instances qui utilisent ce comportement, sans reconstruire.</summary>
        void SetNodeParam(BehaviorData data, string nodeId, string key, float v)
        {
            bool any = false;
            foreach (var b in sim.Brain.Behaviors)
            {
                if (b.Data != data) continue;
                var n = b.Node(nodeId);
                if (n != null) { n.SetParam(key, v); any = true; }
            }
            if (!any)
            {
                var nd = GraphEditing.FindNode(data, nodeId);
                if (nd != null) GraphEditing.SetParam(nd, key, v);
            }
            Touched(data);
        }

        void AddNodeOfType(BehaviorRuntime b, NodeDef def)
        {
            // Placé en haut à gauche de la zone visible, en escalier pour ne pas empiler les nœuds.
            var off = scroll.scrollOffset;
            int k = b.Data.nodes != null ? b.Data.nodes.Length % 6 : 0;
            float x = Mathf.Max(0f, off.x + 30f + k * 24f - Margin);
            float y = Mathf.Max(0f, off.y + 30f + k * 24f - Margin);
            string signal = null;
            if (def.Type == "sense")
            {
                var names = SignalChoices(null);
                signal = names.Contains("interne.faim") ? "interne.faim" : names.Count > 0 ? names[0] : null;
            }
            var nd = GraphEditing.AddNode(b.Data, def.Type, x, y, signal);
            if (nd == null) return;
            selectedNode = nd.id;
            string extra = def.Type == "sense" ? " : choisis le signal perçu dans l'inspecteur." : ".";
            if (def.IsPortIn || def.IsPortOut)
            {
                nd.portType = "val";
                nd.label = def.IsPortIn ? "Entrée" : "Sortie";
                extra = " : il apparaît comme prise sur le bloc dans la vue Cerveau. Choisis son nom et son type dans l'inspecteur.";
            }
            Touched(b.Data);
            if (def.IsAction)
            {
                // Une action n'agit sur le corps que par un câble vers la couche motrice : on le pose d'office (il reste supprimable).
                foreach (var r in sim.BrainData.behaviors ?? new BehaviorRef[0])
                {
                    var rt = r != null ? sim.Brain.Find(r.instance) : null;
                    if (rt != null && rt.Data == b.Data) BrainMigration.AddMotorLink(sim.BrainData, r.instance, nd);
                }
                extra = " et câblé à la couche motrice (canal " + def.Channel + ").";
            }
            Show("Nœud « " + def.Label + " » ajouté" + extra);
            sim.ApplyEdit(true);
        }

        List<string> SignalChoices(string current)
        {
            var set = new SortedSet<string>(System.StringComparer.Ordinal);
            foreach (var s in Simulation.Senses.SignalNames()) set.Add(s);
            foreach (var s in sim.Board.Names) set.Add(s);
            if (!string.IsNullOrEmpty(current)) set.Add(current);
            return new List<string>(set);
        }
    }
}

using System.Collections.Generic;
using Creature.Brain;
using Creature.Simulation;
using UnityEngine;
using UnityEngine.UIElements;

namespace Creature.UI
{
    /// <summary>
    /// Éditeur graphique (P0a : lecture seule) et vue cerveau.
    /// Il lit directement le graphe exécuté par le moteur : ce que l'on voit est ce qui tourne.
    /// - Onglet "Cerveau" : comportements, liens entre comportements, canaux moteurs et commandes finales.
    /// - Un onglet par comportement : ses nœuds et connexions, surlignés en temps réel.
    /// </summary>
    public sealed class GraphView
    {
        readonly SimulationRunner sim;
        readonly VisualElement window;
        readonly VisualElement tabs;
        readonly ScrollView scroll;
        readonly VisualElement canvas;
        readonly VisualElement lineLayer;
        readonly VisualElement nodeLayer;
        readonly Label hint;

        string current = "";   // "" = vue cerveau, sinon instance du comportement affiché
        readonly List<System.Action> updaters = new List<System.Action>();
        readonly List<(Button b, string id)> tabButtons = new List<(Button, string)>();

        public bool IsOpen => window.style.display == DisplayStyle.Flex;

        static readonly Color Dim = new Color(0.45f, 0.48f, 0.55f);
        static readonly Color Off = new Color(0.30f, 0.32f, 0.37f);
        static readonly Color Warn = new Color(1f, 0.55f, 0.30f);
        static readonly Color NodeBg = new Color(0.14f, 0.15f, 0.19f, 0.98f);

        public static Color CategoryColor(NodeCategory c)
        {
            switch (c)
            {
                case NodeCategory.Perception: return new Color(0.30f, 0.80f, 0.78f);
                case NodeCategory.Source: return new Color(0.70f, 0.62f, 0.90f);
                case NodeCategory.Condition: return new Color(0.98f, 0.80f, 0.30f);
                case NodeCategory.Logic: return new Color(0.40f, 0.62f, 0.98f);
                case NodeCategory.Action: return new Color(0.45f, 0.85f, 0.40f);
            }
            return Color.white;
        }

        public GraphView(SimulationRunner sim, VisualElement root)
        {
            this.sim = sim;
            window = HudView.Panel();
            window.style.position = Position.Absolute;
            window.style.left = 356; window.style.right = 306; window.style.top = 64; window.style.bottom = 76;
            window.style.display = DisplayStyle.None;

            var head = new VisualElement();
            head.style.flexDirection = FlexDirection.Row;
            head.style.alignItems = Align.Center;
            var title = HudView.Text("Éditeur graphique (lecture seule)", 15, true);
            title.style.flexGrow = 1;
            head.Add(title);
            head.Add(HudView.Btn("Fermer", Close));
            window.Add(head);

            tabs = new VisualElement();
            tabs.style.flexDirection = FlexDirection.Row;
            tabs.style.flexWrap = Wrap.Wrap;
            tabs.style.marginTop = 4;
            window.Add(tabs);

            hint = HudView.Text("", 11, false, HudView.DimText);
            hint.style.whiteSpace = WhiteSpace.Normal;
            hint.style.marginTop = 2;
            hint.style.marginBottom = 4;
            window.Add(hint);

            scroll = new ScrollView(ScrollViewMode.VerticalAndHorizontal);
            scroll.style.flexGrow = 1;
            scroll.style.backgroundColor = new Color(0.06f, 0.07f, 0.09f, 0.9f);
            HudView.Radius(scroll, 4);
            canvas = new VisualElement();
            canvas.style.position = Position.Relative;
            lineLayer = new VisualElement { pickingMode = PickingMode.Ignore };
            lineLayer.style.position = Position.Absolute;
            lineLayer.style.left = 0; lineLayer.style.top = 0;
            nodeLayer = new VisualElement();
            nodeLayer.style.position = Position.Absolute;
            nodeLayer.style.left = 0; nodeLayer.style.top = 0;
            canvas.Add(lineLayer);
            canvas.Add(nodeLayer);
            scroll.Add(canvas);
            window.Add(scroll);
            root.Add(window);
        }

        public void Open(string instance)
        {
            current = instance ?? "";
            window.style.display = DisplayStyle.Flex;
            Rebuild();
        }

        public void Toggle()
        {
            if (IsOpen) Close();
            else Open(current);
        }

        public void Close() => window.style.display = DisplayStyle.None;

        public void Rebuild()
        {
            tabs.Clear();
            tabButtons.Clear();
            AddTab("Cerveau", "");
            foreach (var b in sim.Brain.Behaviors) AddTab(b.Name, b.Instance);

            lineLayer.Clear();
            nodeLayer.Clear();
            updaters.Clear();
            if (current != "" && sim.Brain.Find(current) == null) current = "";
            if (current == "") BuildBrain();
            else BuildBehavior(sim.Brain.Find(current));
        }

        void AddTab(string label, string id)
        {
            var b = HudView.Btn(label, () => { current = id; Rebuild(); });
            b.style.height = 22;
            b.style.fontSize = 12;
            b.style.marginBottom = 2;
            tabs.Add(b);
            tabButtons.Add((b, id));
        }

        public void Update()
        {
            if (!IsOpen) return;
            foreach (var (b, id) in tabButtons)
                b.style.backgroundColor = id == current ? HudView.Accent : new Color(0.20f, 0.22f, 0.27f);
            foreach (var u in updaters) u();
        }

        // ---------- Primitives de dessin ----------

        sealed class Line
        {
            public VisualElement El;
            public float Thickness = 1.5f;
        }

        Line AddLine(Vector2 a, Vector2 b)
        {
            var el = new VisualElement { pickingMode = PickingMode.Ignore };
            el.style.position = Position.Absolute;
            var d = b - a;
            float len = d.magnitude;
            el.style.left = a.x;
            el.style.top = a.y;
            el.style.width = len;
            el.style.height = 2;
            el.style.transformOrigin = new TransformOrigin(Length.Percent(0), Length.Percent(0), 0f);
            el.style.rotate = new Rotate(new Angle(Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg, AngleUnit.Degree));
            el.style.backgroundColor = Off;
            lineLayer.Add(el);
            // petit point à l'arrivée
            var dot = new VisualElement { pickingMode = PickingMode.Ignore };
            dot.style.position = Position.Absolute;
            dot.style.left = b.x - 3; dot.style.top = b.y - 3;
            dot.style.width = 6; dot.style.height = 6;
            HudView.Radius(dot, 3);
            dot.style.backgroundColor = Off;
            lineLayer.Add(dot);
            var line = new Line { El = el };
            updaters.Add(() => dot.style.backgroundColor = el.style.backgroundColor);
            return line;
        }

        static void SetLine(Line l, Color c, float thickness)
        {
            l.El.style.backgroundColor = c;
            l.El.style.height = thickness;
        }

        VisualElement Box(float x, float y, float w, float h)
        {
            var e = new VisualElement();
            e.style.position = Position.Absolute;
            e.style.left = x; e.style.top = y;
            e.style.width = w; e.style.height = h;
            e.style.backgroundColor = NodeBg;
            HudView.Radius(e, 5);
            e.style.borderTopWidth = e.style.borderBottomWidth = e.style.borderLeftWidth = e.style.borderRightWidth = 1.5f;
            SetBorder(e, Off);
            e.style.paddingLeft = e.style.paddingRight = 6;
            e.style.paddingTop = 3;
            nodeLayer.Add(e);
            return e;
        }

        static void SetBorder(VisualElement e, Color c)
        {
            e.style.borderTopColor = e.style.borderBottomColor = e.style.borderLeftColor = e.style.borderRightColor = c;
        }

        void SetCanvasSize(float w, float h)
        {
            canvas.style.width = w;
            canvas.style.height = h;
        }

        static string F(float v) => v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

        static string BlockText(BlockState s) => s == BlockState.Suppressed ? "supprimée" : s == BlockState.Inhibited ? "inhibée" : "";

        // ---------- Vue d'un comportement ----------

        const float NodeW = 170f;
        const float HeaderH = 34f;
        const float PortH = 16f;
        const float Margin = 20f;

        static float NodeH(NodeRuntime n) => HeaderH + PortH * n.Def.Inputs.Length + (n.Def.IsAction ? 18f : 4f);

        void BuildBehavior(BehaviorRuntime b)
        {
            hint.text = b.Data.description +
                "\nUn nœud s'allume quand sa sortie est non nulle ; une connexion s'épaissit avec la valeur qu'elle transporte. " +
                "Les entrées touchées par un lien d'un autre comportement apparaissent en orange.";
            var pos = new Dictionary<NodeRuntime, Vector2>();
            float maxX = 0f, maxY = 0f;
            foreach (var n in b.Nodes)
            {
                var p = new Vector2(n.Data.x + Margin, n.Data.y + Margin);
                pos[n] = p;
                maxX = Mathf.Max(maxX, p.x + NodeW);
                maxY = Mathf.Max(maxY, p.y + NodeH(n));
            }
            SetCanvasSize(maxX + Margin, maxY + Margin);

            // Connexions
            foreach (var n in b.Nodes)
                for (int i = 0; i < n.Sources.Length; i++)
                {
                    var s = n.Sources[i];
                    if (s == null) continue;
                    var a = pos[s] + new Vector2(NodeW, 15f);
                    var c = pos[n] + new Vector2(0f, HeaderH + PortH * i + 8f);
                    var line = AddLine(a, c);
                    var src = s;
                    var col = CategoryColor(s.Def.Category);
                    updaters.Add(() =>
                    {
                        float v = Mathf.Abs(src.Def.IsAction ? src.RawActivation : src.Output);
                        SetLine(line, v > 0.001f ? col : Off, 1.5f + Mathf.Clamp01(v) * 3f);
                    });
                }

            // Nœuds
            foreach (var n in b.Nodes) BuildNode(n, pos[n]);
        }

        void BuildNode(NodeRuntime n, Vector2 p)
        {
            var box = Box(p.x, p.y, NodeW, NodeH(n));
            var cat = CategoryColor(n.Def.Category);
            var head = new VisualElement();
            head.style.flexDirection = FlexDirection.Row;
            head.style.justifyContent = Justify.SpaceBetween;
            var title = HudView.Text(string.IsNullOrEmpty(n.Data.label) ? n.Def.Label : n.Data.label, 12, true);
            title.style.overflow = Overflow.Hidden;
            title.style.maxWidth = NodeW - 50;
            head.Add(title);
            var outVal = HudView.Text("", 12, true, cat);
            head.Add(outVal);
            box.Add(head);
            string sub = n.Def.Label + (n.Def.Type == "sense" ? " · " + n.Data.signal : n.Def.IsAction ? " · canal " + n.Def.Channel : "");
            var subLabel = HudView.Text(sub, 10, false, cat);
            subLabel.style.overflow = Overflow.Hidden;
            box.Add(subLabel);

            var inputs = new Label[n.Def.Inputs.Length];
            for (int i = 0; i < inputs.Length; i++)
            {
                inputs[i] = HudView.Text("", 11, false, HudView.DimText);
                inputs[i].style.height = PortH;
                box.Add(inputs[i]);
            }
            Label status = null;
            if (n.Def.IsAction)
            {
                status = HudView.Text("", 11, true);
                box.Add(status);
            }

            updaters.Add(() =>
            {
                bool active = n.IsActive && n.Behavior.Enabled;
                SetBorder(box, active ? cat : Off);
                box.style.backgroundColor = active ? new Color(cat.r * 0.25f, cat.g * 0.25f, cat.b * 0.25f, 0.98f) : NodeBg;
                outVal.text = F(n.Def.IsAction ? n.RawActivation : n.Output);
                for (int i = 0; i < inputs.Length; i++)
                {
                    string name = n.Def.Inputs[i];
                    bool linked = n.Sources[i] != null;
                    var blk = n.InputBlock[i];
                    inputs[i].text = (linked ? "● " : "○ ") + name + " = " + F(n.InputValues[i]) +
                                     (blk != BlockState.None ? "  (" + (blk == BlockState.Suppressed ? "supprimée" : "inhibée") + ")" :
                                      Mathf.Abs(n.InputMult[i] - 1f) > 0.01f ? "  (modulée x" + F(n.InputMult[i]) + ")" : "");
                    inputs[i].style.color = blk != BlockState.None || Mathf.Abs(n.InputMult[i] - 1f) > 0.01f ? Warn
                        : linked ? HudView.TextColor : HudView.DimText;
                }
                if (status != null)
                {
                    var blk = n.Behavior.Blocked != BlockState.None ? n.Behavior.Blocked : n.OutputBlock;
                    float contrib = 0f;
                    foreach (var pr in sim.Brain.Proposals) if (pr.Node == n) contrib = pr.Contribution;
                    if (n.RawActivation <= 0.001f) { status.text = "au repos"; status.style.color = HudView.DimText; }
                    else if (blk != BlockState.None) { status.text = "action " + BlockText(blk); status.style.color = Warn; }
                    else if (contrib > 0.01f) { status.text = "transmise · part " + Mathf.RoundToInt(contrib * 100f) + " %"; status.style.color = cat; }
                    else { status.text = "émise, non retenue"; status.style.color = HudView.DimText; }
                }
            });
        }

        // ---------- Vue cerveau ----------

        void BuildBrain()
        {
            hint.text = "Gauche : comportements (en parallèle). Milieu : liens directs entre comportements, allumés quand ils agissent. " +
                        "Droite : canaux moteurs, actions reçues et commande finale envoyée au corps. Clique sur un onglet pour voir l'intérieur d'un comportement.";
            var brain = sim.Brain;
            const float bx = 20f, bw = 230f, bh = 74f, by0 = 20f, bgap = 92f;
            const float lx = 300f, lw = 210f, lh = 26f, lgap = 32f;
            const float cx = 580f, cw = 260f;

            var bpos = new Dictionary<BehaviorRuntime, Vector2>();
            for (int i = 0; i < brain.Behaviors.Count; i++) bpos[brain.Behaviors[i]] = new Vector2(bx, by0 + i * bgap);

            // Liens entre comportements
            for (int j = 0; j < brain.Links.Count; j++)
            {
                var l = brain.Links[j];
                var p = new Vector2(lx, by0 + j * lgap);
                if (l.Source != null && bpos.TryGetValue(l.Source, out var sp))
                {
                    var line = AddLine(sp + new Vector2(bw, 22f), p + new Vector2(0f, 9f));
                    updaters.Add(() => SetLine(line, l.Active ? new Color(1f, 0.75f, 0.35f) : Off, l.Active ? 2.5f : 1f));
                }
                if (l.Target != null && bpos.TryGetValue(l.Target, out var tp))
                {
                    var line = AddLine(p + new Vector2(0f, 17f), tp + new Vector2(bw, 52f));
                    updaters.Add(() => SetLine(line, l.Active ? Warn : Off, l.Active ? 2.5f : 1f));
                }
                var chip = Box(p.x, p.y, lw, lh);
                chip.style.flexDirection = FlexDirection.Row;
                chip.style.alignItems = Align.Center;
                string verb = l.Data.type == "suppress" ? "supprime" : l.Data.type == "modulate" ? "module" : "inhibe";
                string what = string.IsNullOrEmpty(l.Data.targetNode) ? "" : " (" + l.Data.targetNode + (string.IsNullOrEmpty(l.Data.targetPort) ? "" : "." + l.Data.targetPort) + ")";
                var lab = HudView.Text((l.Source != null ? l.Source.Name : l.Data.source) + " " + verb + " " +
                                       (l.Target != null ? l.Target.Name : l.Data.target) + what, 10);
                lab.style.whiteSpace = WhiteSpace.Normal;
                chip.Add(lab);
                chip.tooltip = l.Error ?? $"seuil {F(l.Data.threshold)} · maintien {F(l.Data.hold)} s · gain {F(l.Data.gain)}";
                updaters.Add(() =>
                {
                    SetBorder(chip, l.Error != null ? Color.red : l.Active ? Warn : Off);
                    lab.style.color = l.Active ? HudView.TextColor : HudView.DimText;
                });
            }

            // Canaux moteurs
            var cpos = new Dictionary<string, Vector2>();
            float cy = by0;
            var chLabels = new List<(ChannelDef ch, VisualElement box, Label head, Label body)>();
            foreach (var ch in ChannelDef.All)
            {
                float h = 104f;
                cpos[ch.Name] = new Vector2(cx, cy);
                var box = Box(cx, cy, cw, h);
                var head = HudView.Text("", 12, true);
                var body = HudView.Text("", 11, false, HudView.DimText);
                body.style.whiteSpace = WhiteSpace.Normal;
                box.Add(head);
                box.Add(body);
                chLabels.Add((ch, box, head, body));
                cy += h + 12f;
            }

            // Fils comportement -> canal (un par action)
            foreach (var b in brain.Behaviors)
                foreach (var n in b.Nodes)
                {
                    if (!n.Def.IsAction || !cpos.TryGetValue(n.Def.Channel, out var cp)) continue;
                    var line = AddLine(bpos[b] + new Vector2(bw, 37f), cp + new Vector2(0f, 14f));
                    var node = n;
                    var col = Visuals.Hex(b.Data.color, HudView.Accent);
                    updaters.Add(() =>
                    {
                        Proposal prop = null;
                        foreach (var pr in sim.Brain.Proposals) if (pr.Node == node) prop = pr;
                        if (prop == null) SetLine(line, Off, 1f);
                        else if (prop.Blocked != BlockState.None) SetLine(line, new Color(0.7f, 0.25f, 0.2f), 1.2f);
                        else if (prop.Contribution > 0.01f) SetLine(line, col, 1.5f + prop.Contribution * 3f);
                        else SetLine(line, Dim, 1.2f);
                    });
                }

            // Boîtes des comportements
            foreach (var b in brain.Behaviors)
            {
                var p = bpos[b];
                var box = Box(p.x, p.y, bw, bh);
                var col = Visuals.Hex(b.Data.color, HudView.Accent);
                box.style.borderLeftWidth = 5;
                var name = HudView.Text(b.Name, 13, true);
                var state = HudView.Text("", 11, false, HudView.DimText);
                var acts = HudView.Text("", 10, false, HudView.DimText);
                box.Add(name); box.Add(state); box.Add(acts);
                var beh = b;
                box.RegisterCallback<ClickEvent>(e => { current = beh.Instance; Rebuild(); });
                box.tooltip = "Cliquer pour ouvrir le graphe de ce comportement";
                updaters.Add(() =>
                {
                    bool on = beh.State == BehaviorState.Contributing;
                    SetBorder(box, on ? col : Off);
                    box.style.borderLeftColor = col;
                    box.style.backgroundColor = beh == sim.Brain.Dominant ? new Color(col.r * 0.3f, col.g * 0.3f, col.b * 0.3f, 0.98f) : NodeBg;
                    state.text = StateLabel(beh.State) + " · activation " + F(beh.RawActivation) + " · part " + F(beh.Contribution);
                    state.style.color = beh.State == BehaviorState.Inhibited || beh.State == BehaviorState.Suppressed ? Warn : HudView.DimText;
                    string s = "";
                    foreach (var pr in sim.Brain.Proposals)
                        if (pr.Behavior == beh)
                            s += (s.Length > 0 ? " · " : "") + pr.Node.Def.Label + (pr.Blocked != BlockState.None ? " (" + BlockText(pr.Blocked) + ")" : "");
                    acts.text = s.Length > 0 ? "émet : " + s : "n'émet rien";
                });
            }

            // Contenu des canaux
            updaters.Add(() =>
            {
                foreach (var (ch, box, head, body) in chLabels)
                {
                    sim.Brain.Commands.TryGetValue(ch.Name, out var cmd);
                    var rule = Combiners.Get(sim.Brain.RuleOf(ch.Name));
                    head.text = ch.Label + " · " + rule.Label;
                    string s = "";
                    foreach (var pr in sim.Brain.Proposals)
                    {
                        if (pr.Channel != ch.Name) continue;
                        s += pr.Behavior.Name + " : " + F(pr.Weight) +
                             (pr.Blocked != BlockState.None ? " (" + BlockText(pr.Blocked) + ")" : " → " + Mathf.RoundToInt(pr.Contribution * 100f) + " %") + "\n";
                    }
                    s += cmd != null && cmd.Active ? "Commande : " + CommandText(ch.Name, cmd) : "Commande : aucune";
                    body.text = s;
                    SetBorder(box, cmd != null && cmd.Active ? HudView.Accent : Off);
                }
            });

            SetCanvasSize(cx + cw + 20f, Mathf.Max(cy, by0 + brain.Behaviors.Count * bgap, by0 + brain.Links.Count * lgap) + 20f);
        }

        static string CommandText(string channel, ChannelCommand c)
        {
            switch (channel)
            {
                case "move": return "cap " + Mathf.RoundToInt(c.Values[0] * Mathf.Rad2Deg) + "°, vitesse " + F(c.Values[1]);
                case "look": return "regard " + Mathf.RoundToInt(c.Values[0] * Mathf.Rad2Deg) + "°";
                case "turn": return "rotation " + F(c.Values[0]) + " rad/s";
                case "eat": return c.Strength >= 0.5f ? "manger (" + F(c.Strength) + ")" : "trop faible (" + F(c.Strength) + ")";
            }
            return "";
        }

        public static string StateLabel(BehaviorState s)
        {
            switch (s)
            {
                case BehaviorState.Disabled: return "désactivé";
                case BehaviorState.Inactive: return "inactif";
                case BehaviorState.Active: return "actif, non utilisé";
                case BehaviorState.Contributing: return "agit";
                case BehaviorState.Inhibited: return "inhibé";
                case BehaviorState.Suppressed: return "supprimé";
            }
            return "";
        }
    }
}

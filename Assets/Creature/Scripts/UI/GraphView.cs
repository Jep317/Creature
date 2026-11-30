using System.Collections.Generic;
using Creature.Brain;
using Creature.Simulation;
using UnityEngine;
using UnityEngine.UIElements;

namespace Creature.UI
{
    /// <summary>
    /// Éditeur graphique et vue cerveau (P0b : édition).
    /// Il lit et modifie directement le graphe exécuté par le moteur : ce que l'on voit est ce qui tourne,
    /// et chaque modification s'applique pendant la simulation.
    /// - Onglet "Cerveau" : comportements, liens entre comportements (modifiables), canaux moteurs.
    /// - Un onglet par comportement : ses nœuds et connexions (ajout, déplacement, liaison, suppression).
    /// - À droite : l'inspecteur de l'élément sélectionné.
    /// Fichiers : GraphView.cs (fenêtre, vue cerveau), GraphView.Behavior.cs (graphe d'un comportement),
    /// GraphView.Inspector.cs (inspecteur).
    /// </summary>
    public sealed partial class GraphView
    {
        readonly SimulationRunner sim;
        readonly VisualElement window;
        readonly VisualElement tabs;
        readonly ScrollView scroll;
        readonly VisualElement canvas;
        readonly VisualElement lineLayer;
        readonly VisualElement wireLayer;
        readonly VisualElement nodeLayer;
        readonly ScrollView inspectorScroll;
        readonly VisualElement inspector;
        readonly Label hint;
        readonly Label status;
        readonly VisualElement filterBar;
        readonly Button maxButton;

        string current = "";   // "" = vue cerveau, sinon instance du comportement affiché
        bool maximized;
        readonly List<System.Action> updaters = new List<System.Action>();
        readonly List<System.Action> wireUpdaters = new List<System.Action>();
        readonly List<System.Action> inspectorUpdaters = new List<System.Action>();
        readonly List<(Button b, string id)> tabButtons = new List<(Button, string)>();

        /// <summary>Appelé quand la liste des préréglages change (composition enregistrée).</summary>
        public System.Action PresetsChanged;

        public bool IsOpen => window.style.display == DisplayStyle.Flex;

        BrainLibrary Library => sim.Library;

        static readonly Color Dim = new Color(0.45f, 0.48f, 0.55f);
        static readonly Color Off = new Color(0.30f, 0.32f, 0.37f);
        static readonly Color Warn = new Color(1f, 0.55f, 0.30f);
        static readonly Color Selected = new Color(1f, 1f, 1f);
        static readonly Color NodeBg = new Color(0.14f, 0.15f, 0.19f, 0.98f);
        static readonly Color ButtonBg = new Color(0.20f, 0.22f, 0.27f);

        public static Color CategoryColor(NodeCategory c)
        {
            switch (c)
            {
                case NodeCategory.Perception: return new Color(0.30f, 0.80f, 0.78f);
                case NodeCategory.Source: return new Color(0.70f, 0.62f, 0.90f);
                case NodeCategory.Condition: return new Color(0.98f, 0.80f, 0.30f);
                case NodeCategory.Logic: return new Color(0.40f, 0.62f, 0.98f);
                case NodeCategory.Action: return new Color(0.45f, 0.85f, 0.40f);
                case NodeCategory.Port: return new Color(0.95f, 0.55f, 0.75f);
            }
            return Color.white;
        }

        public static string CategoryLabel(NodeCategory c)
        {
            switch (c)
            {
                case NodeCategory.Perception: return "Perceptions";
                case NodeCategory.Source: return "Sources";
                case NodeCategory.Condition: return "Conditions";
                case NodeCategory.Logic: return "Logique et calcul";
                case NodeCategory.Action: return "Actions";
                case NodeCategory.Port: return "Connecteurs (prises du bloc)";
            }
            return "";
        }

        public GraphView(SimulationRunner sim, VisualElement root)
        {
            this.sim = sim;
            window = HudView.Panel();
            window.style.position = Position.Absolute;
            window.style.display = DisplayStyle.None;
            window.RegisterCallback<PointerEnterEvent>(e => HudView.PointerOverWindow = true);
            window.RegisterCallback<PointerLeaveEvent>(e => HudView.PointerOverWindow = false);

            var head = new VisualElement();
            head.style.flexDirection = FlexDirection.Row;
            head.style.alignItems = Align.Center;
            var title = HudView.Text("Éditeur graphique", 15, true);
            title.style.flexGrow = 1;
            head.Add(title);
            maxButton = HudView.Btn("Agrandir", () => { maximized = !maximized; ApplyWindowRect(); });
            head.Add(maxButton);
            head.Add(HudView.Btn("Fermer", Close));
            window.Add(head);
            ApplyWindowRect();

            tabs = new VisualElement();
            tabs.style.flexDirection = FlexDirection.Row;
            tabs.style.flexWrap = Wrap.Wrap;
            tabs.style.marginTop = 4;
            window.Add(tabs);

            hint = HudView.Text("", 11, false, HudView.DimText);
            hint.style.whiteSpace = WhiteSpace.Normal;
            hint.style.marginTop = 2;
            window.Add(hint);
            status = HudView.Text("", 11, true, Warn);
            status.style.whiteSpace = WhiteSpace.Normal;
            status.style.marginBottom = 4;
            window.Add(status);
            filterBar = new VisualElement();
            filterBar.style.flexDirection = FlexDirection.Row;
            filterBar.style.flexWrap = Wrap.Wrap;
            filterBar.style.marginBottom = 4;
            window.Add(filterBar);

            var body = new VisualElement();
            body.style.flexDirection = FlexDirection.Row;
            body.style.flexGrow = 1;
            window.Add(body);

            scroll = new ScrollView(ScrollViewMode.VerticalAndHorizontal);
            scroll.style.flexGrow = 1;
            scroll.style.backgroundColor = new Color(0.06f, 0.07f, 0.09f, 0.9f);
            HudView.Radius(scroll, 4);
            canvas = new VisualElement();
            canvas.style.position = Position.Relative;
            lineLayer = Layer(PickingMode.Ignore);
            wireLayer = Layer(PickingMode.Ignore);
            nodeLayer = Layer(PickingMode.Ignore);
            canvas.Add(lineLayer);
            canvas.Add(wireLayer);
            canvas.Add(nodeLayer);
            canvas.RegisterCallback<PointerDownEvent>(OnCanvasPointerDown);
            scroll.Add(canvas);
            body.Add(scroll);

            inspectorScroll = new ScrollView(ScrollViewMode.Vertical);
            inspectorScroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            inspectorScroll.style.width = 310;
            inspectorScroll.style.marginLeft = 6;
            inspectorScroll.style.backgroundColor = new Color(0.12f, 0.13f, 0.17f, 0.95f);
            HudView.Radius(inspectorScroll, 4);
            inspector = new VisualElement();
            inspector.style.paddingLeft = inspector.style.paddingRight = 8;
            inspector.style.paddingTop = inspector.style.paddingBottom = 6;
            inspectorScroll.Add(inspector);
            body.Add(inspectorScroll);
            root.Add(window);
        }

        static VisualElement Layer(PickingMode mode)
        {
            var e = new VisualElement { pickingMode = mode };
            e.style.position = Position.Absolute;
            e.style.left = 0; e.style.top = 0; e.style.right = 0; e.style.bottom = 0;
            return e;
        }

        void ApplyWindowRect()
        {
            window.style.left = maximized ? 8 : 356;
            window.style.right = maximized ? 8 : 306;
            window.style.top = 64;
            window.style.bottom = maximized ? 8 : 76;
            maxButton.text = maximized ? "Réduire" : "Agrandir";
        }

        public void Open(string instance)
        {
            current = instance ?? "";
            selectedNode = null;
            selectedLink = null;
            selectedBlock = null;
            pendingFrom = null;
            window.style.display = DisplayStyle.Flex;
            Rebuild();
        }

        public void Toggle()
        {
            if (IsOpen) Close();
            else Open(current);
        }

        public void Close()
        {
            window.style.display = DisplayStyle.None;
            HudView.PointerOverWindow = false;
        }

        void Show(string message) => status.text = message ?? "";

        public void Rebuild()
        {
            tabs.Clear();
            tabButtons.Clear();
            AddTab("Cerveau", "");
            foreach (var b in sim.Brain.Behaviors)
                AddTab(b.Name + (Library.IsModified(b.Data.id) ? " •" : ""), b.Instance);
            var plus = HudView.Btn("+ Nouveau comportement", CreateBehavior);
            plus.style.height = 22;
            plus.style.fontSize = 12;
            plus.style.marginLeft = 8;
            plus.tooltip = "Crée un comportement vide et l'ajoute à la composition";
            tabs.Add(plus);

            lineLayer.Clear();
            wireLayer.Clear();
            nodeLayer.Clear();
            updaters.Clear();
            wireUpdaters.Clear();
            nodeBoxes.Clear();
            if (current != "" && sim.Brain.Find(current) == null) current = "";
            if (selectedLink != null && System.Array.IndexOf(sim.BrainData.links ?? new LinkData[0], selectedLink) < 0) selectedLink = null;
            filterBar.style.display = current == "" ? DisplayStyle.Flex : DisplayStyle.None;
            if (current == "")
            {
                selectedNode = null;
                pendingFrom = null;
                if (selectedBlock != null && !IsLayer(selectedBlock) && sim.Brain.Find(selectedBlock) == null && sim.Brain.FindState(selectedBlock) == null && sim.Brain.FindResolver(selectedBlock) == null) selectedBlock = null;
                BuildFilterBar(filterBar);
                BuildOverview();
            }
            else
            {
                var b = sim.Brain.Find(current);
                if (selectedNode != null && b.Node(selectedNode) == null) selectedNode = null;
                if (pendingFrom != null && b.Node(pendingFrom) == null) pendingFrom = null;
                BuildBehavior(b);
            }
            BuildInspector();
        }

        void AddTab(string label, string id)
        {
            var b = HudView.Btn(label, () =>
            {
                current = id;
                selectedNode = null;
                selectedLink = null;
                selectedBlock = null;
                pendingFrom = null;
                confirmDelete = null;
                Show("");
                Rebuild();
            });
            b.style.height = 22;
            b.style.fontSize = 12;
            b.style.marginBottom = 2;
            tabs.Add(b);
            tabButtons.Add((b, id));
        }

        public void Update()
        {
            if (!IsOpen) return;
            HandleDeleteKey();
            FlushPendingRebuild();
            foreach (var (b, id) in tabButtons)
                b.style.backgroundColor = id == current ? HudView.Accent : ButtonBg;
            foreach (var u in updaters) u();
            foreach (var u in wireUpdaters) u();
            foreach (var u in inspectorUpdaters) u();
        }

        void OnCanvasPointerDown(PointerDownEvent e)
        {
            if (e.button != 0) return;
            // Vue générale : un clic près d'un câble le sélectionne.
            if (current == "" && PickCable(canvas.WorldToLocal(e.position))) return;
            // Clic dans le vide : annule une liaison en cours et désélectionne.
            bool changed = selectedNode != null || selectedLink != null || selectedBlock != null || pendingFrom != null;
            selectedBlock = null;
            sockSelected = false;
            if (pendingFrom != null) Show("Liaison annulée.");
            selectedNode = null;
            selectedLink = null;
            pendingFrom = null;
            if (changed) BuildInspector();
        }

        // ---------- Primitives de dessin ----------

        sealed class Line
        {
            public VisualElement El;
        }

        Line AddLine(VisualElement layer, List<System.Action> ups, Vector2 a, Vector2 b)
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
            layer.Add(el);
            // petit point à l'arrivée
            var dot = new VisualElement { pickingMode = PickingMode.Ignore };
            dot.style.position = Position.Absolute;
            dot.style.left = b.x - 3; dot.style.top = b.y - 3;
            dot.style.width = 6; dot.style.height = 6;
            HudView.Radius(dot, 3);
            dot.style.backgroundColor = Off;
            layer.Add(dot);
            ups.Add(() => dot.style.backgroundColor = el.style.backgroundColor);
            return new Line { El = el };
        }

        Line AddLine(Vector2 a, Vector2 b) => AddLine(lineLayer, updaters, a, b);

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
            canvas.style.width = Mathf.Max(w, 1200f);
            canvas.style.height = Mathf.Max(h, 800f);
        }

        static string F(float v) => v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

        static string BlockText(BlockState s) => s == BlockState.Suppressed ? "supprimée" : s == BlockState.Inhibited ? "inhibée" : "";

        string CommandText(string channel, ChannelCommand c)
        {
            switch (channel)
            {
                case "move":
                    return (c.Values[1] < 0.01f ? "s'arrêter" : Gaits.Label(Gaits.Of(c.Values[1])) + ", cap " + Mathf.RoundToInt(c.Values[0] * Mathf.Rad2Deg) + "°") +
                           (c.Target != 0f ? ", vers " + TargetName(c.Target) : "");
                case "look": return "regard " + Mathf.RoundToInt(c.Values[0] * Mathf.Rad2Deg) + "° (sans effet)";
                case "turn": return "orientation " + F(c.Values[0]) + " rad/s" + (c.Target != 0f ? ", vers " + TargetName(c.Target) : "");
                case "eat": return c.Strength >= 0.5f ? "manger (" + F(c.Strength) + ")" : "trop faible (" + F(c.Strength) + ")";
                case "sleep": return c.Strength >= 0.5f ? "dormir (" + F(c.Strength) + ")" : "trop faible (" + F(c.Strength) + ")";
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
                case BehaviorState.NotSelected: return "propose, non retenu";
                case BehaviorState.Unmotivated: return "peu motivé (sous son seuil)";
            }
            return "";
        }
    }
}

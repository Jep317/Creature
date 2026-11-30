using System.Collections.Generic;
using Creature.Brain;
using Creature.Simulation;
using UnityEngine;
using UnityEngine.UIElements;

namespace Creature.UI
{
    /// <summary>
    /// Interface provisoire (UI Toolkit, construite par code) :
    /// lecteur de simulation, choix de l'architecture, règles de fusion par canal,
    /// état de chaque comportement, liens actifs et perceptions.
    /// </summary>
    public class HudView : MonoBehaviour
    {
        SimulationRunner sim;
        UIDocument doc;
        VisualElement root;

        Label timeLabel, dominantLabel, eventLabel;
        Button playButton, bubbleButton, brainButton;
        readonly List<Button> speedButtons = new List<Button>();
        VisualElement channelList, linkList, signalList;
        Button brainMenuButton;
        BrainMenu brainMenu;
        BehaviorPanel behaviorPanel;
        BubbleView bubble;
        GraphView graphView;
        LevelPanel levelPanel;
        Button modeButton, newMapButton;
        readonly Dictionary<string, Button> channelButtons = new Dictionary<string, Button>();
        Button avoidButton;
        readonly List<(LinkRuntime link, Label label)> linkLabels = new List<(LinkRuntime, Label)>();
        readonly Dictionary<string, (Label label, VisualElement bar)> signalRows = new Dictionary<string, (Label, VisualElement)>();

        public static readonly Color PanelColor = new Color(0.09f, 0.10f, 0.13f, 0.88f);
        public static readonly Color TextColor = new Color(0.92f, 0.93f, 0.95f);
        public static readonly Color DimText = new Color(0.62f, 0.65f, 0.70f);
        public static readonly Color Accent = new Color(0.35f, 0.62f, 0.98f);

        void Start()
        {
            sim = GetComponent<SimulationRunner>();
            var panel = ScriptableObject.CreateInstance<PanelSettings>();
            panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            panel.referenceResolution = new Vector2Int(1600, 900);
            panel.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            panel.match = 0.5f;
            var theme = Resources.Load<ThemeStyleSheet>("CreatureTheme");
            if (theme != null) panel.themeStyleSheet = theme;

            doc = gameObject.AddComponent<UIDocument>();
            doc.panelSettings = panel;
            root = doc.rootVisualElement;
            root.pickingMode = PickingMode.Ignore;
            if (theme == null)
            {
                var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                if (font != null) root.style.unityFontDefinition = FontDefinition.FromFont(font);
            }
            root.style.color = TextColor;
            root.style.fontSize = 13;

            bubble = new BubbleView(sim, root);
            BuildTopBar();
            BuildLeftPanel();
            BuildRightPanel();
            BuildBottom();
            levelPanel = new LevelPanel(sim, root);
            graphView = new GraphView(sim, root) { PresetsChanged = () => brainMenu.Refresh() };
            brainMenu = new BrainMenu(sim, root);

            sim.BrainChanged += RebuildBrainViews;
            RebuildBrainViews();
            brainMenu.Open(true);
        }

        void OnDestroy()
        {
            if (sim != null) sim.BrainChanged -= RebuildBrainViews;
        }

        // ---------- Construction ----------

        public static VisualElement Panel()
        {
            var p = new VisualElement();
            p.style.backgroundColor = PanelColor;
            Radius(p, 6);
            p.style.paddingLeft = p.style.paddingRight = 10;
            p.style.paddingTop = p.style.paddingBottom = 8;
            return p;
        }

        public static void Radius(VisualElement e, float r)
        {
            e.style.borderTopLeftRadius = e.style.borderTopRightRadius = r;
            e.style.borderBottomLeftRadius = e.style.borderBottomRightRadius = r;
        }

        public static Label Text(string t, int size = 13, bool bold = false, Color? color = null)
        {
            var l = new Label(t);
            l.style.fontSize = size;
            l.style.color = color ?? TextColor;
            if (bold) l.style.unityFontStyleAndWeight = FontStyle.Bold;
            l.style.marginLeft = l.style.marginRight = 0;
            l.style.paddingLeft = l.style.paddingRight = 0;
            return l;
        }

        public static Button Btn(string t, System.Action onClick)
        {
            var b = new Button(onClick) { text = t };
            b.style.fontSize = 13;
            b.style.color = TextColor;
            b.style.backgroundColor = new Color(0.20f, 0.22f, 0.27f);
            b.style.borderTopWidth = b.style.borderBottomWidth = b.style.borderLeftWidth = b.style.borderRightWidth = 0;
            Radius(b, 4);
            b.style.marginLeft = b.style.marginRight = 2;
            b.style.paddingLeft = b.style.paddingRight = 8;
            b.style.height = 26;
            return b;
        }

        public static Label Section(string t)
        {
            var l = Text(t, 12, true, DimText);
            l.style.marginTop = 8;
            l.style.marginBottom = 4;
            return l;
        }

        void BuildTopBar()
        {
            var bar = Panel();
            bar.style.position = Position.Absolute;
            bar.style.left = 8; bar.style.right = 8; bar.style.top = 8;
            bar.style.flexDirection = FlexDirection.Row;
            bar.style.alignItems = Align.Center;
            bar.style.flexWrap = Wrap.Wrap;

            playButton = Btn("Pause", () => sim.TogglePause());
            playButton.style.width = 80;
            bar.Add(playButton);
            bar.Add(Btn("Pas à pas", () => sim.StepOnce()));
            bar.Add(Spacer(10));
            foreach (var s in SimulationRunner.Speeds)
            {
                float speed = s;
                var b = Btn("x" + s.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture), () => sim.Speed = speed);
                speedButtons.Add(b);
                bar.Add(b);
            }
            bar.Add(Spacer(10));
            bar.Add(Btn("Recommencer", () => sim.ResetExperiment()));
            newMapButton = Btn("Nouvelle arène", () => sim.NewSeed());
            bar.Add(newMapButton);
            bubbleButton = Btn("Bulle", () => bubble.Visible = !bubble.Visible);
            bar.Add(bubbleButton);
            brainButton = Btn("Vue cerveau", () => graphView.Toggle());
            bar.Add(brainButton);
            bar.Add(Spacer(14));
            timeLabel = Text("", 13, false, DimText);
            timeLabel.style.width = 170;
            bar.Add(timeLabel);
            bar.Add(Spacer(10));
            modeButton = Btn("", () => levelPanel.ToggleMode());
            modeButton.tooltip = "Bac à sable (carte entière, sans fin) ou mode Niveaux (brouillard, réussite, mort). Le cerveau courant est gardé.";
            bar.Add(modeButton);
            bar.Add(Spacer(10));
            bar.Add(Text("Cerveau :", 13, true));
            brainMenuButton = Btn("", () => brainMenu.Toggle());
            brainMenuButton.tooltip = "Mes cerveaux : reprendre un cerveau enregistré, en commencer un autre (vide ou pré-rempli)";
            bar.Add(brainMenuButton);
            root.Add(bar);
        }

        // ---------- Saisie de texte ----------

        static VisualElement typingField;
        /// <summary>Vrai quand un champ texte a le focus : les raccourcis clavier sont alors ignorés.</summary>
        public static bool IsTyping => typingField != null && typingField.panel != null;
        /// <summary>Vrai quand la souris survole l'éditeur : la molette fait défiler au lieu de zoomer.</summary>
        public static bool PointerOverWindow;

        /// <summary>Champ texte validé à la sortie ou sur Entrée.</summary>
        public static TextField Field(string value, System.Action<string> onCommit, float width = -1f)
        {
            var f = new TextField { value = value ?? "", isDelayed = true };
            f.style.fontSize = 12;
            f.style.marginLeft = f.style.marginRight = 1;
            f.style.marginTop = f.style.marginBottom = 1;
            if (width > 0f) f.style.width = width;
            else f.style.flexGrow = 1;
            f.style.minWidth = 0;
            f.style.flexShrink = 1;
            DarkInput(f);
            f.RegisterCallback<FocusInEvent>(e => typingField = f);
            f.RegisterCallback<FocusOutEvent>(e => { if (typingField == f) typingField = null; });
            f.RegisterValueChangedCallback(e => onCommit(e.newValue));
            return f;
        }

        /// <summary>Champ numérique (texte analysé ; virgule ou point acceptés).</summary>
        public static TextField NumberField(float value, System.Action<float> onCommit, float width = 64f)
        {
            TextField f = null;
            f = Field(Num(value), s =>
            {
                if (TryNum(s, out float v)) onCommit(v);
                else f.SetValueWithoutNotify(Num(value));
            }, width);
            return f;
        }

        /// <summary>Zone de saisie sombre, texte clair (le thème par défaut est clair, le texte hérité aussi).</summary>
        static void DarkInput(VisualElement field)
        {
            var input = field.Q(className: "unity-base-field__input");
            if (input == null) return;
            input.style.backgroundColor = new Color(0.07f, 0.08f, 0.10f);
            input.style.color = TextColor;
            input.style.borderTopColor = input.style.borderBottomColor = input.style.borderLeftColor = input.style.borderRightColor = new Color(0.32f, 0.35f, 0.42f);
            input.style.borderTopWidth = input.style.borderBottomWidth = input.style.borderLeftWidth = input.style.borderRightWidth = 1;
        }

        public static string Num(float v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

        public static bool TryNum(string s, out float v) =>
            float.TryParse((s ?? "").Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out v);

        /// <summary>Liste déroulante (texte affiché, valeur interne).</summary>
        public static DropdownField Dropdown(List<string> labels, int index, System.Action<int> onChange, float width = -1f)
        {
            var d = new DropdownField(labels, Mathf.Clamp(index, 0, Mathf.Max(0, labels.Count - 1)));
            d.style.fontSize = 12;
            d.style.marginLeft = d.style.marginRight = 1;
            d.style.marginTop = d.style.marginBottom = 1;
            if (width > 0f) d.style.width = width;
            else d.style.flexGrow = 1;
            d.style.minWidth = 0;
            d.style.flexShrink = 1;
            DarkInput(d);
            d.RegisterValueChangedCallback(e => onChange(labels.IndexOf(e.newValue)));
            return d;
        }

        static VisualElement Spacer(float w)
        {
            var s = new VisualElement();
            s.style.width = w;
            return s;
        }

        void BuildLeftPanel()
        {
            var p = Panel();
            p.style.position = Position.Absolute;
            p.style.left = 8; p.style.top = 64; p.style.width = 340;
            behaviorPanel = new BehaviorPanel(sim, p, root) { OpenEditor = b => graphView.Open(b.Instance) };
            p.Add(Section("Fusion des actions, par canal (cliquer pour changer)"));
            channelList = new VisualElement();
            p.Add(channelList);
            p.Add(Section("Système moteur (enregistré avec le cerveau)"));
            avoidButton = Btn("", ToggleAvoidance);
            p.Add(avoidButton);
            p.Add(Section("Liens entre comportements"));
            linkList = new VisualElement();
            p.Add(linkList);
            root.Add(p);
        }

        void BuildRightPanel()
        {
            var p = Panel();
            p.style.position = Position.Absolute;
            p.style.right = 8; p.style.top = 64; p.style.width = 290;
            p.Add(Text("Perceptions", 15, true));
            signalList = new VisualElement();
            p.Add(signalList);
            root.Add(p);
        }

        void BuildBottom()
        {
            var p = Panel();
            p.style.position = Position.Absolute;
            p.style.bottom = 8; p.style.left = 360; p.style.right = 310;
            dominantLabel = Text("", 15, true);
            eventLabel = Text("", 12, false, DimText);
            p.Add(dominantLabel);
            p.Add(eventLabel);
            root.Add(p);
        }

        void RebuildBrainViews()
        {
            if (behaviorPanel == null) return;
            behaviorPanel.Rebuild();
            if (graphView != null && graphView.IsOpen) graphView.Rebuild();

            channelList.Clear();
            channelButtons.Clear();
            foreach (var ch in ChannelDef.All)
            {
                if (ch.Hidden) continue;
                var line = new VisualElement();
                line.style.flexDirection = FlexDirection.Row;
                line.style.alignItems = Align.Center;
                var name = Text(ch.Label, 13);
                name.style.width = 110;
                line.Add(name);
                string channel = ch.Name;
                var btn = Btn("", () => CycleRule(channel));
                btn.style.flexGrow = 1;
                channelButtons[channel] = btn;
                line.Add(btn);
                channelList.Add(line);
            }

            linkList.Clear();
            linkLabels.Clear();
            int shown = 0;
            foreach (var l in sim.Brain.Links)
            {
                if (l.IsCommand) continue; // les câbles vers la couche motrice sont visibles dans la vue cerveau
                shown++;
                var lab = Text("", 12);
                linkLabels.Add((l, lab));
                linkList.Add(lab);
            }
            if (shown == 0) linkList.Add(Text("aucun lien", 12, false, DimText));
        }

        /// <summary>Évitement immédiat des obstacles par le moteur, ou par le cerveau seul (Éviter les obstacles...).</summary>
        void ToggleAvoidance()
        {
            if (sim.BrainData == null) return;
            if (sim.BrainData.motor == null) sim.BrainData.motor = new MotorSettings();
            sim.BrainData.motor.localAvoidance = !sim.BrainData.motor.localAvoidance;
        }

        void CycleRule(string channel)
        {
            var all = Combiners.All;
            string current = sim.Brain.RuleOf(channel);
            int i = 0;
            for (int k = 0; k < all.Count; k++) if (all[k].Id == current) i = k;
            sim.Brain.SetRule(channel, all[(i + 1) % all.Count].Id);
        }

        // ---------- Mise à jour à chaque image ----------

        static string LinkTypeText(string t) =>
            t == "suppress" ? "supprime" : t == "excite" ? "influence (↑)" : t == "modulate" ? "module" : t == "normal" ? "→" : t == "reset" ? "réinitialise" : "inhibe";

        void Update()
        {
            if (sim == null || root == null) return;
            var brain = sim.Brain;

            playButton.text = sim.Paused ? "Lecture" : "Pause";
            levelPanel.Update();
            bool levels = levelPanel.LevelMode;
            modeButton.text = levels ? "Mode : Niveaux" : "Mode : Bac à sable";
            modeButton.style.backgroundColor = levels ? Accent : new Color(0.20f, 0.22f, 0.27f);
            newMapButton.text = levels ? "Nouvelle carte" : "Nouvelle arène";
            for (int i = 0; i < speedButtons.Count; i++)
                speedButtons[i].style.backgroundColor = Mathf.Approximately(SimulationRunner.Speeds[i], sim.Speed) ? Accent : new Color(0.20f, 0.22f, 0.27f);
            brainMenuButton.text = (sim.BrainData != null ? sim.BrainData.name : "?") + "  ▾";
            brainMenuButton.style.backgroundColor = brainMenu.IsOpen ? Accent : new Color(0.20f, 0.22f, 0.27f);
            timeLabel.text = $"t = {sim.SimTime:0.0} s   graine {sim.Seed}";

            behaviorPanel.Update();
            graphView.Update();
            brainButton.style.backgroundColor = graphView.IsOpen ? Accent : new Color(0.20f, 0.22f, 0.27f);
            bubbleButton.style.backgroundColor = bubble.Visible ? Accent : new Color(0.20f, 0.22f, 0.27f);

            foreach (var kv in channelButtons)
            {
                var c = Combiners.Get(brain.RuleOf(kv.Key));
                brain.Commands.TryGetValue(kv.Key, out var cmd);
                kv.Value.text = c.Label + (cmd != null && cmd.Active ? "  ●" : "");
            }

            bool avoid = sim.BrainData?.motor == null || sim.BrainData.motor.localAvoidance;
            avoidButton.text = avoid ? "Évitement des obstacles : par le moteur" : "Évitement des obstacles : coupé (le cerveau seul)";
            avoidButton.style.backgroundColor = avoid ? Accent : new Color(0.20f, 0.22f, 0.27f);

            foreach (var (l, lab) in linkLabels)
            {
                var d = l.Data;
                string src = l.IsPerception ? d.sourceNode : sim.Brain.BlockName(d.source);
                string tgt = sim.Brain.BlockName(d.target);
                lab.text = (l.Active ? "● " : "○ ") + src + " " + LinkTypeText(d.type) + " " + tgt + (l.Error != null ? "  (erreur)" : "");
                lab.style.color = l.Active ? new Color(1f, 0.75f, 0.35f) : DimText;
            }

            UpdateSignals();

            var dom = brain.Dominant;
            string others = "";
            foreach (var c in brain.Contributors) if (c != dom) others += (others.Length > 0 ? ", " : "") + c.Name;
            dominantLabel.text = dom != null ? "Dominant : " + dom.Name + (others.Length > 0 ? "   ·   aussi : " + others : "") : "Aucun comportement n'agit";
            var inner = sim.Inner;
            string ev = inner.LastEvent.Length > 0 ? inner.LastEvent : sim.Motor.LastEvent;
            eventLabel.text = $"Corps : faim {inner.Hunger:0.00} · douleur {inner.Pain:0.00} · vigueur {inner.Vigour:0.00} · souffle {inner.Breath:0.00} · {Gaits.Label(sim.Motor.Gait)}"
                + (sim.Motor.Sleeping ? (inner.ForcedSleep ? " · effondrée (sommeil forcé)" : " · endormie") : "")
                + (inner.ExhaustedOnce ? " · déjà épuisée une fois" : "")
                + (inner.SprintExhausted ? " · sprint épuisé" : "")
                + " · repas " + sim.Motor.MealsEaten
                + (ev.Length > 0 ? " · dernier événement : " + ev : "")
                + " · " + sim.Locomotion.Name;
        }

        void LateUpdate()
        {
            if (bubble != null) bubble.Update(Camera.main);
        }

        void UpdateSignals()
        {
            foreach (var name in sim.Board.Names)
            {
                if (!signalRows.TryGetValue(name, out var r))
                {
                    var line = new VisualElement();
                    line.style.flexDirection = FlexDirection.Row;
                    line.style.alignItems = Align.Center;
                    line.style.height = 16;
                    var n = Text(name, 11, false, DimText);
                    n.style.width = 170;
                    line.Add(n);
                    var track = new VisualElement();
                    track.style.width = 50; track.style.height = 5;
                    track.style.backgroundColor = new Color(1f, 1f, 1f, 0.08f);
                    var bar = new VisualElement();
                    bar.style.height = 5;
                    bar.style.backgroundColor = Accent;
                    track.Add(bar);
                    line.Add(track);
                    var v = Text("", 11);
                    v.style.marginLeft = 6;
                    line.Add(v);
                    signalList.Add(line);
                    r = (v, bar);
                    signalRows[name] = r;
                }
                float val = sim.Board.Get(name);
                bool target = name.EndsWith(".cible");
                r.label.text = target ? (Mathf.Abs(val) < 0.5f ? "aucune" : "◎ " + sim.Targets.Describe(val))
                                      : val.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
                r.bar.style.width = Length.Percent(target ? (Mathf.Abs(val) < 0.5f ? 0f : 100f) : Mathf.Clamp01(Mathf.Abs(val)) * 100f);
                r.bar.style.backgroundColor = Mathf.Abs(val) > 0.001f ? Accent : new Color(0f, 0f, 0f, 0f);
            }
        }
    }
}

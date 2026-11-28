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
        Button playButton;
        readonly List<Button> speedButtons = new List<Button>();
        readonly List<Button> presetButtons = new List<Button>();
        VisualElement behaviorList, channelList, linkList, signalList;
        readonly List<BehaviorRow> rows = new List<BehaviorRow>();
        readonly Dictionary<string, Button> channelButtons = new Dictionary<string, Button>();
        readonly List<(LinkRuntime link, Label label)> linkLabels = new List<(LinkRuntime, Label)>();
        readonly Dictionary<string, (Label label, VisualElement bar)> signalRows = new Dictionary<string, (Label, VisualElement)>();

        public static readonly Color PanelColor = new Color(0.09f, 0.10f, 0.13f, 0.88f);
        public static readonly Color TextColor = new Color(0.92f, 0.93f, 0.95f);
        public static readonly Color DimText = new Color(0.62f, 0.65f, 0.70f);
        public static readonly Color Accent = new Color(0.35f, 0.62f, 0.98f);

        sealed class BehaviorRow
        {
            public BehaviorRuntime Behavior;
            public VisualElement Root, Bar, ContribBar;
            public Label State;
        }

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

            BuildTopBar();
            BuildLeftPanel();
            BuildRightPanel();
            BuildBottom();

            sim.BrainChanged += RebuildBrainViews;
            RebuildBrainViews();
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
            bar.Add(Btn("Nouvelle arène", () => sim.NewSeed()));
            bar.Add(Spacer(14));
            timeLabel = Text("", 13, false, DimText);
            timeLabel.style.width = 170;
            bar.Add(timeLabel);
            bar.Add(Spacer(10));
            bar.Add(Text("Architecture :", 13, true));
            foreach (var p in sim.Library.Presets)
            {
                string id = p.id;
                var b = Btn(p.name, () => sim.LoadPreset(id));
                b.tooltip = p.description;
                b.userData = id;
                presetButtons.Add(b);
                bar.Add(b);
            }
            root.Add(bar);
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
            p.Add(Text("Comportements", 15, true));
            p.Add(Text("barre pleine : activation propre · barre fine : part dans les actions du corps", 11, false, DimText));
            behaviorList = new VisualElement();
            p.Add(behaviorList);
            p.Add(Section("Fusion des actions, par canal (cliquer pour changer)"));
            channelList = new VisualElement();
            p.Add(channelList);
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
            if (behaviorList == null) return;
            behaviorList.Clear();
            rows.Clear();
            foreach (var b in sim.Brain.Behaviors) behaviorList.Add(MakeRow(b));

            channelList.Clear();
            channelButtons.Clear();
            foreach (var ch in ChannelDef.All)
            {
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
            if (sim.Brain.Links.Count == 0) linkList.Add(Text("aucun lien", 12, false, DimText));
            foreach (var l in sim.Brain.Links)
            {
                var lab = Text("", 12);
                linkLabels.Add((l, lab));
                linkList.Add(lab);
            }
        }

        VisualElement MakeRow(BehaviorRuntime b)
        {
            var row = new BehaviorRow { Behavior = b };
            var r = new VisualElement();
            r.style.marginTop = 4;
            r.style.paddingLeft = 6; r.style.paddingRight = 6; r.style.paddingTop = 3; r.style.paddingBottom = 4;
            Radius(r, 4);
            r.style.borderLeftWidth = 4;
            r.style.borderLeftColor = Visuals.Hex(b.Data.color, Accent);
            r.tooltip = b.Data.description;

            var head = new VisualElement();
            head.style.flexDirection = FlexDirection.Row;
            head.style.justifyContent = Justify.SpaceBetween;
            head.Add(Text(b.Name, 13, true));
            row.State = Text("", 12, false, DimText);
            head.Add(row.State);
            r.Add(head);

            var track = new VisualElement();
            track.style.height = 6;
            track.style.marginTop = 3;
            track.style.backgroundColor = new Color(1f, 1f, 1f, 0.08f);
            Radius(track, 3);
            row.Bar = new VisualElement();
            row.Bar.style.height = 6;
            row.Bar.style.backgroundColor = Visuals.Hex(b.Data.color, Accent);
            Radius(row.Bar, 3);
            track.Add(row.Bar);
            r.Add(track);

            var track2 = new VisualElement();
            track2.style.height = 2;
            track2.style.marginTop = 2;
            row.ContribBar = new VisualElement();
            row.ContribBar.style.height = 2;
            row.ContribBar.style.backgroundColor = Color.white;
            track2.Add(row.ContribBar);
            r.Add(track2);

            row.Root = r;
            rows.Add(row);
            return r;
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

        static string StateText(BehaviorState s)
        {
            switch (s)
            {
                case BehaviorState.Disabled: return "désactivé";
                case BehaviorState.Inactive: return "inactif";
                case BehaviorState.Active: return "actif, sortie non utilisée";
                case BehaviorState.Contributing: return "agit";
                case BehaviorState.Inhibited: return "inhibé";
                case BehaviorState.Suppressed: return "supprimé";
            }
            return "";
        }

        static string LinkTypeText(string t) => t == "suppress" ? "supprime" : t == "modulate" ? "module" : "inhibe";

        void Update()
        {
            if (sim == null || root == null) return;
            var brain = sim.Brain;

            playButton.text = sim.Paused ? "Lecture" : "Pause";
            for (int i = 0; i < speedButtons.Count; i++)
                speedButtons[i].style.backgroundColor = Mathf.Approximately(SimulationRunner.Speeds[i], sim.Speed) ? Accent : new Color(0.20f, 0.22f, 0.27f);
            foreach (var b in presetButtons)
                b.style.backgroundColor = (string)b.userData == brain.Data.id ? Accent : new Color(0.20f, 0.22f, 0.27f);
            timeLabel.text = $"t = {sim.SimTime:0.0} s   graine {sim.Seed}";

            foreach (var row in rows)
            {
                var b = row.Behavior;
                row.State.text = StateText(b.State);
                row.Bar.style.width = Length.Percent(Mathf.Clamp01(b.RawActivation) * 100f);
                row.ContribBar.style.width = Length.Percent(Mathf.Clamp01(b.Contribution) * 100f);
                bool dominant = b == brain.Dominant;
                row.Root.style.backgroundColor = dominant ? new Color(1f, 1f, 1f, 0.12f)
                    : b.State == BehaviorState.Contributing ? new Color(1f, 1f, 1f, 0.05f) : new Color(0f, 0f, 0f, 0f);
                float alpha = b.State == BehaviorState.Inactive || b.State == BehaviorState.Disabled ? 0.45f : 1f;
                row.Root.style.opacity = alpha;
                row.State.style.color = b.State == BehaviorState.Inhibited || b.State == BehaviorState.Suppressed
                    ? new Color(1f, 0.55f, 0.35f) : DimText;
            }

            foreach (var kv in channelButtons)
            {
                var c = Combiners.Get(brain.RuleOf(kv.Key));
                brain.Commands.TryGetValue(kv.Key, out var cmd);
                kv.Value.text = c.Label + (cmd != null && cmd.Active ? "  ●" : "");
            }

            foreach (var (l, lab) in linkLabels)
            {
                var d = l.Data;
                string src = l.Source != null ? l.Source.Name : d.source;
                string tgt = l.Target != null ? l.Target.Name : d.target;
                lab.text = (l.Active ? "● " : "○ ") + src + " " + LinkTypeText(d.type) + " " + tgt + (l.Error != null ? "  (erreur)" : "");
                lab.style.color = l.Active ? new Color(1f, 0.75f, 0.35f) : DimText;
            }

            UpdateSignals();

            var dom = brain.Dominant;
            string others = "";
            foreach (var c in brain.Contributors) if (c != dom) others += (others.Length > 0 ? ", " : "") + c.Name;
            dominantLabel.text = dom != null ? "Dominant : " + dom.Name + (others.Length > 0 ? "   ·   aussi : " + others : "") : "Aucun comportement n'agit";
            eventLabel.text = $"Faim {sim.Inner.Hunger:0.00} · douleur {sim.Inner.Pain:0.00} · repas {sim.Motor.MealsEaten}"
                + (sim.Motor.LastEvent.Length > 0 ? " · dernier événement : " + sim.Motor.LastEvent : "")
                + " · " + sim.Locomotion.Name;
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
                r.label.text = val.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
                r.bar.style.width = Length.Percent(Mathf.Clamp01(Mathf.Abs(val)) * 100f);
                r.bar.style.backgroundColor = Mathf.Abs(val) > 0.001f ? Accent : new Color(0f, 0f, 0f, 0f);
            }
        }
    }
}

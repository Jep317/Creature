using System.Collections.Generic;
using Creature.Brain;
using Creature.Simulation;
using UnityEngine;
using UnityEngine.UIElements;

namespace Creature.UI
{
    /// <summary>
    /// Panneau des comportements : liste des comportements utilisés, état en direct,
    /// activation / désactivation, réglages à chaud, retrait, et bouton + vers la bibliothèque.
    /// </summary>
    public sealed class BehaviorPanel
    {
        readonly SimulationRunner sim;
        readonly VisualElement list;
        readonly VisualElement addPanel;
        readonly VisualElement addList;
        readonly List<Row> rows = new List<Row>();
        readonly HashSet<string> expanded = new HashSet<string>();

        /// <summary>Demande d'ouverture de l'éditeur graphique pour un comportement (étape 3).</summary>
        public System.Action<BehaviorRuntime> OpenEditor;

        sealed class Row
        {
            public BehaviorRuntime Behavior;
            public VisualElement Root, Bar, ContribBar, Settings;
            public Label State;
            public Button Toggle;
        }

        static readonly Color ButtonColor = new Color(0.20f, 0.22f, 0.27f);

        public BehaviorPanel(SimulationRunner sim, VisualElement container, VisualElement overlayRoot)
        {
            this.sim = sim;

            var head = new VisualElement();
            head.style.flexDirection = FlexDirection.Row;
            head.style.justifyContent = Justify.SpaceBetween;
            head.style.alignItems = Align.Center;
            head.Add(HudView.Text("Comportements", 15, true));
            var plus = HudView.Btn("+", ToggleAddPanel);
            plus.tooltip = "Ajouter un comportement depuis la bibliothèque";
            plus.style.width = 30;
            plus.style.unityFontStyleAndWeight = FontStyle.Bold;
            head.Add(plus);
            container.Add(head);
            container.Add(HudView.Text("barre pleine : activation propre · barre fine : part dans les actions du corps", 11, false, HudView.DimText));

            list = new VisualElement();
            container.Add(list);

            // Panneau secondaire : bibliothèque
            addPanel = HudView.Panel();
            addPanel.style.position = Position.Absolute;
            addPanel.style.left = 356; addPanel.style.top = 64; addPanel.style.width = 320;
            addPanel.style.display = DisplayStyle.None;
            var ah = new VisualElement();
            ah.style.flexDirection = FlexDirection.Row;
            ah.style.justifyContent = Justify.SpaceBetween;
            ah.style.alignItems = Align.Center;
            ah.Add(HudView.Text("Bibliothèque de comportements", 15, true));
            ah.Add(HudView.Btn("Fermer", ToggleAddPanel));
            addPanel.Add(ah);
            addList = new VisualElement();
            addPanel.Add(addList);
            overlayRoot.Add(addPanel);
        }

        void ToggleAddPanel()
        {
            bool show = addPanel.style.display == DisplayStyle.None;
            addPanel.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            if (show) FillLibrary();
        }

        void FillLibrary()
        {
            addList.Clear();
            foreach (var b in sim.Library.Behaviors)
            {
                var item = new VisualElement();
                item.style.marginTop = 6;
                item.style.paddingLeft = 6;
                item.style.borderLeftWidth = 4;
                item.style.borderLeftColor = Visuals.Hex(b.color, HudView.Accent);
                var line = new VisualElement();
                line.style.flexDirection = FlexDirection.Row;
                line.style.justifyContent = Justify.SpaceBetween;
                line.style.alignItems = Align.Center;
                int count = 0;
                foreach (var r in sim.Brain.Behaviors) if (r.Data.id == b.id) count++;
                line.Add(HudView.Text(b.name + (count > 0 ? $"  (utilisé x{count})" : ""), 13, true));
                string id = b.id;
                line.Add(HudView.Btn("Ajouter", () =>
                {
                    sim.Brain.AddBehavior(id);
                    sim.NotifyBrainChanged();
                    FillLibrary();
                }));
                item.Add(line);
                var desc = HudView.Text(b.description, 11, false, HudView.DimText);
                desc.style.whiteSpace = WhiteSpace.Normal;
                item.Add(desc);
                addList.Add(item);
            }
        }

        public void Rebuild()
        {
            list.Clear();
            rows.Clear();
            foreach (var b in sim.Brain.Behaviors) list.Add(MakeRow(b));
            if (sim.Brain.Behaviors.Count == 0)
                list.Add(HudView.Text("Aucun comportement : la créature reste immobile. Utilise + pour en ajouter.", 12, false, HudView.DimText));
            if (addPanel.style.display == DisplayStyle.Flex) FillLibrary();
        }

        VisualElement MakeRow(BehaviorRuntime b)
        {
            var row = new Row { Behavior = b };
            var r = new VisualElement();
            r.style.marginTop = 4;
            r.style.paddingLeft = 6; r.style.paddingRight = 4; r.style.paddingTop = 3; r.style.paddingBottom = 4;
            HudView.Radius(r, 4);
            r.style.borderLeftWidth = 4;
            r.style.borderLeftColor = Visuals.Hex(b.Data.color, HudView.Accent);
            r.tooltip = b.Data.description;

            var head = new VisualElement();
            head.style.flexDirection = FlexDirection.Row;
            head.style.alignItems = Align.Center;
            var name = HudView.Text(b.Name + (b.Instance != b.Data.id ? " (" + b.Instance + ")" : ""), 13, true);
            name.style.flexGrow = 1;
            head.Add(name);
            row.State = HudView.Text("", 11, false, HudView.DimText);
            row.State.style.marginRight = 4;
            head.Add(row.State);

            string inst = b.Instance;
            row.Toggle = SmallBtn("", () => { b.Ref.enabled = !b.Ref.enabled; });
            row.Toggle.tooltip = "Activer / désactiver ce comportement";
            head.Add(row.Toggle);
            var settingsBtn = SmallBtn("Réglages", () =>
            {
                if (!expanded.Add(inst)) expanded.Remove(inst);
                row.Settings.style.display = expanded.Contains(inst) ? DisplayStyle.Flex : DisplayStyle.None;
            });
            head.Add(settingsBtn);
            if (OpenEditor != null)
            {
                var g = SmallBtn("Graphe", () => OpenEditor(b));
                g.tooltip = "Ouvrir l'éditeur graphique de ce comportement";
                head.Add(g);
            }
            var remove = SmallBtn("x", () =>
            {
                int links = sim.Brain.RemoveBehavior(inst);
                if (links > 0) Debug.Log($"[Creature] {b.Name} retiré, ainsi que {links} lien(s) qui le concernaient.");
                sim.NotifyBrainChanged();
            });
            remove.tooltip = "Retirer ce comportement (et ses liens)";
            head.Add(remove);
            r.Add(head);

            var track = new VisualElement();
            track.style.height = 6;
            track.style.marginTop = 3;
            track.style.backgroundColor = new Color(1f, 1f, 1f, 0.08f);
            HudView.Radius(track, 3);
            row.Bar = new VisualElement();
            row.Bar.style.height = 6;
            row.Bar.style.backgroundColor = Visuals.Hex(b.Data.color, HudView.Accent);
            HudView.Radius(row.Bar, 3);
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

            row.Settings = BuildSettings(b);
            row.Settings.style.display = expanded.Contains(inst) ? DisplayStyle.Flex : DisplayStyle.None;
            r.Add(row.Settings);

            row.Root = r;
            rows.Add(row);
            return r;
        }

        static Button SmallBtn(string t, System.Action a)
        {
            var b = HudView.Btn(t, a);
            b.style.height = 20;
            b.style.fontSize = 11;
            b.style.paddingLeft = b.style.paddingRight = 5;
            b.style.marginLeft = b.style.marginRight = 1;
            return b;
        }

        VisualElement BuildSettings(BehaviorRuntime b)
        {
            var s = new VisualElement();
            s.style.marginTop = 4;
            s.style.paddingLeft = 4;
            s.Add(ParamSlider("Poids (gain)", 0f, 2f, b.Ref.gain, v => b.Ref.gain = v));
            if (b.Data.exposed != null)
                foreach (var e in b.Data.exposed)
                {
                    var exp = e;
                    float current = b.Node(exp.node) != null ? b.Node(exp.node).P(exp.key) : 0f;
                    s.Add(ParamSlider(exp.label, exp.min, exp.max, current, v =>
                    {
                        var n = b.Node(exp.node);
                        if (n != null) n.SetParam(exp.key, v);
                    }));
                }
            var note = HudView.Text("Les réglages s'appliquent immédiatement, sans redémarrer.", 10, false, HudView.DimText);
            s.Add(note);
            return s;
        }

        static VisualElement ParamSlider(string label, float min, float max, float value, System.Action<float> onChange)
        {
            var line = new VisualElement();
            line.style.flexDirection = FlexDirection.Row;
            line.style.alignItems = Align.Center;
            var l = HudView.Text(label, 11, false, HudView.TextColor);
            l.style.width = 120;
            l.style.whiteSpace = WhiteSpace.Normal;
            line.Add(l);
            var slider = new Slider(min, max) { value = value };
            slider.style.flexGrow = 1;
            slider.style.marginLeft = slider.style.marginRight = 4;
            line.Add(slider);
            var v = HudView.Text(value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), 11);
            v.style.width = 34;
            line.Add(v);
            slider.RegisterValueChangedCallback(evt =>
            {
                onChange(evt.newValue);
                v.text = evt.newValue.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
            });
            return line;
        }

        static string StateText(BehaviorState s)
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

        public void Update()
        {
            var brain = sim.Brain;
            foreach (var row in rows)
            {
                var b = row.Behavior;
                row.State.text = StateText(b.State);
                row.Toggle.text = b.Enabled ? "On" : "Off";
                row.Toggle.style.backgroundColor = b.Enabled ? new Color(0.18f, 0.45f, 0.28f) : ButtonColor;
                row.Bar.style.width = Length.Percent(Mathf.Clamp01(b.Enabled ? b.RawActivation : 0f) * 100f);
                row.ContribBar.style.width = Length.Percent(Mathf.Clamp01(b.Contribution) * 100f);
                bool dominant = b == brain.Dominant;
                row.Root.style.backgroundColor = dominant ? new Color(1f, 1f, 1f, 0.12f)
                    : b.State == BehaviorState.Contributing ? new Color(1f, 1f, 1f, 0.05f) : new Color(0f, 0f, 0f, 0f);
                row.Root.style.opacity = b.State == BehaviorState.Inactive || b.State == BehaviorState.Disabled ? 0.55f : 1f;
                row.State.style.color = b.State == BehaviorState.Inhibited || b.State == BehaviorState.Suppressed
                    ? new Color(1f, 0.55f, 0.35f) : HudView.DimText;
            }
        }
    }
}

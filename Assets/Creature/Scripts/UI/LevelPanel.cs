using System.Collections.Generic;
using Creature.Levels;
using Creature.Simulation;
using UnityEngine;
using UnityEngine.UIElements;

namespace Creature.UI
{
    /// <summary>
    /// Panneau du mode Niveaux : choix du niveau, graine, recommencer / nouvelle carte, jauges
    /// (carte découverte, énergie, vie) et message de fin. Les autres commandes de la simulation restent dans la barre du haut.
    /// </summary>
    public sealed class LevelPanel
    {
        readonly SimulationRunner sim;
        readonly VisualElement panel, endBox;
        readonly Label descLabel, errorLabel, endTitle, endDetail, compactLabel;
        readonly VisualElement body;
        readonly Button foldButton;
        bool folded, endHidden;
        readonly VisualElement endButtons;
        DropdownField levelDropdown;
        TextField seedField;
        Button overviewButton;
        (Label label, VisualElement bar, VisualElement row) mapGauge, energyGauge, healthGauge;
        LevelData selected;
        LevelOutcome shownOutcome = LevelOutcome.Running;

        public static readonly Color MapColor = new Color(0.35f, 0.62f, 0.98f);
        public static readonly Color EnergyColor = new Color(0.98f, 0.72f, 0.20f);
        public static readonly Color HealthColor = new Color(0.90f, 0.30f, 0.30f);

        public LevelPanel(SimulationRunner sim, VisualElement root)
        {
            this.sim = sim;
            panel = HudView.Panel();
            panel.style.position = Position.Absolute;
            panel.style.top = 64; panel.style.left = 360; panel.style.width = 470;
            panel.style.display = DisplayStyle.None;

            var head = Row();
            head.Add(HudView.Text("Niveau", 13, true));
            // la liste des libellés change (coches de réussite) : l'indice est lu dans la liste actuelle
            levelDropdown = HudView.Dropdown(new List<string> { "?" }, 0, _ => SelectLevel(levelDropdown.choices.IndexOf(levelDropdown.value)));
            head.Add(levelDropdown);
            compactLabel = HudView.Text("", 12, false, HudView.DimText);
            compactLabel.style.marginLeft = 6;
            head.Add(compactLabel);
            foldButton = HudView.Btn("—", () => SetFolded(!folded));
            foldButton.tooltip = "Replier / déplier le panneau du niveau";
            head.Add(foldButton);
            panel.Add(head);
            body = new VisualElement();
            panel.Add(body);

            var ctl = Row();
            ctl.Add(HudView.Text("Graine", 12, false, HudView.DimText));
            seedField = HudView.Field(sim.Seed.ToString(), s =>
            {
                if (int.TryParse(s.Trim(), out int v) && v > 0) { sim.Seed = v; sim.Paused = true; sim.Rebuild(); }
                else seedField.SetValueWithoutNotify(sim.Seed.ToString());
            }, 70);
            ctl.Add(seedField);
            var again = HudView.Btn("Recommencer (même carte)", () => sim.ResetExperiment());
            again.tooltip = "Même graine : exactement la même carte et les mêmes conditions de départ.";
            ctl.Add(again);
            ctl.Add(HudView.Btn("Nouvelle carte", () => sim.NewSeed()));
            overviewButton = HudView.Btn("Vue carte", ToggleOverview);
            ctl.Add(overviewButton);
            body.Add(ctl);

            descLabel = HudView.Text("", 12, false, HudView.DimText);
            descLabel.style.whiteSpace = WhiteSpace.Normal;
            descLabel.style.marginTop = 4;
            body.Add(descLabel);
            errorLabel = HudView.Text("", 12, false, new Color(1f, 0.6f, 0.4f));
            errorLabel.style.whiteSpace = WhiteSpace.Normal;
            body.Add(errorLabel);

            mapGauge = Gauge("Carte découverte", MapColor);
            energyGauge = Gauge("Énergie", EnergyColor);
            healthGauge = Gauge("Vie", HealthColor);
            root.Add(panel);

            // Message de fin (ne bloque pas le reste de l'interface)
            endBox = HudView.Panel();
            endBox.style.position = Position.Absolute;
            endBox.style.top = Length.Percent(38);
            endBox.style.left = Length.Percent(50);
            endBox.style.translate = new Translate(Length.Percent(-50), 0);
            endBox.style.minWidth = 360;
            endBox.style.alignItems = Align.Center;
            endBox.style.paddingTop = endBox.style.paddingBottom = 16;
            endBox.style.paddingLeft = endBox.style.paddingRight = 20;
            endBox.style.display = DisplayStyle.None;
            endTitle = HudView.Text("", 22, true);
            endDetail = HudView.Text("", 13, false, HudView.DimText);
            endDetail.style.marginTop = 6;
            endDetail.style.marginBottom = 10;
            endButtons = Row();
            endBox.Add(endTitle);
            endBox.Add(endDetail);
            endBox.Add(endButtons);
            var close = HudView.Btn("Fermer", () => { endHidden = true; endBox.style.display = DisplayStyle.None; });
            close.style.marginTop = 6;
            endBox.Add(close);
            root.Add(endBox);

            sim.ScenarioChanged += OnScenarioChanged;
        }

        public bool LevelMode => sim.Scenario is LevelScenario;

        void SetFolded(bool f)
        {
            folded = f;
            body.style.display = f ? DisplayStyle.None : DisplayStyle.Flex;
            foldButton.text = f ? "+" : "—";
            panel.style.width = f ? StyleKeyword.Auto : new StyleLength(470);
        }

        /// <summary>Bascule bac à sable / niveaux. Le cerveau courant est gardé.</summary>
        public void ToggleMode()
        {
            if (LevelMode) sim.SetScenario(new SandboxScenario());
            else
            {
                var lib = sim.LevelLib;
                if (lib == null || lib.Levels.Count == 0) { Debug.LogWarning("[Creature] aucun niveau trouvé dans Resources/Levels"); return; }
                if (selected == null) selected = lib.Levels[0];
                sim.SetScenario(new LevelScenario(selected, lib));
            }
        }

        void SelectLevel(int index)
        {
            var lib = sim.LevelLib;
            if (lib == null || index < 0 || index >= lib.Levels.Count) return;
            selected = lib.Levels[index];
            sim.SetScenario(new LevelScenario(selected, lib));
        }

        void ToggleOverview()
        {
            var rig = Camera.main != null ? Camera.main.GetComponent<CameraRig>() : null;
            if (rig != null) rig.Overview = !rig.Overview;
        }

        void OnScenarioChanged()
        {
            shownOutcome = (LevelOutcome)(-1);
            RefreshLevelList();
        }

        void RefreshLevelList()
        {
            var lib = sim.LevelLib;
            if (lib == null) return;
            var labels = new List<string>();
            int current = 0;
            for (int i = 0; i < lib.Levels.Count; i++)
            {
                var l = lib.Levels[i];
                bool done = sim.BrainData != null && lib.Succeeded(sim.BrainData.id, l.id);
                labels.Add((done ? "✓ " : "") + l.order + ". " + l.name);
                if (sim.Scenario is LevelScenario ls && ls.Level == l) current = i;
            }
            if (labels.Count == 0) labels.Add("aucun niveau");
            levelDropdown.choices = labels;
            levelDropdown.SetValueWithoutNotify(labels[Mathf.Clamp(current, 0, labels.Count - 1)]);
        }

        public void Update()
        {
            var ls = sim.Scenario as LevelScenario;
            panel.style.display = ls != null ? DisplayStyle.Flex : DisplayStyle.None;
            var rig = Camera.main != null ? Camera.main.GetComponent<CameraRig>() : null;
            if (ls == null)
            {
                endBox.style.display = DisplayStyle.None;
                if (rig != null) rig.Overview = false;
                return;
            }
            overviewButton.style.backgroundColor = rig != null && rig.Overview ? HudView.Accent : new Color(0.20f, 0.22f, 0.27f);
            if (!HudView.IsTyping && seedField.value != sim.Seed.ToString()) seedField.SetValueWithoutNotify(sim.Seed.ToString());
            descLabel.text = ls.Level.description;
            errorLabel.text = ls.Error != null ? "Génération : " + ls.Error + " — carte vide de secours." : "";
            errorLabel.style.display = ls.Error != null ? DisplayStyle.Flex : DisplayStyle.None;

            SetGauge(mapGauge, ls.Progress, $"{Mathf.FloorToInt(ls.Progress * 1000f) / 10f:0.0} %");
            compactLabel.text = folded ? $"carte {ls.Progress * 100f:0} % · énergie {sim.Inner.Energy * 100f:0} %" + (ls.HasHealth ? $" · vie {ls.Health:0}" : "") : "";
            SetGauge(energyGauge, sim.Inner.Energy, $"{sim.Inner.Energy * 100f:0} %");
            healthGauge.row.style.display = ls.HasHealth ? DisplayStyle.Flex : DisplayStyle.None;
            if (ls.HasHealth) SetGauge(healthGauge, ls.Level.health.initial > 0f ? ls.Health / ls.Level.health.initial : 0f, $"{ls.Health:0} / {ls.Level.health.initial:0}");

            if (ls.Outcome != shownOutcome) ShowOutcome(ls);
        }

        void ShowOutcome(LevelScenario ls)
        {
            shownOutcome = ls.Outcome;
            endHidden = false;
            endButtons.Clear();
            if (ls.Outcome == LevelOutcome.Running) { endBox.style.display = DisplayStyle.None; return; }
            endBox.style.display = DisplayStyle.Flex;
            if (ls.Outcome == LevelOutcome.Success)
            {
                endTitle.text = "Niveau réussi";
                endTitle.style.color = new Color(0.55f, 0.9f, 0.55f);
                endDetail.text = $"Carte entièrement découverte en {FormatTime(ls.EndTime)} · {ls.EndMeals} fruit(s) mangé(s) · graine {sim.Seed}";
                endButtons.Add(HudView.Btn("Rejouer (même carte)", () => sim.ResetExperiment()));
                endButtons.Add(HudView.Btn("Nouvelle carte", () => sim.NewSeed()));
                var next = sim.LevelLib.Next(ls.Level);
                if (next != null) endButtons.Add(HudView.Btn("Niveau suivant", () => { selected = next; sim.SetScenario(new LevelScenario(next, sim.LevelLib)); }));
                RefreshLevelList();
            }
            else
            {
                endTitle.text = "La créature est morte";
                endTitle.style.color = new Color(1f, 0.5f, 0.45f);
                endDetail.text = $"Cause : {ls.DeathCause} · après {FormatTime(ls.EndTime)} · carte découverte à {ls.Progress * 100f:0} %";
                endButtons.Add(HudView.Btn("Réessayer (nouvelle carte)", () => sim.NewSeed()));
            }
        }

        static string FormatTime(float t)
        {
            int s = Mathf.FloorToInt(t);
            return s >= 60 ? $"{s / 60} min {s % 60:00} s" : $"{t:0.0} s";
        }

        static VisualElement Row()
        {
            var r = new VisualElement();
            r.style.flexDirection = FlexDirection.Row;
            r.style.alignItems = Align.Center;
            r.style.flexWrap = Wrap.Wrap;
            r.style.marginTop = 2;
            return r;
        }

        (Label, VisualElement, VisualElement) Gauge(string name, Color color)
        {
            var row = Row();
            row.style.marginTop = 4;
            var n = HudView.Text(name, 12);
            n.style.width = 120;
            row.Add(n);
            var track = new VisualElement();
            track.style.flexGrow = 1;
            track.style.height = 10;
            track.style.backgroundColor = new Color(1f, 1f, 1f, 0.08f);
            HudView.Radius(track, 3);
            var bar = new VisualElement();
            bar.style.height = 10;
            bar.style.width = Length.Percent(0);
            bar.style.backgroundColor = color;
            HudView.Radius(bar, 3);
            track.Add(bar);
            row.Add(track);
            var v = HudView.Text("", 12, false, HudView.DimText);
            v.style.width = 80;
            v.style.unityTextAlign = TextAnchor.MiddleRight;
            row.Add(v);
            body.Add(row);
            return (v, bar, row);
        }

        static void SetGauge((Label label, VisualElement bar, VisualElement row) g, float v01, string text)
        {
            g.bar.style.width = Length.Percent(Mathf.Clamp01(v01) * 100f);
            g.label.text = text;
        }
    }
}

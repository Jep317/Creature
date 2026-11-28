using System.Collections.Generic;
using Creature.Brain;
using Creature.Simulation;
using UnityEngine;
using UnityEngine.UIElements;

namespace Creature.UI
{
    /// <summary>
    /// Bulle au-dessus de la tête : une grande icône pour le comportement dominant,
    /// de petites icônes pour les autres comportements qui agissent aussi,
    /// et des icônes pâles pour ceux qui sont actifs mais dont la sortie n'est pas utilisée.
    /// Vue volontairement simplifiée : elle ne remplace pas la vue cerveau.
    /// </summary>
    public sealed class BubbleView
    {
        readonly SimulationRunner sim;
        readonly VisualElement bubble;
        readonly VisualElement mainIcon;
        readonly Label mainGlyph, mainName;
        readonly VisualElement smallRow;
        readonly List<(VisualElement root, Label glyph)> smalls = new List<(VisualElement, Label)>();

        public bool Visible = true;

        public BubbleView(SimulationRunner sim, VisualElement root)
        {
            this.sim = sim;
            bubble = new VisualElement();
            bubble.pickingMode = PickingMode.Ignore;
            bubble.style.position = Position.Absolute;
            bubble.style.backgroundColor = new Color(1f, 1f, 1f, 0.92f);
            HudView.Radius(bubble, 14);
            bubble.style.paddingLeft = bubble.style.paddingRight = 8;
            bubble.style.paddingTop = bubble.style.paddingBottom = 5;
            bubble.style.alignItems = Align.Center;

            var top = new VisualElement();
            top.pickingMode = PickingMode.Ignore;
            top.style.flexDirection = FlexDirection.Row;
            top.style.alignItems = Align.Center;
            mainIcon = Circle(30, out mainGlyph, 17);
            top.Add(mainIcon);
            mainName = HudView.Text("", 12, true, new Color(0.15f, 0.15f, 0.18f));
            mainName.style.marginLeft = 6;
            top.Add(mainName);
            bubble.Add(top);

            smallRow = new VisualElement();
            smallRow.pickingMode = PickingMode.Ignore;
            smallRow.style.flexDirection = FlexDirection.Row;
            smallRow.style.marginTop = 3;
            bubble.Add(smallRow);
            root.Add(bubble);
        }

        static VisualElement Circle(float size, out Label glyph, int fontSize)
        {
            var c = new VisualElement();
            c.pickingMode = PickingMode.Ignore;
            c.style.width = size; c.style.height = size;
            HudView.Radius(c, size / 2f);
            c.style.alignItems = Align.Center;
            c.style.justifyContent = Justify.Center;
            glyph = HudView.Text("", fontSize, true, Color.white);
            glyph.pickingMode = PickingMode.Ignore;
            glyph.style.unityTextAlign = TextAnchor.MiddleCenter;
            c.Add(glyph);
            return c;
        }

        public void Update(Camera cam)
        {
            var brain = sim.Brain;
            if (!Visible || cam == null || sim.Body == null || bubble.panel == null)
            {
                bubble.style.display = DisplayStyle.None;
                return;
            }
            var world = sim.Body.transform.position + Vector3.up * 0.95f;
            if (Vector3.Dot(cam.transform.forward, world - cam.transform.position) <= 0f)
            {
                bubble.style.display = DisplayStyle.None;
                return;
            }
            bubble.style.display = DisplayStyle.Flex;

            var dom = brain.Dominant;
            if (dom != null)
            {
                mainIcon.style.backgroundColor = Visuals.Hex(dom.Data.color, HudView.Accent);
                mainGlyph.text = dom.Data.icon;
                mainName.text = dom.Name;
            }
            else
            {
                mainIcon.style.backgroundColor = new Color(0.6f, 0.6f, 0.65f);
                mainGlyph.text = "-";
                mainName.text = "rien";
            }

            // Autres comportements : ceux qui agissent (pleins), puis ceux qui sont actifs sans effet (pâles)
            var others = new List<(BehaviorRuntime b, float alpha)>();
            foreach (var b in brain.Contributors) if (b != dom) others.Add((b, 1f));
            foreach (var b in brain.Behaviors)
                if (b != dom && (b.State == BehaviorState.Active || b.State == BehaviorState.Inhibited || b.State == BehaviorState.Suppressed))
                    others.Add((b, 0.35f));
            while (smalls.Count < others.Count)
            {
                var c = Circle(18, out var g, 11);
                c.style.marginLeft = c.style.marginRight = 2;
                smallRow.Add(c);
                smalls.Add((c, g));
            }
            for (int i = 0; i < smalls.Count; i++)
            {
                var (root, glyph) = smalls[i];
                if (i < others.Count)
                {
                    root.style.display = DisplayStyle.Flex;
                    root.style.backgroundColor = Visuals.Hex(others[i].b.Data.color, HudView.Accent);
                    root.style.opacity = others[i].alpha;
                    root.tooltip = others[i].b.Name;
                    glyph.text = others[i].b.Data.icon;
                }
                else root.style.display = DisplayStyle.None;
            }
            smallRow.style.display = others.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None;

            var p = RuntimePanelUtils.CameraTransformWorldToPanel(bubble.panel, world, cam);
            float w = bubble.resolvedStyle.width;
            float h = bubble.resolvedStyle.height;
            if (float.IsNaN(w)) w = 0f;
            if (float.IsNaN(h)) h = 0f;
            bubble.style.left = p.x - w / 2f;
            bubble.style.top = p.y - h - 6f;
        }
    }
}

using Creature.Brain;
using Creature.Simulation;
using UnityEngine;
using UnityEngine.UIElements;

namespace Creature.UI
{
    /// <summary>
    /// Fenêtre « Mes cerveaux » : reprendre un cerveau enregistré, en commencer un autre
    /// (vide ou pré-rempli à partir d'un modèle), renommer, effacer.
    /// Ouverte au lancement du jeu (simulation en pause) et depuis le bouton « Cerveau » de la barre du haut.
    /// Chaque cerveau est enregistré automatiquement dans Sauvegardes/Cerveaux.
    /// </summary>
    public sealed class BrainMenu
    {
        readonly SimulationRunner sim;
        readonly VisualElement overlay;
        readonly VisualElement box;
        bool startup;

        public bool IsOpen => overlay.style.display == DisplayStyle.Flex;

        public BrainMenu(SimulationRunner sim, VisualElement root)
        {
            this.sim = sim;
            overlay = new VisualElement();
            overlay.style.position = Position.Absolute;
            overlay.style.left = overlay.style.right = overlay.style.top = overlay.style.bottom = 0;
            overlay.style.backgroundColor = new Color(0f, 0f, 0f, 0.45f);
            overlay.style.alignItems = Align.Center;
            overlay.style.justifyContent = Justify.Center;
            overlay.style.display = DisplayStyle.None;
            overlay.RegisterCallback<PointerDownEvent>(e => { if (e.target == overlay) Close(); });

            box = HudView.Panel();
            box.style.width = 560;
            box.style.maxHeight = new Length(85, LengthUnit.Percent);
            box.style.paddingLeft = box.style.paddingRight = 18;
            box.style.paddingTop = box.style.paddingBottom = 14;
            box.style.backgroundColor = new Color(0.09f, 0.10f, 0.13f, 0.97f);
            overlay.Add(box);
            root.Add(overlay);
        }

        public void Open(bool atStartup = false)
        {
            startup = atStartup;
            Build();
            overlay.style.display = DisplayStyle.Flex;
            overlay.BringToFront();
        }

        public void Close() => overlay.style.display = DisplayStyle.None;

        public void Toggle()
        {
            if (IsOpen) Close(); else Open();
        }

        /// <summary>À appeler quand la liste des modèles change (composition enregistrée...).</summary>
        public void Refresh()
        {
            if (IsOpen) Build();
        }

        void Build()
        {
            box.Clear();
            var lib = sim.Library;
            var current = sim.BrainData;

            box.Add(HudView.Text(startup ? "Creature" : "Mes cerveaux", 18, true));
            if (startup)
                box.Add(WrapText(HudView.Text("Choisis le cerveau de la créature. La simulation est en pause : " +
                                          "appuie sur Lecture (ou Espace) quand tu es prêt.", 13, false, HudView.DimText)));

            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.style.flexShrink = 1;
            box.Add(scroll);

            // --- Cerveaux enregistrés (et le cerveau courant, même s'il n'est pas encore enregistré) ---
            scroll.Add(HudView.Section("MES CERVEAUX"));
            bool currentListed = false;
            foreach (var b in lib.Brains)
            {
                bool isCurrent = current != null && b.id == current.id;
                if (isCurrent) currentListed = true;
                scroll.Add(BrainRow(isCurrent ? current : b, isCurrent));
            }
            if (!currentListed && current != null) scroll.Add(BrainRow(current, true));
            scroll.Add(WrapText(HudView.Text("Chaque cerveau est enregistré automatiquement (dossier Sauvegardes/Cerveaux). " +
                                         "Tu peux en commencer un autre et revenir à l'ancien quand tu veux.", 11, false, HudView.DimText)));

            // --- Commencer un autre cerveau ---
            scroll.Add(HudView.Section("COMMENCER UN AUTRE CERVEAU"));
            scroll.Add(ChoiceRow("Cerveau vide",
                "Aucun comportement : tu ajoutes ceux de la bibliothèque un par un.",
                () => Start(null)));
            foreach (var p in lib.Presets)
            {
                string id = p.id;
                scroll.Add(ChoiceRow("Pré-rempli : " + p.name, p.description, () => Start(id)));
            }

            var bottom = new VisualElement();
            bottom.style.flexDirection = FlexDirection.Row;
            bottom.style.justifyContent = Justify.FlexEnd;
            bottom.style.marginTop = 10;
            var close = HudView.Btn(startup ? "Continuer avec « " + (current != null ? current.name : "?") + " »" : "Fermer", Close);
            bottom.Add(close);
            box.Add(bottom);
        }

        VisualElement BrainRow(BrainData b, bool isCurrent)
        {
            string id = b.id;
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.marginBottom = 3;
            row.style.paddingLeft = 6;
            row.style.borderLeftWidth = 3;
            row.style.borderLeftColor = isCurrent ? HudView.Accent : new Color(0, 0, 0, 0);

            var name = HudView.Field(b.name, v => { sim.RenameBrain(id, v); Build(); }, 220f);
            name.tooltip = "Renommer";
            row.Add(name);
            int n = b.behaviors != null ? b.behaviors.Length : 0;
            var info = HudView.Text("  " + n + (n > 1 ? " comportements" : " comportement"), 11, false, HudView.DimText);
            info.style.flexGrow = 1;
            row.Add(info);

            if (isCurrent) row.Add(HudView.Text("en cours  ", 12, true, HudView.Accent));
            else
            {
                row.Add(HudView.Btn("Reprendre", () => { sim.SwitchBrain(id); Close(); }));
                Button del = null;
                del = HudView.Btn("✕", () =>
                {
                    if (del.text == "✕") { del.text = "Effacer ?"; return; }   // deuxième clic pour confirmer
                    if (sim.DeleteBrain(id, out string err)) Build();
                    else Debug.LogWarning("[Creature] suppression du cerveau : " + err);
                });
                del.tooltip = "Effacer ce cerveau (définitif, deuxième clic pour confirmer)";
                row.Add(del);
            }
            return row;
        }

        VisualElement ChoiceRow(string title, string desc, System.Action onClick)
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.marginBottom = 4;
            var b = HudView.Btn(title, onClick);
            b.style.width = 210;
            b.style.unityTextAlign = TextAnchor.MiddleLeft;
            row.Add(b);
            var d = WrapText(HudView.Text(desc ?? "", 11, false, HudView.DimText));
            d.style.flexShrink = 1;
            d.style.marginLeft = 6;
            row.Add(d);
            return row;
        }

        void Start(string templateId)
        {
            sim.NewBrain(templateId);
            Close();
        }

        static Label WrapText(Label l)
        {
            l.style.whiteSpace = WhiteSpace.Normal;
            return l;
        }
    }
}

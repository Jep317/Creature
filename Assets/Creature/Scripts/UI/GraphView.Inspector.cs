using System.Collections.Generic;
using Creature.Brain;
using Creature.Simulation;
using UnityEngine;
using UnityEngine.UIElements;

namespace Creature.UI
{
    /// <summary>Inspecteur : réglages de l'élément sélectionné (nœud, comportement, lien, composition).</summary>
    public sealed partial class GraphView
    {
        LinkData selectedLink;

        void BuildInspector()
        {
            inspector.Clear();
            inspectorUpdaters.Clear();
            if (current == "")
            {
                if (selectedLink != null) BuildLinkInspector(selectedLink);
                else BuildCompositionInspector();
                return;
            }
            var b = sim.Brain.Find(current);
            if (b == null) return;
            var n = selectedNode != null ? b.Node(selectedNode) : null;
            if (n != null) BuildNodeInspector(b, n);
            else BuildBehaviorInspector(b);
        }

        // ---------- Petits éléments ----------

        Label Title(string t)
        {
            var l = HudView.Text(t, 14, true);
            l.style.whiteSpace = WhiteSpace.Normal;
            inspector.Add(l);
            return l;
        }

        Label Note(string t)
        {
            var l = HudView.Text(t, 10, false, HudView.DimText);
            l.style.whiteSpace = WhiteSpace.Normal;
            l.style.marginTop = 2;
            l.style.marginBottom = 2;
            inspector.Add(l);
            return l;
        }

        void Section(string t) => inspector.Add(HudView.Section(t));

        VisualElement Row(string label, VisualElement field, float labelWidth = 76f)
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.marginBottom = 2;
            if (label != null)
            {
                var l = HudView.Text(label, 11, false, HudView.TextColor);
                l.style.width = labelWidth;
                l.style.whiteSpace = WhiteSpace.Normal;
                row.Add(l);
            }
            if (field != null) row.Add(field);
            inspector.Add(row);
            return row;
        }

        static Button Small(string t, System.Action a)
        {
            var b = HudView.Btn(t, a);
            b.style.height = 22;
            b.style.fontSize = 11;
            b.style.paddingLeft = b.style.paddingRight = 6;
            b.style.marginLeft = b.style.marginRight = 1;
            b.style.marginTop = b.style.marginBottom = 1;
            return b;
        }

        VisualElement ButtonRow(params Button[] buttons)
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.flexWrap = Wrap.Wrap;
            row.style.marginTop = 3;
            foreach (var b in buttons) row.Add(b);
            inspector.Add(row);
            return row;
        }

        // ---------- Comportement (aucun nœud sélectionné) ----------

        void BuildBehaviorInspector(BehaviorRuntime b)
        {
            var d = b.Data;
            Title("Comportement");
            Row("Nom", HudView.Field(d.name, v =>
            {
                d.name = string.IsNullOrWhiteSpace(v) ? d.name : v.Trim();
                Touched(d);
                sim.NotifyBrainChanged();
            }));
            Row("Icône", HudView.Field(d.icon, v =>
            {
                d.icon = string.IsNullOrEmpty(v) ? "?" : v.Trim();
                Touched(d);
                sim.NotifyBrainChanged();
            }, 60f));
            var colors = new List<string>(GraphEditing.Palette);
            if (!colors.Contains(d.color)) colors.Insert(0, d.color);
            var colorRow = Row("Couleur", HudView.Dropdown(colors, colors.IndexOf(d.color), i =>
            {
                if (i < 0) return;
                d.color = colors[i];
                Touched(d);
                sim.NotifyBrainChanged();
            }));
            var swatch = new VisualElement();
            swatch.style.width = 16; swatch.style.height = 16;
            HudView.Radius(swatch, 8);
            swatch.style.backgroundColor = Visuals.Hex(d.color, HudView.Accent);
            colorRow.Add(swatch);
            var desc = HudView.Field(d.description, v => { d.description = v; Touched(d); sim.NotifyBrainChanged(); });
            desc.multiline = true;
            desc.style.whiteSpace = WhiteSpace.Normal;
            desc.style.minHeight = 44;
            Row("Description", null);
            inspector.Add(desc);
            Note("Identifiant : " + d.id + (b.Instance != d.id ? " · instance : " + b.Instance : ""));

            var saved = Note("");
            inspectorUpdaters.Add(() =>
            {
                bool mod = Library.IsModified(d.id);
                saved.text = mod ? "Modifié, pas encore enregistré. Tant qu'il ne l'est pas, la modification disparaît en quittant le jeu." : "Aucune modification non enregistrée.";
                saved.style.color = mod ? Warn : HudView.DimText;
            });
            ButtonRow(
                Small("Enregistrer", () =>
                {
                    string path = Library.SaveBehavior(d, out string err);
                    Show(path != null ? "Comportement enregistré : " + path : "Échec de l'enregistrement : " + err);
                    sim.NotifyBrainChanged();
                }),
                Small("Faire une variante", () => MakeVariant(b)));
            if (Library.IsBuiltin(d.id))
                Note("Comportement fourni avec le jeu : il n'est jamais modifié. Ta première modification crée automatiquement " +
                     "une variante qui le remplace dans cette composition ; l'original reste disponible.");
            else
            {
                var orig = Library.GetBehavior(d.basedOn);
                Note(orig != null ? "Variante de « " + orig.name + " »." : "Comportement créé dans l'éditeur.");
                BuildDeleteBehavior(b);
            }

            Section("Ajouter un nœud");
            var defs = NodeLibrary.All;
            foreach (NodeCategory cat in System.Enum.GetValues(typeof(NodeCategory)))
            {
                var l = HudView.Text(CategoryLabel(cat), 11, true, CategoryColor(cat));
                l.style.marginTop = 3;
                inspector.Add(l);
                var row = new VisualElement();
                row.style.flexDirection = FlexDirection.Row;
                row.style.flexWrap = Wrap.Wrap;
                foreach (var def in defs)
                {
                    if (def.Category != cat) continue;
                    var dd = def;
                    var btn = Small(def.Label, () => AddNodeOfType(b, dd));
                    btn.tooltip = NodeHelp(def);
                    row.Add(btn);
                }
                inspector.Add(row);
            }
            Note("Clique sur un nœud du graphe pour le régler ou le supprimer.");
        }

        static string NodeHelp(NodeDef d)
        {
            string ins = d.Inputs.Length > 0 ? "entrées : " + string.Join(", ", d.Inputs) : "aucune entrée";
            if (d.IsAction) return "Action sur le canal " + d.Channel + " (" + ins + "). L'entrée activation décide de son intensité.";
            return d.Label + " (" + ins + ")";
        }

        // ---------- Nœud ----------

        void BuildNodeInspector(BehaviorRuntime b, NodeRuntime n)
        {
            var d = b.Data;
            var nd = n.Data;
            Title(NodeTitle(n));
            var sub = HudView.Text(n.Def.Label + " · " + CategoryLabel(n.Def.Category) + " · id " + nd.id, 10, false, CategoryColor(n.Def.Category));
            sub.style.whiteSpace = WhiteSpace.Normal;
            inspector.Add(sub);
            ButtonRow(Small("← Comportement", () => { selectedNode = null; BuildInspector(); }));

            Row("Nom affiché", HudView.Field(nd.label, v =>
            {
                nd.label = v;
                Touched(d);
                Rebuild();
            }));

            if (n.Def.Type == "sense")
            {
                var choices = SignalChoices(nd.signal);
                Row("Signal", HudView.Dropdown(choices, choices.IndexOf(nd.signal), i =>
                {
                    if (i < 0) return;
                    string old = nd.signal;
                    nd.signal = choices[i];
                    if (string.IsNullOrEmpty(nd.label) || nd.label == old || nd.label == n.Def.Label) nd.label = nd.signal;
                    Touched(d);
                    Rebuild();
                }));
                Note("Le signal est lu sur le tableau des perceptions (panneau de droite).");
            }

            var live = Note("");
            live.style.color = CategoryColor(n.Def.Category);
            inspectorUpdaters.Add(() => live.text = "Sortie actuelle : " + F(n.Def.IsAction ? n.RawActivation : n.Output));

            if (n.Def.Inputs.Length > 0)
            {
                Section("Entrées");
                for (int i = 0; i < n.Def.Inputs.Length; i++)
                {
                    string port = n.Def.Inputs[i];
                    string src = GraphEditing.SourceOf(d, nd.id, port);
                    if (src != null)
                    {
                        var sn = b.Node(src);
                        var row = Row(port, HudView.Text("← " + (sn != null ? NodeTitle(sn) : src), 11, false, HudView.TextColor));
                        row.Add(Small("Débrancher", () =>
                        {
                            GraphEditing.Disconnect(d, nd.id, port);
                            CommitStructure(b);
                        }));
                    }
                    else ParamRow(b, nd, port, true);
                }
                Note("Une entrée non reliée prend la valeur fixe indiquée.");
            }
            if (n.Def.Params.Length > 0)
            {
                Section("Paramètres");
                foreach (var key in n.Def.Params) ParamRow(b, nd, key, false);
                if (n.Def.Type == "threshold") Note("below = 1 : le seuil s'allume quand l'entrée passe SOUS la valeur. hysteresis évite de clignoter autour du seuil.");
                if (n.Def.Type == "noise") Note("rate : vitesse à laquelle le bruit change.");
            }
            Note("« curseur » ajoute ce réglage au panneau des comportements, pour l'ajuster pendant la simulation.");

            Section("Liaisons");
            ButtonRow(Small("Relier la sortie…", () =>
            {
                pendingFrom = nd.id;
                Show("Liaison depuis « " + NodeTitle(n) + " » : clique sur une entrée (rond à gauche) d'un nœud.");
            }));

            Section("Supprimer");
            ButtonRow(Small("Supprimer ce nœud", () =>
            {
                int removed = GraphEditing.RemoveNode(d, nd.id, sim.BrainData);
                selectedNode = null;
                Show("Nœud supprimé" + (removed > 0 ? " ainsi que " + removed + " lien(s) entre comportements qui le visaient." : "."));
                CommitStructure(b);
            }));
        }

        void ParamRow(BehaviorRuntime b, NodeData nd, string key, bool isInput)
        {
            var d = b.Data;
            var n = b.Node(nd.id);
            float v = n != null ? n.P(key) : GraphEditing.GetParam(nd, key);
            var row = Row(key, HudView.NumberField(v, x => SetNodeParam(d, nd.id, key, x)));
            bool exposed = GraphEditing.FindExposed(d, nd.id, key) != null;
            var t = Small(exposed ? "curseur ✓" : "curseur", () =>
            {
                GraphEditing.SetExposed(d, nd, key, !exposed);
                Touched(d);
                sim.NotifyBrainChanged();
            });
            t.tooltip = exposed ? "Retirer le curseur du panneau des comportements" : "Ajouter un curseur dans le panneau des comportements";
            if (exposed) t.style.backgroundColor = HudView.Accent;
            row.Add(t);
        }

        // ---------- Actions sur les comportements ----------

        void CreateBehavior()
        {
            var nb = GraphEditing.NewBehavior(Library.Exists);
            Library.Register(nb);
            Library.MarkModified(nb.id);
            var inst = sim.Brain.AddBehavior(nb.id);
            if (inst == null) return;
            current = inst.Instance;
            selectedNode = null;
            selectedLink = null;
            pendingFrom = null;
            Show("Comportement créé et ajouté à la composition. Ajoute des nœuds depuis l'inspecteur à droite : au moins une perception et une action.");
            sim.NotifyBrainChanged();
        }

        /// <summary>
        /// À appeler après chaque modification d'un comportement. Un comportement fourni avec le jeu
        /// n'est jamais modifié : il devient une variante qui le remplace dans la composition courante.
        /// </summary>
        void Touched(BehaviorData d)
        {
            if (!Library.ForkIfBuiltin(d, out string originalId)) return;
            if (sim.BrainData.behaviors != null)
                foreach (var r in sim.BrainData.behaviors)
                {
                    var rt = r != null ? sim.Brain.Find(r.instance) : null;
                    if (r != null && r.behavior == originalId && rt != null && rt.Data == d) r.behavior = d.id;
                }
            var orig = Library.GetBehavior(originalId);
            Show("« " + (orig != null ? orig.name : originalId) + " » est fourni avec le jeu : ta modification a créé la variante « " +
                 d.name + " », qui le remplace dans cette composition. L'original reste intact.");
            rebuildPending = true;
        }

        bool rebuildPending;
        string confirmDelete;

        /// <summary>Reconstruit les vues après une variante automatique, une fois le geste en cours terminé.</summary>
        void FlushPendingRebuild()
        {
            if (!rebuildPending || dragBox != null || HudView.IsTyping) return;
            rebuildPending = false;
            sim.ApplyEdit(true);
        }

        void BuildDeleteBehavior(BehaviorRuntime b)
        {
            var d = b.Data;
            bool variant = Library.GetBehavior(d.basedOn) != null;
            string what = variant ? "cette variante" : "ce comportement";
            if (confirmDelete != d.id)
            {
                ButtonRow(Small(variant ? "Supprimer cette variante" : "Supprimer ce comportement", () =>
                {
                    confirmDelete = d.id;
                    BuildInspector();
                }));
                return;
            }
            int used = Library.PresetsUsing(d.id);
            var warn = Note("Supprimer " + what + " ? " +
                (variant ? "Dans la composition, elle sera remplacée par l'original (les liens sont conservés). "
                         : "Il sera retiré de la composition avec ses liens. ") +
                "Son fichier enregistré sera effacé, ce qui ne peut pas être annulé." +
                (used > 0 ? " Attention : " + used + " composition(s) enregistrée(s) l'utilisent et ne le trouveront plus." : ""));
            warn.style.color = Warn;
            ButtonRow(
                Small("Confirmer la suppression", () => DeleteBehavior(b)),
                Small("Annuler", () => { confirmDelete = null; BuildInspector(); }));
        }

        void DeleteBehavior(BehaviorRuntime b)
        {
            var d = b.Data;
            string id = d.id, name = d.name;
            confirmDelete = null;
            string orig = Library.GetBehavior(d.basedOn) != null ? d.basedOn : null;
            var remove = new List<string>();
            if (sim.BrainData.behaviors != null)
                foreach (var r in sim.BrainData.behaviors)
                {
                    if (r == null || r.behavior != id) continue;
                    if (orig != null) r.behavior = orig;
                    else remove.Add(r.instance);
                }
            int links = 0;
            foreach (var inst in remove) links += sim.Brain.RemoveBehavior(inst);
            if (!Library.DeleteBehavior(id, out string err))
            {
                Show("Échec de la suppression : " + err);
                sim.ApplyEdit(true);
                return;
            }
            selectedNode = null;
            pendingFrom = null;
            if (orig == null) current = "";
            Show("« " + name + " » supprimé" + (orig != null ? " ; l'original le remplace dans la composition." :
                 links > 0 ? " avec " + links + " lien(s)." : "."));
            sim.ApplyEdit(true);
        }

        void MakeVariant(BehaviorRuntime b)
        {
            var copy = BrainLibrary.Clone(b.Data);
            string id = Library.UniqueId(b.Data.id + "-variante");
            copy.id = id;
            copy.basedOn = b.Data.id;
            copy.name = b.Data.name + " (variante)";
            Library.Register(copy);
            Library.MarkModified(id);
            b.Ref.behavior = id;
            current = b.Instance;
            Show("Variante créée : « " + copy.name + " » remplace l'original dans cette composition (les liens sont conservés).");
            sim.ApplyEdit(true);
        }

        // ---------- Composition (vue cerveau, aucun lien sélectionné) ----------

        void BuildCompositionInspector()
        {
            var bd = sim.BrainData;
            Title("Composition");
            Note(string.IsNullOrEmpty(bd.description) ? "" : bd.description);
            var nameField = HudView.Field(bd.name, v => { if (!string.IsNullOrWhiteSpace(v)) bd.name = v.Trim(); });
            Row("Nom", nameField);
            ButtonRow(Small("Enregistrer la composition", () =>
            {
                string path = Library.SaveComposition(bd, bd.name, out string err);
                if (path != null)
                {
                    Show("Composition enregistrée : " + path + ". Elle apparaît dans les boutons d'architecture en haut.");
                    PresetsChanged?.Invoke();
                    sim.NotifyBrainChanged();
                }
                else Show("Échec de l'enregistrement : " + err);
            }));
            Note("Enregistre les comportements utilisés, leurs liens et les règles de fusion. Les comportements modifiés sont enregistrés avec.");

            Section("Liens entre comportements");
            Note("inhibe : bloque la cible tant que la source est au-dessus du seuil.\n" +
                 "supprime : remplace la valeur de la cible par celle de la source.\n" +
                 "module : multiplie la cible par (1 + gain × source), sans la bloquer.");
            var brain = sim.Brain;
            foreach (var l in brain.Links)
            {
                var link = l;
                var btn = Small(LinkSentence(l.Data), () => { selectedLink = link.Data; BuildInspector(); });
                btn.style.whiteSpace = WhiteSpace.Normal;
                btn.style.height = StyleKeyword.Auto;
                btn.style.minHeight = 22;
                btn.style.unityTextAlign = TextAnchor.MiddleLeft;
                if (l.Error != null) btn.style.color = Warn;
                inspector.Add(btn);
            }
            if (brain.Links.Count == 0) Note("Aucun lien : les comportements ne s'influencent qu'au moment de la fusion des actions.");
            ButtonRow(Small("+ Nouveau lien", () =>
            {
                if (brain.Behaviors.Count < 1) { Show("Il faut au moins un comportement."); return; }
                var s = brain.Behaviors[0].Instance;
                var t = brain.Behaviors.Count > 1 ? brain.Behaviors[1].Instance : s;
                selectedLink = GraphEditing.AddLink(sim.BrainData, "inhibit", s, t);
                Show("Lien créé : choisis sa source, sa cible et son type.");
                sim.ApplyEdit(true);
            }));
        }

        // ---------- Lien ----------

        static readonly string[] LinkTypes = { "inhibit", "suppress", "modulate" };
        static readonly List<string> LinkTypeLabels = new List<string> { "inhibe (bloque)", "supprime (remplace)", "module (fait varier)" };

        void BuildLinkInspector(LinkData d)
        {
            var brain = sim.Brain;
            LinkRuntime lr = null;
            foreach (var l in brain.Links) if (l.Data == d) lr = l;

            Title("Lien");
            var sentence = Note(LinkSentence(d));
            sentence.style.color = HudView.TextColor;
            ButtonRow(Small("← Composition", () => { selectedLink = null; BuildInspector(); }));

            Row("Type", HudView.Dropdown(LinkTypeLabels, System.Array.IndexOf(LinkTypes, d.type), i =>
            {
                if (i < 0) return;
                d.type = LinkTypes[i];
                if (d.type == "modulate" && Mathf.Approximately(d.gain, 1f)) d.gain = -1f;
                sim.ApplyEdit(true);
            }));

            var instances = new List<string>();
            var names = new List<string>();
            foreach (var b in brain.Behaviors)
            {
                instances.Add(b.Instance);
                names.Add(b.Name + (b.Instance != b.Data.id ? " [" + b.Instance + "]" : ""));
            }

            Section("Source");
            Row("Comportement", HudView.Dropdown(names, instances.IndexOf(d.source), i =>
            {
                if (i < 0) return;
                d.source = instances[i];
                d.sourceNode = null;
                sim.ApplyEdit(true);
            }));
            var src = brain.Find(d.source);
            if (src != null)
            {
                var ids = new List<string> { "" };
                var labels = new List<string> { "son activation" };
                foreach (var n in src.Nodes) { ids.Add(n.Id); labels.Add("nœud " + NodeTitle(n)); }
                Row("Signal", HudView.Dropdown(labels, Mathf.Max(0, ids.IndexOf(d.sourceNode ?? "")), i =>
                {
                    if (i < 0) return;
                    d.sourceNode = ids[i] == "" ? null : ids[i];
                    sim.ApplyEdit(true);
                }));
            }

            Section("Cible");
            Row("Comportement", HudView.Dropdown(names, instances.IndexOf(d.target), i =>
            {
                if (i < 0) return;
                d.target = instances[i];
                d.targetNode = null;
                d.targetPort = null;
                sim.ApplyEdit(true);
            }));
            var tgt = brain.Find(d.target);
            if (tgt != null)
            {
                var ids = new List<string> { "" };
                var labels = new List<string> { "tout le comportement" };
                foreach (var n in tgt.Nodes) { ids.Add(n.Id); labels.Add("nœud " + NodeTitle(n)); }
                Row("Point visé", HudView.Dropdown(labels, Mathf.Max(0, ids.IndexOf(d.targetNode ?? "")), i =>
                {
                    if (i < 0) return;
                    d.targetNode = ids[i] == "" ? null : ids[i];
                    d.targetPort = null;
                    sim.ApplyEdit(true);
                }));
                var tn = tgt.Node(d.targetNode);
                if (tn != null)
                {
                    var ports = new List<string> { "" };
                    var plabels = new List<string> { "sa sortie" };
                    foreach (var p in tn.Def.Inputs) { ports.Add(p); plabels.Add("entrée " + p); }
                    Row("Où", HudView.Dropdown(plabels, Mathf.Max(0, ports.IndexOf(d.targetPort ?? "")), i =>
                    {
                        if (i < 0) return;
                        d.targetPort = ports[i] == "" ? null : ports[i];
                        sim.ApplyEdit(true);
                    }));
                }
            }

            Section("Réglages");
            if (d.type == "modulate")
            {
                Row("Gain", HudView.NumberField(d.gain, v => d.gain = v));
                Note("Facteur appliqué = 1 + gain × source (jamais négatif). Gain négatif : la source affaiblit la cible.");
            }
            else
            {
                Row("Seuil", HudView.NumberField(d.threshold, v => d.threshold = v));
                Row("Maintien (s)", HudView.NumberField(d.hold, v => d.hold = Mathf.Max(0f, v)));
                Note("Le lien agit quand la source dépasse le seuil, et reste actif le temps du maintien après qu'elle est retombée.");
            }
            Note("Les réglages s'appliquent immédiatement, sans redémarrer.");

            var state = Note("");
            inspectorUpdaters.Add(() =>
            {
                if (lr == null) { state.text = ""; return; }
                if (lr.Error != null) { state.text = "Erreur : " + lr.Error; state.style.color = Color.red; return; }
                state.text = (lr.Active ? "Actif" : "Au repos") + " · valeur de la source " + F(lr.SourceValue);
                state.style.color = lr.Active ? Warn : HudView.DimText;
            });

            ButtonRow(Small("Supprimer ce lien", () =>
            {
                GraphEditing.RemoveLink(sim.BrainData, d);
                selectedLink = null;
                Show("Lien supprimé.");
                sim.ApplyEdit(true);
            }));
        }
    }
}

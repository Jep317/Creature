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
        bool showBank;   // vue générale : l'inspecteur montre la banque de comportements

        void BuildInspector()
        {
            inspector.Clear();
            inspectorUpdaters.Clear();
            if (current == "")
            {
                if (showBank) BuildBankInspector();
                else if (selectedLink != null) BuildLinkInspector(selectedLink);
                else if (selectedBlock != null) BuildBlockInspector(selectedBlock);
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
                    if (def.Category != cat || def.Hidden) continue;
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

            if (n.Def.IsPortIn || n.Def.IsPortOut)
            {
                var types = new List<string> { "val", "act", "dir", "cible" };
                var tlabels = new List<string> { "Valeur", "Activation", "Direction", "Cible" };
                Row("Type", HudView.Dropdown(tlabels, types.IndexOf(NodeLibrary.PortType(nd)), i =>
                {
                    if (i < 0) return;
                    nd.portType = types[i];
                    Touched(d);
                    sim.ApplyEdit(true);
                }));
                Note(n.Def.IsPortIn
                    ? "Prise d'entrée du bloc dans la vue Cerveau. Sans câble actif, elle laisse passer son entrée « defaut » (la logique interne). Un câble normal lui donne une valeur ; une suppression (S) la remplace."
                    : "Prise de sortie du bloc dans la vue Cerveau. « valeur » est publiée ; « intensite » dit si le signal est présent (non reliée : l'activation du comportement).");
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
                if (n.Def.Type == "dir_hold") Note("Pendant « garder », l'angle mémorisé est corrigé de la rotation de la créature (reliez « rotation » à la perception corps.rotation) : il continue de viser le même point du monde.");
            }
            if (n.Def.Params.Length > 0)
            {
                Section("Paramètres");
                foreach (var key in n.Def.Params) ParamRow(b, nd, key, false);
                if (n.Def.Type == "threshold") Note("below = 1 : le seuil s'allume quand l'entrée passe SOUS la valeur. hysteresis évite de clignoter autour du seuil.");
                if (n.Def.Type == "noise") Note("rate : vitesse à laquelle le bruit change.");
                if (n.Def.Type == "wander") Note("Garde un cap droit pendant une durée au hasard (dureeMin..dureeMax, s), puis vire de virageMin..virageMax (rad). Reliez « rotation » à la perception corps.rotation pour que le cap reste fixe dans le monde.");
                if (n.Def.Type == "sustain") Note("duree : temps (s) pendant lequel la sortie reste à 1 après l'extinction de l'entrée.");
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

        // ---------- Banque de comportements ----------

        void OpenBank()
        {
            showBank = true;
            selectedBlock = null;
            selectedLink = null;
            BuildInspector();
        }

        void BuildBankInspector()
        {
            Title("Banque de comportements");
            Note("Clique sur « Ajouter » pour placer un comportement dans ce cerveau. Un même comportement peut être ajouté plusieurs fois. Pour en retirer un : clic sur son bloc puis Suppr.");
            ButtonRow(Small("Fermer la banque", () => { showBank = false; BuildInspector(); }),
                      Small("+ Comportement vide", () => { showBank = false; CreateBehavior(); }));
            foreach (var d in Library.Behaviors)
            {
                int count = 0;
                foreach (var r in sim.Brain.Behaviors) if (r.Data.id == d.id) count++;
                var row = new VisualElement();
                row.style.flexDirection = FlexDirection.Row;
                row.style.alignItems = Align.Center;
                row.style.marginTop = 6;
                row.style.paddingLeft = 6;
                row.style.borderLeftWidth = 4;
                row.style.borderLeftColor = Visuals.Hex(d.color, HudView.Accent);
                var name = HudView.Text((d.name ?? d.id) + (count > 0 ? "  ×" + count : ""), 12, true);
                name.style.flexGrow = 1;
                name.style.whiteSpace = WhiteSpace.Normal;
                row.Add(name);
                string id = d.id;
                row.Add(Small("Ajouter", () =>
                {
                    var inst = sim.Brain.AddBehavior(id);
                    if (inst == null) { Show("Impossible d'ajouter " + id + "."); return; }
                    Show((d.name ?? id) + " ajouté au cerveau.");
                    sim.NotifyBrainChanged();
                }));
                if (!Library.IsBuiltin(id))
                {
                    var x = Small("✕", () => { confirmDelete = id; BuildInspector(); });
                    x.tooltip = "Supprimer ce comportement de la banque (créé ou variante)";
                    row.Add(x);
                }
                inspector.Add(row);
                if (!string.IsNullOrEmpty(d.description)) Note(d.description);
                if (confirmDelete == id)
                {
                    bool variant = Library.GetBehavior(d.basedOn) != null;
                    int brains = 0;
                    foreach (var bb in Library.Brains)
                        if (bb.id != sim.BrainData.id && bb.behaviors != null && System.Array.Exists(bb.behaviors, r => r != null && r.behavior == id)) brains++;
                    var warn = Note("Supprimer « " + (d.name ?? id) + " » de la banque ? " +
                        (variant ? "Dans ce cerveau, l'original le remplace (câbles conservés). "
                                 : count > 0 ? "Il sera retiré de ce cerveau avec ses câbles. " : "") +
                        "Son fichier est effacé, ce qui ne peut pas être annulé." +
                        (brains > 0 ? " Attention : " + brains + " autre(s) cerveau(x) l'utilisent et ne le trouveront plus." : ""));
                    warn.style.color = Warn;
                    ButtonRow(Small("Confirmer la suppression", () => { DeleteBehavior(d); showBank = true; current = ""; BuildInspector(); }),
                              Small("Annuler", () => { confirmDelete = null; BuildInspector(); }));
                }
            }
            BuildBlockBank();
        }

        /// <summary>Banque des autres blocs : états internes, sélecteurs, combinateurs. Rien n'est câblé à l'ajout.</summary>
        void BuildBlockBank()
        {
            foreach (OrganFamily fam in System.Enum.GetValues(typeof(OrganFamily)))
            {
                Section(fam == OrganFamily.Sense ? "Organes des sens" : "Organes d'action");
                Note(fam == OrganFamily.Sense
                    ? "Ce que la créature peut percevoir du monde. Sans un sens, ses signaux restent à 0 et la partie du corps disparaît."
                    : "Ce que le corps sait faire. Les commandes du cerveau n'ont d'effet que si l'organe est là ; il rend compte de ce qu'il fait (retours).");
                foreach (var o in OrganLibrary.Physical)
                {
                    if (o.Family != fam) continue;
                    var od = o;
                    bool present = OrganLibrary.Has(sim.BrainData, o.Id);
                    var row = BankRow(o.Label + (o.Part != null ? " (" + o.Part + ")" : "") + (present ? "  ✓" : ""),
                        fam == OrganFamily.Sense ? COrganSense : COrganAction);
                    var add = Small("Ajouter", () =>
                    {
                        string err = OrganLibrary.Add(sim.BrainData, od.Id);
                        if (err != null) { Show(err); return; }
                        Show(od.Label + " ajouté" + (od.Family == OrganFamily.Sense ? " : ses signaux peuvent être lus." : " : ses canaux reçoivent les commandes."));
                        sim.ApplyEdit(true);
                    });
                    add.SetEnabled(!present);
                    row.Add(add);
                    Note(o.Description);
                }
            }
            foreach (StateFamily fam in System.Enum.GetValues(typeof(StateFamily)))
            {
                Section(fam == StateFamily.Sensation ? "Sensations internes" : "États émotionnels");
                Note(fam == StateFamily.Sensation
                    ? "Informations sur l'état de l'organisme. Liées au corps : le bloc montre la valeur du corps, ses réglages sont ceux de l'individu, et ce qu'on lui envoie (↑) s'ajoute à son évolution."
                    : "États internes qui évoluent avec le temps. Ils ne décident rien : ils reçoivent des influences (↑) et en transmettent par leurs sorties.");
                foreach (var def in StateLibrary.All)
                {
                    if (def.Family != fam || def.Hidden) continue;
                    var dd = def;
                    bool present = false;
                    if (sim.BrainData.states != null) foreach (var st in sim.BrainData.states) if (st != null && st.kind == def.Kind) present = true;
                    var row = BankRow(def.Label + (present ? "  ✓" : ""), fam == StateFamily.Sensation ? new Color(0.92f, 0.58f, 0.30f) : new Color(0.86f, 0.48f, 0.78f));
                    row.Add(Small("Ajouter", () =>
                    {
                        var d = GraphEditing.AddState(sim.BrainData, dd.Kind, out string err);
                        if (d == null) { Show(err); return; }
                        Show(dd.Label + " ajouté au cerveau, sans câble : relie-le depuis ses sorties.");
                        sim.ApplyEdit(true);
                    }));
                    Note(def.Description + " " + def.Dynamics);
                }
            }
            Section("Sélecteurs et combinateurs");
            Note("Ils résolvent les propositions concurrentes d'un canal : on leur câble des commandes, ils en transmettent une (sélecteur) ou une fusion (combinateur). " +
                 "Chaque canal peut avoir le sien : ce n'est pas un arbitre central. Sans eux, la règle du canal de la couche motrice s'applique comme avant.");
            foreach (var ch in ChannelDef.All)
            {
                if (ch.Hidden) continue;
                var c = ch;
                var row = BankRow(ch.Label, new Color(0.55f, 0.64f, 0.86f));
                row.Add(Small("Sélecteur", () => AddResolverBlock("selector", c.Name)));
                var comb = Small("Combinateur", () => AddResolverBlock("combiner", c.Name));
                comb.SetEnabled(ch.Combinable);
                if (!ch.Combinable) comb.tooltip = "Ces commandes ne se fusionnent pas (manger / ne pas manger) : utiliser un sélecteur.";
                row.Add(comb);
            }
        }

        VisualElement BankRow(string label, Color color)
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.marginTop = 6;
            row.style.paddingLeft = 6;
            row.style.borderLeftWidth = 4;
            row.style.borderLeftColor = color;
            var name = HudView.Text(label, 12, true);
            name.style.flexGrow = 1;
            name.style.whiteSpace = WhiteSpace.Normal;
            row.Add(name);
            inspector.Add(row);
            return row;
        }

        void AddResolverBlock(string kind, string channel)
        {
            var d = GraphEditing.AddResolver(sim.BrainData, kind, channel, out string err);
            if (d == null) { Show(err); return; }
            Show((kind == "combiner" ? "Combinateur" : "Sélecteur") + " ajouté, sans câble : branche des commandes sur « Propositions », puis sa sortie vers la couche motrice.");
            sim.ApplyEdit(true);
        }

        /// <summary>Retire un comportement du cerveau (il reste dans la banque), avec ses câbles.</summary>
        void RemoveBlock(string instance)
        {
            var organ = OrganLibrary.OfBlock(instance);
            if (organ != null)
            {
                int n = OrganLibrary.Remove(sim.BrainData, organ.Id);
                selectedBlock = null;
                Show(organ.Label + " retiré : la créature perd " + (organ.Part != null ? "ses " + organ.Part : "cette capacité") +
                     (n > 0 ? $" ({n} câble(s) retiré(s))" : "") + ". Il reste disponible dans la banque (+ Bloc).");
                sim.ApplyEdit(true);
                return;
            }
            if (sim.Brain.FindState(instance) != null || sim.Brain.FindResolver(instance) != null)
            {
                string name = sim.Brain.BlockName(instance);
                int n = GraphEditing.RemoveBlock(sim.BrainData, instance);
                selectedBlock = null;
                Show(name + " retiré du cerveau" + (n > 0 ? $", avec {n} câble(s)" : "") + ". Il reste disponible dans la banque (+ Bloc).");
                sim.ApplyEdit(true);
                return;
            }
            var b = sim.Brain.Find(instance);
            if (b == null) return;
            string label = b.Name;
            int links = sim.Brain.RemoveBehavior(instance);
            selectedBlock = null;
            Show(label + " retiré du cerveau" + (links > 0 ? $", avec {links} câble(s)" : "") + ". Il reste disponible dans la banque (+ Comportement).");
            sim.NotifyBrainChanged();
        }

        /// <summary>Suppr dans la vue générale : retire le bloc ou le câble sélectionné.</summary>
        void HandleDeleteKey()
        {
            if (current != "" || HudView.IsTyping || !InputCompat.DeletePressed()) return;
            if (selectedLink != null)
            {
                GraphEditing.RemoveLink(sim.BrainData, selectedLink);
                selectedLink = null;
                Show("Câble supprimé.");
                sim.ApplyEdit(true);
            }
            else if (selectedBlock != null && (!IsLayer(selectedBlock) || OrganLibrary.OfBlock(selectedBlock) != null))
                RemoveBlock(selectedBlock);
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
                Small("Confirmer la suppression", () => DeleteBehavior(b.Data)),
                Small("Annuler", () => { confirmDelete = null; BuildInspector(); }));
        }

        void DeleteBehavior(BehaviorData d)
        {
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

        // ---------- Composition (vue générale, rien de sélectionné) ----------

        void BuildCompositionInspector()
        {
            var bd = sim.BrainData;
            bool empty = bd.behaviors == null || bd.behaviors.Length == 0;
            if (empty) Title("Cerveau vide");
            if (empty) Note("Ajoute des comportements depuis la banque, puis relie-les par des câbles.");
            ButtonRow(Small("+ Ajouter un comportement", OpenBank));
            Title("Pourquoi ce mouvement ?");
            var why = Note("");
            why.style.color = HudView.TextColor;
            inspectorUpdaters.Add(() => why.text = WhyText(null));

            Section("Catégories");
            Note("Des étiquettes de classement, sans priorité ni règle : un câble peut relier n'importe quelles catégories.");
            if (bd.groups != null)
                foreach (var g in bd.groups)
                {
                    if (g == null) continue;
                    var grp = g;
                    var row = Row(null, null);
                    var colors = new List<string>(GroupPalette);
                    if (!colors.Contains(grp.color)) colors.Insert(0, grp.color);
                    var sw = Small("●", () =>
                    {
                        int k = colors.IndexOf(grp.color);
                        grp.color = colors[(k + 1) % colors.Count];
                        sim.ApplyEdit(true);
                    });
                    sw.style.color = Simulation.Visuals.Hex(grp.color, HudView.Accent);
                    sw.tooltip = "Changer la couleur";
                    row.Add(sw);
                    var f = HudView.Field(grp.name, v => { if (!string.IsNullOrWhiteSpace(v)) { grp.name = v.Trim(); sim.ApplyEdit(true); } }, 150f);
                    row.Add(f);
                    int n = grp.members != null ? grp.members.Length : 0;
                    row.Add(HudView.Text(" " + n, 11, false, HudView.DimText));
                    var x = Small("✕", () => { GraphEditing.RemoveGroup(bd, grp); sim.ApplyEdit(true); });
                    x.tooltip = "Supprimer la catégorie (ses comportements deviennent sans catégorie)";
                    row.Add(x);
                }
            ButtonRow(Small("+ Nouvelle catégorie", () =>
            {
                int k = bd.groups != null ? bd.groups.Length : 0;
                GraphEditing.AddGroup(bd, "Nouvelle catégorie", GroupPalette[k % GroupPalette.Length]);
                Show("Catégorie créée : renomme-la ici, puis range un comportement dedans (clic sur le bloc).");
                sim.ApplyEdit(true);
            }));

            Section("Ce cerveau");
            Note(string.IsNullOrEmpty(bd.description) ? "" : bd.description);
            string brainId = bd.id;
            var nameField = HudView.Field(bd.name, v => sim.RenameBrain(brainId, v));
            Row("Nom", nameField);
            Note("Enregistré automatiquement. Bouton « Cerveau » en haut : reprendre un autre cerveau ou en commencer un nouveau.");
            ButtonRow(Small("Enregistrer comme modèle", () =>
            {
                string path = Library.SaveComposition(bd, bd.name, out string err);
                if (path != null)
                {
                    Show("Modèle enregistré : " + path + ". Il est proposé dans « Cerveau > Commencer un autre cerveau ».");
                    PresetsChanged?.Invoke();
                }
                else Show("Échec de l'enregistrement : " + err);
            }));
            Note("Un modèle copie les comportements, les câbles, les catégories, la position des blocs et les règles de fusion.");
        }

        static readonly string[] GroupPalette = { "#C98A1B", "#4F8A1D", "#1B7FA3", "#8A4FD1", "#C2410C", "#0F766E", "#BE185D", "#64748B" };

        /// <summary>
        /// Explication lue dans le moteur : commandes envoyées au corps, qui y contribue,
        /// sorties bloquées, entrées remplacées, resets récents. "only" limite à un comportement.
        /// </summary>
        string WhyText(BehaviorRuntime only)
        {
            var brain = sim.Brain;
            var sb = new System.Text.StringBuilder();
            if (only == null)
            {
                foreach (var ch in ChannelDef.All)
                {
                    brain.Commands.TryGetValue(ch.Name, out var cmd);
                    if (cmd == null || !cmd.Active) continue;
                    var who = new List<string>();
                    foreach (var p in brain.Proposals)
                        if (p.To == null && p.Channel == ch.Name && p.Blocked == BlockState.None && p.Behavior != null)
                            who.Add((p.FromResolver != null ? p.FromResolver.Name + " → " : "") + p.Behavior.Name + " (" + Mathf.RoundToInt(p.Contribution * 100f) + " %)");
                    sb.Append("• ").Append(ch.Label).Append(" = ").Append(CommandText(ch.Name, cmd))
                      .Append(". Vient de : ").Append(string.Join(" + ", who))
                      .Append(" [").Append(Combiners.Get(brain.RuleOf(ch.Name)).Label.ToLowerInvariant()).Append("]\n");
                }
                if (sb.Length == 0) sb.Append("• Aucune commande n'est envoyée au corps.\n");
            }
            foreach (var l in brain.Links)
            {
                if (!l.Active || l.Error != null || l.IsCommand) continue;
                if (only != null && l.Target != only && l.Source != only) continue;
                string src = l.IsPerception ? l.Data.sourceNode : brain.BlockName(l.Data.source) + (l.SourceNode != null ? " · " + NodeTitle(l.SourceNode) : "");
                string tgt = brain.BlockName(l.Data.target) + (l.TargetNode != null ? " · " + NodeTitle(l.TargetNode) : l.TargetsActivation ? " · Activation" : "");
                switch (l.Data.type)
                {
                    case "inhibit":
                        sb.Append("− ").Append(tgt).Append(" est bloquée par ").Append(src).Append(" (").Append(F(l.SourceStrength)).Append(" > ").Append(F(l.Data.threshold)).Append(")\n");
                        break;
                    case "suppress":
                    {
                        var t = l.TargetNode;
                        bool port = t != null && t.Def.IsPortIn && t.ExternalBy == l;
                        sb.Append("S ").Append(tgt).Append(" reçoit ").Append(port && NodeLibrary.PortType(t.Data) == "dir" ? Mathf.RoundToInt(l.SourceValue * Mathf.Rad2Deg) + "°" : F(l.SourceValue))
                          .Append(" de ").Append(src).Append(port ? " au lieu de " + (NodeLibrary.PortType(t.Data) == "dir" ? Mathf.RoundToInt(t.InternalValue * Mathf.Rad2Deg) + "°" : F(t.InternalValue)) + " (logique interne)" : "").Append("\n");
                        break;
                    }
                    case "reset":
                        sb.Append("↺ ").Append(brain.BlockName(l.Data.target)).Append(" réinitialisé par ").Append(src).Append("\n");
                        break;
                    case "excite":
                    {
                        float a = l.Data.gain * l.SourceValue;
                        sb.Append("↑ ").Append(src).Append(a >= 0f ? " favorise " : " défavorise ").Append(tgt).Append(" (").Append(a >= 0f ? "+" : "−").Append(F(Mathf.Abs(a)))
                          .Append(l.TargetState != null ? " par seconde" : " de pertinence").Append(")\n");
                        break;
                    }
                    case "normal":
                        if (only != null) sb.Append("→ ").Append(src).Append(" envoie ").Append(F(l.SourceValue)).Append(" à ").Append(tgt).Append("\n");
                        break;
                    case "modulate":
                        sb.Append("~ ").Append(tgt).Append(" modulé par ").Append(src).Append("\n");
                        break;
                }
            }
            if (only == null)
                foreach (var r in brain.Resolvers)
                {
                    if (r.Inputs.Count == 0) continue;
                    var kept = new List<string>();
                    var lost = new List<string>();
                    foreach (var p in r.Inputs) (p.Rejected || p.Blocked != BlockState.None ? lost : kept).Add(p.Behavior != null ? p.Behavior.Name : "?");
                    sb.Append(r.IsSelector ? "◇ " : "◈ ").Append(r.Name).Append(" [").Append(ResolverModes.Label(r.Data.kind, r.Data.mode).ToLowerInvariant()).Append("] : ")
                      .Append(kept.Count > 0 ? (r.IsSelector ? "retient " : "fusionne ") + string.Join(" + ", kept) : "rien de retenu")
                      .Append(lost.Count > 0 ? " · non retenu : " + string.Join(", ", lost) : "").Append(r.Blocked != BlockState.None ? " · sortie inhibée" : "").Append("\n");
                }
            if (only == null)
            {
                sb.Append("\nEn parallèle : ");
                var parts = new List<string>();
                foreach (var b in brain.Behaviors) parts.Add(b.Name + " " + StateLabel(b.State));
                sb.Append(string.Join(" · ", parts));
            }
            return sb.ToString().TrimEnd();
        }

        // ---------- Bloc sélectionné dans la vue générale ----------

        void BuildOrganInspector(OrganDef o)
        {
            bool sense = o.Family == OrganFamily.Sense;
            Title(o.Label);
            var sub = HudView.Text((sense ? "Organe des sens" : "Organe d'action") + (o.Part != null ? " · " + o.Part : ""), 10, false, sense ? COrganSense : COrganAction);
            inspector.Add(sub);
            Note(o.Description);
            if (sense)
                Note("Ses signaux se lisent par un nœud Perception dans un comportement, ou se câblent depuis ses lignes (entrée, ↑, inhibition). " +
                     "Les lignes « ◎ » sont des cibles : un objet perçu, à donner à Aller vers, S'éloigner de ou S'orienter vers.");
            else
            {
                Note("Reçoit les commandes de ses canaux (" + string.Join(", ", System.Array.ConvertAll(o.Channels, c => ChannelDef.Get(c)?.Label ?? c)) +
                     "). Clic sur la règle (▾) d'un canal pour choisir comment fusionner les commandes qui arrivent directement ; un sélecteur ou un combinateur placé avant fait sa propre résolution. " +
                     "Les lignes de retour disent ce que l'organe a fait : le cerveau décide quoi en faire.");
                var live = Note("");
                live.style.color = HudView.TextColor;
                inspectorUpdaters.Add(() => live.text = WhyText(null));
            }
            string bid = o.BlockId;
            ButtonRow(Small("Retirer cet organe (Suppr)", () => RemoveBlock(bid)), Small("← Composition", () => { selectedBlock = null; BuildInspector(); }));
        }

        void BuildBlockInspector(string id)
        {
            var bd = sim.BrainData;
            var organ = OrganLibrary.OfBlock(id);
            if (organ != null) { BuildOrganInspector(organ); return; }
            if (IsLayer(id))
            {
                bool motor = id == BrainRuntime.MotorId;
                Title(motor ? "Couche motrice" : "Perceptions");
                Note(motor
                    ? "Les commandes arrivent maintenant aux organes d'action (Se déplacer, Manger, Dormir)."
                    : "Les signaux viennent maintenant des organes des sens (Vue, Toucher) et des sensations (Faim, Fatigue, Douleur).");
                ButtonRow(Small("← Composition", () => { selectedBlock = null; BuildInspector(); }));
                return;
            }
            var stBlock = sim.Brain.FindState(id);
            if (stBlock != null) { BuildStateInspector(stBlock); return; }
            var rsBlock = sim.Brain.FindResolver(id);
            if (rsBlock != null) { BuildResolverInspector(rsBlock); return; }
            var b = sim.Brain.Find(id);
            if (b == null) { selectedBlock = null; BuildCompositionInspector(); return; }
            Title(b.Name);
            if (!string.IsNullOrEmpty(b.Data.description)) Note(b.Data.description);
            ButtonRow(Small("Ouvrir le graphe interne", () =>
            {
                current = b.Instance;
                selectedBlock = null;
                Show("");
                Rebuild();
            }), Small("← Composition", () => { selectedBlock = null; BuildInspector(); }));
            string instId = b.Instance;
            ButtonRow(Small("Retirer du cerveau (Suppr)", () => RemoveBlock(instId)));

            var state = Note("");
            inspectorUpdaters.Add(() =>
            {
                state.text = "État : " + StateLabel(b.State) + " · activation " + F(b.RawActivation) + " · part " + F(b.Contribution);
                state.style.color = HudView.TextColor;
            });

            var groups = new List<GroupData> { null };
            var glabels = new List<string> { "Sans catégorie" };
            if (bd.groups != null) foreach (var g in bd.groups) if (g != null) { groups.Add(g); glabels.Add(g.name); }
            Row("Catégorie", HudView.Dropdown(glabels, Mathf.Max(0, groups.IndexOf(GraphEditing.GroupOf(bd, id))), i =>
            {
                if (i < 0) return;
                GraphEditing.SetGroup(bd, id, groups[i]);
                sim.ApplyEdit(true);
            }));
            var en = new Toggle { value = b.Ref.enabled };
            en.RegisterValueChangedCallback(e => { b.Ref.enabled = e.newValue; sim.NotifyBrainChanged(); });
            Row("Activé", en);

            Section("Activation, exécution, expression");
            var aee = Note("");
            inspectorUpdaters.Add(() =>
            {
                string exec = !b.Enabled ? "désactivé (ne tourne pas)" : "tourne (traite ses entrées)";
                string act = b.Influenced ? "pertinence " + F(b.Pertinence) + " (visée " + F(b.PertinenceTarget) + ")" : "pertinence 1 (aucune influence ↑)";
                int sent = 0, kept = 0, blocked = 0;
                foreach (var p in sim.Brain.Proposals)
                {
                    if (p.Behavior != b || p.FromResolver != null) continue;
                    sent++;
                    if (p.Blocked != BlockState.None) blocked++;
                    else if (!p.Rejected) kept++;
                }
                string expr = b.Unmotivated ? "rien (pertinence sous le seuil " + F(b.Ref.activationThreshold) + ")"
                    : sent == 0 ? "aucune commande proposée"
                    : kept + " transmise(s)" + (blocked > 0 ? ", " + blocked + " inhibée(s)" : "") + (sent - kept - blocked > 0 ? ", " + (sent - kept - blocked) + " non retenue(s)" : "");
                aee.text = "Exécution : " + exec + "\nActivation : " + act + "\nExpression : " + expr;
                aee.style.color = HudView.TextColor;
            });
            Note("Pertinence = niveau d'activation graduel. Sans câble ↑ vers ce comportement, elle vaut 1 et rien ne change. " +
                 "Avec des câbles ↑ : pertinence visée = base + somme (gain × valeur reçue), bornée entre 0 et 1, rejointe en « inertie » secondes. " +
                 "Elle multiplie ses propositions ; sous le seuil, il continue de tourner mais n'exprime aucune commande.");
            var bref = b.Ref;
            Row("Base", HudView.NumberField(bref.activationBase, v => bref.activationBase = Mathf.Clamp01(v)));
            Row("Seuil", HudView.NumberField(bref.activationThreshold, v => bref.activationThreshold = Mathf.Clamp01(v)));
            Row("Inertie (s)", HudView.NumberField(bref.activationInertia, v => bref.activationInertia = Mathf.Max(0f, v)));

            Section("Connecteurs");
            foreach (var n in b.Nodes)
            {
                if (!(n.Def.IsPortIn || n.Def.IsPortOut || n.Def.IsAction)) continue;
                string type = n.Def.IsAction ? "Commande " + n.Def.Channel : GraphEditing.TypeLabel(NodeLibrary.PortType(n.Data));
                Note((n.Def.IsPortIn ? "⟵ " : "⟶ ") + NodeTitle(n) + " · " + type);
            }
            Note("⟶ Activation · Activation");
            Note("Pour ajouter une entrée ou une sortie : ouvrir le graphe interne et ajouter un nœud « Entrée du comportement » ou « Sortie du comportement ».");

            Section("Câbles");
            foreach (var l in sim.Brain.Links)
            {
                if (l.Source != b && l.Target != b) continue;
                var link = l;
                var btn = Small(CableSentence(l), () => { selectedLink = link.Data; selectedBlock = null; BuildInspector(); });
                btn.style.whiteSpace = WhiteSpace.Normal;
                btn.style.height = StyleKeyword.Auto;
                btn.style.minHeight = 22;
                btn.style.unityTextAlign = TextAnchor.MiddleLeft;
                btn.style.color = l.Error != null ? Warn : CableColor(KindOf(l));
                inspector.Add(btn);
            }

            Section("En ce moment");
            var why = Note("");
            why.style.color = HudView.TextColor;
            inspectorUpdaters.Add(() => { string w = WhyText(b); why.text = w.Length > 0 ? w : "Aucun câble actif ne le concerne."; });
        }

        string CableSentence(LinkRuntime l)
        {
            var d = l.Data;
            string sym = CableSymbol(KindOf(l)) ?? "→";
            string src = l.IsPerception ? d.sourceNode : sim.Brain.BlockName(d.source) + (l.SourceNode != null ? " · " + NodeTitle(l.SourceNode)
                : l.SourceState != null && d.sourceNode == StateRuntime.HighOut ? " · Élevé" : "");
            string tgt = l.IsMotor ? "Couche motrice · " + d.targetPort
                : sim.Brain.BlockName(d.target) + (l.TargetNode != null ? " · " + NodeTitle(l.TargetNode) : l.TargetsActivation ? " · Activation"
                : l.TargetState != null && d.type == "inhibit" ? (d.targetNode == StateRuntime.HighOut ? " · Élevé" : " · Valeur")
                : d.type == "excite" && l.Target != null ? " · pertinence" : "");
            return sym + "  " + src + "  →  " + tgt + (l.Error != null ? "  (erreur)" : "");
        }

        // ---------- Câble ----------

        void BuildLinkInspector(LinkData d)
        {
            var brain = sim.Brain;
            LinkRuntime lr = null;
            foreach (var l in brain.Links) if (l.Data == d) lr = l;
            if (lr == null) { selectedLink = null; BuildCompositionInspector(); return; }
            string kind = KindOf(lr);

            Title(KindLabel(kind));
            var sentence = Note(CableSentence(lr));
            sentence.style.color = HudView.TextColor;
            var ga = lr.Source != null ? GraphEditing.GroupOf(sim.BrainData, lr.Source.Instance) : null;
            var gb = lr.Target != null ? GraphEditing.GroupOf(sim.BrainData, lr.Target.Instance) : null;
            if (ga != null && gb != null && ga != gb) Note("Relie deux catégories : " + ga.name + " → " + gb.name + ".");
            ButtonRow(Small("← Composition", () => { selectedLink = null; BuildInspector(); }));

            switch (kind)
            {
                case "normal": Note("Transmet la valeur de la sortie à l'entrée. L'entrée l'utilise tant que l'intensité dépasse " + F(BrainRuntime.SignalOn) + " ; sinon elle reprend sa valeur interne. Plusieurs câbles : la plus forte intensité l'emporte."); break;
                case "motor": Note("Envoie cette commande à la couche motrice. Sans ce câble, l'action ne fait pas bouger le corps."); break;
                case "inhibit": Note("Tant que l'intensité de la source dépasse le seuil (plus le maintien), la sortie visée est bloquée. Rien n'est remplacé."); break;
                case "suppress": Note("Tant que l'intensité de la source dépasse le seuil (plus le maintien), sa valeur remplace celle de l'entrée visée. Le comportement continue de tourner avec cette valeur."); break;
                case "reset": Note("Quand l'intensité de la source franchit le seuil vers le haut, l'état interne du comportement visé est remis à zéro."); break;
                case "modulate": Note("Multiplie la cible par (1 + gain × source), sans la bloquer. Gain négatif : la source l'affaiblit."); break;
                case "excite":
                    Note(lr.TargetState != null
                        ? "Influence graduelle : gain × valeur de la source s'ajoute chaque seconde à l'état (multiplié par sa sensibilité). Gain négatif : le fait baisser. Ne bloque ni ne remplace rien."
                        : "Influence graduelle (activation) : gain × valeur de la source s'ajoute à la pertinence du comportement. Gain négatif : la diminue. Ne bloque ni ne remplace rien : ce n'est ni une inhibition ni une suppression.");
                    break;
            }
            if (kind == "motor" && lr.TargetResolver != null) Note("Cette commande est une proposition pour " + lr.TargetResolver.Name + ", qui décide si elle passe.");

            // Le type peut changer quand la prise d'arrivée accepte plusieurs mécanismes.
            var types = new List<string>();
            if (lr.TargetNode != null && lr.TargetNode.Def.IsPortIn && string.IsNullOrEmpty(d.targetPort)) { types.Add("normal"); types.Add("suppress"); }
            else if (lr.TargetState != null && (d.type == "excite" || d.type == "reset")) { types.Add("excite"); types.Add("reset"); }
            else if (!lr.IsCommand && lr.TargetNode == null && !lr.TargetsActivation && lr.Target != null) { types.Add("reset"); types.Add("modulate"); types.Add("inhibit"); types.Add("excite"); }
            else if (lr.TargetsActivation) { types.Add("inhibit"); types.Add("modulate"); }
            if (types.Count > 1 && types.Contains(d.type))
            {
                var labels = new List<string>();
                foreach (var t in types) labels.Add(t == "inhibit" && lr.TargetNode == null && !lr.TargetsActivation ? "Inhibition de tout le comportement" : KindLabel(t));
                Row("Type", HudView.Dropdown(labels, types.IndexOf(d.type), i =>
                {
                    if (i < 0) return;
                    d.type = types[i];
                    if (d.type == "modulate" && Mathf.Approximately(d.gain, 1f)) d.gain = -1f;
                    if ((d.type == "inhibit" || d.type == "suppress" || d.type == "reset") && d.threshold <= 0f) d.threshold = 0.15f;
                    sim.ApplyEdit(true);
                }));
            }

            if (kind == "modulate" || kind == "excite") Row("Gain", HudView.NumberField(d.gain, v => d.gain = v));
            if (kind == "inhibit" || kind == "suppress" || kind == "reset") Row("Seuil", HudView.NumberField(d.threshold, v => d.threshold = v));
            if (kind == "inhibit" || kind == "suppress") Row("Maintien (s)", HudView.NumberField(d.hold, v => d.hold = Mathf.Max(0f, v)));

            var state = Note("");
            inspectorUpdaters.Add(() =>
            {
                if (lr.Error != null) { state.text = "Erreur : " + lr.Error; state.style.color = Color.red; return; }
                state.text = (lr.Active ? "Actif" : "Au repos") + " · valeur " + F(lr.SourceValue) + " · intensité " + F(lr.SourceStrength);
                state.style.color = lr.Active ? CableColor(kind) : HudView.DimText;
            });
            Note("Identifiant dans la composition : " + d.id);

            ButtonRow(Small("Supprimer ce câble", () =>
            {
                GraphEditing.RemoveLink(sim.BrainData, d);
                selectedLink = null;
                Show("Câble supprimé.");
                sim.ApplyEdit(true);
            }));
        }
    }
}

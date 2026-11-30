using System.Collections.Generic;
using Creature.Brain;
using UnityEngine;
using UnityEngine.UIElements;

namespace Creature.UI
{
    /// <summary>
    /// Vue générale du cerveau : un bloc par comportement, des connecteurs typés et des câbles.
    /// Tout ce qui est dessiné vient des données du cerveau (BrainData.links, nœuds port_in / port_out / actions)
    /// et tout l'état affiché est lu dans le moteur (LinkRuntime, NodeRuntime, Proposals, Commands).
    /// Créer un câble passe par GraphEditing.AddCable, qui applique la même règle de compatibilité que le moteur.
    /// </summary>
    public sealed partial class GraphView
    {
        // ---------- Géométrie ----------
        const float BW = 224f;          // largeur d'un bloc
        const float BHead = 44f;        // bandeau (nom, catégorie, état, activation)
        const float BRow = 24f;         // hauteur d'une ligne de connecteur
        const float Grid = 8f;          // pas de la grille de routage
        // Bras de connexion des blocs du cerveau : chaque entrée et chaque sortie sort du bloc par un court bras
        // portant son point de contrôle. Sortie : bord → − (inhibition, carré) → prise ; entrée : prise → S (suppression, losange) → bord.
        const float Stub = 32f;         // longueur du bras (la prise est au bout)
        const float Gate = 16f;         // position du point de contrôle sur le bras (multiple de Grid : le câble y arrive à la verticale)

        // ---------- Couleurs ----------
        static readonly Color CNormal = new Color(0.76f, 0.79f, 0.85f);
        static readonly Color CInhibit = new Color(1f, 0.36f, 0.36f);
        static readonly Color CSuppress = new Color(0.66f, 0.53f, 1f);
        static readonly Color CReset = new Color(0.94f, 0.40f, 0.77f);
        static readonly Color CModulate = new Color(0.88f, 0.64f, 0.25f);
        static readonly Color CExcite = new Color(0.33f, 0.78f, 0.95f);
        static readonly Color CSensation = new Color(0.92f, 0.58f, 0.30f);
        static readonly Color CEmotion = new Color(0.86f, 0.48f, 0.78f);
        static readonly Color CResolver = new Color(0.55f, 0.64f, 0.86f);
        static readonly Color CPerception = new Color(0.42f, 0.47f, 0.54f);
        static readonly Color COrganSense = new Color(0.36f, 0.62f, 0.78f);
        static readonly Color COrganAction = new Color(0.45f, 0.72f, 0.42f);
        static readonly Color COk = new Color(0.30f, 0.85f, 0.50f);
        static readonly Color CBlock = new Color(0.12f, 0.13f, 0.17f, 0.98f);

        // ---------- Filtres d'affichage (gardés entre deux reconstructions) ----------
        static readonly string[] FilterKeys = { "normal", "motor", "inhibit", "suppress", "reset", "modulate", "excite", "perception" };
        static readonly string[] FilterLabels = { "Normales", "Commandes", "− Inhibition", "S Suppression", "↺ Reset", "~ Modulation", "↑ Activation", "Perceptions" };
        readonly HashSet<string> hiddenKinds = new HashSet<string>();
        bool showZones = true;

        string selectedBlock;   // bloc sélectionné dans la vue générale

        // Connecteur sélectionné (clic sur un rond de prise) : seuls ses câbles sont mis en évidence.
        bool sockSelected;
        string selSockBlock, selSockNode;
        GraphEditing.TargetKind selSockKind;
        bool selSockOut;
        Vector2 sockDownPos;

        bool SockActive => sockSelected && selectedLink == null && selectedBlock == selSockBlock;
        bool AnySelection => selectedBlock != null || selectedLink != null;

        bool IsSelectedSock(Sock s) => SockActive && s.Block.Id == selSockBlock && s.Node == selSockNode && s.IsOutput == selSockOut && (s.IsOutput || s.Kind == selSockKind);

        /// <summary>Clic sur une prise : met en évidence les seuls câbles branchés dessus (le bloc reste dans l'inspecteur).</summary>
        void SelectSocket(Sock s)
        {
            sockSelected = true;
            selSockBlock = s.Block.Id; selSockNode = s.Node; selSockKind = s.Kind; selSockOut = s.IsOutput;
            selectedLink = null;
            selectedBlock = s.Block.Id;
            showBank = false;
            int n = 0;
            foreach (var c in ovCables) if (OnSelectedSock(c)) n++;
            Show(n == 0 ? "Aucun câble sur ce connecteur." : n + (n > 1 ? " câbles branchés" : " câble branché") + " sur ce connecteur. Clic dans le vide : tout réafficher.");
            BuildInspector();
        }

        /// <summary>Ce câble est-il branché sur la prise sélectionnée ?</summary>
        bool OnSelectedSock(OvCable c)
        {
            if (selSockOut) return c.From.Id == selSockBlock && c.FromKey == selSockNode;
            if (c.To.Id != selSockBlock) return false;
            switch (selSockKind)
            {
                case GraphEditing.TargetKind.Reset: return c.ToHeader && c.Kind != "excite";
                case GraphEditing.TargetKind.Excite: return c.ToHeader && c.Kind == "excite";
                case GraphEditing.TargetKind.InhibitOutput: return !c.ToHeader && c.ToKey == selSockNode && c.Kind == "inhibit";
                case GraphEditing.TargetKind.SuppressInput: return !c.ToHeader && c.ToKey == selSockNode && c.ToSuppress;
                case GraphEditing.TargetKind.Input: return !c.ToHeader && c.ToKey == selSockNode && !c.ToSuppress && c.Kind != "inhibit";
                default: return !c.ToHeader && c.ToKey == selSockNode;
            }
        }

        // ---------- Modèle d'affichage ----------
        sealed class OvRow
        {
            public string Key;          // id du nœud, "@activation" ou "@sens"
            public string Label;
            public bool IsInput, IsOutput, IsSensor;
            public bool IsReading;      // entrée = lecture de capteur (nœud Perception) : alimentée par sa perception
            public bool IsInfo;
            public bool IsSection;      // titre de famille (Perceptions)
            public float H = BRow;      // hauteur de la ligne (multiple de 8 ; 24 ou 40 pour une ligne à prise)
            public VisualElement Gauge; // jauge ou pastille (couches)
            public Label Glyph;         // flèche orientée (directions, commande)
            public Label Rule;          // couche motrice : règle du canal         // ligne d'affichage seulement (proposition reçue par un sélecteur / combinateur)
            public LinkRuntime Link;    // pour une ligne d'information : le câble qui apporte la proposition
            public string Type;         // act, val, dir, cmd:canal
            public NodeRuntime Node;
            public Label Value;
            public VisualElement Band;
            public Label Text;
            public VisualElement ArmIn, ArmOut;  // bras : côté bloc / côté prise
            public Sock Ctl;                     // point de contrôle (− d'une sortie, S d'une entrée)
        }

        sealed class OvBlock
        {
            public string Id;           // instance, ou "organe.xxx" pour un organe
            public OrganDef Organ;      // bloc d'organe (sens ou action)
            public BehaviorRuntime B;
            public StateRuntime S;      // bloc d'état interne
            public ResolverRuntime R;   // sélecteur / combinateur
            public bool Inner => B != null || S != null || R != null;   // bloc du cerveau (pas un organe)
            public VisualElement Box;
            public Vector2 Pos;
            public readonly List<OvRow> Rows = new List<OvRow>();
            public float H { get { float h = BHead + 8f; foreach (var r in Rows) h += r.H; return h; } }
            /// <summary>Centre de la ligne i, mesuré depuis le haut du bloc.</summary>
            public float RowCenter(int i) { float y = BHead; for (int k = 0; k < i && k < Rows.Count; k++) y += Rows[k].H; return y + (i < Rows.Count ? Rows[i].H : BRow) * 0.5f; }
            public float RowY(int i) => Pos.y + RowCenter(i);
            public int IndexOf(string key) { for (int i = 0; i < Rows.Count; i++) if (Rows[i].Key == key) return i; return -1; }
        }

        sealed class Sock
        {
            public VisualElement El;
            public OvBlock Block;
            public string Node;                     // nœud (ou canal pour la couche motrice)
            public bool IsOutput;
            public GraphEditing.TargetKind Kind;    // pour une prise d'arrivée
            public Color Base;
            public Label Sym;
        }

        sealed class OvCable
        {
            public LinkRuntime L;       // null pour une lecture de perception
            public string Kind;         // normal, motor, inhibit, suppress, reset, modulate, perception
            public OvBlock From, To;
            public string FromKey, ToKey;
            public bool ToHeader, ToSuppress;
            public List<Vector2> Pts = new List<Vector2>();
            public VisualElement Marker;
            public Label MarkerText;
            public Label Tag;
            public NodeRuntime SenseNode;   // perception : un nœud qui lit ce signal
            public string Signal;
        }

        readonly List<OvBlock> ovBlocks = new List<OvBlock>();
        readonly Dictionary<string, OvBlock> ovById = new Dictionary<string, OvBlock>();
        readonly List<OvCable> ovCables = new List<OvCable>();
        readonly List<Sock> ovSocks = new List<Sock>();
        VisualElement cableLayer;
        VisualElement zoneLayer;
        Vector2 ovCanvasSize;

        // glisser un câble
        Sock dragSock;
        Vector2 dragPoint;
        Sock hoverSock;
        string hoverError;
        // glisser un bloc
        OvBlock dragBlock;
        Vector2 dragBlockStart, dragPointerStart;
        bool dragBlockMoved;

        static Color CableColor(string kind)
        {
            switch (kind)
            {
                case "inhibit": return CInhibit;
                case "suppress": return CSuppress;
                case "reset": return CReset;
                case "modulate": return CModulate;
                case "excite": return CExcite;
                case "perception": return CPerception;
            }
            return CNormal;
        }

        static string CableSymbol(string kind)
        {
            switch (kind)
            {
                case "inhibit": return "−";
                case "suppress": return "S";
                case "reset": return "↺";
                case "modulate": return "~";
                case "excite": return "↑";
            }
            return null;
        }

        static string KindLabel(string kind)
        {
            switch (kind)
            {
                case "normal": return "Connexion normale";
                case "motor": return "Commande";
                case "excite": return "Activation / influence";
                case "inhibit": return "Inhibition";
                case "suppress": return "Suppression";
                case "reset": return "Reset";
                case "modulate": return "Modulation";
                case "perception": return "Lecture de perception";
            }
            return kind;
        }

        static string KindOf(LinkRuntime l) => l.IsCommand ? "motor" : l.Data.type ?? "";

        /// <summary>Hauteur (dans le bandeau) d'une prise d'arrivée sans connecteur précis : reset en haut, activation ↑ en dessous.</summary>
        static float HeaderY(string kind) => kind == "excite" ? 31f : 15f;

        // ---------- Construction ----------

        void BuildOverview()
        {
            hint.text = "Tirer depuis une prise de sortie (à droite d'un bloc) et relâcher sur une prise compatible : " +
                        "rond = connexion normale ; carré − posé sur le bras d'une sortie (à droite) = inhibition (cette sortie n'est plus transmise) ; " +
                        "losange S posé sur le bras d'une entrée (à gauche) = suppression (la valeur reçue remplace celle de l'entrée) ; " +
                        "↺ du bandeau = reset, ↑ du bandeau = influence d'activation (graduelle). Glisser un bloc par son bandeau. Clic sur un câble ou un bloc : inspecteur. " +
                        "« + Bloc » : comportements, états internes, sélecteurs et combinateurs. Les catégories n'imposent aucune priorité.";
            ovBlocks.Clear(); ovById.Clear(); ovCables.Clear(); ovSocks.Clear();
            dragSock = null; hoverSock = null; dragBlock = null;
            var brain = sim.Brain;

            zoneLayer = new VisualElement { pickingMode = PickingMode.Ignore };
            zoneLayer.style.position = Position.Absolute;
            zoneLayer.style.left = 0; zoneLayer.style.top = 0; zoneLayer.style.right = 0; zoneLayer.style.bottom = 0;
            lineLayer.Add(zoneLayer);
            cableLayer = new VisualElement { pickingMode = PickingMode.Ignore };
            cableLayer.style.position = Position.Absolute;
            cableLayer.style.left = 0; cableLayer.style.top = 0; cableLayer.style.right = 0; cableLayer.style.bottom = 0;
            cableLayer.generateVisualContent += DrawCables;
            wireLayer.Add(cableLayer);

            // Blocs : organes des sens, comportements, états, sélecteurs, organes d'action
            var signals = new SortedSet<string>(System.StringComparer.Ordinal);
            foreach (var b in brain.Behaviors)
                foreach (var n in b.Nodes)
                    if (n.Def.Type == "sense" && !string.IsNullOrEmpty(n.Data.signal)) signals.Add(n.Data.signal);
            foreach (var l in brain.Links) if (l.IsPerception) signals.Add(l.Data.sourceNode);
            var organSignals = new Dictionary<string, List<string>>();
            foreach (var sg in signals)
            {
                var org = OrganLibrary.OfSignal(sg);
                if (org == null || org.IsSensation) continue;   // sensation : lue sur son bloc d'état
                if (!organSignals.TryGetValue(org.Id, out var list)) organSignals[org.Id] = list = new List<string>();
                list.Add(sg);
            }
            var actionOrgans = new List<OvBlock>();
            foreach (var org in OrganLibrary.Physical)
            {
                if (!OrganLibrary.Has(sim.BrainData, org.Id)) continue;
                var ob = new OvBlock { Id = org.BlockId, Organ = org };
                organSignals.TryGetValue(org.Id, out var used);
                if (org.Family == OrganFamily.Action)
                {
                    foreach (var chName in org.Channels)
                    {
                        var ch = ChannelDef.Get(chName);
                        ob.Rows.Add(new OvRow { Key = ch.Name, Label = ch.Label, IsInput = true, Type = "cmd:" + ch.Name, H = MotorRowH });
                    }
                    if (used != null) FillSignalRows(ob, brain, used);
                    actionOrgans.Add(ob);
                    continue;
                }
                if (used != null) FillSignalRows(ob, brain, used);
                else ob.Rows.Add(new OvRow { Key = "@info:vide", Label = "aucune lecture", IsInfo = true });
                AddOvBlock(ob);
            }

            foreach (var b in brain.Behaviors)
            {
                var ob = new OvBlock { Id = b.Instance, B = b };
                bool senses = false;
                foreach (var n in b.Nodes) if (n.Def.Type == "sense") senses = true;
                var ins = new List<NodeRuntime>();
                var outs = new List<NodeRuntime>();
                foreach (var n in b.Nodes)
                {
                    if (n.Def.IsPortIn) ins.Add(n);
                    else if (n.Def.IsAction || n.Def.IsPortOut) outs.Add(n);
                }
                ins.Sort((x, y) => x.Data.y.CompareTo(y.Data.y));
                outs.Sort((x, y) => x.Data.y.CompareTo(y.Data.y));
                if (senses || ins.Count > 0) ob.Rows.Add(new OvRow { Key = "@section:in", Label = "Entrées", IsSection = true, H = 16f });
                // chaque lecture de capteur est une entrée du comportement (une suppression peut la remplacer)
                var reads = new List<NodeRuntime>();
                foreach (var n in b.Nodes) if (n.Def.Type == "sense") reads.Add(n);
                reads.Sort((x, y) => x.Data.y.CompareTo(y.Data.y));
                foreach (var n in reads)
                    ob.Rows.Add(new OvRow { Key = n.Id, Label = NodeTitle(n), IsInput = true, IsReading = true, Node = n, Type = GraphEditing.SenseType(n.Data.signal) });
                foreach (var n in ins) ob.Rows.Add(new OvRow { Key = n.Id, Label = NodeTitle(n), IsInput = true, Node = n, Type = NodeLibrary.PortType(n.Data) });
                ob.Rows.Add(new OvRow { Key = "@section:out", Label = "Sorties", IsSection = true, H = 16f });
                foreach (var n in outs)
                    ob.Rows.Add(new OvRow { Key = n.Id, Label = NodeTitle(n), IsOutput = true, Node = n, Type = n.Def.IsAction ? "cmd:" + n.Def.Channel : NodeLibrary.PortType(n.Data) });
                ob.Rows.Add(new OvRow { Key = BrainRuntime.ActivationNode, Label = "Activation", IsOutput = true, Type = "act" });
                AddOvBlock(ob);
            }

            // États internes : sensations et émotions
            foreach (var st in brain.States)
            {
                var ob = new OvBlock { Id = st.Id, S = st };
                ob.Rows.Add(new OvRow { Key = StateRuntime.ValueOut, Label = "Valeur", IsOutput = true, Type = "val" });
                ob.Rows.Add(new OvRow { Key = StateRuntime.HighOut, Label = "Élevé", IsOutput = true, Type = "act" });
                AddOvBlock(ob);
            }
            // Sélecteurs et combinateurs : une entrée de propositions, une ligne par proposition câblée, une sortie
            foreach (var rs in brain.Resolvers)
            {
                var ob = new OvBlock { Id = rs.Id, R = rs };
                string t = "cmd:" + rs.Data.channel;
                ob.Rows.Add(new OvRow { Key = GraphEditing.ResolverIn, Label = "Propositions", IsInput = true, Type = t });
                foreach (var l in brain.Links)
                    if (l.IsCommand && l.TargetResolver == rs)
                        ob.Rows.Add(new OvRow { Key = "@info:" + l.Data.id, Label = brain.BlockName(l.Data.source), IsInfo = true, Link = l });
                ob.Rows.Add(new OvRow { Key = GraphEditing.ResolverOut, Label = rs.IsSelector ? "Choix" : "Résultat", IsOutput = true, Type = t });
                AddOvBlock(ob);
            }

            foreach (var ob in actionOrgans) AddOvBlock(ob);

            PlaceBlocks();
            foreach (var ob in ovBlocks) BuildBlockElement(ob);

            // Câbles du cerveau
            foreach (var l in brain.Links)
            {
                var c = CableFor(l);
                if (c != null) ovCables.Add(c);
            }
            // Lectures de perception (déduites des nœuds Perception internes)
            foreach (var b in brain.Behaviors)
            {
                foreach (var n in b.Nodes)
                {
                    if (n.Def.Type != "sense" || string.IsNullOrEmpty(n.Data.signal)) continue;
                    var from = SignalBlock(n.Data.signal);
                    if (from == null) continue;   // organe absent : la lecture donne 0 (ligne grisée dans le bloc)
                    ovCables.Add(new OvCable { Kind = "perception", From = from, FromKey = SignalKey(from, n.Data.signal), To = ovById[b.Instance], ToKey = n.Id, SenseNode = n, Signal = n.Data.signal });
                }
            }
            foreach (var c in ovCables) BuildCableDecor(c);

            RerouteAll();
            DrawZones();
            updaters.Add(UpdateOverview);
        }

        /// <summary>Bloc qui publie ce signal : l'organe (Vue, Toucher, Se déplacer...) ou le bloc de la sensation. null : organe absent.</summary>
        OvBlock SignalBlock(string signal)
        {
            var org = OrganLibrary.OfSignal(signal);
            if (org == null) return null;
            if (org.IsSensation)
            {
                foreach (var ob in ovBlocks) if (ob.S != null && ob.S.BoundToBody && ob.S.Data.kind == org.StateKind) return ob;
                return null;
            }
            return ovById.TryGetValue(org.BlockId, out var b) ? b : null;
        }

        /// <summary>Ligne du bloc qui publie le signal (une sensation le publie sur sa sortie Valeur).</summary>
        static string SignalKey(OvBlock ob, string signal) => ob.S != null ? StateRuntime.ValueOut : signal;

        /// <summary>Bloc d'organe qui exécute ce canal (null : organe absent).</summary>
        OvBlock ChannelBlock(string channel)
        {
            var org = OrganLibrary.OfChannel(channel);
            return org != null && ovById.TryGetValue(org.BlockId, out var b) ? b : null;
        }

        void AddOvBlock(OvBlock ob)
        {
            ovBlocks.Add(ob);
            ovById[ob.Id] = ob;
        }

        /// <summary>Positions enregistrées, sinon une disposition par défaut : perceptions à gauche, couche motrice à droite.</summary>
        void PlaceBlocks()
        {
            var data = sim.BrainData;
            var behaviors = new List<OvBlock>();
            foreach (var ob in ovBlocks) if (ob.B != null) behaviors.Add(ob);
            // par défaut : rangés par catégorie, deux colonnes
            behaviors.Sort((a, b) => GroupIndex(a.Id).CompareTo(GroupIndex(b.Id)));
            float colY0 = 48f, colY1 = 48f;
            int k = 0;
            foreach (var ob in behaviors)
            {
                var saved = GraphEditing.FindLayout(data, ob.Id);
                if (saved != null) { ob.Pos = new Vector2(saved.x, saved.y); continue; }
                bool left = k++ % 2 == 0;
                ob.Pos = new Vector2(left ? 320f : 672f, left ? colY0 : colY1);
                if (left) colY0 += Snap(ob.H + 56f); else colY1 += Snap(ob.H + 56f);
            }
            float maxRight = 0f, maxBottom = 0f;
            foreach (var ob in behaviors) { maxRight = Mathf.Max(maxRight, ob.Pos.x + BW); maxBottom = Mathf.Max(maxBottom, ob.Pos.y + ob.H); }
            // organes des sens à gauche, puis les sensations et autres états internes en dessous
            float sy = 64f, ry = 48f;
            foreach (var ob in ovBlocks)
            {
                if (ob.Organ == null || ob.Organ.Family != OrganFamily.Sense) continue;
                var saved = GraphEditing.FindLayout(data, ob.Id);
                if (saved != null) { ob.Pos = new Vector2(saved.x, saved.y); continue; }
                ob.Pos = new Vector2(24f, sy);
                sy += Snap(ob.H + 48f);
            }
            float rx = Snap(Mathf.Max(maxRight, 832f) + 96f);
            bool anyResolver = false;
            foreach (var ob in ovBlocks)
            {
                if (ob.S == null && ob.R == null) continue;
                var saved = GraphEditing.FindLayout(data, ob.Id);
                if (ob.R != null) anyResolver = true;
                if (saved != null) { ob.Pos = new Vector2(saved.x, saved.y); continue; }
                if (ob.S != null) { ob.Pos = new Vector2(24f, sy); sy += Snap(ob.H + 40f); }
                else { ob.Pos = new Vector2(rx, ry); ry += Snap(ob.H + 48f); }
            }
            // organes d'action à droite
            float ax = Snap(Mathf.Max(maxRight, 832f) + 128f + (anyResolver ? BW + 96f : 0f)), ay = 64f;
            foreach (var ob in ovBlocks)
            {
                if (ob.Organ == null || ob.Organ.Family != OrganFamily.Action) continue;
                var saved = GraphEditing.FindLayout(data, ob.Id);
                if (saved != null) { ob.Pos = new Vector2(saved.x, saved.y); continue; }
                ob.Pos = new Vector2(ax, ay);
                ay += Snap(ob.H + 48f);
            }
            foreach (var ob in ovBlocks) ob.Pos = new Vector2(Snap(ob.Pos.x), Snap(ob.Pos.y));
            UpdateCanvasExtent();
        }

        void UpdateCanvasExtent()
        {
            float w = 0f, h = 0f;
            foreach (var ob in ovBlocks) { w = Mathf.Max(w, ob.Pos.x + BW); h = Mathf.Max(h, ob.Pos.y + ob.H); }
            ovCanvasSize = new Vector2(Mathf.Max(1200f, w + 200f), Mathf.Max(800f, h + 160f));
            SetCanvasSize(ovCanvasSize.x, ovCanvasSize.y);
        }

        static float Snap(float v) => Mathf.Round(v / Grid) * Grid;

        int GroupIndex(string instance)
        {
            var gs = sim.BrainData.groups;
            if (gs != null)
                for (int i = 0; i < gs.Length; i++)
                    if (gs[i] != null && gs[i].members != null && System.Array.IndexOf(gs[i].members, instance) >= 0) return i;
            return 999;
        }

        GroupData GroupOf(string instance) => GraphEditing.GroupOf(sim.BrainData, instance);

        static Color GroupColor(GroupData g) => g != null ? Simulation.Visuals.Hex(g.color, HudView.Accent) : new Color(0.5f, 0.53f, 0.6f);

        // ---------- Éléments d'un bloc ----------

        static VisualElement Abs(VisualElement parent, float x, float y, float w, float h)
        {
            var e = new VisualElement();
            e.style.position = Position.Absolute;
            e.style.left = x; e.style.top = y; e.style.width = w; e.style.height = h;
            parent?.Add(e);
            return e;
        }

        static Label AbsText(VisualElement parent, string t, float x, float y, float w, float h, int size, bool bold, Color c, TextAnchor anchor = TextAnchor.MiddleLeft)
        {
            var l = HudView.Text(t, size, bold, c);
            l.pickingMode = PickingMode.Ignore;
            l.style.position = Position.Absolute;
            l.style.left = x; l.style.top = y; l.style.width = w; l.style.height = h;
            l.style.marginTop = l.style.marginBottom = l.style.marginLeft = l.style.marginRight = 0;
            l.style.paddingTop = l.style.paddingBottom = l.style.paddingLeft = l.style.paddingRight = 0;
            l.style.unityTextAlign = anchor;
            l.style.overflow = Overflow.Hidden;
            l.style.whiteSpace = WhiteSpace.NoWrap;
            parent.Add(l);
            return l;
        }

        static void Border(VisualElement e, float w, Color c)
        {
            e.style.borderTopWidth = e.style.borderBottomWidth = e.style.borderLeftWidth = e.style.borderRightWidth = w;
            SetBorder(e, c);
        }

        void BuildBlockElement(OvBlock ob)
        {
            var box = Abs(nodeLayer, ob.Pos.x, ob.Pos.y, BW, ob.H);
            box.style.backgroundColor = CBlock;
            HudView.Radius(box, 7);
            Border(box, 1f, Off);
            box.pickingMode = PickingMode.Position;
            ob.Box = box;
            const float o = 1f; // les positions absolues partent de l'intérieur de la bordure

            var group = ob.B != null ? GroupOf(ob.Id) : null;
            var gcol = ob.B != null ? GroupColor(group)
                : ob.S != null ? (ob.S.Def != null && ob.S.Def.Family == StateFamily.Sensation ? CSensation : CEmotion)
                : ob.R != null ? CResolver
                : ob.Organ != null && ob.Organ.Family == OrganFamily.Action ? COrganAction : COrganSense;
            var head = Abs(box, 0f, 0f, BW - 2f, BHead - 2f);
            head.style.backgroundColor = new Color(gcol.r * 0.28f, gcol.g * 0.28f, gcol.b * 0.28f, 1f);
            head.style.borderTopLeftRadius = head.style.borderTopRightRadius = 6;
            string title = ob.Inner ? sim.Brain.BlockName(ob.Id) : ob.Organ != null ? ob.Organ.Label : sim.Brain.BlockName(ob.Id);
            string sub = ob.B != null ? (group != null ? group.name : "Sans catégorie")
                : ob.S != null ? (ob.S.Def != null ? StateLibrary.FamilyLabel(ob.S.Def.Family) : "État interne") + (ob.S.BoundToBody ? " · corps" : "")
                : ob.R != null ? ResolverModes.Label(ob.R.Data.kind, ob.R.Data.mode)
                : ob.Organ != null ? (ob.Organ.Family == OrganFamily.Sense ? "sens" : "action") + (ob.Organ.Part != null ? " · " + ob.Organ.Part : "")
                : "";
            AbsText(box, title, 16f, 3f, BW - 24f, 16f, 12, true, HudView.TextColor);
            var subL = AbsText(box, sub, 16f, 20f, ob.B != null ? 110f : 130f, 14f, 10, false, ob.Inner ? gcol : HudView.DimText);
            subL.style.color = ob.Inner ? Color.Lerp(gcol, Color.white, 0.35f) : HudView.DimText;

            Label stateL = null; VisualElement bar = null, pbar = null; Label actL = null;
            if (ob.Inner)
            {
                stateL = AbsText(box, "", BW - (ob.B != null ? 98f : 78f), 20f, ob.B != null ? 88f : 68f, 14f, 10, true, HudView.DimText, TextAnchor.MiddleRight);
                Abs(box, 8f, 37f, BW - 52f, 3f).style.backgroundColor = new Color(0.25f, 0.27f, 0.32f);
                bar = Abs(box, 8f, 37f, 0f, 3f);
                actL = AbsText(box, "", BW - 46f, 32f, 38f, 12f, 9, false, HudView.DimText, TextAnchor.MiddleRight);
                if (ob.B != null)
                {
                    pbar = Abs(box, 8f, 40f, 0f, 2f);   // pertinence (si des câbles ↑ le visent)
                    pbar.style.backgroundColor = CExcite;
                }
                string what = ob.B != null ? "l'état interne de ce comportement" : ob.S != null ? "cet état à sa valeur initiale" : "la mémoire de ce bloc (choix en cours, inertie)";
                AddSocket(ob, null, new Vector2(0f, HeaderY("reset")), "↺", CReset, false, GraphEditing.TargetKind.Reset, 14f, true,
                          "Reset : une intensité qui franchit le seuil remet " + what + " à zéro");
                if (ob.B != null || ob.S != null)
                    AddSocket(ob, null, new Vector2(0f, HeaderY("excite")), "↑", CExcite, false, GraphEditing.TargetKind.Excite, 13f, false,
                              ob.B != null ? "Activation (graduelle) : la valeur reçue × gain s'ajoute à la pertinence de ce comportement. Ne bloque rien."
                                           : "Influence : la valeur reçue × gain s'ajoute chaque seconde à cet état (gain négatif : le fait baisser).");
            }

            for (int i = 0; i < ob.Rows.Count; i++)
            {
                var r = ob.Rows[i];
                float cy = ob.RowCenter(i) - o;
                r.Band = Abs(box, 0f, cy - r.H * 0.5f + 1f, BW - 2f, r.H - 2f);
                r.Band.pickingMode = PickingMode.Ignore;
                if (r.IsSection)
                {
                    var t = AbsText(box, r.Label.ToUpperInvariant(), 12f, cy - 6f, BW - 24f, 12f, 8, true, HudView.DimText);
                    t.style.letterSpacing = 0.6f;
                    var line = Abs(box, 12f, cy + 6f, BW - 26f, 1f);
                    line.style.backgroundColor = new Color(0.26f, 0.28f, 0.33f);
                    continue;
                }
                if (ob.Organ != null && r.IsInfo)
                {
                    r.Text = AbsText(box, r.Label, 14f, cy - 7f, BW - 28f, 14f, 10, false, HudView.DimText);
                    continue;
                }
                if (ob.Organ != null) { if (r.IsInput) BuildMotorRow(ob, r, cy, o); else BuildSignalRow(ob, r, cy, o); continue; }
                if (r.IsSensor)
                {
                    int count = 0;
                    var list = new List<string>();
                    foreach (var n in ob.B.Nodes) if (n.Def.Type == "sense") { count++; list.Add(n.Data.signal); }
                    r.Text = AbsText(box, "Capteurs", 14f, cy - 8f, 100f, 16f, 10, false, HudView.DimText);
                    r.Value = AbsText(box, count + (count > 1 ? " lectures" : " lecture"), BW - 100f, cy - 8f, 88f, 16f, 10, false, HudView.DimText, TextAnchor.MiddleRight);
                    var dot = Abs(box, -4f - o, cy - 4f, 8f, 8f);
                    HudView.Radius(dot, 4); Border(dot, 1.2f, CPerception); dot.style.backgroundColor = CBlock;
                    dot.tooltip = "Lit : " + string.Join(", ", list) + ". Les perceptions se règlent dans le graphe interne.";
                    continue;
                }
                if (r.IsInfo)
                {
                    r.Text = AbsText(box, "· " + r.Label, 22f, cy - 8f, BW - 112f, 16f, 10, false, HudView.DimText);
                    r.Value = AbsText(box, "", BW - 96f, cy - 8f, 84f, 16f, 10, false, HudView.DimText, TextAnchor.MiddleRight);
                    continue;
                }
                if (r.IsOutput)
                {
                    r.Text = AbsText(box, r.Label, 14f, cy - 7f, BW - 100f, 14f, 10, false, HudView.TextColor);
                    r.Value = AbsText(box, "", BW - 90f, cy - 7f, 76f, 14f, 9, false, HudView.DimText, TextAnchor.MiddleRight);
                    if (ob.Inner)
                    {
                        // bord → − → prise : l'inhibition se pose SUR la sortie, entre le bloc et sa prise
                        r.ArmIn = Arm(box, BW, BW + Gate, cy + o);
                        r.ArmOut = Arm(box, BW + Gate, BW + Stub, cy + o);
                        r.Ctl = AddSocket(ob, r.Key, new Vector2(BW + Gate, cy + o), "−", CInhibit, false, GraphEditing.TargetKind.InhibitOutput, 12f, true,
                                  "Inhibition de la sortie « " + r.Label + " » : tant qu'elle est active, cette sortie n'est plus transmise " +
                                  "(le comportement continue de tourner). Le câble d'inhibition arrive ici par le haut ou le bas.");
                    }
                    AddSocket(ob, r.Key, new Vector2(ob.Inner ? BW + Stub : BW, cy + o), null, CNormal, true, default, 11f, false,
                              "Sortie « " + r.Label + " » (" + GraphEditing.TypeLabel(r.Type) + ") : tirer vers une prise compatible");
                }
                else if (r.IsInput)
                {
                    bool motor = ob.Id == BrainRuntime.MotorId;
                    bool cmdIn = motor || ob.R != null;
                    r.Text = AbsText(box, r.Label, 14f, cy - 7f, BW - 98f, 14f, 10, false, HudView.TextColor);
                    r.Value = AbsText(box, "", BW - 96f, cy - 7f, 84f, 14f, 9, false, HudView.DimText, TextAnchor.MiddleRight);
                    float sx = ob.Inner ? -Stub : 0f;
                    if (ob.Inner)
                    {
                        // prise → S → bord : la suppression se pose SUR l'entrée, entre sa prise et le bloc
                        r.ArmOut = Arm(box, -Stub, cmdIn ? 0f : -Gate, cy + o);
                        if (!cmdIn) r.ArmIn = Arm(box, -Gate, 0f, cy + o);
                    }
                    AddSocket(ob, r.Key, new Vector2(sx, cy + o), null, CNormal, false,
                              motor ? GraphEditing.TargetKind.Motor : ob.R != null ? GraphEditing.TargetKind.Proposal : GraphEditing.TargetKind.Input, 11f, false,
                              r.IsReading ? "Lecture de capteur « " + r.Label + " » (" + GraphEditing.TypeLabel(r.Type) + ") : reçoit la perception " + r.Node.Data.signal +
                                            ". Pour remplacer sa valeur, brancher une suppression sur le losange S."
                              : (motor ? "Canal « " : ob.R != null ? "Propositions à résoudre « " : "Entrée « ") + r.Label + " » (" + GraphEditing.TypeLabel(r.Type) + ")");
                    if (!cmdIn)
                        r.Ctl = AddSocket(ob, r.Key, new Vector2(-Gate, cy + o), "S", CSuppress, false, GraphEditing.TargetKind.SuppressInput, 11f, true,
                                  "Suppression de l'entrée « " + r.Label + " » : tant qu'elle est active, la valeur apportée ici REMPLACE celle que l'entrée recevait. " +
                                  "Le comportement continue de tourner avec cette nouvelle valeur. Le câble de suppression arrive ici par le haut ou le bas.");
                }
            }

            // sélection et déplacement par le bandeau
            box.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 0) return;
                e.StopPropagation();
                sockSelected = false;
                selectedBlock = ob.Id;
                showBank = false;
                selectedLink = null;
                BuildInspector();
                if (box.WorldToLocal(e.position).y > BHead) return;
                dragBlock = ob;
                dragBlockStart = ob.Pos;
                dragPointerStart = e.position;
                dragBlockMoved = false;
                box.CapturePointer(e.pointerId);
            });
            box.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (dragBlock != ob || !box.HasPointerCapture(e.pointerId)) return;
                var d = (Vector2)e.position - dragPointerStart;
                if (!dragBlockMoved && d.magnitude < 4f) return;
                dragBlockMoved = true;
                var np = new Vector2(Mathf.Max(ob.Inner ? 8f + Stub : 8f, Snap(dragBlockStart.x + d.x)), Mathf.Max(8f, Snap(dragBlockStart.y + d.y)));
                if (np == ob.Pos) return;
                ob.Pos = np;
                box.style.left = np.x; box.style.top = np.y;
                RerouteOf(ob);
                DrawZones();
            });
            box.RegisterCallback<PointerUpEvent>(e =>
            {
                if (dragBlock != ob) return;
                if (box.HasPointerCapture(e.pointerId)) box.ReleasePointer(e.pointerId);
                dragBlock = null;
                if (!dragBlockMoved) return;
                GraphEditing.SetLayout(sim.BrainData, ob.Id, ob.Pos.x, ob.Pos.y);
                UpdateCanvasExtent();
                RerouteAll();
                DrawZones();
            });

            if (ob.B != null)
            {
                var beh = ob.B;
                box.tooltip = "Barre : intensité de ses propositions. Barre fine bleue (si des câbles ↑ le visent) : pertinence, son niveau d'activation.";
                updaters.Add(() =>
                {
                    var st = StateOf(beh);
                    stateL.text = st.text;
                    stateL.style.color = st.color;
                    bar.style.width = (BW - 52f) * Mathf.Clamp01(beh.RawActivation);
                    bar.style.backgroundColor = st.color;
                    pbar.style.width = beh.Influenced ? (BW - 52f) * Mathf.Clamp01(beh.Pertinence) : 0f;
                    actL.text = beh.Influenced ? "P " + F(beh.Pertinence) : F(beh.RawActivation);
                    actL.style.color = beh.Influenced ? CExcite : HudView.DimText;
                    SetBorder(box, ob.Id == selectedBlock ? Selected : beh.State == BehaviorState.Contributing ? Color.Lerp(Off, COk, 0.6f) : Off);
                    box.style.opacity = beh.Enabled ? 1f : 0.5f;
                });
            }
            else if (ob.S != null)
            {
                var st = ob.S;
                updaters.Add(() =>
                {
                    float range = Mathf.Max(1e-4f, st.Data.max - st.Data.min);
                    float k = Mathf.Clamp01((st.Value - st.Data.min) / range);
                    bar.style.width = (BW - 52f) * k;
                    bar.style.backgroundColor = st.High ? Color.Lerp(gcol, Color.white, 0.3f) : gcol;
                    actL.text = Mathf.RoundToInt(st.Value * 100f) + "/100";
                    float tr = st.Var != null ? st.Var.Trend : 0f;
                    stateL.text = tr > 0.002f ? "monte ↗" : tr < -0.002f ? "descend ↘" : "stable";
                    if (sim.Brain.Time - st.LastReset < 0.6f) stateL.text = "reset ↺";
                    stateL.style.color = Mathf.Abs(tr) > 0.002f ? HudView.TextColor : HudView.DimText;
                    SetBorder(box, ob.Id == selectedBlock ? Selected : Off);
                });
            }
            else if (ob.R != null)
            {
                var rs = ob.R;
                updaters.Add(() =>
                {
                    int n = 0, kept = 0;
                    foreach (var p in rs.Inputs) { n++; if (!p.Rejected) kept++; }
                    bool out_ = rs.Output != null && rs.Blocked == BlockState.None;
                    bar.style.width = (BW - 52f) * (rs.Output != null ? Mathf.Clamp01(rs.Output.Weight) : 0f);
                    bar.style.backgroundColor = out_ ? COk : CInhibit;
                    actL.text = rs.Output != null ? F(rs.Output.Weight) : "";
                    stateL.text = rs.Error != null ? "erreur" : rs.Blocked != BlockState.None ? "Inhibé" : n == 0 ? "aucune" : kept + "/" + n + " retenue" + (kept > 1 ? "s" : "");
                    stateL.style.color = rs.Error != null || rs.Blocked != BlockState.None ? CInhibit : n > 0 ? HudView.TextColor : HudView.DimText;
                    SetBorder(box, ob.Id == selectedBlock ? Selected : out_ ? Color.Lerp(Off, COk, 0.6f) : Off);
                });
            }
            else
                updaters.Add(() => SetBorder(box, ob.Id == selectedBlock ? Selected : Off));
        }

        /// <summary>Bras d'un connecteur (trait horizontal de x0 à x1, mesurés depuis le bord gauche du bloc).</summary>
        static VisualElement Arm(VisualElement box, float x0, float x1, float y)
        {
            var e = Abs(box, x0 - 1f, y - 1.75f, x1 - x0, 1.5f);
            e.pickingMode = PickingMode.Ignore;
            e.style.backgroundColor = ArmColor;
            return e;
        }

        static readonly Color ArmColor = new Color(0.55f, 0.58f, 0.65f, 0.8f);

        /// <summary>
        /// État visible du bras d'un connecteur. Sortie inhibée : carré − plein, bras coupé après lui (rien n'est transmis).
        /// Entrée supprimée : losange S plein, le bras qui entre dans le bloc prend la couleur de la suppression
        /// (la valeur de remplacement), celui qui vient de la prise s'efface (la valeur d'origine n'entre plus).
        /// </summary>
        static void UpdateArm(OvRow r, bool on, bool blocked)
        {
            var col = r.IsInput ? CSuppress : CInhibit;
            if (r.Ctl != null)
            {
                r.Ctl.El.style.backgroundColor = on ? col : CBlock;
                if (r.Ctl.Sym != null) r.Ctl.Sym.style.color = on ? CBlock : col;
            }
            if (r.IsOutput)
            {
                if (r.ArmIn != null) r.ArmIn.style.backgroundColor = on && blocked ? col : ArmColor;
                if (r.ArmOut != null) r.ArmOut.style.opacity = on ? 0.15f : 1f;
            }
            else
            {
                if (r.ArmIn != null) r.ArmIn.style.backgroundColor = on ? col : ArmColor;
                if (r.ArmOut != null) r.ArmOut.style.opacity = on ? 0.25f : 1f;
            }
        }

        Sock AddSocket(OvBlock ob, string node, Vector2 center, string symbol, Color c, bool output, GraphEditing.TargetKind kind, float size, bool square, string tip)
        {
            // formes : rond = données, carré − = inhibition (sur une sortie), losange S = suppression (sur une entrée)
            bool gate = symbol == "−" && kind == GraphEditing.TargetKind.InhibitOutput;
            bool diamond = symbol == "S";
            var el = Abs(ob.Box, center.x - 1f - size / 2f, center.y - 1f - size / 2f, size, size);
            HudView.Radius(el, gate || diamond ? 2f : size / 2f);
            Border(el, 1.5f, c);
            el.style.backgroundColor = CBlock;
            el.pickingMode = PickingMode.Position;
            el.tooltip = tip;
            if (diamond) el.style.rotate = new Rotate(new Angle(45f, AngleUnit.Degree));
            Label sym = null;
            if (symbol != null)
            {
                if (diamond)
                {
                    // le texte ne tourne pas avec le losange : il est posé par-dessus, dans le bloc
                    sym = AbsText(ob.Box, symbol, center.x - 1f - size / 2f, center.y - 1f - size / 2f, size, size, 9, true, c, TextAnchor.MiddleCenter);
                }
                else
                {
                    sym = AbsText(el, symbol, -2f, -2f, size, size, 11, true, c, TextAnchor.MiddleCenter);
                    sym.style.left = -1.5f; sym.style.top = -1.5f;
                }
            }
            var s = new Sock { El = el, Block = ob, Node = node, IsOutput = output, Kind = kind, Base = c, Sym = sym };
            el.userData = s;
            ovSocks.Add(s);
            if (!output)
                el.RegisterCallback<PointerDownEvent>(e =>
                {
                    if (e.button != 0) return;
                    e.StopPropagation();
                    SelectSocket(s);
                });
            if (output)
            {
                el.RegisterCallback<PointerDownEvent>(e =>
                {
                    if (e.button != 0) return;
                    e.StopPropagation();
                    sockDownPos = e.position;
                    dragSock = s;
                    dragPoint = canvas.WorldToLocal(e.position);
                    hoverSock = null;
                    el.CapturePointer(e.pointerId);
                    HighlightTargets();
                    Show("Relâche sur une prise verte. Source : " + EndpointName(ob, node) + " (" + GraphEditing.TypeLabel(RowType(ob, node)) + ").");
                });
                el.RegisterCallback<PointerMoveEvent>(e =>
                {
                    if (dragSock != s || !el.HasPointerCapture(e.pointerId)) return;
                    dragPoint = canvas.WorldToLocal(e.position);
                    var picked = el.panel.Pick(e.position);
                    Sock target = null;
                    for (var p = picked; p != null; p = p.parent)
                        if (p.userData is Sock ts && !ts.IsOutput) { target = ts; break; }
                    if (target != hoverSock)
                    {
                        hoverSock = target;
                        hoverError = target != null ? CheckTarget(s, target) : null;
                        if (target == null) Show("Relâche sur une prise verte. Source : " + EndpointName(ob, node) + ".");
                        else if (hoverError == null) Show("Relâcher crée : " + KindLabel(KindForTarget(target)).ToLowerInvariant() + " vers " + EndpointName(target.Block, target.Node) + ".");
                        else Show("Refusé : " + hoverError);
                        HighlightTargets();
                    }
                    cableLayer.MarkDirtyRepaint();
                });
                el.RegisterCallback<PointerUpEvent>(e =>
                {
                    if (dragSock != s) return;
                    if (el.HasPointerCapture(e.pointerId)) el.ReleasePointer(e.pointerId);
                    var target = hoverSock;
                    dragSock = null;
                    hoverSock = null;
                    ClearHighlights();
                    cableLayer.MarkDirtyRepaint();
                    if (target == null)
                    {
                        if (((Vector2)e.position - sockDownPos).magnitude < 5f) SelectSocket(s);
                        else Show("Tirage annulé.");
                        return;
                    }
                    var d = GraphEditing.AddCable(sim.Brain, EndpointOf(s), EndpointOf(target), target.Kind, out string err);
                    if (d == null) { Show("Câble refusé, rien n'a changé : " + err); return; }
                    selectedLink = d;
                    selectedBlock = null;
                    showBank = false;
                    Show("Câble créé : " + KindLabel(d.target == BrainRuntime.MotorId ? "motor" : d.type).ToLowerInvariant() + ". Il agit dès le pas suivant.");
                    sim.ApplyEdit(true);
                });
            }
            return s;
        }

        static string RowType(OvBlock ob, string key)
        {
            int i = ob.IndexOf(key ?? BrainRuntime.ActivationNode);
            return i >= 0 ? ob.Rows[i].Type : null;
        }

        static GraphEditing.Endpoint EndpointOf(Sock s)
        {
            string node = s.Node == BrainRuntime.ActivationNode && s.IsOutput ? "" : s.Node;
            if (s.Block.Organ != null) return new GraphEditing.Endpoint(s.IsOutput ? BrainRuntime.PerceptionId : BrainRuntime.MotorId, node);
            return new GraphEditing.Endpoint(s.Block.Id, node);
        }

        string CheckTarget(Sock from, Sock to)
        {
            if (to.Block.Organ != null && to.Kind != GraphEditing.TargetKind.Motor) return "Un sens ne reçoit pas de câble : il perçoit.";
            return GraphEditing.CanConnect(sim.Brain, EndpointOf(from), EndpointOf(to), to.Kind);
        }

        static string KindForTarget(Sock t)
        {
            switch (t.Kind)
            {
                case GraphEditing.TargetKind.Motor: return "motor";
                case GraphEditing.TargetKind.Input: return "normal";
                case GraphEditing.TargetKind.SuppressInput: return "suppress";
                case GraphEditing.TargetKind.InhibitOutput: return "inhibit";
                case GraphEditing.TargetKind.Reset: return "reset";
                case GraphEditing.TargetKind.Modulate: return "modulate";
                case GraphEditing.TargetKind.Excite: return "excite";
                case GraphEditing.TargetKind.Proposal: return "motor";
            }
            return "normal";
        }

        string EndpointName(OvBlock ob, string key)
        {
            string bn = sim.Brain.BlockName(ob.Id);
            if (string.IsNullOrEmpty(key)) return bn;
            int i = ob.IndexOf(key);
            return bn + " · " + (i >= 0 ? ob.Rows[i].Label : key);
        }

        void HighlightTargets()
        {
            foreach (var s in ovSocks)
            {
                if (s.IsOutput) { s.El.style.opacity = s == dragSock ? 1f : 0.35f; continue; }
                bool ok = dragSock != null && CheckTarget(dragSock, s) == null;
                SetBorder(s.El, ok ? COk : s.Base);
                float w = s == hoverSock ? 3f : ok ? 2.2f : 1.5f;
                s.El.style.borderTopWidth = s.El.style.borderBottomWidth = s.El.style.borderLeftWidth = s.El.style.borderRightWidth = w;
                s.El.style.opacity = ok ? 1f : 0.25f;
            }
        }

        void ClearHighlights()
        {
            foreach (var s in ovSocks)
            {
                SetBorder(s.El, s.Base);
                s.El.style.borderTopWidth = s.El.style.borderBottomWidth = s.El.style.borderLeftWidth = s.El.style.borderRightWidth = 1.5f;
                s.El.style.opacity = 1f;
            }
        }

        // ---------- Câbles ----------

        OvCable CableFor(LinkRuntime l)
        {
            var d = l.Data;
            var c = new OvCable { L = l, Kind = KindOf(l) };
            // source
            if (l.IsPerception)
            {
                c.From = SignalBlock(d.sourceNode);
                if (c.From == null) return null;
                c.FromKey = SignalKey(c.From, d.sourceNode);
            }
            else
            {
                if (!ovById.TryGetValue(d.source ?? "", out c.From)) return null;
                if (l.SourceState != null) c.FromKey = string.IsNullOrEmpty(d.sourceNode) ? StateRuntime.ValueOut : d.sourceNode;
                else if (l.SourceResolver != null) c.FromKey = GraphEditing.ResolverOut;
                else
                {
                    c.FromKey = string.IsNullOrEmpty(d.sourceNode) ? BrainRuntime.ActivationNode : d.sourceNode;
                    if (c.From.IndexOf(c.FromKey) < 0) c.FromKey = BrainRuntime.ActivationNode; // nœud interne quelconque (ancien format)
                }
                if (c.From.IndexOf(c.FromKey) < 0) return null;
            }
            // cible
            if (l.IsMotor) { c.To = ChannelBlock(d.targetPort); c.ToKey = d.targetPort; if (c.To == null || c.To.IndexOf(c.ToKey) < 0) return null; return c; }
            if (!ovById.TryGetValue(d.target ?? "", out c.To)) return null;
            if (l.TargetResolver != null)
            {
                if (l.IsCommand) c.ToKey = GraphEditing.ResolverIn;
                else if (d.type == "inhibit") c.ToKey = GraphEditing.ResolverOut;
                else c.ToHeader = true;
                return c;
            }
            string tn = d.targetNode;
            if (!string.IsNullOrEmpty(tn) && string.IsNullOrEmpty(d.targetPort) && c.To.IndexOf(tn) >= 0)
            {
                c.ToKey = tn;
                c.ToSuppress = d.type == "suppress" && c.To.Rows[c.To.IndexOf(tn)].IsInput;
            }
            else c.ToHeader = true; // comportement entier, ou entrée interne d'un nœud (ancien format)
            return c;
        }

        void BuildCableDecor(OvCable c)
        {
            string sym = CableSymbol(c.Kind);
            var col = CableColor(c.Kind);
            if (ToControl(c))
            {
                // le point de contrôle porte déjà le symbole : pas de pastille, on y note qui agit dessus
                sym = null;
                var kind = c.ToSuppress ? GraphEditing.TargetKind.SuppressInput : GraphEditing.TargetKind.InhibitOutput;
                foreach (var so in ovSocks)
                    if (so.Block == c.To && so.Node == c.ToKey && so.Kind == kind)
                        so.El.tooltip += "\n" + (c.ToSuppress ? "Remplacée par : " : "Inhibée par : ") + EndpointName(c.From, c.FromKey);
            }
            if (sym != null)
            {
                c.Marker = Abs(nodeLayer, 0f, 0f, 15f, 15f);
                c.Marker.pickingMode = PickingMode.Ignore;
                HudView.Radius(c.Marker, 7.5f);
                Border(c.Marker, 1.5f, col);
                c.Marker.style.backgroundColor = CBlock;
                c.MarkerText = AbsText(c.Marker, sym, -1.5f, -1.5f, 15f, 15f, sym == "S" ? 9 : 11, true, col, TextAnchor.MiddleCenter);
            }
            if (c.Kind != "perception")
            {
                c.Tag = AbsText(nodeLayer, "", 0f, 0f, 76f, 14f, 9, true, col, TextAnchor.MiddleCenter);
                c.Tag.style.backgroundColor = new Color(0.08f, 0.09f, 0.11f, 0.92f);
                HudView.Radius(c.Tag, 3);
            }
        }

        Vector2 StartOf(OvCable c)
        {
            int i = c.From.IndexOf(c.FromKey);
            return new Vector2(c.From.Pos.x + BW + (c.From.Inner ? Stub : 0f), c.From.RowY(Mathf.Max(0, i)));
        }

        /// <summary>Le câble arrive-t-il sur un point de contrôle (− d'une sortie ou S d'une entrée) ?</summary>
        static bool ToControl(OvCable c) => !c.ToHeader && c.ToKey != null && c.To.Inner && (c.ToSuppress || (c.Kind == "inhibit" && IsOutputRow(c.To, c.ToKey)));

        static bool IsOutputRow(OvBlock ob, string key) { int i = ob.IndexOf(key); return i >= 0 && ob.Rows[i].IsOutput; }

        /// <summary>
        /// Un câble d'inhibition ou de suppression arrive sur son point de contrôle à la verticale, par le côté
        /// (haut ou bas du bloc) où il croise le moins d'autres points de contrôle. Vrai : par le haut.
        /// </summary>
        static bool ControlFromAbove(OvCable c)
        {
            int i = c.To.IndexOf(c.ToKey);
            bool output = c.To.Rows[i].IsOutput;
            int above = 0, below = 0;
            for (int k = 0; k < c.To.Rows.Count; k++)
            {
                var r = c.To.Rows[k];
                if (k == i || (output ? !r.IsOutput : !r.IsInput)) continue;
                if (k < i) above++; else below++;
            }
            return above <= below;
        }

        Vector2 EndOf(OvCable c)
        {
            var t = c.To;
            if (c.ToHeader || c.ToKey == null) return new Vector2(t.Pos.x, t.Pos.y + HeaderY(c.Kind));
            int i = t.IndexOf(c.ToKey);
            float y = t.RowY(Mathf.Max(0, i));
            if (ToControl(c))
            {
                float half = c.ToSuppress ? 8f : 7f;   // demi-hauteur du losange / du carré
                return new Vector2(c.ToSuppress ? t.Pos.x - Gate : t.Pos.x + BW + Gate, y + (ControlFromAbove(c) ? -half : half));
            }
            if (i >= 0 && t.Rows[i].IsInput && t.Inner) return new Vector2(t.Pos.x - Stub, y);
            return new Vector2(t.Pos.x, y);
        }

        /// <summary>Point d'approche (sur la grille) d'où le câble rejoint son extrémité.</summary>
        Vector2 EntryOf(OvCable c, Vector2 end)
        {
            if (ToControl(c))
                return new Vector2(end.x, ControlFromAbove(c) ? c.To.Pos.y - 16f : c.To.Pos.y + c.To.H + 16f);
            // à gauche d'un bloc du cerveau, la marge des bras est réservée
            return new Vector2(end.x - (c.To.Inner && Mathf.Abs(end.x - c.To.Pos.x) < 1f ? 48f : 32f), end.y);
        }

        bool Visible(OvCable c) => !hiddenKinds.Contains(c.Kind);

        void RerouteAll()
        {
            var router = new Router(ovCanvasSize, ovBlocks);
            string[] order = { "motor", "normal", "perception", "inhibit", "suppress", "reset", "modulate", "excite" };
            foreach (var k in order)
                foreach (var c in ovCables)
                    if (c.Kind == k && Visible(c)) { var e = EndOf(c); c.Pts = router.Route(StartOf(c), e, EntryOf(c, e)); router.Mark(c.Pts); }
            foreach (var c in ovCables) PlaceDecor(c);
            cableLayer?.MarkDirtyRepaint();
        }

        void RerouteOf(OvBlock ob)
        {
            var router = new Router(ovCanvasSize, ovBlocks);
            foreach (var c in ovCables) if (Visible(c) && c.From != ob && c.To != ob) router.Mark(c.Pts);
            foreach (var c in ovCables)
                if (Visible(c) && (c.From == ob || c.To == ob)) { var e = EndOf(c); c.Pts = router.Route(StartOf(c), e, EntryOf(c, e)); router.Mark(c.Pts); PlaceDecor(c); }
            cableLayer.MarkDirtyRepaint();
        }

        void PlaceDecor(OvCable c)
        {
            bool vis = Visible(c) && c.Pts.Count > 1;
            if (c.Marker != null)
            {
                c.Marker.style.display = vis ? DisplayStyle.Flex : DisplayStyle.None;
                if (vis)
                {
                    var e = c.Pts[c.Pts.Count - 1];
                    c.Marker.style.left = e.x - 18f - 7.5f;
                    c.Marker.style.top = e.y - 7.5f;
                }
            }
            if (c.Tag != null && vis)
            {
                var m = LongestMid(c.Pts);
                c.Tag.style.left = m.x - 38f;
                c.Tag.style.top = m.y - 16f;
            }
            if (c.Tag != null && !vis) c.Tag.style.display = DisplayStyle.None;
        }

        static Vector2 LongestMid(List<Vector2> p)
        {
            float best = -1f; var m = p[0];
            for (int i = 1; i < p.Count; i++)
            {
                float l = (p[i] - p[i - 1]).magnitude;
                if (l > best) { best = l; m = (p[i] + p[i - 1]) * 0.5f; }
            }
            return m;
        }

        // ---------- État en direct ----------

        bool CableLive(OvCable c)
        {
            if (c.L != null) return c.L.Active;
            return c.SenseNode != null && Mathf.Abs(c.SenseNode.Output) > 0.02f && c.SenseNode.Behavior.Enabled;
        }

        bool Related(OvCable c)
        {
            if (selectedLink != null) return c.L != null && c.L.Data == selectedLink;
            if (SockActive) return OnSelectedSock(c);
            if (selectedBlock != null) return c.From.Id == selectedBlock || c.To.Id == selectedBlock;
            return true;
        }

        string CableValue(OvCable c)
        {
            var l = c.L;
            if (l == null) return "";
            if (l.IsCommand && l.Proposal != null)
                return (l.Proposal.Rejected ? "✗ " : "") + ProposalText(l.Proposal);
            if (l.Data.type == "excite")
            {
                float a = l.Data.gain * l.SourceValue;
                return (a >= 0f ? "+" : "−") + F(Mathf.Abs(a)) + (l.TargetState != null ? "/s" : "");
            }
            if (l.SourceNode != null && l.SourceNode.Def.IsAction)
            {
                var n = l.SourceNode;
                var v = n.ActionValues;
                return ActionText(n);
            }
            string t = RowType(c.From, c.FromKey);
            return Fmt(t, l.SourceValue);
        }

        static string Deg(float rad) => Mathf.RoundToInt(rad * Mathf.Rad2Deg) + "°";

        /// <summary>Texte court d'une proposition (valeurs selon le canal).</summary>
        string ProposalText(Proposal p) => ChannelText(p.Channel, p.Values, p.Target, p.Weight);

        /// <summary>Texte court d'une commande : allure et cible pour le déplacement, sens pour l'orientation.</summary>
        string ChannelText(string channel, float[] v, float target, float strength)
        {
            v = v ?? new float[0];
            switch (channel)
            {
                case "move":
                    if (v.Length < 2) return F(strength);
                    string gait = v[1] < 0.01f ? "arrêt" : Gaits.Label(Gaits.Of(v[1]));
                    return target != 0f ? gait + " → " + TargetName(target) : gait + " " + Deg(v[0]);
                case "turn": return v.Length > 0 ? (target != 0f ? "vers " + TargetName(target) : (v[0] >= 0f ? "↻ " : "↺ ") + F(Mathf.Abs(v[0]))) : F(strength);
                case "look": return v.Length > 0 ? Deg(v[0]) : F(strength);
                case "eat": return strength >= 0.5f ? "manger" : "faible";
                case "sleep": return strength >= 0.5f ? "dormir" : "faible";
            }
            return F(strength);
        }

        string TargetName(float h) => sim.Targets != null ? sim.Targets.Describe(h) : (h > 0f ? "objet" : h < 0f ? "lieu" : "aucune");

        (string text, Color color) StateOf(BehaviorRuntime b)
        {
            string flags = "";
            bool sup = false, inh = b.ActivationBlocked || b.Blocked != BlockState.None;
            foreach (var n in b.Nodes)
            {
                if (n.Def.IsPortIn && n.ExternalSuppressed) sup = true;
                if (n.OutputBlock != BlockState.None) inh = true;
            }
            if (sup) flags += " S";
            if (inh) flags += " −";
            switch (b.State)
            {
                case BehaviorState.Disabled: return ("Désactivé", HudView.DimText);
                case BehaviorState.Inactive: return ("Inactif" + flags, HudView.DimText);
                case BehaviorState.Contributing: return ("Contribue" + flags, COk);
                case BehaviorState.Inhibited: return ("Inhibé" + flags, CInhibit);
                case BehaviorState.Suppressed: return ("Bloqué" + flags, CInhibit);
                case BehaviorState.NotSelected: return ("Non retenu" + flags, CModulate);
                case BehaviorState.Unmotivated: return ("Peu motivé" + flags, HudView.DimText);
            }
            return ("Actif" + flags, HudView.Accent);
        }

        readonly HashSet<(OvBlock, string, bool)> liveCtl = new HashSet<(OvBlock, string, bool)>();

        void UpdateOverview()
        {
            var brain = sim.Brain;
            liveCtl.Clear();
            foreach (var c in ovCables) if (ToControl(c) && CableLive(c)) liveCtl.Add((c.To, c.ToKey, c.ToSuppress));
            foreach (var ob in ovBlocks)
            {
                foreach (var r in ob.Rows)
                {
                    if (r.IsSection || r.IsSensor) continue;
                    if (ob.Organ != null) { if (r.Value != null && !r.IsInfo) { if (r.IsInput) UpdateMotorRow(r); else UpdateSignalRow(r); } continue; }
                    if (r.Value == null) continue;
                    var band = Color.clear;
                    string v = "";
                    var vc = HudView.DimText;
                    if (r.IsInfo)
                    {
                        var pr = r.Link.Proposal;
                        if (r.Link.Error != null) { v = "erreur"; vc = CInhibit; }
                        else if (pr == null) v = "—";
                        else if (pr.Blocked != BlockState.None) { v = "bloquée"; vc = CInhibit; }
                        else if (pr.Rejected) v = F(pr.Weight) + " ✗";
                        else { v = F(pr.Weight) + (ob.R.IsSelector ? " ✓" : " " + Mathf.RoundToInt(pr.Contribution * 100f) + "%"); vc = COk; band = new Color(COk.r, COk.g, COk.b, 0.08f); }
                    }
                    else if (ob.S != null)
                    {
                        var st = ob.S;
                        bool blocked = r.Key == StateRuntime.HighOut ? st.HighBlocked : st.ValueBlocked;
                        if (blocked) { v = "bloquée"; band = new Color(CInhibit.r, CInhibit.g, CInhibit.b, 0.12f); vc = CInhibit; }
                        else if (r.Key == StateRuntime.HighOut) { v = st.High ? "oui (≥ " + Mathf.RoundToInt(st.Data.high * 100f) + ")" : "non"; if (st.High) vc = HudView.TextColor; }
                        else { v = F(st.Value); vc = HudView.TextColor; }
                    }
                    else if (ob.R != null)
                    {
                        var rs = ob.R;
                        if (r.IsInput) { v = ResolverModes.Label(rs.Data.kind, rs.Data.mode).ToLowerInvariant(); }
                        else if (rs.Blocked != BlockState.None && rs.Output != null) { v = "bloquée"; band = new Color(CInhibit.r, CInhibit.g, CInhibit.b, 0.12f); vc = CInhibit; }
                        else if (rs.Output != null) { v = ProposalText(rs.Output); vc = HudView.TextColor; }
                        else v = "—";
                    }
                    else if (ob.Id == BrainRuntime.PerceptionId)
                    {
                        float x = sim.Board.Get(r.Key);
                        v = Fmt(r.Type, x);
                        r.Text.text = ShortSignal(r.Key);
                        r.Text.tooltip = r.Key;
                    }
                    else if (ob.Id == BrainRuntime.MotorId)
                    {
                        brain.Commands.TryGetValue(r.Key, out var cmd);
                        v = cmd != null && cmd.Active ? ShortCommand(r.Key, cmd) : "—";
                        r.Text.text = r.Label + "  ·  " + Combiners.Get(brain.RuleOf(r.Key)).Label.ToLowerInvariant();
                        if (cmd != null && cmd.Active) vc = HudView.TextColor;
                    }
                    else if (r.Key == BrainRuntime.ActivationNode)
                    {
                        v = ob.B.ActivationBlocked ? "bloquée" : F(ob.B.RawActivation);
                        if (ob.B.ActivationBlocked) { band = new Color(CInhibit.r, CInhibit.g, CInhibit.b, 0.12f); vc = CInhibit; }
                    }
                    else if (r.Node != null)
                    {
                        var n = r.Node;
                        if (r.IsInput)
                        {
                            if (n.ExternalSuppressed) { v = Fmt(r.Type, n.ExternalValue) + " ← S"; band = new Color(CSuppress.r, CSuppress.g, CSuppress.b, 0.14f); vc = CSuppress; }
                            else if (n.ExternalSet) { v = Fmt(r.Type, n.ExternalValue); vc = HudView.TextColor; }
                            else v = Fmt(r.Type, n.InternalValue) + (r.IsReading ? "" : " int.");
                        }
                        else
                        {
                            bool blocked = n.OutputBlock != BlockState.None || (n.Def.IsAction && ob.B.Blocked != BlockState.None);
                            float s = n.Def.IsAction ? n.RawActivation : (n.Strength >= 0f ? n.Strength : ob.B.RawActivation);
                            if (blocked && (n.Def.IsAction ? n.RawActivation > 0.001f : true)) { v = "bloquée"; band = new Color(CInhibit.r, CInhibit.g, CInhibit.b, 0.12f); vc = CInhibit; }
                            else if (n.Def.IsAction) v = n.RawActivation > 0.001f ? ActionText(n) : "—";
                            else v = Fmt(r.Type, n.Output);
                            if (!blocked && s > BrainRuntime.SignalOn) vc = HudView.TextColor;
                        }
                    }
                    r.Value.text = v;
                    r.Value.style.color = vc;
                    r.Band.style.backgroundColor = band;
                    if (r.ArmIn != null || r.ArmOut != null)
                        UpdateArm(r, liveCtl.Contains((ob, r.Key, r.IsInput)) || (r.IsInput && vc == CSuppress), v == "bloquée");
                }
            }
            if (dragSock == null)
                foreach (var so in ovSocks)
                {
                    float w = IsSelectedSock(so) ? 3f : 1.5f;
                    so.El.style.borderTopWidth = so.El.style.borderBottomWidth = so.El.style.borderLeftWidth = so.El.style.borderRightWidth = w;
                    SetBorder(so.El, IsSelectedSock(so) ? Selected : so.Base);
                }
            foreach (var c in ovCables)
            {
                if (c.Marker != null)
                {
                    bool live = CableLive(c) && Visible(c);
                    var col = CableColor(c.Kind);
                    c.Marker.style.backgroundColor = live ? col : CBlock;
                    c.MarkerText.style.color = live ? CBlock : col;
                    c.Marker.style.opacity = Related(c) ? 1f : 0.15f;
                }
                if (c.Tag != null)
                {
                    bool show = Visible(c) && c.Pts.Count > 1 && (CableLive(c) || (Related(c) && AnySelection));
                    c.Tag.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
                    if (show) c.Tag.text = CableLive(c) ? CableValue(c) : "inactif";
                    c.Tag.style.color = CableLive(c) ? CableColor(c.Kind) : HudView.DimText;
                }
            }
            cableLayer.MarkDirtyRepaint();
        }

        static string ShortSignal(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Length <= 20 ? s : "…" + s.Substring(s.Length - 19);
        }

        string Fmt(string type, float v) => type == "dir" ? Deg(v) : type == "cible" ? (v == 0f ? "—" : "◎ " + TargetName(v)) : F(v);

        string ActionText(NodeRuntime n) => ChannelText(n.Def.Channel, n.ActionValues, n.ActionTarget, n.RawActivation);

        string ShortCommand(string channel, ChannelCommand c) => ChannelText(channel, c.Values, c.Target, c.Strength);

        // ---------- Zones des catégories ----------

        void DrawZones()
        {
            if (zoneLayer == null) return;
            zoneLayer.Clear();
            if (!showZones || sim.BrainData.groups == null) return;
            foreach (var g in sim.BrainData.groups)
            {
                if (g == null || g.members == null) continue;
                float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
                int n = 0;
                foreach (var m in g.members)
                {
                    if (!ovById.TryGetValue(m, out var ob)) continue;
                    n++;
                    x0 = Mathf.Min(x0, ob.Pos.x); y0 = Mathf.Min(y0, ob.Pos.y);
                    x1 = Mathf.Max(x1, ob.Pos.x + BW); y1 = Mathf.Max(y1, ob.Pos.y + ob.H);
                }
                if (n == 0) continue;
                var col = GroupColor(g);
                var z = Abs(zoneLayer, x0 - 16f - Stub, y0 - 30f, x1 - x0 + 32f + 2f * Stub, y1 - y0 + 46f);   // les bras des connecteurs restent dans la zone
                z.pickingMode = PickingMode.Ignore;
                z.style.backgroundColor = new Color(col.r, col.g, col.b, 0.06f);
                HudView.Radius(z, 12);
                Border(z, 1f, new Color(col.r, col.g, col.b, 0.45f));
                AbsText(z, g.name, 10f, 5f, 200f, 16f, 11, true, Color.Lerp(col, Color.white, 0.3f));
            }
        }

        // ---------- Dessin des câbles ----------

        void DrawCables(MeshGenerationContext ctx)
        {
            var p = ctx.painter2D;
            p.lineJoin = LineJoin.Round;
            p.lineCap = LineCap.Butt;
            float t = Time.unscaledTime;
            // inactifs, puis actifs, puis ceux qui concernent la sélection
            for (int pass = 0; pass < 3; pass++)
                foreach (var c in ovCables)
                {
                    if (!Visible(c) || c.Pts.Count < 2) continue;
                    bool live = CableLive(c);
                    bool rel = Related(c) && AnySelection;
                    int want = rel ? 2 : live ? 1 : 0;
                    if (want != pass) continue;
                    var col = CableColor(c.Kind);
                    float alpha = Related(c) ? (live ? 1f : 0.5f) : 0.12f;
                    col.a = alpha;
                    float w = (c.Kind == "perception" ? 1.2f : 1.8f) + (live ? 1.4f : 0f) + (selectedLink != null && c.L != null && c.L.Data == selectedLink ? 1f : 0f);
                    StrokePolyline(p, c.Pts, col, w, Dash(c.Kind), 0f);
                    if (live && c.Kind != "perception" && Related(c))
                        StrokePolyline(p, c.Pts, new Color(1f, 1f, 1f, 0.55f), 1.6f, new[] { 1.5f, 12f }, -t * 40f);
                    var e = c.Pts[c.Pts.Count - 1];
                    var dir = e - c.Pts[c.Pts.Count - 2];
                    dir = dir.sqrMagnitude > 0.01f ? dir.normalized : Vector2.right;
                    var nrm = new Vector2(-dir.y, dir.x);
                    if (ToControl(c) && c.Kind == "inhibit")
                    {
                        // ⊣ : barre d'arrêt posée sur le carré de la sortie
                        p.strokeColor = col;
                        p.lineWidth = 2.6f;
                        p.BeginPath();
                        p.MoveTo(e - dir * 1.5f - nrm * 7f);
                        p.LineTo(e - dir * 1.5f + nrm * 7f);
                        p.Stroke();
                    }
                    else if ((CableSymbol(c.Kind) == null || ToControl(c)) && c.Kind != "perception")
                    {
                        // flèche : la valeur entre (dans une prise, ou dans le losange S où elle remplace l'entrée)
                        p.fillColor = col;
                        p.BeginPath();
                        p.MoveTo(e - dir * 9f - nrm * 4f);
                        p.LineTo(e - dir * 2f);
                        p.LineTo(e - dir * 9f + nrm * 4f);
                        p.ClosePath();
                        p.Fill();
                    }
                }
            // câble en cours de tirage
            if (dragSock != null)
            {
                var a = SockCenter(dragSock);
                float mx = Mathf.Max(a.x + 16f, (a.x + dragPoint.x) * 0.5f);
                var pts = new List<Vector2> { a, new Vector2(mx, a.y), new Vector2(mx, dragPoint.y), dragPoint };
                var col = hoverSock == null || hoverError != null ? HudView.DimText : COk;   // refusé : gris (le rouge est la couleur des inhibitions)
                StrokePolyline(p, pts, col, 2f, new[] { 5f, 4f }, 0f);
            }
        }

        Vector2 SockCenter(Sock s)
        {
            int i = s.Block.IndexOf(s.Node ?? BrainRuntime.ActivationNode);
            return new Vector2(s.Block.Pos.x + (s.IsOutput ? BW + (s.Block.Inner ? Stub : 0f) : 0f), s.Node == null && !s.IsOutput ? s.Block.Pos.y + HeaderY(KindForTarget(s)) : s.Block.RowY(Mathf.Max(0, i)));
        }

        static float[] Dash(string kind)
        {
            switch (kind)
            {
                case "suppress": return new[] { 7f, 4f };
                case "reset": return new[] { 2f, 5f };
                case "modulate": return new[] { 8f, 3f, 2f, 3f };
                case "excite": return new[] { 10f, 3f };
                case "perception": return new[] { 1.5f, 4f };
            }
            return null;
        }

        static void StrokePolyline(Painter2D p, List<Vector2> pts, Color c, float width, float[] dash, float phase)
        {
            p.strokeColor = c;
            p.lineWidth = width;
            if (dash == null)
            {
                p.BeginPath();
                p.MoveTo(pts[0]);
                for (int i = 1; i < pts.Count; i++) p.LineTo(pts[i]);
                p.Stroke();
                return;
            }
            float period = 0f;
            foreach (var d in dash) period += d;
            float pos = ((phase % period) + period) % period; // position dans le motif
            int di = 0;
            while (pos >= dash[di]) { pos -= dash[di]; di = (di + 1) % dash.Length; }
            float left = dash[di] - pos;
            p.BeginPath();
            for (int i = 1; i < pts.Count; i++)
            {
                var a = pts[i - 1]; var b = pts[i];
                float len = (b - a).magnitude;
                if (len < 0.01f) continue;
                var dir = (b - a) / len;
                float s = 0f;
                while (s < len)
                {
                    float step = Mathf.Min(left, len - s);
                    if (di % 2 == 0) { p.MoveTo(a + dir * s); p.LineTo(a + dir * (s + step)); }
                    s += step;
                    left -= step;
                    if (left <= 0.001f) { di = (di + 1) % dash.Length; left = dash[di]; }
                }
            }
            p.Stroke();
        }

        /// <summary>Clic dans la toile de la vue générale : sélection du câble le plus proche (à 6 px près).</summary>
        bool PickCable(Vector2 local)
        {
            OvCable best = null;
            float bestD = 6f;
            foreach (var c in ovCables)
            {
                if (c.L == null || !Visible(c)) continue;
                for (int i = 1; i < c.Pts.Count; i++)
                {
                    float d = DistToSegment(local, c.Pts[i - 1], c.Pts[i]);
                    if (d < bestD) { bestD = d; best = c; }
                }
            }
            if (best == null) return false;
            selectedLink = best.L.Data;
            selectedBlock = null;
            BuildInspector();
            return true;
        }

        static float DistToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            float t = ab.sqrMagnitude < 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
            return (p - (a + ab * t)).magnitude;
        }

        // ---------- Barre de filtres ----------

        void BuildFilterBar(VisualElement bar)
        {
            bar.Clear();
            var add = HudView.Btn("+ Bloc", OpenBank);
            add.style.height = 20; add.style.fontSize = 11;
            add.style.backgroundColor = HudView.Accent;
            add.tooltip = "Banque : comportements, états internes (sensations, émotions), sélecteurs et combinateurs";
            bar.Add(add);
            var gap = new VisualElement(); gap.style.width = 12;
            bar.Add(gap);
            for (int i = 0; i < FilterKeys.Length; i++)
            {
                string k = FilterKeys[i];
                Button b = null;
                b = HudView.Btn(FilterLabels[i], () =>
                {
                    if (!hiddenKinds.Remove(k)) hiddenKinds.Add(k);
                    RerouteAll();
                    foreach (var c in ovCables) PlaceDecor(c);
                    BuildFilterBar(bar);
                });
                b.style.height = 20; b.style.fontSize = 11;
                b.style.color = CableColor(k);
                b.style.opacity = hiddenKinds.Contains(k) ? 0.4f : 1f;
                b.tooltip = hiddenKinds.Contains(k) ? "Afficher ces câbles" : "Masquer ces câbles";
                bar.Add(b);
            }
            var z = HudView.Btn(showZones ? "Zones ✓" : "Zones", () => { showZones = !showZones; DrawZones(); BuildFilterBar(bar); });
            z.style.height = 20; z.style.fontSize = 11;
            z.tooltip = "Afficher le cadre des catégories";
            bar.Add(z);
        }

        // ---------- Routage orthogonal ----------
        // Recherche de chemin A* sur une grille de 8 px : angles droits, coût des virages,
        // blocs contournés avec une marge, câbles déjà posés rendus plus coûteux pour les écarter.

        sealed class Router
        {
            readonly int gw, gh;
            readonly bool[] blocked;
            readonly float[] occ;
            readonly float[] g;
            readonly int[] from;
            static readonly int[] DX = { 1, 0, -1, 0 }, DY = { 0, 1, 0, -1 };

            public Router(Vector2 size, List<OvBlock> blocks)
            {
                gw = Mathf.CeilToInt(size.x / Grid) + 1;
                gh = Mathf.CeilToInt(size.y / Grid) + 1;
                blocked = new bool[gw * gh];
                occ = new float[gw * gh];
                g = new float[gw * gh * 4];
                from = new int[gw * gh * 4];
                foreach (var b in blocks)
                {
                    float mx = b.Inner ? Stub + 4f : 12f;   // les bras des blocs du cerveau ne sont pas traversés
                    int x0 = Mathf.Max(0, Mathf.FloorToInt((b.Pos.x - mx) / Grid)), x1 = Mathf.Min(gw - 1, Mathf.CeilToInt((b.Pos.x + BW + mx) / Grid));
                    int y0 = Mathf.Max(0, Mathf.FloorToInt((b.Pos.y - 12f) / Grid)), y1 = Mathf.Min(gh - 1, Mathf.CeilToInt((b.Pos.y + b.H + 12f) / Grid));
                    for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++) blocked[y * gw + x] = true;
                }
            }

            int Cx(float x) => Mathf.Clamp(Mathf.RoundToInt(x / Grid), 0, gw - 1);
            int Cy(float y) => Mathf.Clamp(Mathf.RoundToInt(y / Grid), 0, gh - 1);

            /// <summary>Chemin orthogonal de a à b, qui rejoint b depuis le point d'approche "entry".</summary>
            public List<Vector2> Route(Vector2 a, Vector2 b, Vector2 entry)
            {
                int sx = Cx(a.x + 16f), sy = Cy(a.y), tx = Cx(entry.x), ty = Cy(entry.y);
                var cells = AStar(sx, sy, tx, ty);
                var pts = new List<Vector2> { a };
                if (cells != null) foreach (var c in cells) pts.Add(new Vector2((c % gw) * Grid, (c / gw) * Grid));
                else { float mx = Mathf.Max(a.x + 16f, (a.x + entry.x) * 0.5f); pts.Add(new Vector2(mx, a.y)); pts.Add(new Vector2(mx, entry.y)); pts.Add(new Vector2(entry.x, entry.y)); }
                // dernière approche : à la verticale (point de contrôle) ou à l'horizontale (prise)
                var last = pts[pts.Count - 1];
                bool vertical = Mathf.Abs(entry.x - b.x) < 0.5f;
                pts.Add(vertical ? new Vector2(b.x, last.y) : new Vector2(last.x, b.y));
                pts.Add(b);
                return Simplify(pts);
            }

            public void Mark(List<Vector2> pts)
            {
                if (pts == null) return;
                for (int i = 1; i < pts.Count; i++)
                {
                    var a = pts[i - 1]; var b = pts[i];
                    int steps = Mathf.Max(1, Mathf.RoundToInt(Mathf.Max(Mathf.Abs(b.x - a.x), Mathf.Abs(b.y - a.y)) / Grid));
                    for (int k = 0; k <= steps; k++)
                    {
                        var q = Vector2.Lerp(a, b, k / (float)steps);
                        occ[Cy(q.y) * gw + Cx(q.x)] += 1f;
                    }
                }
            }

            List<int> AStar(int sx, int sy, int tx, int ty)
            {
                System.Array.Fill(g, float.MaxValue);
                System.Array.Fill(from, -1);
                var heap = new List<(float k, int s)>();
                int s0 = (sy * gw + sx) * 4;
                g[s0] = 0f;
                Push(heap, (Mathf.Abs(tx - sx) + Mathf.Abs(ty - sy), s0));
                int end = -1, guard = 0;
                while (heap.Count > 0 && guard++ < 120000)
                {
                    var (_, s) = Pop(heap);
                    int d = s & 3, c = s >> 2, cx = c % gw, cy = c / gw;
                    if (cx == tx && cy == ty) { end = s; break; }
                    float gs = g[s];
                    for (int nd = 0; nd < 4; nd++)
                    {
                        if (nd == ((d + 2) & 3)) continue;
                        int nx = cx + DX[nd], ny = cy + DY[nd];
                        if (nx < 0 || ny < 0 || nx >= gw || ny >= gh) continue;
                        int nc = ny * gw + nx;
                        if (blocked[nc] && !(nx == tx && ny == ty)) continue;
                        float ng = gs + 1f + (nd != d ? 5f : 0f) + occ[nc] * 2.5f;
                        int ns = nc * 4 + nd;
                        if (ng < g[ns]) { g[ns] = ng; from[ns] = s; Push(heap, (ng + Mathf.Abs(tx - nx) + Mathf.Abs(ty - ny), ns)); }
                    }
                }
                if (end < 0) return null;
                var cells = new List<int>();
                for (int s = end; s >= 0; s = from[s]) cells.Add(s >> 2);
                cells.Reverse();
                return cells;
            }

            static void Push(List<(float k, int s)> h, (float k, int s) v)
            {
                h.Add(v);
                int i = h.Count - 1;
                while (i > 0)
                {
                    int p = (i - 1) >> 1;
                    if (h[p].k <= h[i].k) break;
                    (h[p], h[i]) = (h[i], h[p]);
                    i = p;
                }
            }

            static (float k, int s) Pop(List<(float k, int s)> h)
            {
                var top = h[0];
                var last = h[h.Count - 1];
                h.RemoveAt(h.Count - 1);
                if (h.Count > 0)
                {
                    h[0] = last;
                    int i = 0;
                    while (true)
                    {
                        int l = 2 * i + 1, r = l + 1, m = i;
                        if (l < h.Count && h[l].k < h[m].k) m = l;
                        if (r < h.Count && h[r].k < h[m].k) m = r;
                        if (m == i) break;
                        (h[m], h[i]) = (h[i], h[m]);
                        i = m;
                    }
                }
                return top;
            }

            static List<Vector2> Simplify(List<Vector2> p)
            {
                var o = new List<Vector2> { p[0] };
                for (int i = 1; i < p.Count - 1; i++)
                {
                    var a = o[o.Count - 1]; var b = p[i]; var c = p[i + 1];
                    if ((b - a).sqrMagnitude < 0.01f) continue;
                    bool col = (Mathf.Approximately(a.x, b.x) && Mathf.Approximately(b.x, c.x)) || (Mathf.Approximately(a.y, b.y) && Mathf.Approximately(b.y, c.y));
                    if (!col) o.Add(b);
                }
                o.Add(p[p.Count - 1]);
                return o;
            }
        }
    }
}

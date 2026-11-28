using System;
using System.Collections.Generic;

namespace Creature.Brain
{
    public enum BlockState { None, Inhibited, Suppressed }

    public enum BehaviorState { Disabled, Inactive, Active, Contributing, Inhibited, Suppressed }

    /// <summary>Un nœud en cours d'exécution. Son état est lisible à tout moment (visualisation).</summary>
    public sealed class NodeRuntime
    {
        public readonly NodeData Data;
        public readonly NodeDef Def;
        public readonly BehaviorRuntime Behavior;
        public readonly NodeRuntime[] Sources;
        public readonly float[] InputValues;
        readonly Dictionary<string, float> prm = new Dictionary<string, float>();

        public float Output;
        public float PrevOutput;
        public bool Evaluated;
        public float State0;

        // Effets des liens entre comportements (remis à zéro à chaque pas)
        public readonly BlockState[] InputBlock;
        public readonly float[] InputReplace;
        public readonly float[] InputMult;
        public BlockState OutputBlock;
        public float OutputMult = 1f;

        // Actions
        public float[] ActionValues = new float[0];
        public float RawActivation;

        // Connecteurs (port_in / port_out)
        public float Strength = -1f;        // intensité publiée (port_out : -1 = activation du comportement)
        public float InternalValue;         // port_in : valeur de la logique interne (entrée "defaut")
        public bool ExternalSet;            // port_in : un câble actif fournit la valeur ce pas-ci
        public bool ExternalSuppressed;     //   ... et c'est une suppression
        public float ExternalValue, ExternalStrength;
        public LinkRuntime ExternalBy;      //   ... le câble qui la fournit

        public NodeRuntime(NodeData data, NodeDef def, BehaviorRuntime behavior)
        {
            Data = data;
            Def = def;
            Behavior = behavior;
            int n = def.Inputs.Length;
            Sources = new NodeRuntime[n];
            InputValues = new float[n];
            InputBlock = new BlockState[n];
            InputReplace = new float[n];
            InputMult = new float[n];
            if (data.parameters != null)
                foreach (var p in data.parameters) if (p != null && p.key != null) prm[p.key] = p.value;
            ClearModifiers();
        }

        public string Id => Data.id;

        /// <summary>Le nœud est-il "allumé" ce pas-ci (pour le surlignage) ?</summary>
        public bool IsActive => Def.IsAction ? RawActivation > 0.02f : Math.Abs(Output) > 0.001f;

        public float P(string key) => prm.TryGetValue(key, out var v) ? v : Def.ParamDefault(key);

        public void SetParam(string key, float value)
        {
            prm[key] = value;
            if (Data.parameters == null) Data.parameters = new ParamData[0];
            foreach (var p in Data.parameters)
                if (p.key == key) { p.value = value; return; }
            var list = new List<ParamData>(Data.parameters) { new ParamData { key = key, value = value } };
            Data.parameters = list.ToArray();
        }

        public float In(int i)
        {
            var s = Sources[i];
            float v = s != null ? (s.Evaluated ? s.Output : s.PrevOutput) : P(Def.Inputs[i]);
            if (InputBlock[i] == BlockState.Inhibited) v = 0f;
            else if (InputBlock[i] == BlockState.Suppressed) v = InputReplace[i];
            v *= InputMult[i];
            InputValues[i] = v;
            return v;
        }

        public void ClearModifiers()
        {
            for (int i = 0; i < InputBlock.Length; i++)
            {
                InputBlock[i] = BlockState.None;
                InputReplace[i] = 0f;
                InputMult[i] = 1f;
            }
            OutputBlock = BlockState.None;
            OutputMult = 1f;
            ExternalSet = ExternalSuppressed = false;
            ExternalValue = ExternalStrength = 0f;
            ExternalBy = null;
        }

        /// <summary>Évaluation d'un nœud action : activation et paramètres de l'intention.</summary>
        public float EvalAction()
        {
            float a = In(0);
            a = a < 0f ? 0f : (a > 1f ? 1f : a);
            RawActivation = a * Behavior.Gain * Behavior.ModGain * OutputMult;
            if (RawActivation < 0f) RawActivation = 0f;
            int n = Def.Inputs.Length - 1;
            if (ActionValues.Length != n) ActionValues = new float[n];
            for (int i = 0; i < n; i++) ActionValues[i] = In(i + 1);
            return RawActivation;
        }

        public void Evaluate(EvalContext ctx)
        {
            float v = Def.Eval(this, ctx);
            if (float.IsNaN(v) || float.IsInfinity(v)) v = 0f;
            if (!Def.IsAction)
            {
                v *= OutputMult;
                if (OutputBlock == BlockState.Inhibited) { v = 0f; if (Def.IsPortOut) Strength = 0f; }
            }
            Output = v;
            Evaluated = true;
        }
    }

    /// <summary>Un comportement : un sous-graphe exécuté en parallèle des autres.</summary>
    public sealed class BehaviorRuntime
    {
        public readonly BehaviorData Data;
        public readonly BehaviorRef Ref;
        public readonly List<NodeRuntime> Nodes = new List<NodeRuntime>();
        public readonly List<NodeRuntime> Order = new List<NodeRuntime>();
        readonly Dictionary<string, NodeRuntime> byId = new Dictionary<string, NodeRuntime>();
        public readonly List<string> Errors = new List<string>();

        public float ModGain = 1f;
        public BlockState Blocked;
        public bool ActivationBlocked;   // sortie "Activation" inhibée ce pas-ci
        public float ExportedActivation; // activation vue par les câbles (pas précédent, 0 si inhibée)
        public float LastReset = -1f;    // instant du dernier reset reçu
        public float RawActivation;   // activation calculée par le comportement lui-même
        public float Activation;      // activation des actions réellement transmises
        public float Contribution;    // poids dans les commandes motrices finales
        public BehaviorState State;

        public BehaviorRuntime(BehaviorData data, BehaviorRef r)
        {
            Data = data;
            Ref = r;
            Build();
        }

        public string Instance => string.IsNullOrEmpty(Ref.instance) ? Ref.behavior : Ref.instance;
        public string Name => Data.name;
        public bool Enabled => Ref.enabled;
        public float Gain => Ref.gain;

        public NodeRuntime Node(string id) => id != null && byId.TryGetValue(id, out var n) ? n : null;

        /// <summary>(Re)construit le graphe à partir des données, en gardant l'état interne des nœuds existants.</summary>
        public void Build()
        {
            var old = new Dictionary<string, NodeRuntime>(byId);
            Nodes.Clear(); Order.Clear(); byId.Clear(); Errors.Clear();
            if (Data.nodes != null)
                foreach (var nd in Data.nodes)
                {
                    var def = NodeLibrary.Get(nd.type);
                    if (def == null) { Errors.Add($"{Data.id}: type de nœud inconnu '{nd.type}'"); continue; }
                    if (byId.ContainsKey(nd.id)) { Errors.Add($"{Data.id}: id de nœud en double '{nd.id}'"); continue; }
                    var n = new NodeRuntime(nd, def, this);
                    if (old.TryGetValue(nd.id, out var o) && o.Def == def)
                    {
                        n.Output = o.Output; n.PrevOutput = o.PrevOutput; n.State0 = o.State0;
                    }
                    Nodes.Add(n);
                    byId[nd.id] = n;
                }
            if (Data.wires != null)
                foreach (var w in Data.wires)
                {
                    var from = Node(w.from); var to = Node(w.to);
                    if (from == null || to == null) { Errors.Add($"{Data.id}: connexion invalide {w.from} -> {w.to}"); continue; }
                    int idx = to.Def.InputIndex(w.toPort);
                    if (idx < 0) { Errors.Add($"{Data.id}: entrée '{w.toPort}' absente sur {w.to}"); continue; }
                    to.Sources[idx] = from;
                }
            ComputeOrder();
        }

        void ComputeOrder()
        {
            // Tri topologique ; les nœuds pris dans une boucle sont ajoutés à la fin
            // et lisent alors la valeur du pas précédent (boucles de rétroaction autorisées).
            var indeg = new Dictionary<NodeRuntime, int>();
            foreach (var n in Nodes) indeg[n] = 0;
            foreach (var n in Nodes) foreach (var s in n.Sources) if (s != null) indeg[n]++;
            var ready = new Queue<NodeRuntime>();
            foreach (var n in Nodes) if (indeg[n] == 0) ready.Enqueue(n);
            var done = new HashSet<NodeRuntime>();
            while (ready.Count > 0)
            {
                var n = ready.Dequeue();
                Order.Add(n); done.Add(n);
                foreach (var m in Nodes)
                {
                    if (done.Contains(m)) continue;
                    foreach (var s in m.Sources)
                        if (s == n) { indeg[m]--; if (indeg[m] == 0) ready.Enqueue(m); }
                }
            }
            foreach (var n in Nodes) if (!done.Contains(n)) Order.Add(n);
        }

        public void BeginStep()
        {
            ModGain = 1f;
            Blocked = BlockState.None;
            ActivationBlocked = false;
            foreach (var n in Nodes)
            {
                n.PrevOutput = n.Output;
                n.Evaluated = false;
                n.ClearModifiers();
            }
        }

        public void Evaluate(EvalContext ctx)
        {
            RawActivation = 0f;
            foreach (var n in Order)
            {
                n.Evaluate(ctx);
                if (n.Def.IsAction) RawActivation = Math.Max(RawActivation, n.RawActivation);
            }
        }

        /// <summary>Reset reçu par un câble : l'état interne des nœuds repart de zéro (le comportement continue de tourner).</summary>
        public void ResetInternal()
        {
            foreach (var n in Nodes) n.Output = n.PrevOutput = n.State0 = 0f;
        }

        public void ResetState()
        {
            foreach (var n in Nodes)
            {
                n.Output = n.PrevOutput = n.State0 = n.RawActivation = 0f;
                n.Evaluated = false;
            }
            RawActivation = Activation = Contribution = ExportedActivation = 0f;
        }
    }

    /// <summary>Lien d'interaction entre comportements, avec son état courant.</summary>
    public sealed class LinkRuntime
    {
        public readonly LinkData Data;
        public BehaviorRuntime Source, Target;
        public NodeRuntime SourceNode, TargetNode;
        public int TargetInput = -1;
        public float SourceValue;       // valeur transportée
        public float SourceStrength;    // intensité transportée (comparée au seuil)
        public float HoldTimer;
        public bool Active;             // le câble transporte / agit ce pas-ci
        public string Error;
        public bool IsMotor;            // vers la couche motrice (Data.targetPort = canal)
        public bool IsPerception;       // depuis une perception (Data.sourceNode = signal)
        public bool TargetsActivation;  // inhibition de la sortie "Activation"
        public bool Above;              // reset : la source était au-dessus du seuil au pas précédent
        public float LastFire = -10f;   // reset : instant du dernier déclenchement

        public LinkRuntime(LinkData d) { Data = d; }
    }

    /// <summary>
    /// Le cerveau : des comportements en parallèle, des liens directs entre eux,
    /// et une règle de fusion locale par canal moteur. Aucun arbitre central imposé.
    /// </summary>
    public sealed class BrainRuntime
    {
        public BrainData Data { get; private set; }
        public readonly Func<string, BehaviorData> Library;
        public readonly List<BehaviorRuntime> Behaviors = new List<BehaviorRuntime>();
        public readonly List<LinkRuntime> Links = new List<LinkRuntime>();
        public readonly List<Proposal> Proposals = new List<Proposal>();
        public readonly Dictionary<string, ChannelCommand> Commands = new Dictionary<string, ChannelCommand>();
        public readonly List<string> Errors = new List<string>();

        public BehaviorRuntime Dominant { get; private set; }
        public readonly List<BehaviorRuntime> Contributors = new List<BehaviorRuntime>();

        readonly EvalContext ctx = new EvalContext();

        public const string MotorId = "motor";
        public const string PerceptionId = "perception";
        public const string ActivationNode = "@activation";
        /// <summary>Intensité au-dessus de laquelle un câble normal est considéré comme portant un signal.</summary>
        public const float SignalOn = 0.05f;
        public float Time => ctx.Time;

        public BrainRuntime(BrainData data, Func<string, BehaviorData> library, int seed)
        {
            Data = data;
            Library = library;
            ctx.Rng = new Rng(seed);
            BrainMigration.Upgrade(data, library);
            Build();
        }

        public BehaviorRuntime Find(string instance)
        {
            foreach (var b in Behaviors) if (b.Instance == instance) return b;
            return null;
        }

        public string RuleOf(string channel)
        {
            if (Data.channels != null)
                foreach (var c in Data.channels) if (c.channel == channel) return c.rule;
            return "direct";
        }

        /// <summary>Change la règle de fusion d'un canal pendant la simulation.</summary>
        public void SetRule(string channel, string rule)
        {
            var list = new List<ChannelRule>(Data.channels ?? new ChannelRule[0]);
            var existing = list.Find(c => c.channel == channel);
            if (existing != null) existing.rule = rule;
            else list.Add(new ChannelRule { channel = channel, rule = rule });
            Data.channels = list.ToArray();
        }

        /// <summary>(Re)construit comportements et liens, en gardant l'état des comportements déjà présents.</summary>
        public void Build()
        {
            var old = new Dictionary<string, BehaviorRuntime>();
            foreach (var b in Behaviors) old[b.Instance] = b;
            Behaviors.Clear();
            Errors.Clear();
            if (Data.behaviors != null)
                foreach (var r in Data.behaviors)
                {
                    if (r == null) continue;
                    if (string.IsNullOrEmpty(r.instance)) r.instance = r.behavior;
                    var data = Library(r.behavior);
                    if (data == null) { Errors.Add($"comportement introuvable : {r.behavior}"); continue; }
                    // Même instance et même définition : on garde son état interne.
                    if (old.TryGetValue(r.instance, out var existing) && existing.Ref == r && existing.Data == data)
                    {
                        existing.Build();
                        Behaviors.Add(existing);
                        Errors.AddRange(existing.Errors);
                        continue;
                    }
                    var b = new BehaviorRuntime(data, r);
                    Behaviors.Add(b);
                    Errors.AddRange(b.Errors);
                }
            BuildLinks();
        }

        /// <summary>Ajoute un comportement de la bibliothèque (pendant la simulation). Renvoie son instance.</summary>
        public BehaviorRuntime AddBehavior(string behaviorId)
        {
            if (Library(behaviorId) == null) return null;
            string inst = behaviorId;
            int k = 2;
            while (Find(inst) != null) inst = behaviorId + "_" + k++;
            var list = new List<BehaviorRef>(Data.behaviors ?? new BehaviorRef[0])
            {
                new BehaviorRef { behavior = behaviorId, instance = inst, gain = 1f, enabled = true }
            };
            Data.behaviors = list.ToArray();
            BrainMigration.AddMotorLinks(Data, inst, Library(behaviorId));
            Build();
            return Find(inst);
        }

        /// <summary>Retire un comportement et les liens qui le concernent. Renvoie le nombre de liens retirés.</summary>
        public int RemoveBehavior(string instance)
        {
            var list = new List<BehaviorRef>(Data.behaviors ?? new BehaviorRef[0]);
            list.RemoveAll(r => r.instance == instance);
            Data.behaviors = list.ToArray();
            var links = new List<LinkData>(Data.links ?? new LinkData[0]);
            int removed = links.RemoveAll(l => l.source == instance || l.target == instance);
            Data.links = links.ToArray();
            if (Data.groups != null)
                foreach (var g in Data.groups)
                    if (g != null && g.members != null) g.members = Array.FindAll(g.members, m => m != instance);
            Build();
            return removed;
        }

        public void BuildLinks()
        {
            Links.Clear();
            if (Data.links == null) return;
            foreach (var d in Data.links)
            {
                if (d == null) continue;
                var l = new LinkRuntime(d);
                l.Error = Resolve(l);
                if (l.Error != null) Errors.Add($"lien {d.id} : {l.Error}");
                Links.Add(l);
            }
        }

        string Resolve(LinkRuntime l)
        {
            var d = l.Data;
            string type = d.type ?? "";
            if (type != "normal" && type != "inhibit" && type != "suppress" && type != "reset" && type != "modulate")
                return $"type inconnu : {d.type}";

            // Source
            if (d.source == PerceptionId)
            {
                l.IsPerception = true;
                if (string.IsNullOrEmpty(d.sourceNode)) return "perception sans signal";
            }
            else
            {
                l.Source = Find(d.source);
                if (l.Source == null) return $"source inconnue : {d.source}";
                if (!string.IsNullOrEmpty(d.sourceNode))
                {
                    l.SourceNode = l.Source.Node(d.sourceNode);
                    if (l.SourceNode == null) return $"nœud source inconnu : {d.sourceNode}";
                }
            }

            // Couche motrice
            if (d.target == MotorId)
            {
                l.IsMotor = true;
                if (type != "normal") return "seul un câble normal peut aller à la couche motrice";
                if (l.SourceNode == null || !l.SourceNode.Def.IsAction) return "la couche motrice reçoit une sortie de commande (nœud action)";
                if (ChannelDef.Get(d.targetPort) == null) return $"canal moteur inconnu : {d.targetPort}";
                if (l.SourceNode.Def.Channel != d.targetPort) return $"commande {l.SourceNode.Def.Channel} branchée sur le canal {d.targetPort}";
                return null;
            }

            l.Target = Find(d.target);
            if (l.Target == null) return $"cible inconnue : {d.target}";
            if (d.targetNode == ActivationNode)
            {
                if (type != "inhibit" && type != "modulate") return "la sortie Activation ne peut être qu'inhibée ou modulée";
                l.TargetsActivation = true;
                return null;
            }
            if (!string.IsNullOrEmpty(d.targetNode))
            {
                l.TargetNode = l.Target.Node(d.targetNode);
                if (l.TargetNode == null) return $"nœud cible inconnu : {d.targetNode}";
                if (!string.IsNullOrEmpty(d.targetPort))
                {
                    l.TargetInput = l.TargetNode.Def.InputIndex(d.targetPort);
                    if (l.TargetInput < 0) return $"entrée cible inconnue : {d.targetPort}";
                }
            }
            if (type == "normal" && (l.TargetNode == null || !l.TargetNode.Def.IsPortIn || l.TargetInput >= 0))
                return "un câble normal arrive sur un connecteur d'entrée du comportement";
            if (type == "reset" && l.TargetNode != null) return "un reset vise le comportement entier";
            return null;
        }

        public void ResetState(int seed)
        {
            ctx.Rng = new Rng(seed);
            foreach (var b in Behaviors) b.ResetState();
            foreach (var l in Links) { l.HoldTimer = 0f; l.Active = false; l.SourceValue = 0f; }
            Proposals.Clear();
            Commands.Clear();
            Contributors.Clear();
            Dominant = null;
        }

        /// <summary>Un pas de pensée : perceptions -> comportements -> liens -> fusion -> commandes.</summary>
        public void Step(SignalBoard board, float dt, float time)
        {
            ctx.Board = board; ctx.Dt = dt; ctx.Time = time;

            foreach (var b in Behaviors) b.BeginStep();

            // 1. Câbles : ils lisent l'état du pas précédent (comme des fils avec un petit délai),
            //    ce qui rend le résultat indépendant de l'ordre des comportements.
            foreach (var l in Links) ApplyLink(l, dt);

            // 2. Tous les comportements actifs pensent en parallèle.
            foreach (var b in Behaviors) if (b.Enabled) b.Evaluate(ctx);

            // 3. Actions émises : seules les commandes câblées à la couche motrice l'atteignent.
            Proposals.Clear();
            foreach (var b in Behaviors) { b.Activation = 0f; b.Contribution = 0f; }
            var seen = new HashSet<NodeRuntime>();
            foreach (var l in Links)
            {
                if (!l.IsMotor) continue;
                l.Active = false;
                l.SourceValue = l.SourceStrength = 0f;
                if (l.Error != null) continue;
                var b = l.Source;
                var n = l.SourceNode;
                if (!b.Enabled) continue;
                l.SourceValue = l.SourceStrength = n.RawActivation;
                if (n.RawActivation <= 0.001f || !seen.Add(n)) continue;
                var block = b.Blocked != BlockState.None ? b.Blocked : n.OutputBlock;
                Proposals.Add(new Proposal
                {
                    Behavior = b, Node = n, Link = l, Channel = n.Def.Channel, Weight = n.RawActivation,
                    Values = (float[])n.ActionValues.Clone(), Blocked = block
                });
                l.Active = block == BlockState.None;
                if (block == BlockState.None) b.Activation = Math.Max(b.Activation, n.RawActivation);
            }

            // 4. Fusion locale par canal
            Commands.Clear();
            var props = new List<Proposal>();
            var vecs = new List<float[]>();
            foreach (var ch in ChannelDef.All)
            {
                props.Clear(); vecs.Clear();
                foreach (var p in Proposals)
                    if (p.Channel == ch.Name && p.Blocked == BlockState.None && p.Weight > 0.001f)
                    {
                        props.Add(p);
                        vecs.Add(ch.ToVec(p.Values));
                    }
                var cmd = new ChannelCommand { Channel = ch.Name };
                if (props.Count > 0)
                {
                    var combined = Combiners.Get(RuleOf(ch.Name)).Combine(props, vecs, ch.VecSize, out float strength);
                    cmd.Active = true;
                    cmd.Values = ch.FromVec(combined);
                    cmd.Strength = strength;
                    foreach (var p in props) p.Behavior.Contribution += p.Contribution * ch.DominanceWeight;
                }
                Commands[ch.Name] = cmd;
            }

            // 5. États pour la visualisation, comportement dominant et contributeurs
            Dominant = null;
            Contributors.Clear();
            foreach (var b in Behaviors)
            {
                b.State = ComputeState(b);
                if (b.State == BehaviorState.Contributing)
                {
                    Contributors.Add(b);
                    if (Dominant == null || b.Contribution > Dominant.Contribution) Dominant = b;
                }
            }
            Contributors.Sort((x, y) => y.Contribution.CompareTo(x.Contribution));

            // 6. Ce que les câbles liront au pas suivant
            foreach (var b in Behaviors)
                b.ExportedActivation = b.Enabled && !b.ActivationBlocked ? b.RawActivation : 0f;
        }

        BehaviorState ComputeState(BehaviorRuntime b)
        {
            if (!b.Enabled) return BehaviorState.Disabled;
            if (b.RawActivation < 0.02f) return BehaviorState.Inactive;
            if (b.Contribution > 0.05f) return BehaviorState.Contributing;
            if (b.Blocked == BlockState.Suppressed) return BehaviorState.Suppressed;
            if (b.Blocked == BlockState.Inhibited) return BehaviorState.Inhibited;
            bool anyFree = false, anySuppressed = false, any = false;
            foreach (var p in Proposals)
            {
                if (p.Behavior != b) continue;
                any = true;
                if (p.Blocked == BlockState.None) anyFree = true;
                else if (p.Blocked == BlockState.Suppressed) anySuppressed = true;
            }
            if (!any) return BehaviorState.Active; // agit seulement par ses sorties vers d'autres comportements
            if (!anyFree && anySuppressed) return BehaviorState.Suppressed;
            if (!anyFree) return BehaviorState.Inhibited;
            return BehaviorState.Active;
        }

        /// <summary>Valeur et intensité que transporte un câble (état du pas précédent, perceptions du pas courant).</summary>
        void ReadSource(LinkRuntime l, out float v, out float s)
        {
            if (l.IsPerception) { v = ctx.Board != null ? ctx.Board.Get(l.Data.sourceNode) : 0f; s = 1f; return; }
            var n = l.SourceNode;
            if (n == null) { v = s = l.Source.ExportedActivation; return; }
            if (n.Def.IsAction) { v = s = n.RawActivation; return; }
            v = n.Output;
            if (n.Def.IsPortOut) s = n.Strength >= 0f ? n.Strength : l.Source.ExportedActivation;
            else s = n.Output;
        }

        void ApplyLink(LinkRuntime l, float dt)
        {
            if (l.IsMotor) return; // traité avec les propositions
            l.Active = false;
            bool on = l.Error == null && (l.IsPerception || l.Source.Enabled) && l.Target.Enabled;
            if (!on) { l.SourceValue = l.SourceStrength = 0f; l.HoldTimer = 0f; l.Above = false; return; }
            ReadSource(l, out float v, out float s);
            l.SourceValue = v;
            l.SourceStrength = s;
            var d = l.Data;

            switch (d.type)
            {
                case "modulate":
                {
                    float factor = Math.Max(0f, 1f + d.gain * v);
                    l.Active = Math.Abs(factor - 1f) > 0.01f;
                    if (l.TargetNode == null) l.Target.ModGain *= factor;
                    else if (l.TargetInput < 0) l.TargetNode.OutputMult *= factor;
                    else l.TargetNode.InputMult[l.TargetInput] *= factor;
                    return;
                }
                case "normal":
                {
                    // Plusieurs câbles sur une entrée : l'intensité la plus forte l'emporte. Une suppression passe avant.
                    l.Active = s > SignalOn;
                    var t = l.TargetNode;
                    if (!l.Active || t.ExternalSuppressed) return;
                    if (t.ExternalSet && t.ExternalStrength >= s) return;
                    t.ExternalSet = true; t.ExternalValue = v; t.ExternalStrength = s; t.ExternalBy = l;
                    return;
                }
                case "reset":
                {
                    bool above = s > d.threshold;
                    if (above && !l.Above)
                    {
                        l.Target.ResetInternal();
                        l.Target.LastReset = ctx.Time;
                        l.LastFire = ctx.Time;
                    }
                    l.Above = above;
                    l.Active = ctx.Time - l.LastFire < 0.5f;
                    return;
                }
            }

            // Inhibition et suppression : actives au-dessus du seuil, maintenues "hold" secondes.
            if (s > d.threshold) l.HoldTimer = Math.Max(d.hold, dt * 0.5f);
            else l.HoldTimer -= dt;
            if (l.HoldTimer <= 0f) { l.HoldTimer = 0f; return; }
            l.Active = true;

            if (d.type == "inhibit")
            {
                if (l.TargetsActivation) l.Target.ActivationBlocked = true;
                else if (l.TargetNode == null) { if (l.Target.Blocked == BlockState.None) l.Target.Blocked = BlockState.Inhibited; }
                else if (l.TargetInput < 0) l.TargetNode.OutputBlock = BlockState.Inhibited;
                else l.TargetNode.InputBlock[l.TargetInput] = BlockState.Inhibited;
                return;
            }

            // Suppression : la valeur de la source remplace celle de l'entrée visée.
            if (l.TargetNode == null) l.Target.Blocked = BlockState.Suppressed; // ancien format : comportement entier
            else if (l.TargetNode.Def.IsPortIn && l.TargetInput < 0)
            {
                var t = l.TargetNode;
                if (t.ExternalSuppressed && t.ExternalStrength >= s) return; // plusieurs suppressions : la plus forte
                t.ExternalSet = t.ExternalSuppressed = true;
                t.ExternalValue = v; t.ExternalStrength = s; t.ExternalBy = l;
            }
            else if (l.TargetInput < 0) l.TargetNode.OutputBlock = BlockState.Suppressed; // ancien format
            else
            {
                l.TargetNode.InputBlock[l.TargetInput] = BlockState.Suppressed;
                l.TargetNode.InputReplace[l.TargetInput] = v;
            }
        }
    }
}

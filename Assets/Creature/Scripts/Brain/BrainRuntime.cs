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
                if (OutputBlock == BlockState.Inhibited) v = 0f;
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

        public void ResetState()
        {
            foreach (var n in Nodes)
            {
                n.Output = n.PrevOutput = n.State0 = n.RawActivation = 0f;
                n.Evaluated = false;
            }
            RawActivation = Activation = Contribution = 0f;
        }
    }

    /// <summary>Lien d'interaction entre comportements, avec son état courant.</summary>
    public sealed class LinkRuntime
    {
        public readonly LinkData Data;
        public BehaviorRuntime Source, Target;
        public NodeRuntime SourceNode, TargetNode;
        public int TargetInput = -1;
        public float SourceValue;
        public float HoldTimer;
        public bool Active;
        public string Error;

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

        public BrainRuntime(BrainData data, Func<string, BehaviorData> library, int seed)
        {
            Data = data;
            Library = library;
            ctx.Rng = new Rng(seed);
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
                var l = new LinkRuntime(d) { Source = Find(d.source), Target = Find(d.target) };
                if (l.Source == null) l.Error = $"source inconnue : {d.source}";
                else if (l.Target == null) l.Error = $"cible inconnue : {d.target}";
                else
                {
                    if (!string.IsNullOrEmpty(d.sourceNode))
                    {
                        l.SourceNode = l.Source.Node(d.sourceNode);
                        if (l.SourceNode == null) l.Error = $"nœud source inconnu : {d.sourceNode}";
                    }
                    if (!string.IsNullOrEmpty(d.targetNode))
                    {
                        l.TargetNode = l.Target.Node(d.targetNode);
                        if (l.TargetNode == null) l.Error = $"nœud cible inconnu : {d.targetNode}";
                        else if (!string.IsNullOrEmpty(d.targetPort))
                        {
                            l.TargetInput = l.TargetNode.Def.InputIndex(d.targetPort);
                            if (l.TargetInput < 0) l.Error = $"entrée cible inconnue : {d.targetPort}";
                        }
                    }
                }
                if (l.Error != null) Errors.Add($"lien {d.id} : {l.Error}");
                Links.Add(l);
            }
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

            // 1. Liens : ils lisent l'état du pas précédent (comme des fils avec un petit délai),
            //    ce qui rend le résultat indépendant de l'ordre des comportements.
            foreach (var l in Links) ApplyLink(l, dt);

            // 2. Tous les comportements actifs pensent en parallèle.
            foreach (var b in Behaviors) if (b.Enabled) b.Evaluate(ctx);

            // 3. Actions émises
            Proposals.Clear();
            foreach (var b in Behaviors)
            {
                b.Activation = 0f;
                b.Contribution = 0f;
                if (!b.Enabled) continue;
                foreach (var n in b.Nodes)
                {
                    if (!n.Def.IsAction || n.RawActivation <= 0.001f) continue;
                    var block = b.Blocked != BlockState.None ? b.Blocked : n.OutputBlock;
                    Proposals.Add(new Proposal
                    {
                        Behavior = b, Node = n, Channel = n.Def.Channel, Weight = n.RawActivation,
                        Values = (float[])n.ActionValues.Clone(), Blocked = block
                    });
                    if (block == BlockState.None) b.Activation = Math.Max(b.Activation, n.RawActivation);
                }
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
        }

        BehaviorState ComputeState(BehaviorRuntime b)
        {
            if (!b.Enabled) return BehaviorState.Disabled;
            if (b.RawActivation < 0.02f) return BehaviorState.Inactive;
            if (b.Contribution > 0.05f) return BehaviorState.Contributing;
            if (b.Blocked == BlockState.Suppressed) return BehaviorState.Suppressed;
            if (b.Blocked == BlockState.Inhibited) return BehaviorState.Inhibited;
            bool anyFree = false, anySuppressed = false;
            foreach (var p in Proposals)
            {
                if (p.Behavior != b) continue;
                if (p.Blocked == BlockState.None) anyFree = true;
                else if (p.Blocked == BlockState.Suppressed) anySuppressed = true;
            }
            if (!anyFree && anySuppressed) return BehaviorState.Suppressed;
            if (!anyFree) return BehaviorState.Inhibited;
            return BehaviorState.Active;
        }

        void ApplyLink(LinkRuntime l, float dt)
        {
            l.Active = false;
            if (l.Error != null || !l.Source.Enabled || !l.Target.Enabled) { l.SourceValue = 0f; return; }
            l.SourceValue = l.SourceNode != null
                ? (l.SourceNode.Def.IsAction ? l.SourceNode.RawActivation : l.SourceNode.Output)
                : l.Source.RawActivation;

            var d = l.Data;
            if (d.type == "modulate")
            {
                float factor = Math.Max(0f, 1f + d.gain * l.SourceValue);
                l.Active = Math.Abs(factor - 1f) > 0.01f;
                if (l.TargetNode == null) l.Target.ModGain *= factor;
                else if (l.TargetInput < 0) l.TargetNode.OutputMult *= factor;
                else l.TargetNode.InputMult[l.TargetInput] *= factor;
                return;
            }

            // Inhibition et suppression : actives au-dessus du seuil, maintenues "hold" secondes.
            if (l.SourceValue > d.threshold) l.HoldTimer = Math.Max(d.hold, dt * 0.5f);
            else l.HoldTimer -= dt;
            if (l.HoldTimer <= 0f) { l.HoldTimer = 0f; return; }
            l.Active = true;

            var mode = d.type == "suppress" ? BlockState.Suppressed : BlockState.Inhibited;
            if (l.TargetNode == null)
            {
                if (l.Target.Blocked == BlockState.None || mode == BlockState.Suppressed) l.Target.Blocked = mode;
            }
            else if (l.TargetInput < 0)
            {
                l.TargetNode.OutputBlock = mode;
            }
            else
            {
                l.TargetNode.InputBlock[l.TargetInput] = mode;
                if (mode == BlockState.Suppressed) l.TargetNode.InputReplace[l.TargetInput] = l.SourceValue;
            }
        }
    }
}

using System;
using System.Collections.Generic;

namespace Creature.Brain
{
    public enum BlockState { None, Inhibited, Suppressed }

    /// <summary>
    /// État visible d'un comportement. Exécution (il tourne), activation (pertinence), expression (ses propositions passent)
    /// sont distinctes : NotSelected = il propose mais un sélecteur ne le retient pas ; Unmotivated = il tourne,
    /// mais sa pertinence est sous son seuil, donc il n'exprime aucune commande.
    /// </summary>
    public enum BehaviorState { Disabled, Inactive, Active, Contributing, Inhibited, Suppressed, NotSelected, Unmotivated }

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
        public float State1;   // seconde mémoire (ex. minuterie du Cap de promenade)

        // Effets des liens entre comportements (remis à zéro à chaque pas)
        public readonly BlockState[] InputBlock;
        public readonly float[] InputReplace;
        public readonly float[] InputMult;
        public BlockState OutputBlock;
        public float OutputMult = 1f;

        // Actions
        public float[] ActionValues = new float[0];
        public float RawActivation;
        public float ActionTarget;          // cible visée par l'action (0 = aucune)

        // Connecteurs (port_in / port_out)
        public float Strength = -1f;        // intensité publiée (port_out : -1 = activation du comportement)
        public float InternalValue;         // port_in : valeur de la logique interne (entrée "defaut") ; sense : valeur lue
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
            RawActivation = a * Behavior.Gain * Behavior.ModGain * OutputMult * Behavior.Expression;
            if (RawActivation < 0f) RawActivation = 0f;
            int n = Def.Inputs.Length - 1;
            if (ActionValues.Length != n) ActionValues = new float[n];
            for (int i = 0; i < n; i++) ActionValues[i] = In(i + 1);
            return RawActivation;
        }

        /// <summary>Action qui calcule elle-même ses paramètres (cible localisée -> angle, vitesse).</summary>
        public float SetAction(float activation, float target, params float[] values)
        {
            float a = activation < 0f ? 0f : (activation > 1f ? 1f : activation);
            RawActivation = a * Behavior.Gain * Behavior.ModGain * OutputMult * Behavior.Expression;
            if (RawActivation < 0f) RawActivation = 0f;
            ActionTarget = target;
            ActionValues = values;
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

        // Pertinence (activation graduelle, Maes). Sans câble ↑ entrant : 1, rien ne change.
        public bool Influenced;          // au moins un câble d'activation le vise
        public float ExciteSum;          // somme des influences reçues ce pas-ci
        public float PertinenceTarget = 1f;
        public float Pertinence = 1f;
        public bool Unmotivated;         // pertinence sous le seuil : tourne, n'exprime rien
        /// <summary>Facteur appliqué à ses actions : pertinence, ou 0 sous le seuil.</summary>
        public float Expression => Unmotivated ? 0f : Pertinence;

        /// <summary>Pertinence visée, puis lissée (inertie). Appelé après les câbles, avant l'évaluation.</summary>
        public void UpdatePertinence(float dt)
        {
            if (!Influenced) { PertinenceTarget = Pertinence = 1f; Unmotivated = false; return; }
            float t = Ref.activationBase + ExciteSum;
            PertinenceTarget = t < 0f ? 0f : (t > 1f ? 1f : t);
            float tau = Ref.activationInertia;
            Pertinence = tau <= dt ? PertinenceTarget : Pertinence + (PertinenceTarget - Pertinence) * (dt / tau);
            Unmotivated = Ref.activationThreshold > 0f && Pertinence < Ref.activationThreshold;
        }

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
                        n.Output = o.Output; n.PrevOutput = o.PrevOutput; n.State0 = o.State0; n.State1 = o.State1;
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
            ExciteSum = 0f;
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
            foreach (var n in Nodes) n.Output = n.PrevOutput = n.State0 = n.State1 = 0f;
        }

        public void ResetState()
        {
            foreach (var n in Nodes)
            {
                n.Output = n.PrevOutput = n.State0 = n.State1 = n.RawActivation = 0f;
                n.Evaluated = false;
            }
            RawActivation = Activation = Contribution = ExportedActivation = 0f;
            Pertinence = PertinenceTarget = Influenced ? Math.Max(0f, Math.Min(1f, Ref.activationBase)) : 1f;
            Unmotivated = false;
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
        public bool IsCommand;          // porte une commande : vers la couche motrice ou un sélecteur / combinateur
        public Proposal Proposal;       // commande : la proposition portée ce pas-ci (null = rien)
        public bool IsPerception;       // depuis une perception (Data.sourceNode = signal)
        public bool TargetsActivation;  // inhibition de la sortie "Activation"
        public StateRuntime SourceState, TargetState;           // bloc d'état interne
        public ResolverRuntime SourceResolver, TargetResolver;  // sélecteur / combinateur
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
        public readonly List<StateRuntime> States = new List<StateRuntime>();
        public readonly List<ResolverRuntime> Resolvers = new List<ResolverRuntime>();
        /// <summary>Variables d'état du corps (faim, fatigue...) : les sensations liées s'y branchent. Peut être null (tests).</summary>
        public readonly Func<string, StateVariable> Body;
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

        public BrainRuntime(BrainData data, Func<string, BehaviorData> library, int seed, Func<string, StateVariable> body = null)
        {
            Data = data;
            Library = library;
            Body = body;
            ctx.Rng = new Rng(seed);
            BrainMigration.Upgrade(data, library);
            Build();
            foreach (var st in States) InitValue(st);
        }

        public StateRuntime FindState(string id)
        {
            foreach (var s in States) if (s.Id == id) return s;
            return null;
        }

        public ResolverRuntime FindResolver(string id)
        {
            foreach (var r in Resolvers) if (r.Id == id) return r;
            return null;
        }

        /// <summary>Le nom d'un bloc quelconque (comportement, état, sélecteur / combinateur).</summary>
        public string BlockName(string id)
        {
            var b = Find(id); if (b != null) return b.Name;
            var s = FindState(id); if (s != null) return s.Name;
            var r = FindResolver(id); if (r != null) return r.Name;
            if (id == MotorId) return "Couche motrice";
            if (id == PerceptionId) return "Perceptions";
            var organ = OrganLibrary.OfBlock(id); if (organ != null) return organ.Label;
            return id;
        }

        static void InitValue(StateRuntime st)
        {
            if (st.Var == null) return;
            st.Var.Value = st.Data.initial;
            st.Var.Clamp();
            st.Var.Influence = st.Var.Trend = 0f;
        }

        void BuildStates()
        {
            var old = new Dictionary<string, StateRuntime>();
            foreach (var s in States) old[s.Id] = s;
            States.Clear();
            var bodyUsed = new HashSet<string>();
            if (Data.states != null)
                foreach (var d in Data.states)
                {
                    if (d == null || string.IsNullOrEmpty(d.id)) continue;
                    var def = StateLibrary.Get(d.kind);
                    var st = new StateRuntime(d, def);
                    StateVariable bodyVar = def != null && def.Body && Body != null ? Body(d.kind) : null;
                    if (bodyVar != null && !bodyUsed.Add(d.kind))
                    {
                        Errors.Add($"état {d.id} : la sensation « {def.Label} » du corps a déjà un bloc");
                        bodyVar = null;
                    }
                    if (bodyVar != null) { st.Var = bodyVar; st.BoundToBody = true; }
                    else if (old.TryGetValue(d.id, out var o) && o.Data == d && !o.BoundToBody) st.Var = o.Var;
                    else
                    {
                        st.Var = new StateVariable { Kind = d.kind };
                        st.Var.Value = d.initial;
                    }
                    st.Var.CopyParams(d);   // les paramètres du bloc s'appliquent (y compris à l'individu)
                    if (old.TryGetValue(d.id, out var prev)) { st.LastReset = prev.LastReset; st.Exported = prev.Exported; st.ExportedHigh = prev.ExportedHigh; }
                    States.Add(st);
                }
        }

        void BuildResolvers()
        {
            var old = new Dictionary<string, ResolverRuntime>();
            foreach (var r in Resolvers) old[r.Id] = r;
            Resolvers.Clear();
            if (Data.resolvers == null) return;
            foreach (var d in Data.resolvers)
            {
                if (d == null || string.IsNullOrEmpty(d.id)) continue;
                var r = new ResolverRuntime(d);
                if (old.TryGetValue(d.id, out var o) && o.Data == d) { r.Chosen = o.Chosen; r.ChosenSince = o.ChosenSince; r.Output = o.Output; r.LastReset = o.LastReset; }
                var ch = ChannelDef.Get(d.channel);
                if (ch == null) r.Error = "canal inconnu : " + d.channel;
                else if (!r.IsSelector && !ch.Combinable) r.Error = "les commandes « " + ch.Label + " » ne se combinent pas : utiliser un sélecteur";
                if (r.Error != null) Errors.Add($"{d.id} : {r.Error}");
                Resolvers.Add(r);
            }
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
            BuildStates();
            BuildResolvers();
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
            foreach (var b in Behaviors) b.Influenced = false;
            if (Data.links == null) { OrderResolvers(); return; }
            foreach (var d in Data.links)
            {
                if (d == null) continue;
                var l = new LinkRuntime(d);
                l.Error = Resolve(l);
                if (l.Error != null) Errors.Add($"lien {d.id} : {l.Error}");
                else if (l.Data.type == "excite" && l.Target != null) l.Target.Influenced = true;
                Links.Add(l);
            }
            OrderResolvers();
        }

        string Resolve(LinkRuntime l)
        {
            var d = l.Data;
            string type = d.type ?? "";
            if (type != "normal" && type != "inhibit" && type != "suppress" && type != "reset" && type != "modulate" && type != "excite")
                return $"type inconnu : {d.type}";

            // Source
            if (d.source == PerceptionId)
            {
                l.IsPerception = true;
                if (string.IsNullOrEmpty(d.sourceNode)) return "perception sans signal";
            }
            else if ((l.SourceState = FindState(d.source)) != null)
            {
                if (!string.IsNullOrEmpty(d.sourceNode) && d.sourceNode != StateRuntime.ValueOut && d.sourceNode != StateRuntime.HighOut)
                    return $"sortie d'état inconnue : {d.sourceNode}";
            }
            else if ((l.SourceResolver = FindResolver(d.source)) != null)
            {
                if (type != "normal") return "un sélecteur / combinateur ne transmet qu'une commande";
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

            // Couche motrice, ou sélecteur / combinateur (reçoivent des commandes)
            l.TargetResolver = FindResolver(d.target);
            if (d.target == MotorId || (l.TargetResolver != null && type == "normal"))
            {
                l.IsMotor = d.target == MotorId;
                l.IsCommand = true;
                string channel = l.IsMotor ? d.targetPort : l.TargetResolver.Data.channel;
                if (type != "normal") return "seul un câble normal peut transmettre une commande";
                string srcChannel = l.SourceResolver != null ? l.SourceResolver.Data.channel
                    : l.SourceNode != null && l.SourceNode.Def.IsAction ? l.SourceNode.Def.Channel : null;
                if (srcChannel == null) return "il faut une sortie de commande (nœud action, sélecteur ou combinateur)";
                if (ChannelDef.Get(channel) == null) return $"canal moteur inconnu : {channel}";
                if (l.IsMotor)
                {
                    var organ = OrganLibrary.OfChannel(channel);
                    if (organ == null) return $"le canal « {ChannelDef.Get(channel).Label} » n'existe plus (aucun organe ne l'exécute)";
                    if (!OrganLibrary.Has(Data, organ.Id)) return $"la créature n'a pas l'organe « {organ.Label} » (+ Action)";
                }
                if (srcChannel != channel) return $"commande {srcChannel} branchée sur le canal {channel}";
                if (l.SourceResolver != null && l.SourceResolver == l.TargetResolver) return "un bloc ne peut pas se recevoir lui-même";
                return null;
            }
            if (l.TargetResolver != null)
            {
                if (type != "inhibit" && type != "reset") return "un sélecteur / combinateur reçoit des commandes, une inhibition (sa sortie) ou un reset (sa mémoire)";
                if (!IntensitySource(l)) return "il faut une source d'intensité";
                return null;
            }
            l.TargetState = FindState(d.target);
            if (l.TargetState != null)
            {
                if (!IntensitySource(l)) return "un état reçoit une intensité ou une valeur, pas une commande";
                if (type == "excite" || type == "reset") return null;
                if (type == "inhibit")
                {
                    if (d.targetNode != StateRuntime.ValueOut && d.targetNode != StateRuntime.HighOut) return "l'inhibition vise une sortie de l'état";
                    return null;
                }
                return "un état reçoit des influences (↑), une inhibition de sortie ou un reset";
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
            if (type == "excite")
            {
                if (l.TargetNode != null) return "une influence d'activation vise le comportement entier (sa pertinence)";
                if (!IntensitySource(l)) return "une influence d'activation part d'une intensité ou d'une valeur";
            }
            return null;
        }

        /// <summary>La source transporte-t-elle une intensité (pas une commande) ?</summary>
        static bool IntensitySource(LinkRuntime l)
        {
            if (l.SourceResolver != null) return false;
            if (l.SourceNode != null && l.SourceNode.Def.IsAction) return false;
            return true;
        }

        public void ResetState(int seed)
        {
            ctx.Rng = new Rng(seed);
            foreach (var b in Behaviors) b.ResetState();
            foreach (var st in States) InitValue(st);
            foreach (var r in Resolvers) { r.ResetMemory(); r.Output = r.LastOutput = null; }
            foreach (var l in Links) { l.HoldTimer = 0f; l.Active = false; l.SourceValue = 0f; }
            Proposals.Clear();
            Commands.Clear();
            Contributors.Clear();
            Dominant = null;
        }

        readonly List<ResolverRuntime> resolverOrder = new List<ResolverRuntime>();

        /// <summary>Ordre des sélecteurs / combinateurs : ceux qui en alimentent d'autres d'abord (boucles : pas précédent).</summary>
        void OrderResolvers()
        {
            resolverOrder.Clear();
            var indeg = new Dictionary<ResolverRuntime, int>();
            foreach (var r in Resolvers) indeg[r] = 0;
            foreach (var l in Links)
                if (l.IsCommand && l.Error == null && l.SourceResolver != null && l.TargetResolver != null) indeg[l.TargetResolver]++;
            var ready = new Queue<ResolverRuntime>();
            foreach (var r in Resolvers) if (indeg[r] == 0) ready.Enqueue(r);
            var done = new HashSet<ResolverRuntime>();
            while (ready.Count > 0)
            {
                var r = ready.Dequeue();
                resolverOrder.Add(r); done.Add(r);
                foreach (var l in Links)
                    if (l.IsCommand && l.Error == null && l.SourceResolver == r && l.TargetResolver != null && !done.Contains(l.TargetResolver))
                        if (--indeg[l.TargetResolver] == 0) ready.Enqueue(l.TargetResolver);
            }
            foreach (var r in Resolvers) if (!done.Contains(r)) resolverOrder.Add(r);
        }

        /// <summary>
        /// Un pas de pensée : câbles -> états internes et pertinences -> comportements -> propositions
        /// -> sélecteurs / combinateurs -> fusion par canal -> commandes.
        /// </summary>
        /// <summary>Localisation des cibles par le corps (null dans les tests sans corps).</summary>
        public ITargetLocator Targets { get => ctx.Targets; set => ctx.Targets = value; }
        /// <summary>Rotation du corps (rad/s) au dernier pas : pour les nœuds qui gardent un cap fixe dans le monde.</summary>
        public float BodyYawRate { get => ctx.YawRate; set => ctx.YawRate = value; }

        public void Step(SignalBoard board, float dt, float time)
        {
            ctx.Board = board; ctx.Dt = dt; ctx.Time = time;

            foreach (var b in Behaviors) b.BeginStep();
            foreach (var st in States) { st.ValueBlocked = st.HighBlocked = false; if (st.Var != null) st.Var.Influence = 0f; }
            foreach (var r in Resolvers) { r.Blocked = BlockState.None; r.Inputs.Clear(); }

            // 1. Câbles : ils lisent l'état du pas précédent (comme des fils avec un petit délai),
            //    ce qui rend le résultat indépendant de l'ordre des blocs.
            foreach (var l in Links) ApplyLink(l, dt);

            // 2. États internes du cerveau : dynamique propre + influences reçues.
            //    Les sensations liées au corps sont intégrées par le corps (au pas suivant, avec repas, effort...).
            foreach (var st in States) if (!st.BoundToBody && st.Var != null) st.Var.Integrate(dt);

            // 3. Pertinence des comportements (influences ↑), puis tous pensent en parallèle.
            foreach (var b in Behaviors) if (b.Enabled) b.UpdatePertinence(dt);
            foreach (var b in Behaviors) if (b.Enabled) b.Evaluate(ctx);

            // 4. Actions émises : seules les commandes câblées (couche motrice, sélecteur, combinateur) partent.
            Proposals.Clear();
            foreach (var b in Behaviors) { b.Activation = 0f; b.Contribution = 0f; }
            var seen = new HashSet<(NodeRuntime, ResolverRuntime)>();
            foreach (var l in Links)
            {
                if (!l.IsCommand) continue;
                l.Active = false;
                l.SourceValue = l.SourceStrength = 0f;
                if (l.Error != null || l.SourceResolver != null) continue;
                var b = l.Source;
                var n = l.SourceNode;
                if (!b.Enabled) continue;
                l.SourceValue = l.SourceStrength = n.RawActivation;
                if (n.RawActivation <= 0.001f || !seen.Add((n, l.TargetResolver))) continue;
                var block = b.Blocked != BlockState.None ? b.Blocked : n.OutputBlock;
                var p = new Proposal
                {
                    Behavior = b, Node = n, Link = l, Channel = n.Def.Channel, Weight = n.RawActivation,
                    Values = (float[])n.ActionValues.Clone(), Blocked = block, To = l.TargetResolver, Target = n.ActionTarget
                };
                Proposals.Add(p);
                if (l.TargetResolver != null) l.TargetResolver.Inputs.Add(p);
                l.Active = block == BlockState.None;
                if (block == BlockState.None) b.Activation = Math.Max(b.Activation, n.RawActivation);
            }

            // 5. Sélecteurs et combinateurs, chacun sur son canal, avec ce qu'on lui a câblé.
            foreach (var r in resolverOrder)
            {
                foreach (var l in Links)
                {
                    if (!l.IsCommand || l.Error != null || l.TargetResolver != r || l.SourceResolver == null) continue;
                    var src = l.SourceResolver.Output;
                    if (src == null) continue;
                    var fw = Forward(src, l, r);
                    Proposals.Add(fw);
                    r.Inputs.Add(fw);
                    l.Active = fw.Blocked == BlockState.None;
                    l.SourceValue = l.SourceStrength = fw.Weight;
                }
                if (r.Error != null) { r.LastOutput = r.Output; r.Output = null; foreach (var p in r.Inputs) p.Rejected = true; continue; }
                r.Resolve(ctx, ChannelDef.Get(r.Data.channel));
            }
            foreach (var l in Links)
            {
                if (!l.IsCommand || l.Error != null || l.SourceResolver == null || l.TargetResolver != null) continue;
                var src = l.SourceResolver.Output;
                if (src == null) continue;
                var fw = Forward(src, l, null);
                Proposals.Add(fw);
                l.Active = fw.Blocked == BlockState.None;
                l.SourceValue = l.SourceStrength = fw.Weight;
            }

            // Un câble vers un sélecteur / combinateur est « actif » si sa proposition est retenue.
            foreach (var l in Links) if (l.IsCommand) l.Proposal = null;
            foreach (var p in Proposals)
            {
                if (p.Link == null) continue;
                p.Link.Proposal = p;
                if (p.To != null) p.Link.Active = p.Blocked == BlockState.None && !p.Rejected;
            }

            // 6. Fusion locale par canal (couche motrice)
            Commands.Clear();
            var props = new List<Proposal>();
            var vecs = new List<float[]>();
            foreach (var ch in ChannelDef.All)
            {
                props.Clear(); vecs.Clear();
                foreach (var p in Proposals)
                    if (p.To == null && p.Channel == ch.Name && p.Blocked == BlockState.None && p.Weight > 0.001f)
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
                    float best = -1f;
                    foreach (var p in props) if (p.Contribution > best) { best = p.Contribution; cmd.Target = p.Target; }
                    foreach (var p in props) Credit(p, p.Contribution * ch.DominanceWeight, 0);
                }
                Commands[ch.Name] = cmd;
            }

            // 7. États pour la visualisation, comportement dominant et contributeurs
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

            // 8. Ce que les câbles liront au pas suivant
            foreach (var b in Behaviors)
                b.ExportedActivation = b.Enabled && !b.ActivationBlocked ? b.RawActivation : 0f;
            foreach (var st in States)
            {
                st.Exported = st.ValueBlocked ? 0f : st.Value;
                st.ExportedHigh = st.HighBlocked ? 0f : (st.High ? 1f : 0f);
            }
        }

        /// <summary>Copie d'une proposition de sélecteur / combinateur, portée par un câble vers sa cible.</summary>
        static Proposal Forward(Proposal src, LinkRuntime l, ResolverRuntime to)
        {
            var p = new Proposal
            {
                Behavior = src.Behavior, Node = src.Node, Link = l, Channel = src.Channel, Weight = src.Weight,
                Values = (float[])src.Values.Clone(), Blocked = src.Blocked, FromResolver = l.SourceResolver, To = to, Target = src.Target
            };
            p.Origins.Add((src, 1f));
            return p;
        }

        /// <summary>Répartit la part d'une commande finale entre les comportements d'origine (à travers sélecteurs et combinateurs).</summary>
        static void Credit(Proposal p, float amount, int depth)
        {
            if (p.Origins.Count == 0 || depth > 16) { if (p.Behavior != null) p.Behavior.Contribution += amount; return; }
            foreach (var os in p.Origins) Credit(os.p, amount * os.share, depth + 1);
        }

        BehaviorState ComputeState(BehaviorRuntime b)
        {
            if (!b.Enabled) return BehaviorState.Disabled;
            if (b.Unmotivated) return BehaviorState.Unmotivated;
            if (b.RawActivation < 0.02f) return BehaviorState.Inactive;
            if (b.Contribution > 0.05f) return BehaviorState.Contributing;
            if (b.Blocked == BlockState.Suppressed) return BehaviorState.Suppressed;
            if (b.Blocked == BlockState.Inhibited) return BehaviorState.Inhibited;
            bool anyFree = false, anySuppressed = false, any = false, anyKept = false;
            foreach (var p in Proposals)
            {
                if (p.Behavior != b || p.FromResolver != null) continue;
                any = true;
                if (p.Blocked == BlockState.None) { anyFree = true; if (!p.Rejected) anyKept = true; }
                else if (p.Blocked == BlockState.Suppressed) anySuppressed = true;
            }
            if (!any) return BehaviorState.Active; // agit seulement par ses sorties vers d'autres comportements
            if (!anyFree && anySuppressed) return BehaviorState.Suppressed;
            if (!anyFree) return BehaviorState.Inhibited;
            if (!anyKept) return BehaviorState.NotSelected;
            return BehaviorState.Active;
        }

        /// <summary>Valeur et intensité que transporte un câble (état du pas précédent, perceptions du pas courant).</summary>
        void ReadSource(LinkRuntime l, out float v, out float s)
        {
            if (l.IsPerception) { v = ctx.Board != null ? ctx.Board.Get(l.Data.sourceNode) : 0f; s = 1f; return; }
            if (l.SourceState != null)
            {
                v = s = l.Data.sourceNode == StateRuntime.HighOut ? l.SourceState.ExportedHigh : l.SourceState.Exported;
                return;
            }
            var n = l.SourceNode;
            if (n == null) { v = s = l.Source.ExportedActivation; return; }
            if (n.Def.IsAction) { v = s = n.RawActivation; return; }
            v = n.Output;
            if (n.Def.IsPortOut) s = n.Strength >= 0f ? n.Strength : l.Source.ExportedActivation;
            else s = n.Output;
        }

        void ApplyLink(LinkRuntime l, float dt)
        {
            if (l.IsCommand) return; // traité avec les propositions
            l.Active = false;
            bool srcOn = l.IsPerception || l.SourceState != null || (l.Source != null && l.Source.Enabled);
            bool tgtOn = l.TargetState != null || l.TargetResolver != null || (l.Target != null && l.Target.Enabled);
            bool on = l.Error == null && srcOn && tgtOn;
            if (!on) { l.SourceValue = l.SourceStrength = 0f; l.HoldTimer = 0f; l.Above = false; return; }
            ReadSource(l, out float v, out float s);
            l.SourceValue = v;
            l.SourceStrength = s;
            var d = l.Data;

            switch (d.type)
            {
                case "excite":
                {
                    // Influence graduelle : s'ajoute, ne bloque ni ne remplace rien.
                    float amount = d.gain * v;
                    l.Active = Math.Abs(amount) > 0.001f;
                    if (l.TargetState != null) { if (l.TargetState.Var != null) l.TargetState.Var.Influence += amount; }
                    else l.Target.ExciteSum += amount;
                    return;
                }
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
                        if (l.TargetState != null) { InitValue(l.TargetState); l.TargetState.LastReset = ctx.Time; }
                        else if (l.TargetResolver != null) { l.TargetResolver.ResetMemory(); l.TargetResolver.LastReset = ctx.Time; }
                        else { l.Target.ResetInternal(); l.Target.LastReset = ctx.Time; }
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
                if (l.TargetState != null) { if (d.targetNode == StateRuntime.HighOut) l.TargetState.HighBlocked = true; else l.TargetState.ValueBlocked = true; }
                else if (l.TargetResolver != null) l.TargetResolver.Blocked = BlockState.Inhibited;
                else if (l.TargetsActivation) l.Target.ActivationBlocked = true;
                else if (l.TargetNode == null) { if (l.Target.Blocked == BlockState.None) l.Target.Blocked = BlockState.Inhibited; }
                else if (l.TargetInput < 0) l.TargetNode.OutputBlock = BlockState.Inhibited;
                else l.TargetNode.InputBlock[l.TargetInput] = BlockState.Inhibited;
                return;
            }

            // Suppression : la valeur de la source remplace celle de l'entrée visée.
            if (l.TargetNode == null) l.Target.Blocked = BlockState.Suppressed; // ancien format : comportement entier
            else if ((l.TargetNode.Def.IsPortIn || l.TargetNode.Def.Type == "sense") && l.TargetInput < 0)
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

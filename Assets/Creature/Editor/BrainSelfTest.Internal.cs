// Tests des ajouts : états internes, pertinence (câbles ↑), sélecteurs et combinateurs.
// Aucun préréglage ni comportement fourni ne les utilise : ces tests construisent leurs propres petits cerveaux.
using System;
using System.Collections.Generic;
using Creature.Brain;

namespace Creature.EditorTools
{
    static partial class BrainSelfTest
    {
        static void RunInternalStateTests()
        {
            Try("État interne : dynamique et influences, indépendante du pas de temps", StateDynamics);
            Try("Sensation liée au corps : même variable, influences transmises au corps", BodySensation);
            Try("Pertinence : 1 sans câble ↑, sinon base + influences ; seuil = n'exprime rien", Pertinence);
            Try("Sélecteur : poids maximal, propositions non retenues, inertie", SelectorMax);
            Try("Sélecteur : tirage selon les poids, reproductible avec la graine", SelectorProba);
            Try("Combinateur : moyenne de directions ; refusé pour « manger »", CombinerAverage);
            Try("Inhibition de la sortie d'un sélecteur ; types de commandes vérifiés", ResolverInhibitAndTypes);
            Try("Fournis : aucun préréglage n'utilise états, sélecteurs ou câbles ↑", NothingPrewired);
        }

        static BrainData Data(BehaviorData[] behaviors, out Func<string, BehaviorData> lib, params LinkData[] links)
        {
            var map = new Dictionary<string, BehaviorData>();
            var refs = new List<BehaviorRef>();
            foreach (var b in behaviors) { map[b.id] = b; refs.Add(new BehaviorRef { behavior = b.id, instance = b.id }); }
            lib = id => map.TryGetValue(id ?? "", out var x) ? x : null;
            return new BrainData { id = "test", version = BrainMigration.CurrentVersion, organs = OrganLibrary.AllPhysicalIds(), behaviors = refs.ToArray(), links = links,
                                   channels = new[] { new ChannelRule { channel = "move", rule = "direct" } } };
        }

        static LinkData Cmd(string src, string srcNode, string tgt, string port = "") =>
            new LinkData { id = "cmd" + src + ">" + tgt + port, type = "normal", source = src, sourceNode = srcNode, target = tgt, targetNode = "", targetPort = port, threshold = 0f };

        static void RunSteps(BrainRuntime b, SignalBoard board, int n, float dt, ref float t)
        {
            for (int i = 0; i < n; i++) { b.Step(board, dt, t); t += dt; }
        }

        static void StateDynamics()
        {
            foreach (float dt in new[] { 0.02f, 0.005f })
            {
                var data = Data(new BehaviorData[0], out var lib, new LinkData { id = "p>s", type = "excite", source = "perception", sourceNode = "p", target = "etat_stress", gain = 0.5f });
                Check(GraphEditing.AddState(data, "stress", out _) != null, "ajout du bloc Stress");
                var b = new BrainRuntime(data, lib, 1);
                Check(b.Errors.Count == 0, "erreurs : " + string.Join(" ; ", b.Errors));
                var st = b.FindState("etat_stress");
                var board = new SignalBoard();
                float t = 0f;
                board.Set("p", 1f);
                RunSteps(b, board, (int)Math.Round(1f / dt), dt, ref t);
                Near(st.Value, 0.45f, "stress après 1 s d'influence (+0,5/s, retour 0,05/s), pas " + dt);
                board.Set("p", 0f);
                RunSteps(b, board, (int)Math.Round(2f / dt), dt, ref t);
                Near(st.Value, 0.35f, "stress après 2 s sans influence (retour 0,05/s), pas " + dt);
            }
        }

        static void BodySensation()
        {
            var hunger = StateLibrary.Get("faim").NewVariable();
            var data = Data(new BehaviorData[0], out var lib, new LinkData { id = "p>f", type = "excite", source = "perception", sourceNode = "p", target = "etat_faim", gain = 0.25f });
            GraphEditing.AddState(data, "faim", out _);
            Check(GraphEditing.AddState(data, "faim", out _) == null, "une seule Faim par corps");
            var b = new BrainRuntime(data, lib, 1, k => k == "faim" ? hunger : null);
            var st = b.FindState("etat_faim");
            Check(st.BoundToBody && st.Var == hunger, "le bloc Faim doit être la faim du corps");
            var board = new SignalBoard();
            board.Set("p", 1f);
            float t = 0f;
            RunSteps(b, board, 1, 0.02f, ref t);
            Near(hunger.Influence, 0.25f, "influence envoyée au corps");
            Near(st.Value, 0.5f, "le cerveau ne fait pas évoluer lui-même une sensation du corps");
        }

        static void Pertinence()
        {
            var data = Data(new[] { Emitter("a", 0.3f, 1f) }, out var lib, Cmd("a", "move", BrainRuntime.MotorId, "move"));
            var b = new BrainRuntime(data, lib, 1);
            var board = new SignalBoard();
            float t = 0f;
            RunSteps(b, board, 3, 0.02f, ref t);
            Near(b.Find("a").RawActivation, 1f, "sans câble ↑, rien ne change");

            var list = new List<LinkData>(data.links) { new LinkData { id = "p>a", type = "excite", source = "perception", sourceNode = "p", target = "a", gain = 1f } };
            data.links = list.ToArray();
            data.behaviors[0].activationInertia = 0f;
            b = new BrainRuntime(data, lib, 1);
            Check(b.Errors.Count == 0, "erreurs : " + string.Join(" ; ", b.Errors));
            board.Set("p", 0.6f);
            RunSteps(b, board, 3, 0.02f, ref t);
            var a = b.Find("a");
            Near(a.Pertinence, 0.6f, "pertinence = base 0 + 1 × 0,6");
            Near(a.RawActivation, 0.6f, "la pertinence multiplie ses propositions");
            Check(b.Commands["move"].Active, "il s'exprime");

            data.behaviors[0].activationThreshold = 0.7f;
            RunSteps(b, board, 2, 0.02f, ref t);
            Check(a.State == BehaviorState.Unmotivated, "sous le seuil : peu motivé, et non " + a.State);
            Check(!b.Commands["move"].Active, "sous le seuil : aucune commande");
        }

        static BrainRuntime TwoToResolver(string kind, string mode, float wa, float wb, float angA, float angB, out BrainData data, int seed = 1)
        {
            var a = Emitter("a", angA, wa);
            var bb = Emitter("b", angB, wb);
            data = Data(new[] { a, bb }, out var lib);
            var r = GraphEditing.AddResolver(data, kind, "move", out _);
            r.mode = mode;
            data.links = new[] { Cmd("a", "move", r.id), Cmd("b", "move", r.id), Cmd(r.id, "", BrainRuntime.MotorId, "move") };
            var b = new BrainRuntime(data, lib, seed);
            Check(b.Errors.Count == 0, "erreurs : " + string.Join(" ; ", b.Errors));
            return b;
        }

        static void SelectorMax()
        {
            var b = TwoToResolver("selector", "max", 0.8f, 0.4f, 0.5f, -0.5f, out var data);
            var board = new SignalBoard();
            float t = 0f;
            RunSteps(b, board, 3, 0.02f, ref t);
            var cmd = b.Commands["move"];
            Check(cmd.Active, "une commande sort");
            Near(cmd.Values[0], 0.5f, "le plus fort (a) est retenu");
            Check(b.Find("b").State == BehaviorState.NotSelected, "b propose mais n'est pas retenu, état " + b.Find("b").State);
            Check(b.Find("a").State == BehaviorState.Contributing, "a contribue");
            // inertie : a faiblit à 0,35 mais reste retenu (0,35 × 1,5 > 0,4)
            data.resolvers[0].inertia = 0.5f;
            b.Find("a").Node("move").SetParam("activation", 0.35f);
            RunSteps(b, board, 3, 0.02f, ref t);
            Near(b.Commands["move"].Values[0], 0.5f, "avec inertie, a garde la commande");
            data.resolvers[0].inertia = 0f;
            RunSteps(b, board, 2, 0.02f, ref t);
            Near(b.Commands["move"].Values[0], -0.5f, "sans inertie, b l'emporte");
        }

        static string ProbaSequence(int seed)
        {
            var b = TwoToResolver("selector", "proba", 0.5f, 0.5f, 0.5f, -0.5f, out _, seed);
            var board = new SignalBoard();
            float t = 0f;
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < 200; i++) { RunSteps(b, board, 1, 0.02f, ref t); sb.Append(b.Commands["move"].Values[0] > 0f ? 'a' : 'b'); }
            return sb.ToString();
        }

        static void SelectorProba()
        {
            string s1 = ProbaSequence(3), s2 = ProbaSequence(3);
            Check(s1 == s2, "même graine, mêmes tirages");
            Check(s1.Contains("a") && s1.Contains("b"), "à poids égaux, les deux sont parfois choisis");
        }

        static void CombinerAverage()
        {
            var b = TwoToResolver("combiner", "average", 0.8f, 0.8f, 0f, (float)Math.PI / 2f, out _);
            var board = new SignalBoard();
            float t = 0f;
            RunSteps(b, board, 3, 0.02f, ref t);
            Near(b.Commands["move"].Values[0], (float)Math.PI / 4f, "direction résultante à 45°");
            Check(b.Find("a").State == BehaviorState.Contributing && b.Find("b").State == BehaviorState.Contributing, "les deux contribuent");
            var data = new BrainData { id = "x" };
            Check(GraphEditing.AddResolver(data, "combiner", "eat", out _) == null, "« manger » ne se combine pas");
            Check(GraphEditing.AddResolver(data, "selector", "eat", out _) != null, "un sélecteur pour « manger » est permis");
        }

        static void ResolverInhibitAndTypes()
        {
            var b = TwoToResolver("selector", "max", 0.8f, 0.4f, 0.5f, -0.5f, out var data);
            string id = data.resolvers[0].id;
            var list = new List<LinkData>(data.links) { new LinkData { id = "p-|r", type = "inhibit", source = "perception", sourceNode = "p", target = id, targetNode = "", threshold = 0.5f } };
            data.links = list.ToArray();
            b.Build();
            Check(b.Errors.Count == 0, "erreurs : " + string.Join(" ; ", b.Errors));
            var board = new SignalBoard();
            board.Set("p", 1f);
            float t = 0f;
            RunSteps(b, board, 3, 0.02f, ref t);
            Check(!b.Commands["move"].Active, "sortie du sélecteur inhibée : rien ne passe");
            Check(b.FindResolver(id).Output != null, "le sélecteur a quand même choisi (il tourne)");
            var look = GraphEditing.AddResolver(data, "selector", "look", out _);
            b.Build();
            Check(GraphEditing.CanConnect(b, new GraphEditing.Endpoint("a", "move"), new GraphEditing.Endpoint(look.id, GraphEditing.ResolverIn), GraphEditing.TargetKind.Proposal) != null,
                  "une commande Déplacement ne va pas dans un sélecteur de Regard");
            Check(GraphEditing.CanConnect(b, new GraphEditing.Endpoint("perception", "p"), new GraphEditing.Endpoint("a", null), GraphEditing.TargetKind.Excite) == null,
                  "une perception peut favoriser un comportement");
        }

        static void NothingPrewired()
        {
            foreach (var asset in UnityEngine.Resources.LoadAll<UnityEngine.TextAsset>("Presets"))
            {
                var d = UnityEngine.JsonUtility.FromJson<BrainData>(asset.text);
                Check(d.states == null || d.states.Length == 0, asset.name + " : contient des états");
                Check(d.resolvers == null || d.resolvers.Length == 0, asset.name + " : contient des sélecteurs");
                if (d.links != null) foreach (var l in d.links) Check(l.type != "excite", asset.name + " : contient un câble ↑");
            }
        }
    }
}

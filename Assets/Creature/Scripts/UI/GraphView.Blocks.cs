using System.Collections.Generic;
using Creature.Brain;
using UnityEngine;
using UnityEngine.UIElements;

namespace Creature.UI
{
    /// <summary>Inspecteur des blocs d'état interne et des sélecteurs / combinateurs (vue générale).</summary>
    public sealed partial class GraphView
    {
        void BuildStateInspector(StateRuntime st)
        {
            var d = st.Data;
            Title(st.Name);
            Note((st.Def != null ? StateLibrary.FamilyLabel(st.Def.Family) : "État interne") + (st.BoundToBody ? " · liée au corps de l'individu" : " · propre au cerveau"));
            if (st.Def != null) Note(st.Def.Description + " " + st.Def.Dynamics);
            ButtonRow(Small("← Composition", () => { selectedBlock = null; BuildInspector(); }),
                      Small("Retirer du cerveau (Suppr)", () => RemoveBlock(st.Id)));
            Row("Nom", HudView.Field(d.name, v => { if (!string.IsNullOrWhiteSpace(v)) { d.name = v.Trim(); sim.ApplyEdit(true); } }));

            var live = Note("");
            inspectorUpdaters.Add(() =>
            {
                float tr = st.Var != null ? st.Var.Trend : 0f;
                live.text = "Valeur : " + Mathf.RoundToInt(st.Value * 100f) + "/100 (" + F(st.Value) + ")" +
                            " · évolution " + (tr >= 0f ? "+" : "−") + F(Mathf.Abs(tr)) + "/s" +
                            (st.Var != null && Mathf.Abs(st.Var.Influence) > 0.0005f ? " · influences reçues " + F(st.Var.Influence) + "/s" : "") +
                            (st.High ? " · élevé" : "");
                live.style.color = HudView.TextColor;
            });

            Section("Dynamique (par seconde de simulation)");
            Note("Chaque seconde : valeur + vitesse + sensibilité × influences reçues (câbles ↑), puis retour vers le repos à la vitesse « retour ». " +
                 "Elle suit le temps simulé : même résultat à toutes les vitesses de simulation." +
                 (st.BoundToBody ? " Pour une sensation, c'est le corps qui applique ces réglages (repas, effort, blessure) : ce sont les caractéristiques de l'individu." : ""));
            StateParam(st, "Valeur initiale", d.initial, v => d.initial = v);
            StateParam(st, "Vitesse", d.rate, v => d.rate = v);
            StateParam(st, "Retour", d.decay, v => d.decay = Mathf.Max(0f, v));
            StateParam(st, "Repos", d.baseline, v => d.baseline = v);
            StateParam(st, "Sensibilité", d.sensitivity, v => d.sensitivity = v);
            StateParam(st, "Minimum", d.min, v => d.min = v);
            StateParam(st, "Maximum", d.max, v => d.max = v);
            StateParam(st, "Seuil « Élevé »", d.high, v => d.high = v);
            Note("Valeurs de 0 à 1 (affichées sur 100). Le reset (↺) remet la valeur initiale.");

            Section("Câbles");
            Note("Sorties : « Valeur » (graduelle) et « Élevé » (1 au-dessus du seuil). Entrées : ↑ influences, ↺ reset, − à gauche d'une sortie pour l'inhiber.");
            CableList(st.Id);
        }

        void StateParam(StateRuntime st, string label, float value, System.Action<float> set)
        {
            Row(label, HudView.NumberField(value, v =>
            {
                set(v);
                st.Var?.CopyParams(st.Data);   // appliqué tout de suite, sans toucher à la valeur courante
                st.Var?.Clamp();
            }));
        }

        void BuildResolverInspector(ResolverRuntime r)
        {
            var d = r.Data;
            var ch = ChannelDef.Get(d.channel);
            Title(r.Name);
            Note(r.IsSelector
                ? "Sélecteur : reçoit des propositions pour ce canal et n'en transmet qu'une. Les autres ne sont pas désactivées : elles restent visibles, « non retenues », et peuvent l'emporter au pas suivant."
                : "Combinateur : fusionne les propositions compatibles de ce canal (par exemple des directions) en une seule commande résultante.");
            if (r.Error != null) { var e = Note("Erreur : " + r.Error); e.style.color = Warn; }
            ButtonRow(Small("← Composition", () => { selectedBlock = null; BuildInspector(); }),
                      Small("Retirer du cerveau (Suppr)", () => RemoveBlock(r.Id)));
            Row("Nom", HudView.Field(d.name ?? "", v => { d.name = string.IsNullOrWhiteSpace(v) ? null : v.Trim(); sim.ApplyEdit(true); }));
            Note("Canal : " + (ch != null ? ch.Label : d.channel) + ".");

            var modes = new List<string>(r.IsSelector ? ResolverModes.SelectorModes : ResolverModes.CombinerModes);
            var labels = new List<string>();
            foreach (var m in modes) labels.Add(ResolverModes.Label(d.kind, m));
            Row("Mode", HudView.Dropdown(labels, Mathf.Max(0, modes.IndexOf(d.mode)), i =>
            {
                if (i < 0) return;
                d.mode = modes[i];
                sim.ApplyEdit(true);
            }));
            Row("Seuil", HudView.NumberField(d.threshold, v => d.threshold = Mathf.Max(0f, v)));
            Note("Une proposition dont le poids est sous le seuil n'est pas candidate.");
            if (r.IsSelector)
            {
                Row("Inertie", HudView.NumberField(d.inertia, v => d.inertia = Mathf.Max(0f, v)));
                Note("Bonus pour la proposition déjà retenue : son poids compte × (1 + inertie). Favorise le comportement engagé.");
                Row("Durée min. (s)", HudView.NumberField(d.hold, v => d.hold = Mathf.Max(0f, v)));
                Note("Une décision est gardée au moins cette durée (tant que la proposition existe). Utile surtout pour le tirage, qui sinon changerait à chaque pas.");
                Row("Aléatoire", HudView.NumberField(d.randomness, v => d.randomness = Mathf.Clamp01(v)));
                Note("Part de hasard (0 à 1) : probabilité, à chaque décision, de choisir un candidat au hasard. Le hasard suit la graine de l'expérience (reset identique).");
            }

            Section("En ce moment");
            var live = Note("");
            inspectorUpdaters.Add(() =>
            {
                var sb = new System.Text.StringBuilder();
                foreach (var p in r.Inputs)
                {
                    string who = p.Behavior != null ? p.Behavior.Name : "?";
                    if (p.FromResolver != null) who = p.FromResolver.Name + " (" + who + ")";
                    string st = p.Blocked != BlockState.None ? "bloquée" : p.Rejected ? "non retenue" : r.IsSelector ? "retenue" : "part " + Mathf.RoundToInt(p.Contribution * 100f) + " %";
                    sb.Append("• ").Append(who).Append(" : poids ").Append(F(p.Weight)).Append(" · ").Append(ProposalText(p)).Append(" → ").Append(st).Append("\n");
                }
                if (r.Inputs.Count == 0) sb.Append("Aucune proposition reçue.\n");
                sb.Append(r.Output == null ? "Transmet : rien." : "Transmet : " + ProposalText(r.Output) + " (poids " + F(r.Output.Weight) + ")" + (r.Blocked != BlockState.None ? ", mais sa sortie est inhibée." : "."));
                live.text = sb.ToString();
                live.style.color = HudView.TextColor;
            });

            Section("Câbles");
            CableList(r.Id);
        }

        void CableList(string id)
        {
            int n = 0;
            foreach (var l in sim.Brain.Links)
            {
                if (l.Data.source != id && l.Data.target != id) continue;
                n++;
                var link = l;
                var btn = Small(CableSentence(l), () => { selectedLink = link.Data; selectedBlock = null; BuildInspector(); });
                btn.style.whiteSpace = WhiteSpace.Normal;
                btn.style.height = StyleKeyword.Auto;
                btn.style.minHeight = 22;
                btn.style.unityTextAlign = TextAnchor.MiddleLeft;
                btn.style.color = l.Error != null ? Warn : CableColor(KindOf(l));
                inspector.Add(btn);
            }
            if (n == 0) Note("Aucun câble : ce bloc n'agit sur rien tant qu'on ne le relie pas.");
        }
    }
}

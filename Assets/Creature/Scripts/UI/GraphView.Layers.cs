using System.Collections.Generic;
using Creature.Brain;
using UnityEngine;
using UnityEngine.UIElements;

namespace Creature.UI
{
    /// <summary>
    /// Blocs « couches » de la vue générale : Perceptions (le monde et le corps en mouvement),
    /// Sensations internes (signaux interne.* du corps) et Couche motrice.
    /// Lignes regroupées par famille, libellés lisibles (nom technique en infobulle), jauges en direct.
    /// L'affichage seulement change : les comportements lisent toujours les mêmes signaux.
    /// </summary>
    public sealed partial class GraphView
    {
        /// <summary>Bloc d'affichage des signaux interne.* (ses sorties sont des perceptions pour le moteur).</summary>
        const string InternalId = "@interne";
        const float SectionH = 16f;   // ligne de titre de famille
        const float MotorRowH = 40f;  // une ligne par canal moteur

        static bool IsLayer(string id) => id == BrainRuntime.PerceptionId || id == BrainRuntime.MotorId || id == InternalId;
        static bool IsSignalBlock(string id) => id == BrainRuntime.PerceptionId || id == InternalId;

        /// <summary>Famille (ordre, titre) et libellé lisible d'un signal.</summary>
        static (int order, string group, string label) SignalInfo(string s)
        {
            if (string.IsNullOrEmpty(s)) return (99, "Autres", "?");
            var p = s.Split('.');
            string last = p[p.Length - 1];
            if (p[0] == "vision" && p.Length >= 3)
            {
                string what;
                int o;
                switch (p[1])
                {
                    case "nourriture": what = "nourriture"; o = 0; break;
                    case "danger": what = "danger"; o = 1; break;
                    case "neutre": what = "objet neutre"; o = 2; break;
                    case "individu": what = "individu"; o = 3; break;
                    case "plante": what = "plante"; o = 3; break;
                    case "hostile": what = "créature hostile"; o = 1; break;
                    case "objet": what = "objet le plus proche"; o = 4; break;
                    case "nouveau": what = "objet le plus nouveau"; o = 5; break;
                    default: what = p[1]; o = 6; break;
                }
                return (o, "Vue · " + what, FieldLabel(last));
            }
            switch (p[0])
            {
                case "obstacle": return (10, "Obstacles", last == "gauche" ? "à gauche" : last == "droite" ? "à droite" : last == "centre" ? "devant" : last);
                case "toucher": return (11, "Toucher", last == "neutre" ? "objet neutre" : last);
                case "lieu":
                    if (s == "lieu.familiarite") return (12, "Lieux", "familiarité ici");
                    if (s == "lieu.inexplore.angle") return (12, "Lieux", "vers l'inexploré");
                    if (s == "lieu.inexplore.nouveaute") return (12, "Lieux", "nouveauté là-bas");
                    return (12, "Lieux", last);
                case "corps":
                    if (s == "corps.pied.gauche") return (13, "Corps (proprioception)", "pied gauche au sol");
                    if (s == "corps.pied.droit") return (13, "Corps (proprioception)", "pied droit au sol");
                    return (13, "Corps (proprioception)", last);
                case "interne":
                    return (20, "Sensations internes", last == "douleur" ? "douleur" : last);
            }
            return (30, "Autres", s);
        }

        static string FieldLabel(string f)
        {
            switch (f)
            {
                case "vue": return "visible";
                case "angle": return "direction";
                case "distance": return "distance";
                case "proximite": return "proximité";
                case "nouveaute": return "nouveauté";
            }
            return f;
        }

        /// <summary>Signal binaire (0 ou 1) : affiché par une pastille plutôt qu'une jauge.</summary>
        static bool IsBinary(string s) => s.StartsWith("toucher.") || s.EndsWith(".vue") || s.StartsWith("corps.pied.");

        /// <summary>Range les signaux en familles, avec une ligne de titre par famille.</summary>
        void FillSignalRows(OvBlock ob, BrainRuntime brain, List<string> signals)
        {
            signals.Sort((a, b) =>
            {
                var ia = SignalInfo(a); var ib = SignalInfo(b);
                int c = ia.order.CompareTo(ib.order);
                if (c != 0) return c;
                c = string.CompareOrdinal(ia.group, ib.group);
                return c != 0 ? c : string.CompareOrdinal(a, b);
            });
            string group = null;
            foreach (var s in signals)
            {
                var info = SignalInfo(s);
                if (info.group != group && ob.Id != InternalId)
                {
                    group = info.group;
                    ob.Rows.Add(new OvRow { Key = "@section:" + group, Label = group, IsSection = true, H = SectionH });
                }
                ob.Rows.Add(new OvRow { Key = s, Label = info.label, IsOutput = true, Type = GraphEditing.OutputType(brain, new GraphEditing.Endpoint(BrainRuntime.PerceptionId, s)) });
            }
        }

        /// <summary>Ligne de signal : libellé, jauge ou pastille, valeur ; prise de sortie à droite.</summary>
        void BuildSignalRow(OvBlock ob, OvRow r, float cy, float o)
        {
            var box = ob.Box;
            r.Text = AbsText(box, r.Label, 14f, cy - 7f, BW - 104f, 14f, 10, false, HudView.TextColor);
            r.Text.tooltip = r.Key;
            r.Value = AbsText(box, "", BW - 52f, cy - 7f, 40f, 14f, 9, false, HudView.DimText, TextAnchor.MiddleRight);
            if (r.Type != "dir")
            {
                if (IsBinary(r.Key))
                {
                    r.Gauge = Abs(box, BW - 64f, cy - 4f, 8f, 8f);
                    HudView.Radius(r.Gauge, 4);
                    Border(r.Gauge, 1f, new Color(0.45f, 0.48f, 0.55f));
                }
                else
                {
                    var track = Abs(box, BW - 90f, cy - 1.5f, 36f, 3f);
                    track.style.backgroundColor = new Color(0.25f, 0.27f, 0.32f);
                    r.Gauge = Abs(box, BW - 90f, cy - 1.5f, 0f, 3f);
                }
            }
            else
            {
                r.Glyph = AbsText(box, "↑", BW - 70f, cy - 7f, 14f, 14f, 11, true, CNormal, TextAnchor.MiddleCenter);
            }
            AddSocket(ob, r.Key, new Vector2(BW, cy + o), null, CNormal, true, default, 11f, false,
                      r.Key + " (" + GraphEditing.TypeLabel(r.Type) + ") : tirer vers une entrée, un ↑ ou une prise compatible");
        }

        void UpdateSignalRow(OvRow r)
        {
            float x = sim.Board.Get(r.Key);
            bool on = Mathf.Abs(x) > 0.02f;
            if (r.Type == "dir")
            {
                r.Value.text = Deg(x);
                r.Glyph.style.rotate = new Rotate(new Angle(x * Mathf.Rad2Deg, AngleUnit.Degree));
                r.Glyph.style.color = on ? HudView.TextColor : HudView.DimText;
            }
            else if (IsBinary(r.Key))
            {
                r.Value.text = x > 0.5f ? "oui" : "non";
                r.Gauge.style.backgroundColor = x > 0.5f ? Color.Lerp(CPerception, Color.white, 0.45f) : CBlock;
            }
            else
            {
                r.Value.text = r.Key.StartsWith("interne.") ? Mathf.RoundToInt(x * 100f) + "/100" : F(x);
                r.Gauge.style.width = 36f * Mathf.Clamp01(Mathf.Abs(x));
                r.Gauge.style.backgroundColor = r.Key.StartsWith("interne.") ? CSensation : new Color(0.62f, 0.68f, 0.78f);
            }
            r.Value.style.color = on ? HudView.TextColor : HudView.DimText;
            r.Text.style.color = on ? HudView.TextColor : HudView.DimText;
        }

        /// <summary>Ligne de canal moteur : nom, règle (clic = changer), commande en direct, nombre de sources.</summary>
        void BuildMotorRow(OvBlock ob, OvRow r, float cy, float o)
        {
            var box = ob.Box;
            AbsText(box, r.Label, 14f, cy - 16f, 90f, 14f, 11, true, HudView.TextColor);
            var rule = AbsText(box, "", BW - 104f, cy - 16f, 92f, 14f, 9, false, HudView.DimText, TextAnchor.MiddleRight);
            rule.pickingMode = PickingMode.Position;
            rule.tooltip = "Règle de ce canal quand plusieurs commandes arrivent directement (clic : changer). Un sélecteur ou un combinateur placé avant lui fait sa propre résolution.";
            string channel = r.Key;
            rule.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 0) return;
                e.StopPropagation();
                var all = Combiners.All;
                string current = sim.Brain.RuleOf(channel);
                int k = 0;
                for (int i = 0; i < all.Count; i++) if (all[i].Id == current) k = i;
                sim.Brain.SetRule(channel, all[(k + 1) % all.Count].Id);
                Show("Canal " + r.Label + " : " + all[(k + 1) % all.Count].Label.ToLowerInvariant() + ".");
            });
            r.Rule = rule;
            r.Glyph = AbsText(box, "↑", 14f, cy + 1f, 14f, 14f, 12, true, HudView.DimText, TextAnchor.MiddleCenter);
            r.Value = AbsText(box, "", 32f, cy + 1f, BW - 96f, 14f, 10, false, HudView.DimText);
            r.Text = AbsText(box, "", BW - 64f, cy + 1f, 52f, 14f, 9, false, HudView.DimText, TextAnchor.MiddleRight);
            AddSocket(ob, r.Key, new Vector2(0f, cy + o), null, CNormal, false, GraphEditing.TargetKind.Motor, 11f, false,
                      "Canal « " + r.Label + " » (" + GraphEditing.TypeLabel(r.Type) + ")");
        }

        void UpdateMotorRow(OvRow r)
        {
            var brain = sim.Brain;
            brain.Commands.TryGetValue(r.Key, out var cmd);
            bool on = cmd != null && cmd.Active;
            r.Rule.text = Combiners.Get(brain.RuleOf(r.Key)).Label.ToLowerInvariant() + " ▾";
            int n = 0;
            foreach (var p in brain.Proposals) if (p.To == null && p.Channel == r.Key && p.Blocked == BlockState.None && p.Weight > 0.001f) n++;
            r.Text.text = n == 0 ? "" : n == 1 ? "1 source" : n + " sources";
            string glyph = "", text = "aucune commande";
            float rot = 0f;
            if (on)
                switch (r.Key)
                {
                    case "move":
                        if (cmd.Values[1] < 0.01f) { glyph = "■"; text = "arrêt"; }
                        else { glyph = "↑"; rot = cmd.Values[0] * Mathf.Rad2Deg; text = Deg(cmd.Values[0]) + "  ·  vitesse " + F(cmd.Values[1]); }
                        break;
                    case "look": glyph = "◉"; text = "regarde à " + Deg(cmd.Values[0]); break;
                    case "turn": glyph = cmd.Values[0] >= 0f ? "↻" : "↺"; text = F(Mathf.Abs(cmd.Values[0])) + " rad/s " + (cmd.Values[0] >= 0f ? "à droite" : "à gauche"); break;
                    case "eat": glyph = "●"; text = cmd.Strength >= 0.5f ? "mange" : "trop faible (" + F(cmd.Strength) + ")"; break;
                }
            r.Glyph.text = glyph;
            r.Glyph.style.rotate = new Rotate(new Angle(rot, AngleUnit.Degree));
            r.Glyph.style.color = on ? COk : HudView.DimText;
            r.Value.text = text;
            r.Value.style.color = on ? HudView.TextColor : HudView.DimText;
        }
    }
}

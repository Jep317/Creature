// Organes de la créature : les sens (entrées du cerveau) et les actions (sorties) sont des blocs
// que le joueur ajoute à son cerveau. Un organe absent = la capacité n'existe pas :
// sans Vue, aucun signal de vision n'est écrit ; sans Se déplacer, les commandes de déplacement ne font rien.
// Le corps, lui, tourne toujours (énergie, vigueur, blessures) : il peut mourir même sans le sens qui le dit.
// Les sensations (faim, fatigue, douleur) sont aussi des organes : ce sont les blocs d'état « Sensation » liés au corps.
using System;
using System.Collections.Generic;

namespace Creature.Brain
{
    public enum OrganFamily { Sense, Action }

    public sealed class OrganDef
    {
        public string Id;            // "vue", "toucher", "deplacer", "manger", "dormir" ; sensation : "faim"...
        public string Label;         // nom du bloc
        public string Part;          // partie du corps qu'il ajoute (yeux, bras, jambes, bouche...)
        public OrganFamily Family;
        public string Description;
        public string StateKind;     // sensation : modèle d'état lié au corps (StateLibrary), sinon null
        public string[] Signals = new string[0];   // sens : signaux écrits ; action : retours écrits
        public string[] Channels = new string[0];  // action : canaux moteurs reçus

        public bool IsSensation => StateKind != null;
        /// <summary>Id du bloc dans la vue générale du cerveau (et dans BrainData.layout).</summary>
        public string BlockId => OrganLibrary.BlockPrefix + Id;
    }

    public static class OrganLibrary
    {
        public const string BlockPrefix = "organe.";

        /// <summary>Types d'objets que la vue distingue (pas encore de catégories apprises : les types du monde).</summary>
        public static readonly string[] VisionKinds = { "nourriture", "danger", "neutre", "individu", "plante", "hostile" };
        public static readonly string[] TouchKinds = { "nourriture", "danger", "neutre", "obstacle", "individu", "plante", "hostile" };

        static readonly List<OrganDef> all = new List<OrganDef>();
        static readonly Dictionary<string, OrganDef> byId = new Dictionary<string, OrganDef>();

        public static IReadOnlyList<OrganDef> All => all;
        public static OrganDef Get(string id) => id != null && byId.TryGetValue(id, out var d) ? d : null;

        /// <summary>Organes non-sensations (stockés dans BrainData.organs).</summary>
        public static IEnumerable<OrganDef> Physical { get { foreach (var o in all) if (!o.IsSensation) yield return o; } }

        static OrganLibrary()
        {
            var vue = new List<string>();
            foreach (var k in VisionKinds) { vue.Add("vision." + k + ".vue"); vue.Add("vision." + k + ".proximite"); vue.Add("vision." + k + ".cible"); }
            foreach (var g in new[] { "objet", "nouveau" })
            {
                vue.Add("vision." + g + ".vue"); vue.Add("vision." + g + ".proximite"); vue.Add("vision." + g + ".cible"); vue.Add("vision." + g + ".nouveaute");
            }
            vue.Add("lieu.familiarite"); vue.Add("lieu.inexplore.cible"); vue.Add("lieu.inexplore.nouveaute");
            Add(new OrganDef
            {
                Id = "vue", Label = "Vue", Part = "yeux", Family = OrganFamily.Sense, Signals = vue.ToArray(),
                Description = "Les yeux. Pour chaque type d'objet : le plus proche visible (vu, proximité, cible). " +
                              "Aussi l'objet le plus proche, le plus nouveau, et le lieu inconnu (brouillard) le plus intéressant. " +
                              "Sans yeux, rien de tout ça ; endormie, la créature est aveugle."
            });
            var touch = new List<string>();
            foreach (var k in TouchKinds) touch.Add("toucher." + k);
            touch.Add("toucher.cible");
            Add(new OrganDef
            {
                Id = "toucher", Label = "Toucher", Part = "bras", Family = OrganFamily.Sense, Signals = touch.ToArray(),
                Description = "Les bras et la peau : ce que la créature touche, par type d'objet, et la cible touchée."
            });
            Add(new OrganDef
            {
                Id = "faim", Label = "Faim", Family = OrganFamily.Sense, StateKind = "faim", Signals = new[] { "interne.faim" },
                Description = "Sensation du manque d'énergie. Sans elle, la créature peut mourir de faim sans le savoir."
            });
            Add(new OrganDef
            {
                Id = "fatigue", Label = "Fatigue", Family = OrganFamily.Sense, StateKind = "fatigue", Signals = new[] { "interne.fatigue" },
                Description = "Sensation du manque de vigueur. Sans elle, la créature s'épuise sans le savoir (sommeil forcé, puis mort)."
            });
            Add(new OrganDef
            {
                Id = "douleur", Label = "Douleur", Family = OrganFamily.Sense, StateKind = "douleur", Signals = new[] { "interne.douleur" },
                Description = "Sensation des blessures. Sans elle, la créature se blesse sans le savoir."
            });
            Add(new OrganDef
            {
                Id = "deplacer", Label = "Se déplacer", Part = "jambes", Family = OrganFamily.Action,
                Channels = new[] { "move", "turn" },
                Signals = new[] { "deplacer.en_route", "deplacer.arrive", "deplacer.bloque", "deplacer.sprint_epuise" },
                Description = "Les jambes. Reçoit les commandes de déplacement (aller vers, s'éloigner de, avancer, s'arrêter) et d'orientation " +
                              "(s'orienter vers). Allures : marcher, courir, sprinter (le sprint est limité). Contourne seul les obstacles proches. " +
                              "Rend compte : en route, arrivée, bloquée, sprint épuisé."
            });
            Add(new OrganDef
            {
                Id = "manger", Label = "Manger", Part = "bouche", Family = OrganFamily.Action,
                Channels = new[] { "eat" }, Signals = new[] { "manger.a_mange", "manger.rien" },
                Description = "La bouche. Mange ce qui est touché. Rend compte : a mangé, rien à manger."
            });
            Add(new OrganDef
            {
                Id = "dormir", Label = "Dormir", Family = OrganFamily.Action,
                Channels = new[] { "sleep" }, Signals = new[] { "dormir.endormi" },
                Description = "Se coucher et dormir : la vigueur remonte vite, la créature est aveugle et immobile. " +
                              "Un sommeil mené jusqu'au bout efface l'épuisement passé. Sans ce bloc, elle ne dort que si elle s'effondre."
            });
        }

        static void Add(OrganDef d) { all.Add(d); byId[d.Id] = d; }

        /// <summary>Organe qui écrit ce signal (null : signal inconnu ou ancien).</summary>
        public static OrganDef OfSignal(string signal)
        {
            if (string.IsNullOrEmpty(signal)) return null;
            foreach (var o in all) if (Array.IndexOf(o.Signals, signal) >= 0) return o;
            return null;
        }

        /// <summary>Organe qui exécute ce canal moteur (null : canal sans organe, comme l'ancien regard).</summary>
        public static OrganDef OfChannel(string channel)
        {
            foreach (var o in all) if (Array.IndexOf(o.Channels, channel) >= 0) return o;
            return null;
        }

        /// <summary>Organe d'un bloc de la vue générale ("organe.vue" -> Vue).</summary>
        public static OrganDef OfBlock(string blockId) =>
            blockId != null && blockId.StartsWith(BlockPrefix) ? Get(blockId.Substring(BlockPrefix.Length)) : null;

        /// <summary>Tous les signaux que le corps peut écrire (pour les listes de l'éditeur).</summary>
        public static List<string> AllSignals()
        {
            var l = new List<string>();
            foreach (var o in all) l.AddRange(o.Signals);
            return l;
        }

        /// <summary>La créature de ce cerveau a-t-elle cet organe ? (sensation : un bloc d'état lié de ce type)</summary>
        public static bool Has(BrainData brain, string id)
        {
            if (brain == null) return false;
            var d = Get(id);
            if (d != null && d.IsSensation)
            {
                if (brain.states != null) foreach (var s in brain.states) if (s != null && s.kind == d.StateKind) return true;
                return false;
            }
            return brain.organs != null && Array.IndexOf(brain.organs, id) >= 0;
        }

        /// <summary>Ajoute un organe (sensation : son bloc d'état). Renvoie une erreur, ou null.</summary>
        public static string Add(BrainData brain, string id)
        {
            var d = Get(id);
            if (d == null) return "organe inconnu : " + id;
            if (Has(brain, id)) return "« " + d.Label + " » est déjà là.";
            if (d.IsSensation) { GraphEditing.AddState(brain, d.StateKind, out string err); return err; }
            var list = new List<string>(brain.organs ?? new string[0]) { id };
            brain.organs = list.ToArray();
            return null;
        }

        /// <summary>Retire un organe. Les câbles qui y arrivent (commandes) sont retirés ; les lectures restent (elles lisent 0).</summary>
        public static int Remove(BrainData brain, string id)
        {
            var d = Get(id);
            if (d == null || brain == null) return 0;
            if (d.IsSensation)
            {
                if (brain.states == null) return 0;
                foreach (var s in brain.states) if (s != null && s.kind == d.StateKind) return GraphEditing.RemoveBlock(brain, s.id);
                return 0;
            }
            brain.organs = Array.FindAll(brain.organs ?? new string[0], o => o != id);
            int n = 0;
            if (brain.links != null)
            {
                var keep = new List<LinkData>();
                foreach (var l in brain.links)
                {
                    bool cmd = l != null && l.target == BrainRuntime.MotorId && Array.IndexOf(d.Channels, l.targetPort) >= 0;
                    bool read = l != null && l.source == BrainRuntime.PerceptionId && Array.IndexOf(d.Signals, l.sourceNode) >= 0;
                    if (cmd || read) { n++; continue; }
                    keep.Add(l);
                }
                brain.links = keep.ToArray();
            }
            return n;
        }

        /// <summary>Tous les organes (pour un ancien cerveau : il gardait toutes ses capacités).</summary>
        public static string[] AllPhysicalIds()
        {
            var l = new List<string>();
            foreach (var o in Physical) l.Add(o.Id);
            return l.ToArray();
        }
    }

    /// <summary>
    /// Allures du déplacement. Une commande porte une vitesse (0..1) ; l'allure en découle.
    /// Le sprint est limité dans le temps (souffle) et fatigue beaucoup.
    /// </summary>
    public static class Gaits
    {
        public static readonly string[] Labels = { "marcher", "courir", "sprinter" };
        public static readonly float[] Speeds = { 0.45f, 0.75f, 1f };

        /// <summary>Vitesse demandée pour une allure (0 marcher, 1 courir, 2 sprinter ; valeurs intermédiaires interpolées).</summary>
        public static float Speed(float gait)
        {
            if (gait <= 0f) return Speeds[0];
            if (gait >= 2f) return Speeds[2];
            int i = (int)gait;
            float t = gait - i;
            return Speeds[i] + (Speeds[i + 1] - Speeds[i]) * t;
        }

        /// <summary>Allure d'une vitesse (0..1) : 0 arrêt, 1 marche, 2 course, 3 sprint.</summary>
        public static int Of(float speed01)
        {
            if (speed01 < 0.02f) return 0;
            if (speed01 <= 0.6f) return 1;
            if (speed01 <= 0.88f) return 2;
            return 3;
        }

        public static string Label(int g) => g == 0 ? "arrêt" : g == 1 ? "marche" : g == 2 ? "course" : "sprint";
    }

    /// <summary>
    /// Une cible est transportée dans le graphe comme un nombre (une poignée) : un objet perçu ou un lieu.
    /// 0 = aucune cible. Le corps sait la localiser ; le cerveau ne manipule jamais d'angle ni de distance du monde.
    /// </summary>
    public interface ITargetLocator
    {
        /// <summary>Angle (rad, relatif à l'avant, + = à droite) et distance (m, jusqu'à la surface) d'une cible perçue. Faux si elle ne l'est pas.</summary>
        bool Locate(float handle, out float angle, out float distance);
        /// <summary>Nom lisible d'une cible (affichage).</summary>
        string Describe(float handle);
    }
}

// Données sérialisables du cerveau : un comportement est un graphe de nœuds,
// un cerveau est un ensemble de comportements + des liens entre eux + des règles de fusion.
// Ces classes sont de simples données (JSON). Le même format sert au moteur (P0a)
// et servira à l'éditeur graphique (P0b) : rien n'est codé en dur ailleurs.
using System;

namespace Creature.Brain
{
    [Serializable]
    public class ParamData
    {
        public string key;
        public float value;
    }

    [Serializable]
    public class NodeData
    {
        public string id;
        public string type;      // voir NodeLibrary (sense, threshold, add, move, ...)
        public string label;     // texte affiché dans l'éditeur (optionnel)
        public string signal;    // pour les nœuds "sense" : nom du signal perçu
        public string portType;  // pour les connecteurs (port_in, port_out) : "act", "val" ou "dir"
        public float x;          // position dans l'éditeur graphique
        public float y;
        public ParamData[] parameters = new ParamData[0]; // paramètres et valeurs par défaut des entrées non reliées
    }

    [Serializable]
    public class WireData
    {
        public string from;      // id du nœud source
        public string to;        // id du nœud cible
        public string toPort;    // nom de l'entrée du nœud cible
    }

    /// <summary>Paramètre exposé au joueur (curseur dans le panneau).</summary>
    [Serializable]
    public class ExposedParam
    {
        public string label;
        public string node;
        public string key;
        public float min;
        public float max = 1f;
    }

    [Serializable]
    public class BehaviorData
    {
        public string id;
        public string name;
        public string icon;          // caractère ou mot court affiché dans la bulle
        public string color = "#4A90D9";
        public string description;
        public string basedOn;       // pour une variante : id du comportement d'origine
        public NodeData[] nodes = new NodeData[0];
        public WireData[] wires = new WireData[0];
        public ExposedParam[] exposed = new ExposedParam[0];
    }

    /// <summary>Un comportement utilisé par un cerveau.</summary>
    [Serializable]
    public class BehaviorRef
    {
        public string behavior;      // id dans la bibliothèque
        public string instance;      // id unique dans ce cerveau (par défaut = behavior)
        public float gain = 1f;
        public bool enabled = true;

        // Pertinence (niveau d'activation graduel, inspiré de Maes). Sans câble d'activation (↑) vers ce
        // comportement, sa pertinence vaut 1 et il fonctionne exactement comme avant.
        // Avec au moins un câble : pertinence visée = base + somme des influences, bornée à [0, 1].
        public float activationBase;          // pertinence de départ quand des influences existent
        public float activationThreshold;     // en dessous : le comportement tourne mais n'exprime rien (0 = pas de seuil)
        public float activationInertia = 0.3f; // temps (s) pour rejoindre la pertinence visée (lissage)
    }

    /// <summary>
    /// Câble entre comportements (vue générale du cerveau).
    /// type :
    /// - "normal"   : transmet un signal à un connecteur d'entrée (nœud port_in), ou une commande
    ///                à la couche motrice (target = "motor", targetPort = canal).
    /// - "inhibit"  : bloque une SORTIE (nœud action ou port_out ; targetNode "@activation" = l'activation ;
    ///                targetNode vide = toutes les sorties du comportement).
    /// - "suppress" : remplace la valeur d'une ENTRÉE (nœud port_in, ou entrée précise d'un nœud).
    /// - "reset"    : remet à zéro l'état interne du comportement cible quand la source franchit le seuil.
    /// - "modulate" : multiplie l'activation ou une sortie par (1 + gain × source).
    /// - "excite"   : influence graduelle (Maes) : ajoute gain × source à la pertinence d'un comportement,
    ///                ou gain × source (par seconde) à la valeur d'un état interne. Gain négatif : diminue.
    /// Les états internes (BrainData.states) et les sélecteurs / combinateurs (BrainData.resolvers)
    /// sont aussi des blocs : source ou cible = leur id.
    /// Source : l'activation d'un comportement (sourceNode vide), un nœud action, un nœud port_out,
    /// ou une perception (source = "perception", sourceNode = nom du signal).
    /// Chaque câble transporte une valeur et une intensité (0..1) : c'est l'intensité qui est comparée au seuil.
    /// </summary>
    [Serializable]
    public class LinkData
    {
        public string id;
        public string type = "inhibit";
        public string source;
        public string sourceNode;
        public string target;
        public string targetNode;
        public string targetPort;
        public float threshold = 0.1f; // au-dessus : le lien agit (inhibit / suppress / reset)
        public float hold;             // durée de maintien après extinction de la source (s)
        public float gain = 1f;        // modulate : facteur = 1 + gain * source
    }

    /// <summary>Règle de combinaison pour un canal d'action (move, look, turn, eat).</summary>
    [Serializable]
    public class ChannelRule
    {
        public string channel;
        public string rule = "direct";
    }

    /// <summary>Position d'un bloc dans la vue générale (affichage seulement, ignoré par le moteur).</summary>
    [Serializable]
    public class BlockLayout
    {
        public string id;   // instance de comportement, "perception" ou "motor"
        public float x;
        public float y;
    }

    /// <summary>
    /// Catégorie de classement (Survie, Exploration, Social...). Simple étiquette d'organisation :
    /// aucune priorité, aucune règle. Le moteur ne la lit pas.
    /// </summary>
    [Serializable]
    public class GroupData
    {
        public string id;
        public string name;
        public string color = "#8E9AAF";
        public string[] members = new string[0]; // instances de comportements
    }

    /// <summary>
    /// Bloc d'état interne : sensation physiologique (faim, fatigue, douleur, soif) ou état émotionnel
    /// (stress, peur, colère, joie...). Valeur graduelle 0..1 (affichée sur 100), avec sa propre dynamique :
    /// chaque seconde, valeur += rate + sensibilité × influences reçues, puis retour vers "baseline" à la vitesse "decay".
    /// Les sensations sont liées au corps de l'individu (c'est le corps qui les fait évoluer : repas, effort, blessure) ;
    /// les paramètres du bloc sont alors ceux de cet individu.
    /// </summary>
    [Serializable]
    public class StateData
    {
        public string id;
        public string kind;          // modèle dans StateLibrary (faim, stress, libre...)
        public string name;
        public float initial;
        public float min;
        public float max = 1f;
        public float rate;           // évolution spontanée (par seconde, signée)
        public float decay;          // vitesse de retour vers baseline (par seconde)
        public float baseline;
        public float sensitivity = 1f; // multiplie les influences reçues
        public float high = 0.7f;    // seuil de la sortie « Élevé »
    }

    /// <summary>
    /// Bloc de résolution des propositions concurrentes d'UN canal moteur.
    /// kind "selector" : choisit une proposition (exclusif) ; kind "combiner" : fusionne des propositions compatibles.
    /// Ce n'est pas un arbitre central : il ne voit que les câbles qu'on lui branche.
    /// </summary>
    [Serializable]
    public class ResolverData
    {
        public string id;
        public string kind = "selector";
        public string name;
        public string channel = "move";
        public string mode = "max";   // sélecteur : max, proba ; combinateur : average, sum, softmax, direct
        public float threshold = 0.05f; // poids minimal pour être candidat
        public float inertia;         // sélecteur : bonus (×(1+inertie)) pour la proposition déjà retenue
        public float hold;            // sélecteur : durée minimale (s) d'une décision
        public float randomness;      // sélecteur : part d'aléatoire (0..1) : probabilité de choisir au hasard
    }

    [Serializable]
    public class BrainData
    {
        public string id;
        public string name;
        public string description;
        public int version;          // voir BrainMigration (4 = organes)
        public BehaviorRef[] behaviors = new BehaviorRef[0];
        public LinkData[] links = new LinkData[0];
        public ChannelRule[] channels = new ChannelRule[0];
        public BlockLayout[] layout = new BlockLayout[0];
        public GroupData[] groups = new GroupData[0];
        public StateData[] states = new StateData[0];
        public ResolverData[] resolvers = new ResolverData[0];
        public MotorSettings motor = new MotorSettings();
        /// <summary>
        /// Organes de la créature (sens et actions) : "vue", "toucher", "deplacer", "manger", "dormir".
        /// Absent = la capacité n'existe pas. Les sensations (faim, fatigue, douleur) sont des blocs d'état liés au corps (states).
        /// </summary>
        public string[] organs = new string[0];
    }

    /// <summary>
    /// Réglages du système moteur enregistrés avec la composition (un reset rejoue la même expérience).
    /// L'évitement moteur est une correction locale de la direction demandée par le cerveau, pas une navigation :
    /// le coupe pour laisser le cerveau gérer seul les obstacles (expérience Brooks d'origine, avec Éviter).
    /// </summary>
    [Serializable]
    public class MotorSettings
    {
        public bool localAvoidance = true;
        public float avoidanceStrength = 1f;   // 0..2 : portée de la correction (1 = 2 m)
    }
}

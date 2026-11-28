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
    }

    /// <summary>
    /// Interaction directe entre comportements.
    /// type : "inhibit" (bloque), "suppress" (remplace), "modulate" (fait varier).
    /// Source : l'activation d'un comportement (sourceNode vide) ou la sortie d'un nœud.
    /// Cible : un comportement entier (targetNode vide), la sortie d'un nœud (targetPort vide)
    /// ou une entrée précise d'un nœud.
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
        public float threshold = 0.1f; // au-dessus : le lien agit (inhibit / suppress)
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

    [Serializable]
    public class BrainData
    {
        public string id;
        public string name;
        public string description;
        public BehaviorRef[] behaviors = new BehaviorRef[0];
        public LinkData[] links = new LinkData[0];
        public ChannelRule[] channels = new ChannelRule[0];
    }
}

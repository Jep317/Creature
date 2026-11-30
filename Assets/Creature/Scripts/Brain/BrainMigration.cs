// Mise à niveau des anciennes compositions (versions 1 à 3 -> 4).
// Elle ne change pas le fonctionnement : elle rend explicite ce qui était implicite.
using System;
using System.Collections.Generic;

namespace Creature.Brain
{
    public static class BrainMigration
    {
        public const int CurrentVersion = 4;

        /// <summary>
        /// Version 1 -> 2 :
        /// - chaque nœud action reçoit un câble normal vers la couche motrice (avant, toute action y allait d'office) ;
        /// - un "suppress" visant la SORTIE d'un nœud (sans entrée précise) bloquait simplement cette sortie :
        ///   c'est une inhibition, il est renommé "inhibit". Le résultat à l'exécution est identique.
        /// Renvoie vrai si la composition a été modifiée.
        /// </summary>
        public static bool Upgrade(BrainData brain, Func<string, BehaviorData> library)
        {
            if (brain == null || brain.version >= CurrentVersion) return false;
            if (brain.version < 2) UpgradeLinks(brain, library);
            if (brain.version < 3) UpgradeMotor(brain, library);
            if (brain.version < 4) UpgradeOrgans(brain, library);
            brain.version = CurrentVersion;
            return true;
        }

        static void UpgradeLinks(BrainData brain, Func<string, BehaviorData> library)
        {
            var byInstance = new Dictionary<string, BehaviorData>();
            if (brain.behaviors != null)
                foreach (var r in brain.behaviors)
                {
                    if (r == null) continue;
                    string inst = string.IsNullOrEmpty(r.instance) ? r.behavior : r.instance;
                    var b = library(r.behavior);
                    if (b != null) byInstance[inst] = b;
                }

            if (brain.links != null)
                foreach (var l in brain.links)
                {
                    if (l == null || l.type != "suppress" || string.IsNullOrEmpty(l.targetNode) || !string.IsNullOrEmpty(l.targetPort)) continue;
                    if (!byInstance.TryGetValue(l.target ?? "", out var tb)) continue;
                    var n = GraphEditing.FindNode(tb, l.targetNode);
                    if (n != null && n.type != "port_in" && n.type != "sense") l.type = "inhibit";   // une lecture de capteur se supprime vraiment
                }

            foreach (var kv in byInstance) AddMotorLinks(brain, kv.Key, kv.Value);
        }

        /// <summary>
        /// Version 3 -> 4 : organes. Un ancien cerveau garde toutes ses capacités (tous les organes), et reçoit les blocs
        /// des sensations que ses comportements lisent (faim, fatigue, douleur) : il fonctionne comme avant.
        /// Le regard n'existe plus : les câbles vers ce canal et ses sélecteurs / combinateurs sont retirés.
        /// </summary>
        static void UpgradeOrgans(BrainData brain, Func<string, BehaviorData> library)
        {
            brain.organs = OrganLibrary.AllPhysicalIds();
            var read = new HashSet<string>();
            if (brain.behaviors != null)
                foreach (var r in brain.behaviors)
                {
                    var b = r != null ? library?.Invoke(r.behavior) : null;
                    if (b?.nodes == null) continue;
                    foreach (var n in b.nodes) if (n != null && n.type == "sense" && n.signal != null) read.Add(n.signal);
                }
            if (brain.links != null)
                foreach (var l in brain.links) if (l != null && l.source == BrainRuntime.PerceptionId && l.sourceNode != null) read.Add(l.sourceNode);
            foreach (var o in OrganLibrary.All)
            {
                if (!o.IsSensation || OrganLibrary.Has(brain, o.Id)) continue;
                foreach (var sig in o.Signals) if (read.Contains(sig)) { OrganLibrary.Add(brain, o.Id); break; }
            }
            var lookResolvers = new HashSet<string>();
            if (brain.resolvers != null)
            {
                foreach (var r in brain.resolvers) if (r != null && r.channel == "look") lookResolvers.Add(r.id);
                brain.resolvers = Array.FindAll(brain.resolvers, r => r != null && r.channel != "look");
            }
            if (brain.links != null)
                brain.links = Array.FindAll(brain.links, l => l != null && !(l.target == BrainRuntime.MotorId && l.targetPort == "look")
                                                             && !lookResolvers.Contains(l.source ?? "") && !lookResolvers.Contains(l.target ?? ""));
            if (brain.channels != null) brain.channels = Array.FindAll(brain.channels, c => c != null && c.channel != "look");
        }

        /// <summary>
        /// Version 2 -> 3 : évitement des obstacles dans le système moteur. Une composition qui contient déjà
        /// Éviter les obstacles le garde coupé (elle fonctionne comme avant) ; les autres l'ont activé.
        /// </summary>
        static void UpgradeMotor(BrainData brain, Func<string, BehaviorData> library)
        {
            bool hasAvoid = false;
            if (brain.behaviors != null)
                foreach (var r in brain.behaviors)
                {
                    // Éviter ou une de ses variantes
                    string id = r?.behavior;
                    for (int guard = 0; id != null && guard < 8; guard++)
                    {
                        if (id == "eviter") { hasAvoid = true; break; }
                        id = library?.Invoke(id)?.basedOn;
                    }
                }
            if (brain.motor == null) brain.motor = new MotorSettings();
            brain.motor.localAvoidance = !hasAvoid;
        }

        /// <summary>Ajoute un câble vers la couche motrice pour chaque action du comportement qui n'en a pas.</summary>
        public static void AddMotorLinks(BrainData brain, string instance, BehaviorData behavior)
        {
            if (brain == null || behavior == null || behavior.nodes == null) return;
            foreach (var n in behavior.nodes) AddMotorLink(brain, instance, n);
        }

        /// <summary>Câble l'action "node" à son canal moteur (s'il ne l'est pas déjà). Renvoie le lien, ou null.</summary>
        public static LinkData AddMotorLink(BrainData brain, string instance, NodeData node)
        {
            var def = node != null ? NodeLibrary.Get(node.type) : null;
            if (def == null || !def.IsAction) return null;
            var list = new List<LinkData>(brain.links ?? new LinkData[0]);
            foreach (var l in list)
                if (l != null && l.target == BrainRuntime.MotorId && l.source == instance && l.sourceNode == node.id) return null;
            var d = new LinkData
            {
                id = GraphEditing.UniqueLinkId(list, instance + "." + node.id + ">motor"),
                type = "normal", source = instance, sourceNode = node.id,
                target = BrainRuntime.MotorId, targetNode = "", targetPort = def.Channel,
                threshold = 0f, hold = 0f, gain = 1f
            };
            list.Add(d);
            brain.links = list.ToArray();
            return d;
        }
    }
}

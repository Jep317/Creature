using System.Collections.Generic;
using Creature.Brain;
using UnityEngine;

namespace Creature.Simulation
{
    /// <summary>
    /// Bibliothèque de comportements et de préréglages, chargés depuis des fichiers JSON
    /// (Assets/Creature/Resources/Behaviors et Presets). Aucun comportement n'est codé en dur.
    /// </summary>
    public sealed class BrainLibrary
    {
        public readonly List<BehaviorData> Behaviors = new List<BehaviorData>();
        public readonly List<BrainData> Presets = new List<BrainData>();
        public readonly List<string> Errors = new List<string>();
        readonly Dictionary<string, BehaviorData> byId = new Dictionary<string, BehaviorData>();

        public static BrainLibrary Load()
        {
            var lib = new BrainLibrary();
            foreach (var ta in Resources.LoadAll<TextAsset>("Behaviors"))
            {
                try
                {
                    var b = JsonUtility.FromJson<BehaviorData>(ta.text);
                    if (b == null || string.IsNullOrEmpty(b.id)) { lib.Errors.Add($"{ta.name} : id manquant"); continue; }
                    lib.Behaviors.Add(b);
                    lib.byId[b.id] = b;
                }
                catch (System.Exception e) { lib.Errors.Add($"{ta.name} : {e.Message}"); }
            }
            foreach (var ta in Resources.LoadAll<TextAsset>("Presets"))
            {
                try
                {
                    var p = JsonUtility.FromJson<BrainData>(ta.text);
                    if (p != null) lib.Presets.Add(p);
                }
                catch (System.Exception e) { lib.Errors.Add($"{ta.name} : {e.Message}"); }
            }
            lib.Behaviors.Sort((a, b) => string.CompareOrdinal(a.id, b.id));
            lib.Presets.Sort((a, b) => string.CompareOrdinal(Order(a.id), Order(b.id)));
            return lib;
        }

        static string Order(string id) => id == "subsomption" ? "0" : id == "schemas" ? "1" : id == "selection" ? "2" : "9" + id;

        public BehaviorData GetBehavior(string id) => id != null && byId.TryGetValue(id, out var b) ? b : null;

        public BrainData GetPreset(string id)
        {
            foreach (var p in Presets) if (p.id == id) return p;
            return Presets.Count > 0 ? Presets[0] : null;
        }

        /// <summary>Copie profonde (les modifications en jeu ne touchent pas l'original).</summary>
        public static T Clone<T>(T data) => JsonUtility.FromJson<T>(JsonUtility.ToJson(data));
    }
}

using System.Collections.Generic;
using System.IO;
using Creature.Brain;
using UnityEngine;

namespace Creature.Simulation
{
    /// <summary>
    /// Bibliothèque de comportements et de préréglages, chargés depuis des fichiers JSON.
    /// - Fournis avec le jeu : Assets/Creature/Resources/Behaviors et Presets.
    /// - Créés ou modifiés par le joueur : dossier Sauvegardes (à la racine du projet dans l'éditeur,
    ///   dans persistentDataPath dans un build). Un fichier sauvegardé remplace celui du jeu de même id.
    /// Aucun comportement n'est codé en dur.
    /// </summary>
    public sealed class BrainLibrary
    {
        public readonly List<BehaviorData> Behaviors = new List<BehaviorData>();
        public readonly List<BrainData> Presets = new List<BrainData>();
        public readonly List<string> Errors = new List<string>();
        readonly Dictionary<string, BehaviorData> byId = new Dictionary<string, BehaviorData>();
        readonly HashSet<string> modified = new HashSet<string>();
        readonly HashSet<string> userPresets = new HashSet<string>();

        public static string SaveFolder =>
            Application.isEditor
                ? Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Sauvegardes"))
                : Path.Combine(Application.persistentDataPath, "Sauvegardes");

        static string BehaviorFolder => Path.Combine(SaveFolder, "Comportements");
        static string PresetFolder => Path.Combine(SaveFolder, "Compositions");

        public static BrainLibrary Load()
        {
            var lib = new BrainLibrary();
            foreach (var ta in Resources.LoadAll<TextAsset>("Behaviors")) lib.ReadBehavior(ta.name, ta.text);
            foreach (var ta in Resources.LoadAll<TextAsset>("Presets")) lib.ReadPreset(ta.name, ta.text, false);
            try
            {
                if (Directory.Exists(BehaviorFolder))
                    foreach (var f in Directory.GetFiles(BehaviorFolder, "*.json")) lib.ReadBehavior(Path.GetFileName(f), File.ReadAllText(f));
                if (Directory.Exists(PresetFolder))
                    foreach (var f in Directory.GetFiles(PresetFolder, "*.json")) lib.ReadPreset(Path.GetFileName(f), File.ReadAllText(f), true);
            }
            catch (System.Exception e) { lib.Errors.Add("lecture des sauvegardes : " + e.Message); }
            lib.Behaviors.Sort((a, b) => string.CompareOrdinal(a.id, b.id));
            lib.SortPresets();
            return lib;
        }

        void ReadBehavior(string file, string text)
        {
            try
            {
                var b = JsonUtility.FromJson<BehaviorData>(text);
                if (b == null || string.IsNullOrEmpty(b.id)) { Errors.Add($"{file} : id manquant"); return; }
                Register(b);
            }
            catch (System.Exception e) { Errors.Add($"{file} : {e.Message}"); }
        }

        void ReadPreset(string file, string text, bool user)
        {
            try
            {
                var p = JsonUtility.FromJson<BrainData>(text);
                if (p == null || string.IsNullOrEmpty(p.id)) { Errors.Add($"{file} : id manquant"); return; }
                Presets.RemoveAll(x => x.id == p.id);
                Presets.Add(p);
                if (user) userPresets.Add(p.id);
            }
            catch (System.Exception e) { Errors.Add($"{file} : {e.Message}"); }
        }

        void SortPresets() => Presets.Sort((a, b) => string.CompareOrdinal(Order(a.id), Order(b.id)));

        string Order(string id) => id == "subsomption" ? "0" : id == "schemas" ? "1" : id == "selection" ? "2" : (userPresets.Contains(id) ? "8" : "7") + id;

        /// <summary>Ajoute (ou remplace) un comportement dans la bibliothèque en mémoire.</summary>
        public void Register(BehaviorData b)
        {
            if (byId.TryGetValue(b.id, out var old)) Behaviors.Remove(old);
            Behaviors.Add(b);
            byId[b.id] = b;
        }

        public bool Exists(string id) => id != null && byId.ContainsKey(id);

        public BehaviorData GetBehavior(string id) => id != null && byId.TryGetValue(id, out var b) ? b : null;

        public BrainData GetPreset(string id)
        {
            foreach (var p in Presets) if (p.id == id) return p;
            return Presets.Count > 0 ? Presets[0] : null;
        }

        public bool IsUserPreset(string id) => userPresets.Contains(id);

        // ---------- Modifications et sauvegarde ----------

        public void MarkModified(string behaviorId) { if (behaviorId != null) modified.Add(behaviorId); }
        public bool IsModified(string behaviorId) => behaviorId != null && modified.Contains(behaviorId);

        /// <summary>Écrit un comportement en JSON dans le dossier Sauvegardes. Renvoie le chemin, ou null.</summary>
        public string SaveBehavior(BehaviorData b, out string error)
        {
            error = null;
            try
            {
                Directory.CreateDirectory(BehaviorFolder);
                string path = Path.Combine(BehaviorFolder, Safe(b.id) + ".json");
                File.WriteAllText(path, JsonUtility.ToJson(b, true));
                modified.Remove(b.id);
                return path;
            }
            catch (System.Exception e) { error = e.Message; return null; }
        }

        /// <summary>
        /// Enregistre la composition courante comme préréglage (avec les comportements modifiés qu'elle utilise).
        /// Renvoie le chemin, ou null.
        /// </summary>
        public string SaveComposition(BrainData brain, string name, out string error)
        {
            error = null;
            try
            {
                var copy = Clone(brain);
                copy.name = string.IsNullOrEmpty(name) ? "Ma composition" : name;
                copy.id = "compo-" + Safe(copy.name.ToLowerInvariant());
                if (string.IsNullOrEmpty(copy.description)) copy.description = "Composition enregistrée depuis l'éditeur.";
                Directory.CreateDirectory(PresetFolder);
                string path = Path.Combine(PresetFolder, copy.id + ".json");
                File.WriteAllText(path, JsonUtility.ToJson(copy, true));
                if (copy.behaviors != null)
                    foreach (var r in copy.behaviors)
                    {
                        var b = GetBehavior(r.behavior);
                        if (b != null && IsModified(b.id)) SaveBehavior(b, out _);
                    }
                Presets.RemoveAll(p => p.id == copy.id);
                Presets.Add(copy);
                userPresets.Add(copy.id);
                SortPresets();
                brain.id = copy.id;
                brain.name = copy.name;
                return path;
            }
            catch (System.Exception e) { error = e.Message; return null; }
        }

        static string Safe(string s)
        {
            var sb = new System.Text.StringBuilder();
            foreach (char c in s)
                sb.Append(char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '-');
            return sb.Length > 0 ? sb.ToString() : "sans-nom";
        }

        /// <summary>Copie profonde (les modifications en jeu ne touchent pas l'original).</summary>
        public static T Clone<T>(T data) => JsonUtility.FromJson<T>(JsonUtility.ToJson(data));
    }
}

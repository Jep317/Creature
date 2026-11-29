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
        readonly HashSet<string> builtin = new HashSet<string>();
        readonly Dictionary<string, string> pristine = new Dictionary<string, string>();

        public static string SaveFolder =>
            Application.isEditor
                ? Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Sauvegardes"))
                : Path.Combine(Application.persistentDataPath, "Sauvegardes");

        static string BehaviorFolder => Path.Combine(SaveFolder, "Comportements");
        static string PresetFolder => Path.Combine(SaveFolder, "Compositions");
        static string BrainFolder => Path.Combine(SaveFolder, "Cerveaux");
        static string ActiveFile => Path.Combine(BrainFolder, "_actif.txt");

        /// <summary>Cerveaux du joueur (dossier Sauvegardes/Cerveaux), enregistrés automatiquement.</summary>
        public readonly List<BrainData> Brains = new List<BrainData>();
        /// <summary>Id du dernier cerveau utilisé, ou null.</summary>
        public string LastBrainId { get; private set; }

        public static BrainLibrary Load()
        {
            var lib = new BrainLibrary();
            foreach (var ta in Resources.LoadAll<TextAsset>("Behaviors"))
            {
                var b = lib.ReadBehavior(ta.name, ta.text);
                if (b != null) lib.builtin.Add(b.id);
            }
            foreach (var ta in Resources.LoadAll<TextAsset>("Presets")) lib.ReadPreset(ta.name, ta.text, false);
            try
            {
                if (Directory.Exists(BehaviorFolder))
                    foreach (var f in Directory.GetFiles(BehaviorFolder, "*.json")) lib.ReadBehavior(Path.GetFileName(f), File.ReadAllText(f));
                if (Directory.Exists(PresetFolder))
                    foreach (var f in Directory.GetFiles(PresetFolder, "*.json")) lib.ReadPreset(Path.GetFileName(f), File.ReadAllText(f), true);
                if (Directory.Exists(BrainFolder))
                {
                    foreach (var f in Directory.GetFiles(BrainFolder, "*.json")) lib.ReadBrain(Path.GetFileName(f), File.ReadAllText(f));
                    if (File.Exists(ActiveFile)) lib.LastBrainId = File.ReadAllText(ActiveFile).Trim();
                }
            }
            catch (System.Exception e) { lib.Errors.Add("lecture des sauvegardes : " + e.Message); }
            lib.Behaviors.Sort((a, b) => string.CompareOrdinal(a.id, b.id));
            lib.SortPresets();
            lib.Brains.Sort((a, b) => string.CompareOrdinal(a.id, b.id));
            if (lib.GetBrain(lib.LastBrainId) == null) lib.LastBrainId = null;
            return lib;
        }

        BehaviorData ReadBehavior(string file, string text)
        {
            try
            {
                var b = JsonUtility.FromJson<BehaviorData>(text);
                if (b == null || string.IsNullOrEmpty(b.id)) { Errors.Add($"{file} : id manquant"); return null; }
                Register(b);
                pristine[b.id] = text;
                return b;
            }
            catch (System.Exception e) { Errors.Add($"{file} : {e.Message}"); return null; }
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

        void ReadBrain(string file, string text)
        {
            try
            {
                var b = JsonUtility.FromJson<BrainData>(text);
                if (b == null || string.IsNullOrEmpty(b.id)) { Errors.Add($"{file} : id manquant"); return; }
                Brains.RemoveAll(x => x.id == b.id);
                Brains.Add(b);
            }
            catch (System.Exception e) { Errors.Add($"{file} : {e.Message}"); }
        }

        void SortPresets() => Presets.Sort((a, b) => string.CompareOrdinal(Order(a.id), Order(b.id)));

        string Order(string id) => id == "subsomption" ? "0" : id == "subsomption-classique" ? "0b" : id == "schemas" ? "1" : id == "selection" ? "2" : (userPresets.Contains(id) ? "8" : "7") + id;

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

        /// <summary>Le préréglage de cet id exactement, ou null.</summary>
        public BrainData FindPreset(string id)
        {
            foreach (var p in Presets) if (p.id == id) return p;
            return null;
        }

        public bool IsUserPreset(string id) => userPresets.Contains(id);

        // ---------- Cerveaux du joueur ----------

        public BrainData GetBrain(string id)
        {
            if (id == null) return null;
            foreach (var b in Brains) if (b.id == id) return b;
            return null;
        }

        /// <summary>Nouvel id et nom par défaut pour un cerveau : cerveau-1, cerveau-2...</summary>
        public void NextBrainIdentity(out string id, out string name)
        {
            int k = 1;
            while (GetBrain("cerveau-" + k) != null) k++;
            id = "cerveau-" + k;
            name = "Cerveau " + k;
        }

        /// <summary>
        /// Enregistre un cerveau du joueur (copie) dans Sauvegardes/Cerveaux, avec les comportements
        /// modifiés qu'il utilise, et le note comme dernier utilisé. Renvoie le chemin, ou null.
        /// </summary>
        public string SaveBrain(BrainData brain, out string error, bool makeActive = true)
        {
            error = null;
            if (brain == null || string.IsNullOrEmpty(brain.id)) { error = "cerveau sans id"; return null; }
            try
            {
                var copy = Clone(brain);
                Directory.CreateDirectory(BrainFolder);
                string path = Path.Combine(BrainFolder, Safe(copy.id) + ".json");
                File.WriteAllText(path, JsonUtility.ToJson(copy, true));
                if (makeActive)
                {
                    File.WriteAllText(ActiveFile, copy.id);
                    LastBrainId = copy.id;
                }
                if (copy.behaviors != null)
                    foreach (var r in copy.behaviors)
                    {
                        var b = GetBehavior(r.behavior);
                        if (b != null && IsModified(b.id)) SaveBehavior(b, out _);
                    }
                int i = Brains.FindIndex(x => x.id == copy.id);
                if (i >= 0) Brains[i] = copy; else Brains.Add(copy);
                return path;
            }
            catch (System.Exception e) { error = e.Message; return null; }
        }

        /// <summary>Efface un cerveau du joueur (fichier compris).</summary>
        public bool DeleteBrain(string id, out string error)
        {
            error = null;
            Brains.RemoveAll(b => b.id == id);
            if (LastBrainId == id) LastBrainId = null;
            try
            {
                string path = Path.Combine(BrainFolder, Safe(id) + ".json");
                if (File.Exists(path)) File.Delete(path);
            }
            catch (System.Exception e) { error = e.Message; return false; }
            return true;
        }

        // ---------- Modifications et sauvegarde ----------

        /// <summary>Comportement fourni avec le jeu : il n'est jamais modifié, on en fait une variante.</summary>
        public bool IsBuiltin(string id) => id != null && builtin.Contains(id);

        public string UniqueId(string baseId)
        {
            string id = baseId;
            int k = 2;
            while (Exists(id)) id = baseId + k++;
            return id;
        }

        /// <summary>
        /// À appeler quand le comportement d vient d'être modifié. Si c'est un comportement fourni,
        /// d devient une variante (nouvel id, basedOn = l'original) et l'original est rechargé intact
        /// depuis son fichier. Renvoie vrai si une variante a été créée.
        /// </summary>
        public bool ForkIfBuiltin(BehaviorData d, out string originalId)
        {
            originalId = d.id;
            if (!IsBuiltin(d.id) || GetBehavior(d.id) != d || !pristine.TryGetValue(d.id, out var text))
            {
                MarkModified(d.id);
                return false;
            }
            var fresh = JsonUtility.FromJson<BehaviorData>(text);
            string id = UniqueId(d.id + "-variante");
            d.id = id;
            d.basedOn = originalId;
            d.name = (d.name ?? originalId) + " (variante)";
            Register(fresh);
            Register(d);
            MarkModified(id);
            return true;
        }

        /// <summary>Nombre de compositions enregistrées qui utilisent ce comportement.</summary>
        public int PresetsUsing(string behaviorId)
        {
            int n = 0;
            foreach (var p in Presets)
                if (p.behaviors != null && System.Array.Exists(p.behaviors, r => r != null && r.behavior == behaviorId)) n++;
            return n;
        }

        /// <summary>Retire un comportement (variante ou créé) de la bibliothèque et efface son fichier s'il existe.</summary>
        public bool DeleteBehavior(string id, out string error)
        {
            error = null;
            if (IsBuiltin(id)) { error = "comportement fourni avec le jeu"; return false; }
            if (byId.TryGetValue(id, out var b)) Behaviors.Remove(b);
            byId.Remove(id);
            modified.Remove(id);
            pristine.Remove(id);
            try
            {
                string path = Path.Combine(BehaviorFolder, Safe(id) + ".json");
                if (File.Exists(path)) File.Delete(path);
            }
            catch (System.Exception e) { error = e.Message; return false; }
            return true;
        }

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
        /// Enregistre la composition courante comme modèle (proposé pour un nouveau cerveau) (avec les comportements modifiés qu'elle utilise).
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

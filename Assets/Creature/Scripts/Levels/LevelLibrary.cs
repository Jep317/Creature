using System;
using System.Collections.Generic;
using System.IO;
using Creature.Simulation;
using UnityEngine;

namespace Creature.Levels
{
    [Serializable]
    public class LevelResult
    {
        public string brainId, brainName, levelId;
        public int seed;
        public float time;
        public int meals;
        public string date;
    }

    [Serializable]
    class LevelResultList { public List<LevelResult> items = new List<LevelResult>(); }

    /// <summary>
    /// Les niveaux : fichiers JSON de Resources/Levels (fournis), remplacés par une copie de même id
    /// dans Sauvegardes/Niveaux s'il y en a une. Les réussites sont notées dans Sauvegardes/Niveaux/resultats.json.
    /// </summary>
    public sealed class LevelLibrary
    {
        public readonly List<LevelData> Levels = new List<LevelData>();
        public readonly List<string> Errors = new List<string>();
        readonly LevelResultList results = new LevelResultList();

        public static string Folder => Path.Combine(BrainLibrary.SaveFolder, "Niveaux");
        static string ResultsFile => Path.Combine(Folder, "resultats.json");

        public static LevelLibrary Load()
        {
            var lib = new LevelLibrary();
            var byId = new Dictionary<string, LevelData>();
            foreach (var t in Resources.LoadAll<TextAsset>("Levels"))
                lib.Add(byId, t.text, "Resources/Levels/" + t.name);
            try
            {
                if (Directory.Exists(Folder))
                    foreach (var f in Directory.GetFiles(Folder, "*.json"))
                        if (Path.GetFileName(f) != "resultats.json") lib.Add(byId, File.ReadAllText(f), f);
                if (File.Exists(ResultsFile))
                {
                    var r = JsonUtility.FromJson<LevelResultList>(File.ReadAllText(ResultsFile));
                    if (r != null && r.items != null) lib.results.items.AddRange(r.items);
                }
            }
            catch (Exception e) { lib.Errors.Add("niveaux enregistrés : " + e.Message); }
            lib.Levels.AddRange(byId.Values);
            lib.Levels.Sort((a, b) => a.order != b.order ? a.order.CompareTo(b.order) : string.CompareOrdinal(a.id, b.id));
            return lib;
        }

        void Add(Dictionary<string, LevelData> byId, string json, string where)
        {
            try
            {
                var d = JsonUtility.FromJson<LevelData>(json);
                if (d == null || string.IsNullOrEmpty(d.id)) { Errors.Add(where + " : pas d'identifiant"); return; }
                byId[d.id] = d;   // une copie enregistrée remplace celle du jeu
            }
            catch (Exception e) { Errors.Add(where + " : " + e.Message); }
        }

        public LevelData Get(string id) => Levels.Find(l => l.id == id);

        public LevelData Next(LevelData l)
        {
            int i = Levels.IndexOf(l);
            return i >= 0 && i + 1 < Levels.Count ? Levels[i + 1] : null;
        }

        public bool Succeeded(string brainId, string levelId) =>
            results.items.Exists(r => r.brainId == brainId && r.levelId == levelId);

        public void Record(LevelResult r)
        {
            results.items.Add(r);
            try
            {
                Directory.CreateDirectory(Folder);
                File.WriteAllText(ResultsFile, JsonUtility.ToJson(results, true));
            }
            catch (Exception e) { Debug.LogWarning("[Creature] résultats des niveaux : " + e.Message); }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Creature.Levels;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Creature.EditorTools
{
    /// <summary>
    /// Vérifie le générateur de cartes sans lancer de simulation : pour chaque niveau, N graines,
    /// carte valide, départ atteignable, fruits atteignables, culs-de-sac demandés, coin masqué du niveau 1,
    /// et même graine = même carte.
    /// </summary>
    public static class LevelSelfTest
    {
        const int Seeds = 200;

        [MenuItem("Creature/Tester les niveaux (générateur)")]
        public static void Run()
        {
            var levels = new List<LevelData>();
            foreach (var t in Resources.LoadAll<TextAsset>("Levels"))
                levels.Add(JsonUtility.FromJson<LevelData>(t.text));
            levels.Sort((a, b) => a.order.CompareTo(b.order));
            int failures = 0;
            foreach (var L in levels)
            {
                var sw = Stopwatch.StartNew();
                int fails = 0, attempts = 0;
                string first = null;
                float minDisc = float.MaxValue;
                for (int seed = 1; seed <= Seeds; seed++)
                {
                    try
                    {
                        var m = MapGenerator.Generate(L, seed);
                        attempts += m.Attempts;
                        Check(m.Error == null, m.Error);
                        var g = m.Grid;
                        Check(g.Reachable[g.Index(g.CI(m.Spawn.X), g.CJ(m.Spawn.Z))], "départ non atteignable");
                        Check(m.Plants.Count == L.plants.count, "plantes : " + m.Plants.Count);
                        foreach (var p in m.Plants)
                        {
                            Check(Math.Abs(p.Pos.X) < m.Half && Math.Abs(p.Pos.Z) < m.Half, "plante hors carte");
                            Check(g.NearestReachable(p.Fruit.X, p.Fruit.Z, 0.7f) <= 0.7f, "fruit inaccessible");
                        }
                        Check(m.Dangers.Count == L.dangers.count, "dangers : " + m.Dangers.Count);
                        int nh = L.hostiles != null ? L.hostiles.count : 0;
                        Check(m.Hostiles.Count == nh, "créatures hostiles : " + m.Hostiles.Count);
                        foreach (var hz in m.Hostiles)
                            Check(g.Reachable[g.Index(g.CI(hz.X), g.CJ(hz.Z))], "créature hostile hors du sol atteignable");
                        if (L.obstacles.deadEndsMin > 0) Check(m.DeadEnds.Count >= L.obstacles.deadEndsMin, "culs-de-sac : " + m.DeadEnds.Count);
                        Check(g.DiscoverableCount > 0, "rien à découvrir");
                        minDisc = Math.Min(minDisc, g.DiscoverableCount * g.Cell * g.Cell);
                        if (L.rules.hiddenCornerPlant)
                        {
                            var fog = new FogOfWar(g, L.fog.nearRadius, MapGenerator.ConeRange(L), MapGenerator.ConeHalf(L));
                            fog.Update(m.Spawn.X, m.Spawn.Z, m.SpawnYaw);
                            var pl = m.Plants[0].Pos;
                            Check(fog.State[g.Index(g.CI(pl.X), g.CJ(pl.Z))] == FogOfWar.Never, "plante visible au départ");
                            Check(fog.Progress < 0.97f, "carte entièrement visible au départ");
                        }
                        // déterminisme
                        var m2 = MapGenerator.Generate(L, seed);
                        Check(m2.Obstacles.Count == m.Obstacles.Count && m2.Spawn.X == m.Spawn.X && m2.Spawn.Z == m.Spawn.Z
                              && m2.Grid.DiscoverableCount == g.DiscoverableCount, "même graine, carte différente");
                    }
                    catch (Exception e)
                    {
                        fails++;
                        if (first == null) first = "graine " + seed + " : " + e.Message;
                    }
                }
                failures += fails;
                string msg = $"[Creature] {L.order}. {L.name} : {Seeds - fails}/{Seeds} cartes valides, {attempts / (float)Seeds:0.0} essais en moyenne, côté {L.size.Side:0.0} m, {sw.ElapsedMilliseconds} ms";
                if (fails > 0) Debug.LogError(msg + " — " + first);
                else Debug.Log(msg + $", surface découvrable min. {minDisc:0} m²");
            }
            if (failures == 0) Debug.Log("[Creature] Générateur des niveaux : tout est valide.");
        }

        static void Check(bool ok, string what) { if (!ok) throw new Exception(what); }
    }
}

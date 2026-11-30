using Creature.Simulation;
using UnityEngine;

namespace Creature.Levels
{
    /// <summary>
    /// Ce qui distingue le bac à sable d'un niveau : le monde construit et les règles qui l'observent.
    /// Un scénario ne pilote jamais la créature et n'écrit rien sur le tableau noir du cerveau.
    /// </summary>
    public interface IScenario
    {
        string Name { get; }
        World BuildWorld(int seed, Transform parent);
        /// <summary>Après la reconstruction complète (corps, cerveau) : état de départ propre au scénario.</summary>
        void OnRebuilt(SimulationRunner sim);
        /// <summary>À la fin de chaque pas de simulation, après la physique.</summary>
        void AfterStep(SimulationRunner sim, float dt);
        /// <summary>Vrai quand la partie est terminée : la simulation ne peut plus avancer.</summary>
        bool Finished { get; }
    }

    /// <summary>Le bac à sable : l'arène actuelle, sans règle ni fin.</summary>
    public sealed class SandboxScenario : IScenario
    {
        public string Name => "Bac à sable";
        public World BuildWorld(int seed, Transform parent) => WorldBuilder.Build(seed, parent);
        public void OnRebuilt(SimulationRunner sim) { }
        public void AfterStep(SimulationRunner sim, float dt) { }
        public bool Finished => false;
    }

    public enum LevelOutcome { Running, Success, Dead }

    /// <summary>Un niveau : carte générée, brouillard, vie, énergie, conditions de réussite et de mort.</summary>
    public sealed class LevelScenario : IScenario
    {
        public readonly LevelData Level;
        public readonly LevelLibrary Library;
        public MapLayout Layout { get; private set; }
        public FogOfWar Fog { get; private set; }
        public FogView View { get; private set; }
        public float Health { get; private set; }
        public LevelOutcome Outcome { get; private set; }
        public string DeathCause { get; private set; } = "";
        public float EndTime { get; private set; }
        public int EndMeals { get; private set; }
        /// <summary>Erreur de génération (la carte affichée est alors une carte vide de secours).</summary>
        public string Error { get; private set; }

        float fogTimer;
        bool revealed;

        public LevelScenario(LevelData level, LevelLibrary library)
        {
            Level = level;
            Library = library;
        }

        public string Name => Level.name;
        public bool Finished => Outcome != LevelOutcome.Running;
        public bool HasHealth => Level.health.enabled;
        public float Progress => Fog != null ? Fog.Progress : 0f;

        public World BuildWorld(int seed, Transform parent)
        {
            Layout = MapGenerator.Generate(Level, seed);
            Error = Layout.Error;
            if (Error != null)
            {
                Debug.LogWarning("[Creature] " + Level.name + " : " + Error);
                var fallback = JsonUtility.FromJson<LevelData>(JsonUtility.ToJson(Level));
                fallback.layout = "empty";
                fallback.dangers.count = 0;
                fallback.rules.hiddenCornerPlant = false;
                Layout = MapGenerator.Generate(fallback, seed);
            }
            return LevelWorldBuilder.Build(Level, Layout, seed, parent);
        }

        public void OnRebuilt(SimulationRunner sim)
        {
            Outcome = LevelOutcome.Running;
            DeathCause = "";
            revealed = false;
            Health = Level.health.initial;
            sim.Inner.EnergyDrainScale = Mathf.Max(0f, Level.energy.drainScale);
            sim.Inner.SetEnergy(Level.energy.initial);
            sim.Inner.Lethal = true;   // un second épuisement d'affilée tue (voir InternalState)
            Fog = new FogOfWar(Layout.Grid, Level.fog.nearRadius,
                Level.fog.coneRange > 0f ? Level.fog.coneRange : sim.Senses.VisionRange,
                Level.fog.coneHalfAngle > 0f ? Level.fog.coneHalfAngle : sim.Senses.VisionHalfAngle);
            View = new FogView(sim.World, Fog);
            var hp = Level.hostiles;
            if (hp != null && sim.World != null)
            {
                float maxSpeed = sim.Locomotion != null && sim.Locomotion.MaxSpeed > 0f ? sim.Locomotion.MaxSpeed : 1.6f;
                foreach (var hz in sim.World.Hostiles)
                {
                    if (hz == null) continue;
                    hz.WanderSpeedFactor = hp.wanderFactor;
                    hz.SetTarget(sim.Body.transform, hp.speedRatio * maxSpeed, hp.visionRange, hp.visionHalfAngle, hp.loseSeconds);
                }
            }
            UpdateFog(sim);
            fogTimer = 0f;
        }

        void UpdateFog(SimulationRunner sim)
        {
            var t = sim.Body.transform;
            Fog.Update(t.position.x, t.position.z, t.eulerAngles.y);
            View.Refresh();
        }

        public void AfterStep(SimulationRunner sim, float dt)
        {
            if (Finished) return;

            // Dégâts : contact avec un danger (le même toucher que celui qui fait monter la douleur).
            if (Level.health.enabled && sim.TouchesDanger)
            {
                Health = Mathf.Max(0f, Health - Level.dangers.damagePerSecond * dt);
                if (Health <= 0f) { End(sim, LevelOutcome.Dead, "ses blessures"); return; }
            }
            if (Level.health.enabled && Level.hostiles != null && Level.hostiles.count > 0 && sim.TouchesHostile)
            {
                Health = Mathf.Max(0f, Health - Level.hostiles.damagePerSecond * dt);
                if (Health <= 0f) { End(sim, LevelOutcome.Dead, "attrapée par une créature hostile"); return; }
            }
            if (Level.energy.lethal && sim.Inner.Energy <= 0f) { End(sim, LevelOutcome.Dead, "faim : plus d'énergie"); return; }
            if (sim.Inner.DeathCause != null) { End(sim, LevelOutcome.Dead, sim.Inner.DeathCause); return; }

            if (Level.rules.revealAllOnMeal && !revealed && sim.Motor.MealsEaten > 0)
            {
                revealed = true;
                Fog.RevealAll();
                View.Refresh();
            }

            fogTimer += dt;
            if (fogTimer >= Mathf.Max(SimulationRunner.Dt, Level.fog.updateInterval) - 1e-5f)
            {
                fogTimer = 0f;
                UpdateFog(sim);
            }

            bool explored = Fog.Progress * 100f >= Level.success.discoveredPercent - 1e-3f;
            if (explored && (!Level.success.requireMeal || sim.Motor.MealsEaten > 0)) End(sim, LevelOutcome.Success, "");
        }

        void End(SimulationRunner sim, LevelOutcome outcome, string cause)
        {
            Outcome = outcome;
            DeathCause = cause;
            EndTime = sim.SimTime;
            EndMeals = sim.Motor.MealsEaten;
            sim.Paused = true;
            if (outcome == LevelOutcome.Success && Library != null && sim.BrainData != null)
                Library.Record(new LevelResult
                {
                    brainId = sim.BrainData.id, brainName = sim.BrainData.name, levelId = Level.id, seed = sim.Seed,
                    time = EndTime, meals = EndMeals, date = System.DateTime.Now.ToString("yyyy-MM-dd HH:mm")
                });
        }
    }
}

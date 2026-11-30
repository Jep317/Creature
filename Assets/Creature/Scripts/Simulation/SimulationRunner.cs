using Creature.Brain;
using UnityEngine;

namespace Creature.Simulation
{
    /// <summary>
    /// Chef d'orchestre de la simulation : pas de temps fixe, lecture / pause / pas à pas / vitesses,
    /// et reset qui recrée exactement les mêmes conditions initiales (même graine, même monde, même état).
    /// Un pas = capteurs -> cerveau -> couche motrice -> physique.
    /// </summary>
    public class SimulationRunner : MonoBehaviour
    {
        public const float Dt = 0.02f;
        public static readonly float[] Speeds = { 0.5f, 1f, 2f, 4f, 10f };

        public int Seed = 1;
        public bool Paused;
        public float Speed = 1f;

        public BrainLibrary Library { get; private set; }
        public BrainData BrainData { get; private set; }   // composition courante (modifiable en jeu)
        public BrainRuntime Brain { get; private set; }
        public World World { get; private set; }
        public CreatureBody Body { get; private set; }
        public ILocomotionController Locomotion { get; private set; }
        public readonly SignalBoard Board = new SignalBoard();
        public readonly InternalState Inner = new InternalState();
        public readonly Senses Senses = new Senses();
        public readonly MotorLayer Motor = new MotorLayer();
        public readonly TargetRegistry Targets = new TargetRegistry();

        /// <summary>La créature du cerveau courant a-t-elle cet organe ? (sens, action ou sensation)</summary>
        public bool HasOrgan(string id) => OrganLibrary.Has(BrainData, id);
        System.Func<string, bool> hasOrgan;

        /// <summary>Bac à sable (par défaut) ou niveau : construit le monde et observe la partie, sans piloter la créature.</summary>
        public Creature.Levels.IScenario Scenario { get; private set; } = new Creature.Levels.SandboxScenario();
        public Creature.Levels.LevelLibrary LevelLib { get; private set; }

        public float SimTime { get; private set; }
        public int StepCount { get; private set; }

        /// <summary>Déclenché après chaque reconstruction du cerveau (changement de préréglage, reset...).</summary>
        public event System.Action BrainChanged;

        float accumulator;
        bool stepOnce;
        CameraRig cameraRig;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap()
        {
            if (FindAnyObjectByType<SimulationRunner>() != null) return;
            new GameObject("Creature Simulation").AddComponent<SimulationRunner>();
        }

        void Awake()
        {
#if UNITY_2022_2_OR_NEWER
            Physics.simulationMode = SimulationMode.Script;
#else
            Physics.autoSimulation = false;
#endif
            Library = BrainLibrary.Load();
            foreach (var e in Library.Errors) Debug.LogWarning("[Creature] " + e);
            LevelLib = Creature.Levels.LevelLibrary.Load();
            foreach (var e in LevelLib.Errors) Debug.LogWarning("[Creature] " + e);
            // Au lancement : pause, et le dernier cerveau du joueur (ou un premier cerveau pré-rempli,
            // pas encore enregistré). Le menu des cerveaux s'ouvre pour choisir.
            Paused = true;
            var last = Library.GetBrain(Library.LastBrainId);
            if (last != null)
            {
                BrainData = BrainLibrary.Clone(last);
                savedJson = JsonUtility.ToJson(BrainData);
            }
            else BrainData = MakeBrain(Library.FindPreset("subsomption"));
            SetupScene();
            Rebuild();
            initialJson = JsonUtility.ToJson(BrainData);
            if (GetComponent<UI.HudView>() == null) gameObject.AddComponent<UI.HudView>();
        }

        MotorArrows arrows;

        void LateUpdate()
        {
            if (Body == null) return;
            if (arrows == null) arrows = new MotorArrows(transform);
            arrows.Show(Body.transform.position, Motor.IntentWorld, Motor.SteeredWorld);
        }

        void OnApplicationQuit() => SaveCurrentBrain(false);

        void OnDestroy()
        {
#if UNITY_2022_2_OR_NEWER
            Physics.simulationMode = SimulationMode.FixedUpdate;
#else
            Physics.autoSimulation = true;
#endif
        }

        void SetupScene()
        {
            var cam = Camera.main;
            if (cam == null)
            {
                var go = new GameObject("Main Camera") { tag = "MainCamera" };
                cam = go.AddComponent<Camera>();
                go.AddComponent<AudioListener>();
            }
            cam.backgroundColor = new Color(0.62f, 0.72f, 0.82f);
            cameraRig = cam.GetComponent<CameraRig>();
            if (cameraRig == null) cameraRig = cam.gameObject.AddComponent<CameraRig>();

            bool hasSun = false;
            foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.None))
                if (l.type == LightType.Directional) hasSun = true;
            if (!hasSun)
            {
                var sun = new GameObject("Soleil").AddComponent<Light>();
                sun.type = LightType.Directional;
                sun.intensity = 1.1f;
                sun.shadows = LightShadows.Soft;
                sun.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            }
        }

        /// <summary>Recrée le monde, la créature et l'état du cerveau à l'identique (même graine).</summary>
        public void Rebuild()
        {
            World?.Destroy();
            if (Body != null)
            {
                Body.gameObject.SetActive(false);
                Destroy(Body.gameObject);
            }

            World = Scenario.BuildWorld(Seed, transform);
            Body = CreatureBody.Create(transform, World.Spawn, World.SpawnYaw, World.Floor);
            Locomotion = new SimpleBipedLocomotion();
            Locomotion.Initialize(Body);
            Inner.Reset();
            Senses.Reset();
            Motor.Reset();
            Targets.Reset();
            Board.Clear();
            SimTime = 0f;
            StepCount = 0;
            accumulator = 0f;
            Physics.SyncTransforms();

            Brain = new BrainRuntime(BrainData, Library.GetBehavior, Seed, Inner.Variable);
            Brain.Targets = Targets;
            foreach (var e in Brain.Errors) Debug.LogWarning("[Creature] " + e);
            Scenario.OnRebuilt(this);
            if (cameraRig != null) { cameraRig.Target = Body.transform; cameraRig.MapHalf = World.HalfSize; }
            BrainChanged?.Invoke();
            ScenarioChanged?.Invoke();
        }

        /// <summary>Déclenché après chaque reconstruction du monde (changement de mode, de niveau, de carte...).</summary>
        public event System.Action ScenarioChanged;

        /// <summary>Passe au bac à sable ou à un niveau (le cerveau courant est gardé ; le monde est reconstruit, en pause).</summary>
        public void SetScenario(Creature.Levels.IScenario scenario)
        {
            Scenario = scenario ?? new Creature.Levels.SandboxScenario();
            Paused = true;
            Rebuild();
        }

        /// <summary>Recommencer l'expérience avec la composition actuelle.</summary>
        public void ResetExperiment() => Rebuild();

        /// <summary>Contact du corps avec un danger / une créature hostile à ce pas (blessures), avec ou sans le sens du toucher.</summary>
        public bool TouchesDanger { get; private set; }
        public bool TouchesHostile { get; private set; }

        /// <summary>Contact avec un objet de ce type (collision, ou tout près pour un petit objet) : le corps le sent, même sans le sens du toucher.</summary>
        bool TouchingNear(StimulusKind kind)
        {
            var p = Body.transform.position;
            foreach (var s in World.Stimuli)
            {
                if (s == null || s.Consumed || s.Kind != kind) continue;
                var d = s.transform.position - p; d.y = 0f;
                if (d.magnitude - s.Radius < Senses.TouchGrace) return true;
            }
            return false;
        }

        /// <summary>Nouvelle arène : autre graine, puis reset.</summary>
        public void NewSeed()
        {
            Seed = Seed * 7 + 13;
            if (Seed > 100000) Seed = Seed % 997 + 1;
            Rebuild();
        }

        // ---------- Cerveaux du joueur ----------

        string savedJson;        // dernier état enregistré du cerveau courant (null = jamais enregistré)
        float lastSaveCheck;

        /// <summary>Vrai si le cerveau courant est déjà dans Sauvegardes/Cerveaux.</summary>
        public bool CurrentBrainSaved => savedJson != null;

        /// <summary>Nouveau cerveau à partir d'un modèle (null = cerveau vide), avec un id et un nom libres.</summary>
        BrainData MakeBrain(BrainData template)
        {
            Library.NextBrainIdentity(out string id, out string name);
            BrainData b;
            if (template != null)
            {
                b = BrainLibrary.Clone(template);
                b.description = "Créé à partir de « " + template.name + " ». " + (template.description ?? "");
            }
            else b = new BrainData { version = BrainMigration.CurrentVersion, description = "Cerveau vide, corps sans organes : ajoute des organes (Vue, Toucher, Se déplacer, Manger, Dormir), des sensations et des comportements depuis la banque (+ Bloc)." };
            b.id = id;
            b.name = name;
            return b;
        }

        /// <summary>
        /// Enregistre le cerveau courant s'il a changé. force = true l'enregistre même s'il n'a jamais été
        /// enregistré et n'a pas été modifié (sinon un cerveau pré-rempli intact n'encombre pas la liste).
        /// </summary>
        public void SaveCurrentBrain(bool force)
        {
            if (BrainData == null || Library == null) return;
            string json = JsonUtility.ToJson(BrainData);
            if (json == savedJson) return;
            if (savedJson == null && !force && json == initialJson) return;
            if (Library.SaveBrain(BrainData, out string err) != null) savedJson = json;
            else Debug.LogWarning("[Creature] enregistrement du cerveau : " + err);
        }

        string initialJson;      // état de départ d'un cerveau pas encore enregistré

        /// <summary>Commence un autre cerveau (le courant est enregistré et reste disponible).</summary>
        public void NewBrain(string templateId)
        {
            SaveCurrentBrain(false);
            BrainData = MakeBrain(templateId != null ? Library.FindPreset(templateId) : null);
            savedJson = null;
            SaveCurrentBrain(true);
            Paused = true;
            Rebuild();
        }

        /// <summary>Revient à un cerveau enregistré.</summary>
        public void SwitchBrain(string id)
        {
            var b = Library.GetBrain(id);
            if (b == null || (BrainData != null && BrainData.id == id)) return;
            SaveCurrentBrain(false);
            BrainData = BrainLibrary.Clone(b);
            savedJson = null;
            SaveCurrentBrain(true);   // le note comme dernier utilisé
            Paused = true;
            Rebuild();
        }

        /// <summary>Renomme un cerveau (le courant ou un cerveau enregistré).</summary>
        public void RenameBrain(string id, string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            name = name.Trim();
            if (BrainData != null && BrainData.id == id)
            {
                BrainData.name = name;
                SaveCurrentBrain(true);
                BrainChanged?.Invoke();
                return;
            }
            var b = Library.GetBrain(id);
            if (b == null) return;
            b.name = name;
            Library.SaveBrain(b, out _, false);
        }

        /// <summary>Efface un cerveau enregistré (pas le cerveau courant).</summary>
        public bool DeleteBrain(string id, out string error)
        {
            error = null;
            if (BrainData != null && BrainData.id == id) { error = "c'est le cerveau en cours"; return false; }
            return Library.DeleteBrain(id, out error);
        }

        /// <summary>À appeler après une modification de la composition (ajout, retrait de comportements...).</summary>
        public void NotifyBrainChanged()
        {
            BrainChanged?.Invoke();
        }

        /// <summary>
        /// Applique une modification des données du cerveau pendant la simulation (éditeur graphique) :
        /// le moteur est reconstruit en gardant l'état interne de ce qui n'a pas changé.
        /// structural = true : les vues (panneau, éditeur) sont aussi reconstruites.
        /// </summary>
        public void ApplyEdit(bool structural)
        {
            Brain.Build();
            foreach (var e in Brain.Errors) Debug.LogWarning("[Creature] " + e);
            if (structural) BrainChanged?.Invoke();
        }

        public void TogglePause() { if (!Scenario.Finished) Paused = !Paused; }

        public void StepOnce()
        {
            if (Scenario.Finished) return;
            Paused = true;
            stepOnce = true;
        }

        void Update()
        {
            if (InputCompat.SpacePressed() && !UI.HudView.IsTyping) TogglePause();

            // Enregistrement automatique du cerveau courant (toutes les 5 s, seulement s'il a changé).
            if (Time.unscaledTime - lastSaveCheck > 5f)
            {
                lastSaveCheck = Time.unscaledTime;
                SaveCurrentBrain(false);
            }

            if (stepOnce)
            {
                stepOnce = false;
                Step();
                return;
            }
            if (Paused || Scenario.Finished) { Paused = Paused || Scenario.Finished; return; }
            accumulator += Mathf.Min(Time.unscaledDeltaTime, 0.1f) * Speed;
            // x10 à 30 images/s : ~17 pas par image ; au-delà, le temps en retard est abandonné (pas de rattrapage sans fin)
            const int maxSteps = 40;
            int guard = 0;
            while (accumulator >= Dt && guard++ < maxSteps && !Scenario.Finished)
            {
                accumulator -= Dt;
                Step();
            }
            if (guard >= maxSteps) accumulator = 0f;
        }

        /// <summary>Un pas de simulation complet : corps -> sens -> cerveau -> organes d'action -> physique.</summary>
        public void Step()
        {
            if (hasOrgan == null) hasOrgan = HasOrgan;
            TouchesDanger = Body.Touching[(int)StimulusKind.Danger] || TouchingNear(StimulusKind.Danger);
            TouchesHostile = Body.Touching[(int)StimulusKind.Hostile] || TouchingNear(StimulusKind.Hostile);
            Inner.Update(Dt, TouchesDanger || TouchesHostile, Motor.Gait, Motor.Sleeping);
            Body.SetOrgans(HasOrgan("vue"), HasOrgan("toucher"), HasOrgan("manger"));
            Senses.Sense(Board, Body, World, Inner, hasOrgan, Motor.Sleeping, Targets, Dt);
            Motor.Report(Board, Body, Inner, Targets, hasOrgan, Dt);   // compte rendu des actions précédentes (deplacer.*, manger.*, dormir.*)
            Brain.BodyYawRate = Locomotion.YawRate;
            Brain.Step(Board, Dt, SimTime);
            Motor.Settings = BrainData.motor;
            Motor.Apply(Brain.Commands, Body, Locomotion, Inner, hasOrgan, Dt);
            Body.ClearContacts();
            World.Step(Dt);
            Physics.Simulate(Dt);
            Locomotion.AfterPhysics(Dt);
            SimTime += Dt;
            StepCount++;
            Scenario.AfterStep(this, Dt);
        }
    }
}

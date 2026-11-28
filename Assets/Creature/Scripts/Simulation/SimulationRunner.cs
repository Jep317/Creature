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
        public static readonly float[] Speeds = { 0.5f, 1f, 2f, 4f };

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
            var preset = Library.GetPreset("subsomption");
            BrainData = preset != null ? BrainLibrary.Clone(preset) : new BrainData { id = "vide", name = "Vide" };
            SetupScene();
            Rebuild();
            if (GetComponent<UI.HudView>() == null) gameObject.AddComponent<UI.HudView>();
        }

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

            World = WorldBuilder.Build(Seed, transform);
            Body = CreatureBody.Create(transform, World.Spawn, 0f, World.Floor);
            Locomotion = new SimpleBipedLocomotion();
            Locomotion.Initialize(Body);
            Inner.Reset();
            Motor.Reset();
            Board.Clear();
            SimTime = 0f;
            StepCount = 0;
            accumulator = 0f;
            Physics.SyncTransforms();

            Brain = new BrainRuntime(BrainData, Library.GetBehavior, Seed);
            foreach (var e in Brain.Errors) Debug.LogWarning("[Creature] " + e);
            if (cameraRig != null) cameraRig.Target = Body.transform;
            BrainChanged?.Invoke();
        }

        /// <summary>Recommencer l'expérience avec la composition actuelle.</summary>
        public void ResetExperiment() => Rebuild();

        /// <summary>Nouvelle arène : autre graine, puis reset.</summary>
        public void NewSeed()
        {
            Seed = Seed * 7 + 13;
            if (Seed > 100000) Seed = Seed % 997 + 1;
            Rebuild();
        }

        /// <summary>Charge un préréglage d'architecture sans redémarrer l'expérience.</summary>
        public void LoadPreset(string id)
        {
            var p = Library.GetPreset(id);
            if (p == null) return;
            BrainData = BrainLibrary.Clone(p);
            Brain = new BrainRuntime(BrainData, Library.GetBehavior, Seed + StepCount);
            foreach (var e in Brain.Errors) Debug.LogWarning("[Creature] " + e);
            BrainChanged?.Invoke();
        }

        /// <summary>À appeler après une modification de la composition (ajout, retrait de comportements...).</summary>
        public void NotifyBrainChanged() => BrainChanged?.Invoke();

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

        public void TogglePause() => Paused = !Paused;

        public void StepOnce()
        {
            Paused = true;
            stepOnce = true;
        }

        void Update()
        {
            if (InputCompat.SpacePressed() && !UI.HudView.IsTyping) TogglePause();

            if (stepOnce)
            {
                stepOnce = false;
                Step();
                return;
            }
            if (Paused) return;
            accumulator += Mathf.Min(Time.unscaledDeltaTime, 0.1f) * Speed;
            int guard = 0;
            while (accumulator >= Dt && guard++ < 16)
            {
                accumulator -= Dt;
                Step();
            }
            if (guard >= 16) accumulator = 0f;
        }

        /// <summary>Un pas de simulation complet.</summary>
        public void Step()
        {
            Senses.Sense(Board, Body, World, Inner, Locomotion, Dt);
            Brain.Step(Board, Dt, SimTime);
            Motor.Apply(Brain.Commands, Body, Locomotion, Inner, Dt);
            Body.ClearContacts();
            Physics.Simulate(Dt);
            Locomotion.AfterPhysics(Dt);
            SimTime += Dt;
            StepCount++;
        }
    }
}

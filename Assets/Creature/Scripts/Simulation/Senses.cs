using Creature.Brain;
using UnityEngine;

namespace Creature.Simulation
{
    /// <summary>
    /// États physiologiques de l'individu : énergie, vigueur, douleur (et soif, sans effet). Ils tournent toujours,
    /// même si la créature n'a pas le sens qui les ressent : elle peut mourir de faim ou d'épuisement sans le savoir.
    /// Ce sont des StateVariable : un bloc Sensation du cerveau s'y branche directement (même valeur, mêmes réglages),
    /// et les influences que le cerveau lui envoie (câbles ↑) s'ajoutent à leur évolution.
    /// Sans bloc, rien ne change par rapport à avant.
    /// </summary>
    public sealed class InternalState
    {
        public readonly StateVariable HungerVar = StateLibrary.Get("faim").NewVariable();
        public readonly StateVariable FatigueVar = StateLibrary.Get("fatigue").NewVariable();
        public readonly StateVariable PainVar = StateLibrary.Get("douleur").NewVariable();
        public readonly StateVariable ThirstVar = StateLibrary.Get("soif").NewVariable();

        public float Hunger => HungerVar.Value;

        /// <summary>
        /// Énergie de l'individu (0..1) : c'est l'état réel du corps. La faim est la sensation qui en découle
        /// (faim = 1 - énergie, plus les influences que le cerveau envoie à la sensation). Plus d'énergie = mort
        /// (seulement là où les règles le prévoient : le mode Niveaux).
        /// La dépense d'énergie par seconde est la vitesse de la faim de l'individu (réglage du bloc Faim) × EnergyDrainScale.
        /// </summary>
        public float Energy { get; private set; }
        public float EnergyDrainScale = 1f;
        float hungerShift;   // décalage cumulé de la sensation par les influences du cerveau

        /// <summary>
        /// Vigueur (0..1) : réserve physique. Elle baisse en se déplaçant (marche &lt; course &lt; sprint), remonte un peu à l'arrêt
        /// et vite en dormant. La fatigue est la sensation qui en découle (fatigue = 1 - vigueur, plus les influences du cerveau).
        /// Vigueur à zéro : la créature s'effondre dans un sommeil forcé (jusqu'à la moitié de sa vigueur) ;
        /// un second épuisement d'affilée la tue (mode Niveaux). Un vrai sommeil mené jusqu'au bout efface l'épuisement passé.
        /// Vitesse de dépense : réglage « vitesse » du bloc Fatigue (à la course) ; récupération : son réglage « retour ».
        /// </summary>
        public float Vigour { get; private set; }
        public float VigourDrainScale = 1f;
        public float SleepRecovery = 1.5f;    // × retour, en dormant
        public float RestRecovery = 0.25f;    // × retour, immobile et éveillée
        public float ForcedWake = 0.5f;       // vigueur à laquelle un sommeil forcé se termine
        float fatigueShift;

        /// <summary>Un épuisement a déjà eu lieu sans vrai sommeil depuis : le prochain est mortel.</summary>
        public bool ExhaustedOnce { get; private set; }
        /// <summary>Effondrée : dort de force, quoi que demande le cerveau.</summary>
        public bool ForcedSleep { get; private set; }
        /// <summary>Les règles autorisent la mort (mode Niveaux). Sinon, un second épuisement est seulement signalé.</summary>
        public bool Lethal;
        /// <summary>Cause de la mort par le corps (épuisement), null si vivante. Lu par le scénario.</summary>
        public string DeathCause { get; private set; }
        public string LastEvent { get; private set; } = "";

        /// <summary>Souffle du sprint (0..1) : le sprint le vide en SprintDuration secondes, il se recharge ensuite.</summary>
        public float Breath { get; private set; } = 1f;
        public float SprintDuration = 4f;
        public float BreathRecovery = 8f;     // s pour recharger entièrement
        /// <summary>Plus de souffle : sprint impossible jusqu'à ce qu'il remonte à 60 %.</summary>
        public bool SprintExhausted { get; private set; }

        /// <summary>Repas : l'énergie remonte, la faim ressentie baisse d'autant.</summary>
        public void Eat(float energy)
        {
            Energy = Mathf.Clamp01(Energy + energy);
            SyncHunger();
        }

        public void SetEnergy(float energy)
        {
            Energy = Mathf.Clamp01(energy);
            hungerShift = 0f;
            SyncHunger();
        }

        public void SetVigour(float vigour)
        {
            Vigour = Mathf.Clamp01(vigour);
            fatigueShift = 0f;
            SyncFatigue();
        }

        void SyncHunger()
        {
            HungerVar.Value = HungerVar.Min + (HungerVar.Max - HungerVar.Min) * (1f - Energy) + hungerShift;
            HungerVar.Clamp();
        }

        void SyncFatigue()
        {
            FatigueVar.Value = FatigueVar.Min + (FatigueVar.Max - FatigueVar.Min) * (1f - Vigour) + fatigueShift;
            FatigueVar.Clamp();
        }

        public float Pain { get => PainVar.Value; set => PainVar.Value = value; }
        public float Fatigue => FatigueVar.Value;
        public float Thirst { get => ThirstVar.Value; set => ThirstVar.Value = value; }

        /// <summary>Variable du corps pour un bloc Sensation (null si le corps ne l'a pas).</summary>
        public StateVariable Variable(string kind)
        {
            switch (kind)
            {
                case "faim": return HungerVar;
                case "fatigue": return FatigueVar;
                case "douleur": return PainVar;
                case "soif": return ThirstVar;
            }
            return null;
        }

        /// <summary>Caractéristiques par défaut de l'individu, valeurs initiales.</summary>
        public void Reset()
        {
            foreach (var v in new[] { HungerVar, FatigueVar, PainVar, ThirstVar })
            {
                var d = StateLibrary.Get(v.Kind);
                v.CopyParams(d.NewData(v.Kind));
                v.Value = d.Initial;
                v.Influence = v.Trend = 0f;
            }
            EnergyDrainScale = 1f;
            VigourDrainScale = 1f;
            Lethal = false;
            DeathCause = null;
            LastEvent = "";
            ExhaustedOnce = ForcedSleep = SprintExhausted = false;
            Breath = 1f;
            float span = HungerVar.Max - HungerVar.Min;
            SetEnergy(span > 1e-5f ? 1f - (HungerVar.Value - HungerVar.Min) / span : 1f);
            float fspan = FatigueVar.Max - FatigueVar.Min;
            SetVigour(fspan > 1e-5f ? 1f - (FatigueVar.Value - FatigueVar.Min) / fspan : 1f);
        }

        /// <summary>
        /// Un pas du corps. gait : allure réalisée (0 arrêt, 1 marche, 2 course, 3 sprint, voir Gaits) ;
        /// sleeping : endormie (volontairement ou de force).
        /// </summary>
        public void Update(float dt, bool touchingDanger, int gait, bool sleeping)
        {
            // Faim : sensation de l'énergie, qui baisse avec le temps (les repas la font remonter : couche motrice).
            {
                var h = HungerVar;
                float before = h.Value;
                Energy = Mathf.Clamp01(Energy - h.Rate * EnergyDrainScale * dt);
                hungerShift = Mathf.Clamp(hungerShift + h.Sensitivity * h.Influence * dt, -1f, 1f);   // influences envoyées par le cerveau au pas précédent
                SyncHunger();
                h.Trend = dt > 0f ? (h.Value - before) / dt : 0f;
            }
            // Fatigue : sensation de la vigueur.
            {
                var f = FatigueVar;
                float before = f.Value;
                float effort = gait == 1 ? 0.5f : gait == 2 ? 1f : gait == 3 ? 3f : 0f;
                if (sleeping) Vigour += f.Decay * SleepRecovery * dt;
                else if (effort <= 0f) Vigour += f.Decay * RestRecovery * dt;
                else Vigour -= f.Rate * effort * VigourDrainScale * dt;
                Vigour = Mathf.Clamp01(Vigour);
                fatigueShift = Mathf.Clamp(fatigueShift + f.Sensitivity * f.Influence * dt, -1f, 1f);
                SyncFatigue();
                f.Trend = dt > 0f ? (f.Value - before) / dt : 0f;
            }
            // Épuisement : sommeil forcé, puis mort si cela recommence sans vrai sommeil entre les deux.
            if (Vigour <= 0f && !ForcedSleep)
            {
                ForcedSleep = true;
                if (ExhaustedOnce)
                {
                    if (Lethal) DeathCause = "épuisement : second effondrement sans avoir dormi";
                    LastEvent = Lethal ? "morte d'épuisement" : "effondrée une seconde fois (mortel en mode Niveaux)";
                }
                else LastEvent = "effondrée d'épuisement : sommeil forcé";
                ExhaustedOnce = true;
            }
            if (ForcedSleep && Vigour >= ForcedWake) ForcedSleep = false;
            if (sleeping && !ForcedSleep && Vigour >= 0.98f && ExhaustedOnce) { ExhaustedOnce = false; LastEvent = "reposée : l'épuisement est oublié"; }

            // Souffle du sprint
            if (gait == 3) Breath = Mathf.Max(0f, Breath - dt / Mathf.Max(0.1f, SprintDuration));
            else Breath = Mathf.Min(1f, Breath + dt / Mathf.Max(0.1f, BreathRecovery));
            if (Breath <= 0f) SprintExhausted = true;
            else if (SprintExhausted && Breath >= 0.6f) SprintExhausted = false;

            // Douleur : au maximum au contact d'un danger, sinon redescend.
            Step(PainVar, dt, () => { if (touchingDanger) PainVar.Value = PainVar.Max; else PainVar.Relax(dt); });
            // Soif : augmente avec le temps (pas encore d'eau dans l'arène, et pas d'organe : sans effet).
            Step(ThirstVar, dt, () => ThirstVar.Value += ThirstVar.Rate * dt);
        }

        static void Step(StateVariable v, float dt, System.Action body)
        {
            float before = v.Value;
            body();
            v.Value += v.Sensitivity * v.Influence * dt;   // influences envoyées par le cerveau au pas précédent
            v.Clamp();
            v.Trend = dt > 0f ? (v.Value - before) / dt : 0f;
        }
    }

    /// <summary>
    /// Sens de la créature : lisent le monde et le corps et écrivent des signaux nommés sur le tableau noir,
    /// seulement pour les organes présents (Vue, Toucher, sensations). Ils ne décident rien.
    /// Un objet perçu est donné comme une cible (poignée, voir TargetRegistry), jamais comme un angle :
    /// c'est l'organe Se déplacer qui sait où elle est.
    /// </summary>
    public sealed class Senses
    {
        public float VisionRange = 8f;
        public float VisionHalfAngle = 70f;     // degrés
        public float TouchGrace = 0.5f;         // distance à laquelle un petit objet compte comme touché

        // Familiarité des objets : un objet regardé de près (face à la créature) devient familier.
        public float ExamineRange = 1.3f;       // distance (surface) en dessous de laquelle on examine
        public float ExamineHalfAngle = 30f;    // degrés autour de l'avant du corps
        public float ExamineRate = 0.25f;       // familiarité gagnée par seconde d'examen (4 s pour tout connaître)
        public float ObjectForgetRate = 0.004f; // familiarité perdue par seconde (oubli lent)
        public float NoveltyMin = 0.1f;         // en dessous, un objet n'est plus "nouveau"

        // Mémoire des lieux : grille de familiarité de l'arène (1 case = CellSize m).
        public float CellSize = 1f;
        public float PlaceLearnRate = 0.5f;     // familiarité gagnée par seconde passée dans une case (en plus de la vue)
        public float PlaceForgetRate = 0.01f;   // oubli (par seconde)
        public float SightRange = 6f;           // m : les cases vues jusqu'à cette distance deviennent connues
        public float SightLearnRate = 1.2f;     // familiarité gagnée par seconde pour une case vue
        public float SightNear = 1.5f;          // m : vu tout autour, même hors du cône de vision
        public float ExploreLookahead = 9f;     // distance max des points comparés pour trouver le lieu le moins connu
        public float ExploreSampleStep = 1.5f;  // m entre deux points comparés sur une même direction
        public float ExploreDistanceCost = 0.02f; // par m : à nouveauté égale, préférer le plus proche
        public int ExploreDirections = 12;
        public float ExploreKeepBonus = 0.05f;  // préférence pour la direction déjà choisie (évite d'hésiter entre deux directions égales)

        static readonly string[] KindKey = { "nourriture", "danger", "neutre", "obstacle", "individu", "plante", "hostile" };
        static readonly int[] VisionKinds = { 0, 1, 2, 4, 5, 6 };

        readonly System.Collections.Generic.Dictionary<Stimulus, float> familiarity = new System.Collections.Generic.Dictionary<Stimulus, float>();
        float[] places;
        int gridN;
        float gridHalf;
        int lastExploreDir = -1;   // direction choisie au pas précédent (fixe dans l'arène)

        /// <summary>Oublie tout ce qui a été appris (objets et lieux connus) : appelé au reset de l'expérience.</summary>
        public void Reset()
        {
            familiarity.Clear();
            places = null;
            lastExploreDir = -1;
        }

        /// <summary>Familiarité d'un objet (0 = jamais examiné, 1 = bien connu).</summary>
        public float Familiarity(Stimulus s) => s != null && familiarity.TryGetValue(s, out var f) ? f : 0f;

        /// <summary>Tous les signaux que les organes écrivent (pour les listes de l'éditeur).</summary>
        public static System.Collections.Generic.List<string> SignalNames() => OrganLibrary.AllSignals();

        /// <summary>
        /// Un pas des sens. has : la créature a-t-elle cet organe ? sleeping : endormie (aveugle).
        /// Les contacts (body.LastTouched) sont toujours relevés : la bouche mange ce qui est touché, même sans le sens du toucher.
        /// </summary>
        public void Sense(SignalBoard board, CreatureBody body, World world, InternalState inner, System.Func<string, bool> has,
                          bool sleeping, TargetRegistry targets, float dt)
        {
            var t = body.transform;
            var eye = t.position + Vector3.up * 0.15f;
            var fwd = Flat(t.forward).normalized;
            if (places == null || !Mathf.Approximately(gridHalf, world.HalfSize)) InitPlaces(world);
            targets.BeginStep(t, CellSize, gridHalf, gridN);
            bool sees = has("vue") && !sleeping;

            // --- Vue : objet visible le plus proche, par type ---
            // "objet" = le plus proche parmi nourriture, danger et neutre (pas les obstacles ni les individus).
            // "nouveau" = l'objet visible le plus nouveau (le plus proche à nouveauté égale).
            var nearest = new Stimulus[KindKey.Length];
            var nearDist = new float[KindKey.Length];
            for (int k = 0; k < nearDist.Length; k++) nearDist[k] = float.MaxValue;
            Stimulus obj = null, nov = null;
            float objDist = float.MaxValue, novDist = 0f, novScore = float.MinValue;
            if (sees)
                foreach (var s in world.Stimuli)
                {
                    if (s == null || s.Consumed || s.Kind == StimulusKind.Obstacle) continue;
                    var to = Flat(s.transform.position - t.position);
                    float dist = Mathf.Max(0f, to.magnitude - s.Radius);
                    if (dist > VisionRange) continue;
                    float angle = Vector3.SignedAngle(fwd, to, Vector3.up);
                    if (Mathf.Abs(angle) > VisionHalfAngle) continue;
                    if (!LineOfSight(eye, s)) continue;
                    int k = (int)s.Kind;
                    if (dist < nearDist[k]) { nearest[k] = s; nearDist[k] = dist; }
                    if (s.Kind == StimulusKind.Individual || s.Kind == StimulusKind.Plant || s.Kind == StimulusKind.Hostile) continue;
                    if (dist < objDist) { obj = s; objDist = dist; }
                    float novelty = 1f - Familiarity(s);
                    if (novelty < NoveltyMin) continue;
                    float score = novelty + 0.3f * (1f - Mathf.Clamp01(dist / VisionRange));
                    if (score > novScore) { nov = s; novScore = score; novDist = dist; }
                }
            foreach (int k in VisionKinds)
                SetVision(board, targets, "vision." + KindKey[k] + ".", nearest[k], nearDist[k]);
            SetVision(board, targets, "vision.objet.", obj, objDist);
            board.Set("vision.objet.nouveaute", obj != null ? 1f - Familiarity(obj) : 0f);
            SetVision(board, targets, "vision.nouveau.", nov, novDist);
            board.Set("vision.nouveau.nouveaute", nov != null ? 1f - Familiarity(nov) : 0f);

            // --- Examen : ce qui est regardé de près, face à la créature, devient familier ---
            if (ObjectForgetRate > 0f && familiarity.Count > 0)
            {
                var keys = new System.Collections.Generic.List<Stimulus>(familiarity.Keys);
                foreach (var key in keys) familiarity[key] = Mathf.Max(0f, familiarity[key] - ObjectForgetRate * dt);
            }
            if (sees)
                foreach (var s in world.Stimuli)
                {
                    if (s == null || s.Consumed || s.Kind == StimulusKind.Obstacle || s.Kind == StimulusKind.Individual || s.Kind == StimulusKind.Plant || s.Kind == StimulusKind.Hostile) continue;
                    var to = Flat(s.transform.position - t.position);
                    if (to.magnitude - s.Radius > ExamineRange) continue;
                    if (Mathf.Abs(Vector3.SignedAngle(fwd, to, Vector3.up)) > ExamineHalfAngle) continue;
                    if (!LineOfSight(eye, s)) continue;
                    familiarity[s] = Mathf.Min(1f, Familiarity(s) + ExamineRate * dt);
                }

            // --- Lieux (brouillard) : appris par la vue ; le lieu inconnu le plus intéressant est une cible ---
            ForgetPlaces(dt);
            if (sees)
            {
                LearnPlace(t.position, fwd, dt);
                board.Set("lieu.familiarite", PlaceAt(t.position.x, t.position.z));
                SenseUnexplored(board, targets, t, fwd);
            }
            else
            {
                board.Set("lieu.familiarite", 0f);
                board.Set("lieu.inexplore.cible", 0f);
                board.Set("lieu.inexplore.nouveaute", 0f);
            }

            // --- Contacts (toujours relevés) et sens du toucher ---
            bool feels = has("toucher");
            Stimulus touched = null;
            for (int k = 0; k < KindKey.Length; k++)
            {
                bool touching = body.Touching[k];
                if (!touching && k != (int)StimulusKind.Obstacle)
                {
                    foreach (var s in world.Stimuli)
                    {
                        if (s == null || s.Consumed || (int)s.Kind != k) continue;
                        if (Flat(s.transform.position - t.position).magnitude - s.Radius < TouchGrace)
                        {
                            touching = true;
                            body.LastTouched[k] = s;
                            break;
                        }
                    }
                }
                if (touching && k != (int)StimulusKind.Obstacle && touched == null) touched = body.LastTouched[k];
                board.Set("toucher." + KindKey[k], feels && touching ? 1f : 0f);
            }
            board.Set("toucher.cible", feels && touched != null ? targets.Perceive(touched) : 0f);

            // --- Sensations : seulement si la créature a le bloc qui les ressent ---
            board.Set("interne.faim", has("faim") ? inner.Hunger : 0f);
            board.Set("interne.douleur", has("douleur") ? inner.Pain : 0f);
            board.Set("interne.fatigue", has("fatigue") ? inner.Fatigue : 0f);
        }

        static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        void SetVision(SignalBoard board, TargetRegistry targets, string p, Stimulus s, float dist)
        {
            board.Set(p + "vue", s != null ? 1f : 0f);
            board.Set(p + "proximite", s != null ? 1f - Mathf.Clamp01(dist / VisionRange) : 0f);
            board.Set(p + "cible", s != null ? targets.Perceive(s) : 0f);
        }

        void InitPlaces(World world)
        {
            gridHalf = world.HalfSize;
            gridN = Mathf.Max(1, Mathf.CeilToInt(2f * gridHalf / CellSize));
            places = new float[gridN * gridN];
        }

        /// <summary>Familiarité d'un point de l'arène (interpolée entre les centres des cases).</summary>
        float PlaceAt(float x, float z)
        {
            float gx = (x + gridHalf) / CellSize - 0.5f, gz = (z + gridHalf) / CellSize - 0.5f;
            int x0 = Mathf.FloorToInt(gx), z0 = Mathf.FloorToInt(gz);
            float fx = gx - x0, fz = gz - z0;
            return Mathf.Lerp(Mathf.Lerp(Cell(x0, z0), Cell(x0 + 1, z0), fx), Mathf.Lerp(Cell(x0, z0 + 1), Cell(x0 + 1, z0 + 1), fx), fz);
        }

        float Cell(int i, int j) => places[Mathf.Clamp(j, 0, gridN - 1) * gridN + Mathf.Clamp(i, 0, gridN - 1)];

        /// <summary>
        /// Mémoire des lieux, apprise par la vue (comme le brouillard du mode Niveaux, sans le lire) :
        /// une case vue dans le cône de vision (ou tout près) devient peu à peu connue ; un obstacle cache ce qui est derrière.
        /// La case où se tient la créature est aussi apprise.
        /// </summary>
        void ForgetPlaces(float dt)
        {
            float keep = Mathf.Clamp01(1f - PlaceForgetRate * dt);
            for (int i = 0; i < places.Length; i++) places[i] *= keep;
        }

        void LearnPlace(Vector3 pos, Vector3 fwd, float dt)
        {
            int cx = Mathf.Clamp(Mathf.FloorToInt((pos.x + gridHalf) / CellSize), 0, gridN - 1);
            int cz = Mathf.Clamp(Mathf.FloorToInt((pos.z + gridHalf) / CellSize), 0, gridN - 1);
            int c = cz * gridN + cx;
            places[c] = Mathf.Min(1f, places[c] + PlaceLearnRate * dt);

            var origin = new Vector3(pos.x, 0.5f, pos.z);
            float cosHalf = Mathf.Cos(VisionHalfAngle * Mathf.Deg2Rad);
            int r = Mathf.CeilToInt(SightRange / CellSize);
            for (int j = Mathf.Max(0, cz - r); j <= Mathf.Min(gridN - 1, cz + r); j++)
                for (int i = Mathf.Max(0, cx - r); i <= Mathf.Min(gridN - 1, cx + r); i++)
                {
                    var center = new Vector3((i + 0.5f) * CellSize - gridHalf, 0.5f, (j + 0.5f) * CellSize - gridHalf);
                    var d = center - origin;
                    float dist = d.magnitude;
                    if (dist > SightRange) continue;
                    if (dist > SightNear && Vector3.Dot(d / dist, fwd) < cosHalf) continue;
                    if (dist > 0.5f * CellSize && Blocked(origin, d / dist, dist - 0.5f * CellSize)) continue;
                    int k = j * gridN + i;
                    places[k] = Mathf.Min(1f, places[k] + SightLearnRate * dt);
                }
        }

        /// <summary>Un obstacle coupe-t-il la ligne de vue avant cette distance ?</summary>
        static bool Blocked(Vector3 origin, Vector3 dir, float dist)
        {
            if (!Physics.Raycast(origin, dir, out var hit, dist, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) return false;
            var s = hit.collider.GetComponentInParent<Stimulus>();
            return s != null && s.Kind == StimulusKind.Obstacle;
        }

        /// <summary>
        /// Lieu inconnu le plus intéressant, donné comme une cible : sur 12 directions fixes dans l'arène,
        /// le point le moins connu qu'on peut atteindre en ligne droite.
        /// Sur chaque direction, des points tous les 1,5 m jusqu'au premier obstacle ; on garde le moins connu
        /// (un peu pénalisé par la distance). Pas d'itinéraire : un endroit caché derrière un mur ne compte pas.
        /// </summary>
        void SenseUnexplored(SignalBoard board, TargetRegistry targets, Transform t, Vector3 fwd)
        {
            var pos = t.position;
            float bestScore = float.MaxValue, bestFam = 1f;
            Vector3 bestPoint = pos;
            int bestDir = -1;
            var origin = new Vector3(pos.x, 0.5f, pos.z);
            // Les directions comparées sont fixes dans l'arène (nord, nord-est...), pas liées au corps :
            // si elles tournaient avec la créature, chaque petit virage déplacerait les points comparés
            // et le choix pouvait basculer d'une image à l'autre entre deux directions (tremblement sur place).
            float yaw = Mathf.Atan2(fwd.x, fwd.z);
            for (int i = 0; i < ExploreDirections; i++)
            {
                float world = i * 2f * Mathf.PI / ExploreDirections;
                float rel = Angles.Wrap(world - yaw);
                var dir = new Vector3(Mathf.Sin(world), 0f, Mathf.Cos(world));
                float reach = ExploreLookahead;
                if (Physics.Raycast(origin, dir, out var hit, ExploreLookahead, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                {
                    var hs = hit.collider.GetComponentInParent<Stimulus>();
                    // Chemin barré : on ne juge que l'endroit atteignable, devant l'obstacle (les cases derrière
                    // ou dessous resteraient « inconnues » pour toujours et attireraient contre le mur).
                    if (hs != null && hs.Kind == StimulusKind.Obstacle) reach = Mathf.Max(0f, hit.distance - 0.5f);
                }
                float dirFam = float.MaxValue, dirScore = float.MaxValue;
                Vector3 dirPoint = pos;
                for (float dist = ExploreSampleStep; dist <= reach + 1e-3f; dist += ExploreSampleStep)
                {
                    var p = pos + dir * dist;
                    if (Mathf.Abs(p.x) > gridHalf - 0.5f || Mathf.Abs(p.z) > gridHalf - 0.5f) break;
                    float fam = PlaceAt(p.x, p.z);
                    float sc = fam + ExploreDistanceCost * dist;
                    if (sc < dirScore) { dirScore = sc; dirFam = fam; dirPoint = p; }
                }
                if (dirFam == float.MaxValue) continue;   // rien d'atteignable dans cette direction
                float score = dirScore + 0.15f * Mathf.Abs(rel) / Mathf.PI;   // à égalité, préférer tout droit
                if (i == lastExploreDir) score -= ExploreKeepBonus;   // garder la direction choisie, sauf si une autre est nettement mieux
                if (score < bestScore) { bestScore = score; bestFam = dirFam; bestDir = i; bestPoint = dirPoint; }
            }
            lastExploreDir = bestDir;
            int cx = Mathf.Clamp(Mathf.FloorToInt((bestPoint.x + gridHalf) / CellSize), 0, gridN - 1);
            int cz = Mathf.Clamp(Mathf.FloorToInt((bestPoint.z + gridHalf) / CellSize), 0, gridN - 1);
            board.Set("lieu.inexplore.cible", bestDir >= 0 ? targets.Place(cz * gridN + cx) : 0f);
            board.Set("lieu.inexplore.nouveaute", 1f - Mathf.Clamp01(bestFam));
        }

        static bool LineOfSight(Vector3 eye, Stimulus s)
        {
            var target = s.transform.position;
            var d = target - eye;
            float len = d.magnitude;
            if (len < 0.01f) return true;
            if (Physics.Raycast(eye, d / len, out var hit, len, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                return hit.collider.GetComponentInParent<Stimulus>() == s;
            return true;
        }
    }
}

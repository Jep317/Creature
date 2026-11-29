using Creature.Brain;
using UnityEngine;

namespace Creature.Simulation
{
    /// <summary>
    /// États physiologiques de l'individu (faim, fatigue, douleur, soif). Évoluent avec le temps et le corps.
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

        void SyncHunger()
        {
            HungerVar.Value = HungerVar.Min + (HungerVar.Max - HungerVar.Min) * (1f - Energy) + hungerShift;
            HungerVar.Clamp();
        }
        public float Pain { get => PainVar.Value; set => PainVar.Value = value; }
        public float Fatigue { get => FatigueVar.Value; set => FatigueVar.Value = value; }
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
            float span = HungerVar.Max - HungerVar.Min;
            SetEnergy(span > 1e-5f ? 1f - (HungerVar.Value - HungerVar.Min) / span : 1f);
        }

        /// <summary>speed01 : vitesse de marche rapportée à la vitesse maximale (0 = immobile).</summary>
        public void Update(float dt, bool touchingDanger, float speed01)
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
            // Douleur : au maximum au contact d'un danger, sinon redescend.
            Step(PainVar, dt, () => { if (touchingDanger) PainVar.Value = PainVar.Max; else PainVar.Relax(dt); });
            // Fatigue : augmente avec l'effort, diminue au repos.
            float effort = Mathf.Clamp01(Mathf.Abs(speed01));
            Step(FatigueVar, dt, () =>
            {
                if (effort > 0.08f) FatigueVar.Value += FatigueVar.Rate * effort * dt;
                else FatigueVar.Relax(dt);
            });
            // Soif : augmente avec le temps (pas encore d'eau dans l'arène).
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
    /// Capteurs : lisent le monde et le corps et écrivent des signaux nommés sur le tableau noir.
    /// Ils ne décident rien : le traitement appartient aux comportements.
    /// Angles en radians, relatifs à l'avant de la créature, positifs vers la droite.
    /// </summary>
    public sealed class Senses
    {
        public float VisionRange = 8f;
        public float VisionHalfAngle = 70f;     // degrés
        public float ObstacleRange = 2.2f;
        public float ObstacleSideAngle = 35f;   // degrés
        public float TouchGrace = 0.5f;         // distance à laquelle un petit objet compte comme touché

        // Familiarité des objets : un objet regardé de près (dans l'axe du regard) devient familier.
        public float ExamineRange = 1.3f;       // distance (surface) en dessous de laquelle on examine
        public float ExamineHalfAngle = 30f;    // degrés autour de la direction du regard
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
        static readonly string[] VisionFields = { "vue", "angle", "distance", "proximite" };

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

        /// <summary>Tous les signaux que les capteurs écrivent (pour les listes de l'éditeur).</summary>
        public static System.Collections.Generic.List<string> SignalNames()
        {
            var l = new System.Collections.Generic.List<string>();
            foreach (int k in VisionKinds)
                foreach (var f in VisionFields) l.Add("vision." + KindKey[k] + "." + f);
            foreach (var g in new[] { "objet", "nouveau" })
            {
                foreach (var f in VisionFields) l.Add("vision." + g + "." + f);
                l.Add("vision." + g + ".nouveaute");
            }
            l.Add("obstacle.gauche"); l.Add("obstacle.centre"); l.Add("obstacle.droite");
            for (int k = 0; k < KindKey.Length; k++) l.Add("toucher." + KindKey[k]);
            l.Add("lieu.familiarite"); l.Add("lieu.inexplore.angle"); l.Add("lieu.inexplore.nouveaute");
            l.Add("interne.faim"); l.Add("interne.douleur"); l.Add("interne.fatigue"); l.Add("interne.soif");
            l.Add("corps.vitesse"); l.Add("corps.rotation"); l.Add("corps.pied.gauche"); l.Add("corps.pied.droit");
            // Compte rendu du système moteur (écrit par MotorLayer.Report)
            l.Add("moteur.progression"); l.Add("moteur.ecart"); l.Add("moteur.gene"); l.Add("moteur.bloque");
            return l;
        }

        public void Sense(SignalBoard board, CreatureBody body, World world, InternalState inner, ILocomotionController loco, float dt)
        {
            var t = body.transform;
            var eye = t.position + Vector3.up * 0.15f;
            var fwd = Flat(t.forward).normalized;

            // --- Vision : objet visible le plus proche, par catégorie ---
            // "objet" = le plus proche parmi nourriture, danger et neutre (pas les obstacles ni les individus).
            // "nouveau" = l'objet visible le plus nouveau (le plus proche à nouveauté égale).
            var nearest = new Stimulus[KindKey.Length];
            var nearDist = new float[KindKey.Length];
            var nearAngle = new float[KindKey.Length];
            for (int k = 0; k < nearDist.Length; k++) nearDist[k] = float.MaxValue;
            Stimulus obj = null, nov = null;
            float objDist = float.MaxValue, objAngle = 0f, novDist = 0f, novAngle = 0f, novScore = float.MinValue;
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
                if (dist < nearDist[k]) { nearest[k] = s; nearDist[k] = dist; nearAngle[k] = angle; }
                if (s.Kind == StimulusKind.Individual || s.Kind == StimulusKind.Plant || s.Kind == StimulusKind.Hostile) continue;
                if (dist < objDist) { obj = s; objDist = dist; objAngle = angle; }
                float novelty = 1f - Familiarity(s);
                if (novelty < NoveltyMin) continue;
                float score = novelty + 0.3f * (1f - Mathf.Clamp01(dist / VisionRange));
                if (score > novScore) { nov = s; novScore = score; novDist = dist; novAngle = angle; }
            }
            foreach (int k in VisionKinds)
                SetVision(board, "vision." + KindKey[k] + ".", nearest[k], nearDist[k], nearAngle[k]);
            SetVision(board, "vision.objet.", obj, objDist, objAngle);
            board.Set("vision.objet.nouveaute", obj != null ? 1f - Familiarity(obj) : 0f);
            SetVision(board, "vision.nouveau.", nov, novDist, novAngle);
            board.Set("vision.nouveau.nouveaute", nov != null ? 1f - Familiarity(nov) : 0f);

            // --- Examen : ce qui est regardé de près devient familier ---
            float gaze = Vector3.SignedAngle(Vector3.forward, fwd, Vector3.up) + body.LookAngle * Mathf.Rad2Deg;
            var gazeDir = Quaternion.Euler(0f, gaze, 0f) * Vector3.forward;
            if (ObjectForgetRate > 0f && familiarity.Count > 0)
            {
                var keys = new System.Collections.Generic.List<Stimulus>(familiarity.Keys);
                foreach (var key in keys) familiarity[key] = Mathf.Max(0f, familiarity[key] - ObjectForgetRate * dt);
            }
            foreach (var s in world.Stimuli)
            {
                if (s == null || s.Consumed || s.Kind == StimulusKind.Obstacle || s.Kind == StimulusKind.Individual || s.Kind == StimulusKind.Plant || s.Kind == StimulusKind.Hostile) continue;
                var to = Flat(s.transform.position - t.position);
                if (to.magnitude - s.Radius > ExamineRange) continue;
                if (Mathf.Abs(Vector3.SignedAngle(gazeDir, to, Vector3.up)) > ExamineHalfAngle) continue;
                if (!LineOfSight(eye, s)) continue;
                familiarity[s] = Mathf.Min(1f, Familiarity(s) + ExamineRate * dt);
            }

            // --- Lieux : familiarité de l'endroit et direction du lieu le moins connu ---
            if (places == null || !Mathf.Approximately(gridHalf, world.HalfSize)) InitPlaces(world);
            LearnPlace(t.position, fwd, dt);
            board.Set("lieu.familiarite", PlaceAt(t.position.x, t.position.z));
            SenseUnexplored(board, t, fwd);

            // --- Obstacles proches (trois "moustaches") ---
            board.Set("obstacle.gauche", Whisker(t, -ObstacleSideAngle));
            board.Set("obstacle.centre", Whisker(t, 0f));
            board.Set("obstacle.droite", Whisker(t, ObstacleSideAngle));

            // --- Toucher ---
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
                board.Set("toucher." + KindKey[k], touching ? 1f : 0f);
            }

            // --- États internes ---
            inner.Update(dt, board.Get("toucher.danger") > 0.5f || board.Get("toucher.hostile") > 0.5f, loco.MaxSpeed > 0f ? loco.ForwardSpeed / loco.MaxSpeed : 0f);
            board.Set("interne.faim", inner.Hunger);
            board.Set("interne.douleur", inner.Pain);
            board.Set("interne.fatigue", inner.Fatigue);
            board.Set("interne.soif", inner.Thirst);

            // --- Proprioception ---
            board.Set("corps.vitesse", loco.MaxSpeed > 0f ? loco.ForwardSpeed / loco.MaxSpeed : 0f);
            board.Set("corps.rotation", loco.YawRate);
            board.Set("corps.pied.gauche", loco.FootContact(0));
            board.Set("corps.pied.droit", loco.FootContact(1));
        }

        static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        void SetVision(SignalBoard board, string p, Stimulus s, float dist, float angleDeg)
        {
            board.Set(p + "vue", s != null ? 1f : 0f);
            board.Set(p + "angle", s != null ? angleDeg * Mathf.Deg2Rad : 0f);
            board.Set(p + "distance", s != null ? dist : VisionRange);
            board.Set(p + "proximite", s != null ? 1f - Mathf.Clamp01(dist / VisionRange) : 0f);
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
        void LearnPlace(Vector3 pos, Vector3 fwd, float dt)
        {
            float keep = Mathf.Clamp01(1f - PlaceForgetRate * dt);
            for (int i = 0; i < places.Length; i++) places[i] *= keep;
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
        /// Direction (parmi 12, fixes dans l'arène) qui mène le plus vite à un endroit jamais vu.
        /// Sur chaque direction, des points tous les 1,5 m jusqu'au premier obstacle ; on garde le moins connu
        /// (un peu pénalisé par la distance). Pas d'itinéraire : un endroit caché derrière un mur ne compte pas.
        /// </summary>
        void SenseUnexplored(SignalBoard board, Transform t, Vector3 fwd)
        {
            var pos = t.position;
            float bestScore = float.MaxValue, bestAngle = 0f, bestFam = 1f;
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
                for (float dist = ExploreSampleStep; dist <= reach + 1e-3f; dist += ExploreSampleStep)
                {
                    var p = pos + dir * dist;
                    if (Mathf.Abs(p.x) > gridHalf - 0.5f || Mathf.Abs(p.z) > gridHalf - 0.5f) break;
                    float fam = PlaceAt(p.x, p.z);
                    float sc = fam + ExploreDistanceCost * dist;
                    if (sc < dirScore) { dirScore = sc; dirFam = fam; }
                }
                if (dirFam == float.MaxValue) continue;   // rien d'atteignable dans cette direction
                float score = dirScore + 0.15f * Mathf.Abs(rel) / Mathf.PI;   // à égalité, préférer tout droit
                if (i == lastExploreDir) score -= ExploreKeepBonus;   // garder la direction choisie, sauf si une autre est nettement mieux
                if (score < bestScore) { bestScore = score; bestAngle = rel; bestFam = dirFam; bestDir = i; }
            }
            lastExploreDir = bestDir;
            board.Set("lieu.inexplore.angle", bestAngle);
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

        float Whisker(Transform t, float angleDeg)
        {
            var origin = new Vector3(t.position.x, 0.5f, t.position.z);
            var dir = Quaternion.Euler(0f, angleDeg, 0f) * Flat(t.forward).normalized;
            if (Physics.Raycast(origin, dir, out var hit, ObstacleRange + 0.4f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                var s = hit.collider.GetComponentInParent<Stimulus>();
                if (s == null || (s.Kind != StimulusKind.Obstacle && s.Kind != StimulusKind.Neutral && s.Kind != StimulusKind.Plant)) return 0f;
                float d = Mathf.Max(0f, hit.distance - 0.4f);
                return 1f - Mathf.Clamp01(d / ObstacleRange);
            }
            return 0f;
        }
    }
}

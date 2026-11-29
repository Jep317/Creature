using Creature.Brain;
using UnityEngine;

namespace Creature.Simulation
{
    /// <summary>États internes de la créature (faim, douleur, fatigue). Évoluent avec le temps et le corps.</summary>
    public sealed class InternalState
    {
        public float Hunger;
        public float Pain;
        public float Fatigue;
        public float HungerRate = 0.02f;    // par seconde
        public float PainDecay = 0.6f;      // par seconde
        public float FatigueRate = 0.03f;   // par seconde, en marchant à pleine vitesse
        public float RestRate = 0.08f;      // par seconde, à l'arrêt

        public void Reset()
        {
            Hunger = 0.5f;
            Pain = 0f;
            Fatigue = 0.1f;
        }

        /// <summary>speed01 : vitesse de marche rapportée à la vitesse maximale (0 = immobile).</summary>
        public void Update(float dt, bool touchingDanger, float speed01)
        {
            Hunger = Mathf.Clamp01(Hunger + HungerRate * dt);
            if (touchingDanger) Pain = 1f;
            else Pain = Mathf.Max(0f, Pain - PainDecay * dt);
            float effort = Mathf.Clamp01(Mathf.Abs(speed01));
            if (effort > 0.08f) Fatigue = Mathf.Clamp01(Fatigue + FatigueRate * effort * dt);
            else Fatigue = Mathf.Max(0f, Fatigue - RestRate * dt);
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
        public float PlaceLearnRate = 0.5f;     // familiarité gagnée par seconde passée dans une case
        public float PlaceForgetRate = 0.01f;   // oubli (par seconde)
        public float ExploreLookahead = 3f;     // distance des points comparés pour trouver le lieu le moins connu
        public int ExploreDirections = 12;

        static readonly string[] KindKey = { "nourriture", "danger", "neutre", "obstacle", "individu" };
        static readonly int[] VisionKinds = { 0, 1, 2, 4 };
        static readonly string[] VisionFields = { "vue", "angle", "distance", "proximite" };

        readonly System.Collections.Generic.Dictionary<Stimulus, float> familiarity = new System.Collections.Generic.Dictionary<Stimulus, float>();
        float[] places;
        int gridN;
        float gridHalf;

        /// <summary>Oublie tout ce qui a été appris (objets et lieux connus) : appelé au reset de l'expérience.</summary>
        public void Reset()
        {
            familiarity.Clear();
            places = null;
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
            l.Add("interne.faim"); l.Add("interne.douleur"); l.Add("interne.fatigue");
            l.Add("corps.vitesse"); l.Add("corps.rotation"); l.Add("corps.pied.gauche"); l.Add("corps.pied.droit");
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
                if (s.Kind == StimulusKind.Individual) continue;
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
                if (s == null || s.Consumed || s.Kind == StimulusKind.Obstacle || s.Kind == StimulusKind.Individual) continue;
                var to = Flat(s.transform.position - t.position);
                if (to.magnitude - s.Radius > ExamineRange) continue;
                if (Mathf.Abs(Vector3.SignedAngle(gazeDir, to, Vector3.up)) > ExamineHalfAngle) continue;
                if (!LineOfSight(eye, s)) continue;
                familiarity[s] = Mathf.Min(1f, Familiarity(s) + ExamineRate * dt);
            }

            // --- Lieux : familiarité de l'endroit et direction du lieu le moins connu ---
            if (places == null || !Mathf.Approximately(gridHalf, world.HalfSize)) InitPlaces(world);
            LearnPlace(t.position, dt);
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
            inner.Update(dt, board.Get("toucher.danger") > 0.5f, loco.MaxSpeed > 0f ? loco.ForwardSpeed / loco.MaxSpeed : 0f);
            board.Set("interne.faim", inner.Hunger);
            board.Set("interne.douleur", inner.Pain);
            board.Set("interne.fatigue", inner.Fatigue);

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

        void LearnPlace(Vector3 pos, float dt)
        {
            float keep = Mathf.Clamp01(1f - PlaceForgetRate * dt);
            for (int i = 0; i < places.Length; i++) places[i] *= keep;
            int cx = Mathf.Clamp(Mathf.FloorToInt((pos.x + gridHalf) / CellSize), 0, gridN - 1);
            int cz = Mathf.Clamp(Mathf.FloorToInt((pos.z + gridHalf) / CellSize), 0, gridN - 1);
            int c = cz * gridN + cx;
            places[c] = Mathf.Min(1f, places[c] + PlaceLearnRate * dt);
        }

        void SenseUnexplored(SignalBoard board, Transform t, Vector3 fwd)
        {
            var pos = t.position;
            float bestScore = float.MaxValue, bestAngle = 0f, bestFam = 1f;
            var origin = new Vector3(pos.x, 0.5f, pos.z);
            for (int i = 0; i < ExploreDirections; i++)
            {
                float rel = Angles.Wrap(i * 2f * Mathf.PI / ExploreDirections);
                var dir = Quaternion.Euler(0f, rel * Mathf.Rad2Deg, 0f) * fwd;
                var p = pos + dir * ExploreLookahead;
                if (Mathf.Abs(p.x) > gridHalf - 0.5f || Mathf.Abs(p.z) > gridHalf - 0.5f) continue;
                float fam = PlaceAt(p.x, p.z);
                float score = fam + 0.15f * Mathf.Abs(rel) / Mathf.PI;   // à égalité, préférer tout droit
                if (Physics.Raycast(origin, dir, out var hit, ExploreLookahead, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                {
                    var hs = hit.collider.GetComponentInParent<Stimulus>();
                    if (hs != null && hs.Kind == StimulusKind.Obstacle) score += 1f;   // chemin barré par un mur ou un obstacle
                }
                if (score < bestScore) { bestScore = score; bestAngle = rel; bestFam = fam; }
            }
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
                if (s == null || (s.Kind != StimulusKind.Obstacle && s.Kind != StimulusKind.Neutral)) return 0f;
                float d = Mathf.Max(0f, hit.distance - 0.4f);
                return 1f - Mathf.Clamp01(d / ObstacleRange);
            }
            return 0f;
        }
    }
}

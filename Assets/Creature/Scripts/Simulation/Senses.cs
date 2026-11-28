using Creature.Brain;
using UnityEngine;

namespace Creature.Simulation
{
    /// <summary>États internes de la créature (faim, douleur). Évoluent avec le temps et le corps.</summary>
    public sealed class InternalState
    {
        public float Hunger;
        public float Pain;
        public float HungerRate = 0.02f;    // par seconde
        public float PainDecay = 0.6f;      // par seconde

        public void Reset()
        {
            Hunger = 0.5f;
            Pain = 0f;
        }

        public void Update(float dt, bool touchingDanger)
        {
            Hunger = Mathf.Clamp01(Hunger + HungerRate * dt);
            if (touchingDanger) Pain = 1f;
            else Pain = Mathf.Max(0f, Pain - PainDecay * dt);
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

        static readonly string[] KindKey = { "nourriture", "danger", "neutre", "obstacle" };

        /// <summary>Tous les signaux que les capteurs écrivent (pour les listes de l'éditeur).</summary>
        public static System.Collections.Generic.List<string> SignalNames()
        {
            var l = new System.Collections.Generic.List<string>();
            for (int k = 0; k < 3; k++)
                foreach (var f in new[] { "vue", "angle", "distance", "proximite" }) l.Add("vision." + KindKey[k] + "." + f);
            l.Add("obstacle.gauche"); l.Add("obstacle.centre"); l.Add("obstacle.droite");
            for (int k = 0; k < 4; k++) l.Add("toucher." + KindKey[k]);
            l.Add("interne.faim"); l.Add("interne.douleur");
            l.Add("corps.vitesse"); l.Add("corps.rotation"); l.Add("corps.pied.gauche"); l.Add("corps.pied.droit");
            return l;
        }

        public void Sense(SignalBoard board, CreatureBody body, World world, InternalState inner, ILocomotionController loco, float dt)
        {
            var t = body.transform;
            var eye = t.position + Vector3.up * 0.15f;
            var fwd = Flat(t.forward).normalized;

            // --- Vision : objet visible le plus proche, par catégorie ---
            for (int k = 0; k < 3; k++)
            {
                Stimulus best = null;
                float bestDist = float.MaxValue, bestAngle = 0f;
                foreach (var s in world.Stimuli)
                {
                    if (s == null || s.Consumed || (int)s.Kind != k) continue;
                    var to = Flat(s.transform.position - t.position);
                    float dist = Mathf.Max(0f, to.magnitude - s.Radius);
                    if (dist > VisionRange || dist >= bestDist) continue;
                    float angle = Vector3.SignedAngle(fwd, to, Vector3.up);
                    if (Mathf.Abs(angle) > VisionHalfAngle) continue;
                    if (!LineOfSight(eye, s)) continue;
                    best = s; bestDist = dist; bestAngle = angle;
                }
                string p = "vision." + KindKey[k] + ".";
                board.Set(p + "vue", best != null ? 1f : 0f);
                board.Set(p + "angle", best != null ? bestAngle * Mathf.Deg2Rad : 0f);
                board.Set(p + "distance", best != null ? bestDist : VisionRange);
                board.Set(p + "proximite", best != null ? 1f - Mathf.Clamp01(bestDist / VisionRange) : 0f);
            }

            // --- Obstacles proches (trois "moustaches") ---
            board.Set("obstacle.gauche", Whisker(t, -ObstacleSideAngle));
            board.Set("obstacle.centre", Whisker(t, 0f));
            board.Set("obstacle.droite", Whisker(t, ObstacleSideAngle));

            // --- Toucher ---
            for (int k = 0; k < 4; k++)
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
            inner.Update(dt, board.Get("toucher.danger") > 0.5f);
            board.Set("interne.faim", inner.Hunger);
            board.Set("interne.douleur", inner.Pain);

            // --- Proprioception ---
            board.Set("corps.vitesse", loco.MaxSpeed > 0f ? loco.ForwardSpeed / loco.MaxSpeed : 0f);
            board.Set("corps.rotation", loco.YawRate);
            board.Set("corps.pied.gauche", loco.FootContact(0));
            board.Set("corps.pied.droit", loco.FootContact(1));
        }

        static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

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

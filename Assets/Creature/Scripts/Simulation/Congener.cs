using Creature.Brain;
using UnityEngine;

namespace Creature.Simulation
{
    /// <summary>
    /// Un autre individu dans l'arène (catégorie de stimulus "individu").
    /// PROVISOIRE : ce n'est pas une seconde créature avec son propre cerveau, seulement un passant
    /// scripté qui marche au hasard et s'arrête de temps en temps, pour donner une cible mobile aux
    /// comportements sociaux (Approcher un individu, Suivre une cible).
    /// Son mouvement dépend uniquement de la graine du monde et du pas de temps : le reset reste exact.
    /// </summary>
    public class Congener : MonoBehaviour
    {
        public float WalkSpeed = 0.7f;   // m/s (la créature va jusqu'à 1,6 m/s)
        public float TurnRate = 1.6f;    // rad/s

        Rng rng;
        Rigidbody rb;
        float heading;      // radians, 0 = +z, positif vers +x
        float wander;       // dérive aléatoire du cap
        float phaseTimer;
        bool paused;
        float halfSize;

        public void Init(int seed, float arenaHalfSize)
        {
            rng = new Rng(seed);
            rb = GetComponent<Rigidbody>();
            halfSize = arenaHalfSize;
            heading = rng.Range(-Mathf.PI, Mathf.PI);
            phaseTimer = rng.Range(4f, 8f);
            paused = false;
            transform.rotation = Quaternion.Euler(0f, heading * Mathf.Rad2Deg, 0f);
        }

        /// <summary>Un pas de simulation (appelé avant Physics.Simulate).</summary>
        public void Step(float dt)
        {
            if (rng == null || rb == null) return;

            // Alternance marche / pause
            phaseTimer -= dt;
            if (phaseTimer <= 0f)
            {
                paused = !paused;
                phaseTimer = paused ? rng.Range(1.5f, 4f) : rng.Range(5f, 10f);
            }

            var pos = rb.position;
            var fwd = new Vector3(Mathf.Sin(heading), 0f, Mathf.Cos(heading));

            // Cap : dérive aléatoire douce, retour vers le centre près des murs, contournement des obstacles
            wander += (-1.2f * wander) * dt + Mathf.Sqrt(2.4f * dt) * 0.8f * rng.Gaussian();
            float steer = wander;
            float margin = halfSize - 1.5f;
            if (Mathf.Abs(pos.x) > margin || Mathf.Abs(pos.z) > margin)
            {
                float toCenter = Mathf.Atan2(-pos.x, -pos.z);
                steer += 2f * Angles.Wrap(toCenter - heading);
            }
            var origin = new Vector3(pos.x, 0.5f, pos.z) + fwd * 0.35f;
            if (Physics.Raycast(origin, fwd, out var hit, 1.2f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                && hit.rigidbody != rb)
                steer += 2.5f;
            heading = Angles.Wrap(heading + Mathf.Clamp(steer, -TurnRate, TurnRate) * dt);

            float speed = paused ? 0f : WalkSpeed;
            fwd = new Vector3(Mathf.Sin(heading), 0f, Mathf.Cos(heading));
            rb.MovePosition(pos + fwd * speed * dt);
            rb.MoveRotation(Quaternion.Euler(0f, heading * Mathf.Rad2Deg, 0f));
        }
    }
}

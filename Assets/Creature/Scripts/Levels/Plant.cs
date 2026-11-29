using Creature.Brain;
using Creature.Simulation;
using UnityEngine;

namespace Creature.Levels
{
    /// <summary>
    /// Une plante : elle reste dans l'environnement ; seul son fruit (un Stimulus nourriture distinct) disparaît
    /// quand il est mangé, puis repousse au bout d'un délai réglable (temps de simulation, déterministe).
    /// </summary>
    public class Plant : MonoBehaviour
    {
        public Stimulus Fruit;
        public float RegrowSeconds = 30f;
        public float Jitter;
        Rng rng;
        float timer, delay;

        public bool HasFruit => Fruit != null && !Fruit.Consumed;
        /// <summary>Avancement de la repousse (0..1), 1 si le fruit est là.</summary>
        public float RegrowProgress => HasFruit ? 1f : (delay > 0f ? Mathf.Clamp01(timer / delay) : 0f);

        public void Init(Stimulus fruit, float regrowSeconds, float jitter, int seed)
        {
            Fruit = fruit;
            RegrowSeconds = Mathf.Max(0.1f, regrowSeconds);
            Jitter = Mathf.Clamp01(jitter);
            rng = new Rng(seed);
            timer = 0f;
            delay = NextDelay();
        }

        float NextDelay() => RegrowSeconds * (1f + Jitter * (2f * rng.Next() - 1f));

        public void Step(float dt)
        {
            if (Fruit == null || !Fruit.Consumed) return;
            timer += dt;
            if (timer < delay) return;
            Fruit.Restore();
            timer = 0f;
            delay = NextDelay();
        }
    }
}

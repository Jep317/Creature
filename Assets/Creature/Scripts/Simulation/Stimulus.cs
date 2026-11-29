using UnityEngine;

namespace Creature.Simulation
{
    public enum StimulusKind { Food = 0, Danger = 1, Neutral = 2, Obstacle = 3, Individual = 4, Plant = 5, Hostile = 6 }

    /// <summary>Tout objet perceptible de l'environnement porte ce composant.</summary>
    public class Stimulus : MonoBehaviour
    {
        public StimulusKind Kind;
        public float Radius = 0.25f;   // rayon approximatif, pour mesurer la distance à la surface
        public bool Consumed;

        public void Consume()
        {
            Consumed = true;
            gameObject.SetActive(false);
        }

        /// <summary>L'objet réapparaît (repousse d'un fruit).</summary>
        public void Restore()
        {
            Consumed = false;
            gameObject.SetActive(true);
        }

        public const int KindCount = 7;
    }
}

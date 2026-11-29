using UnityEngine;

namespace Creature.Simulation
{
    /// <summary>Caméra qui suit la créature. Clic droit (ou molette enfoncée) + glisser : tourner. Molette : zoom.</summary>
    public class CameraRig : MonoBehaviour
    {
        public Transform Target;
        public float Distance = 11f;
        public float Yaw = 0f;
        public float Pitch = 50f;
        /// <summary>Vue de dessus de toute la carte (cartes du mode Niveaux).</summary>
        public bool Overview;
        public float MapHalf = 10f;
        Vector3 focus;

        void Start()
        {
            if (Target != null) focus = Target.position;
        }

        void LateUpdate()
        {
            if (InputCompat.OrbitHeld())
            {
                var d = InputCompat.MouseDelta();
                Yaw += d.x * 0.25f;
                Pitch = Mathf.Clamp(Pitch - d.y * 0.25f, 10f, 85f);
            }
            if (!UI.HudView.PointerOverWindow)
                Distance = Mathf.Clamp(Distance - InputCompat.Scroll() * Mathf.Max(1.2f, Distance * 0.1f), 3f, Mathf.Max(30f, MapHalf * 3f));
            var goal = Overview ? Vector3.zero : (Target != null ? Target.position : focus);
            focus = Vector3.Lerp(focus, goal, 1f - Mathf.Exp(-4f * Time.unscaledDeltaTime));
            var rot = Quaternion.Euler(Overview ? 82f : Pitch, Yaw, 0f);
            float dist = Overview ? MapHalf * 2.3f + 2f : Distance;
            transform.position = focus - rot * Vector3.forward * dist;
            transform.rotation = rot;
        }
    }
}

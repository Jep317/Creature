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
                Distance = Mathf.Clamp(Distance - InputCompat.Scroll() * 1.2f, 3f, 30f);
            if (Target != null) focus = Vector3.Lerp(focus, Target.position, 1f - Mathf.Exp(-4f * Time.unscaledDeltaTime));
            var rot = Quaternion.Euler(Pitch, Yaw, 0f);
            transform.position = focus - rot * Vector3.forward * Distance;
            transform.rotation = rot;
        }
    }
}

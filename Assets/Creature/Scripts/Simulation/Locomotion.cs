using UnityEngine;

namespace Creature.Simulation
{
    /// <summary>
    /// Couche de locomotion : traduit l'intention "se déplacer dans telle direction à telle vitesse"
    /// en mouvement du corps. Les comportements n'en connaissent que cette interface :
    /// on pourra remplacer la marche simplifiée par une vraie marche physique sans les toucher.
    /// </summary>
    public interface ILocomotionController
    {
        string Name { get; }
        void Initialize(CreatureBody body);
        /// <summary>desired : direction voulue dans le repère du corps (x = droite, y = avant), norme 0..1. turnRate en rad/s.</summary>
        void Drive(Vector2 desired, float turnRate, float dt);
        /// <summary>Appelé après le pas physique : animation de la marche, appuis.</summary>
        void AfterPhysics(float dt);
        float FootContact(int side);   // 0 = gauche, 1 = droit ; 1 si le pied est en appui
        float ForwardSpeed { get; }    // m/s
        float YawRate { get; }         // rad/s
        float MaxSpeed { get; }
    }

    /// <summary>
    /// Marche bipède simplifiée (P0) : le corps est maintenu debout à hauteur constante,
    /// il avance dans la direction où il regarde (il doit tourner pour changer de cap),
    /// et les pieds se posent au sol en alternance selon un cycle de pas (cinématique inverse).
    /// </summary>
    public sealed class SimpleBipedLocomotion : ILocomotionController
    {
        public string Name => "Marche bipède simplifiée";
        public float MaxSpeed => maxSpeed;
        public float ForwardSpeed { get; private set; }
        public float YawRate { get; private set; }

        float maxSpeed = 1.6f;
        const float MaxTurn = 3.0f;          // rad/s
        const float TurnGain = 4.0f;
        const float Accel = 8f;
        const float HoverStiffness = 180f;
        const float HoverDamping = 22f;

        CreatureBody body;
        readonly Foot[] feet = { new Foot(), new Foot() };

        sealed class Foot
        {
            public Vector3 Planted, From, To;
            public bool Stepping;
            public float T, Duration;
            public Vector3 Current;
        }

        public void Initialize(CreatureBody b)
        {
            body = b;
            for (int i = 0; i < 2; i++)
            {
                var f = feet[i];
                f.Planted = f.Current = IdealFoot(i, Vector3.zero);
                f.Stepping = false;
            }
            Pose(0f);
        }

        Vector3 Hip(int side) => body.transform.TransformPoint(side == 0 ? CreatureBody.HipLocalL : CreatureBody.HipLocalR);

        Vector3 IdealFoot(int side, Vector3 velocity)
        {
            var t = body.transform;
            var p = t.position + t.right * (side == 0 ? -0.2f : 0.2f) + velocity * 0.16f;
            p.y = 0f;
            return p;
        }

        static Vector3 Velocity(Rigidbody rb)
        {
#if UNITY_6000_0_OR_NEWER
            return rb.linearVelocity;
#else
            return rb.velocity;
#endif
        }

        public void Drive(Vector2 desired, float turnRate, float dt)
        {
            var rb = body.Rb;
            var t = body.transform;
            var vel = Velocity(rb);

            // Maintien à hauteur (les jambes portent le corps)
            var ray = new Ray(rb.position, Vector3.down);
            if (body.Floor != null && body.Floor.Raycast(ray, out var hit, CreatureBody.BodyHeight + 0.6f))
            {
                float err = CreatureBody.BodyHeight - hit.distance;
                float up = HoverStiffness * err - HoverDamping * vel.y - Physics.gravity.y;
                rb.AddForce(Vector3.up * up, ForceMode.Acceleration);
            }

            // Cap : la créature tourne vers la direction voulue, et n'avance que vers l'avant
            float mag = Mathf.Clamp01(desired.magnitude);
            float heading = mag > 0.01f ? Mathf.Atan2(desired.x, desired.y) : 0f;
            float yaw = Mathf.Clamp(heading * TurnGain, -MaxTurn, MaxTurn) + turnRate;
            yaw = Mathf.Clamp(yaw, -MaxTurn, MaxTurn);
            rb.angularVelocity = new Vector3(0f, yaw, 0f);
            YawRate = yaw;

            float forward = mag * Mathf.Clamp01(Mathf.Cos(heading)) * maxSpeed;
            var target = t.forward * forward;
            var horiz = new Vector3(vel.x, 0f, vel.z);
            var dv = target - horiz;
            rb.AddForce(dv * Accel, ForceMode.Acceleration);
        }

        public void AfterPhysics(float dt)
        {
            var vel = Velocity(body.Rb);
            var horiz = new Vector3(vel.x, 0f, vel.z);
            ForwardSpeed = Vector3.Dot(horiz, body.transform.forward);
            float speed = horiz.magnitude;
            float stride = 0.16f + 0.08f * speed;
            float duration = Mathf.Clamp(0.32f - 0.07f * speed, 0.18f, 0.32f);

            for (int i = 0; i < 2; i++)
            {
                var f = feet[i];
                var other = feet[1 - i];
                if (f.Stepping)
                {
                    f.T += dt / f.Duration;
                    if (f.T >= 1f)
                    {
                        f.Stepping = false;
                        f.Planted = f.To;
                        f.Current = f.To;
                    }
                    else
                    {
                        float s = f.T * f.T * (3f - 2f * f.T);
                        f.Current = Vector3.Lerp(f.From, f.To, s) + Vector3.up * Mathf.Sin(f.T * Mathf.PI) * 0.12f;
                    }
                }
                else if (!other.Stepping)
                {
                    var ideal = IdealFoot(i, horiz);
                    float off = Vector3.Distance(f.Planted, ideal);
                    // en mouvement, on fait le pas du pied le plus en retard
                    bool late = off > stride && off >= Vector3.Distance(other.Planted, IdealFoot(1 - i, horiz)) - 0.01f;
                    bool tidy = speed < 0.05f && off > 0.06f;
                    if (late || tidy)
                    {
                        f.Stepping = true;
                        f.T = 0f;
                        f.Duration = duration;
                        f.From = f.Planted;
                        f.To = ideal + horiz * duration * 0.5f;
                        f.To.y = 0f;
                    }
                }
            }
            Pose(speed);
        }

        void Pose(float speed)
        {
            var t = body.transform;
            for (int i = 0; i < 2; i++)
            {
                var hip = Hip(i);
                var ankle = feet[i].Current + Vector3.up * 0.05f;
                var knee = SolveKnee(hip, ankle, t.forward);
                CreatureBody.PlaceSegment(i == 0 ? body.ThighL : body.ThighR, hip, knee, 0.11f);
                CreatureBody.PlaceSegment(i == 0 ? body.ShinL : body.ShinR, knee, ankle, 0.1f);
                var foot = i == 0 ? body.FootL : body.FootR;
                foot.position = ankle + t.forward * 0.05f - Vector3.up * 0.015f;
                foot.rotation = Quaternion.LookRotation(t.forward, Vector3.up);
            }
            // Balancement des bras, opposé aux pieds
            float zl = t.InverseTransformPoint(feet[0].Current).z;
            float zr = t.InverseTransformPoint(feet[1].Current).z;
            body.ArmL.localRotation = Quaternion.Euler(Mathf.Clamp(zl * 160f, -45f, 45f), 0f, -8f);
            body.ArmR.localRotation = Quaternion.Euler(Mathf.Clamp(zr * 160f, -45f, 45f), 0f, 8f);
        }

        static Vector3 SolveKnee(Vector3 hip, Vector3 ankle, Vector3 forward)
        {
            float l1 = CreatureBody.ThighLength, l2 = CreatureBody.ShinLength;
            var d = ankle - hip;
            float dist = Mathf.Clamp(d.magnitude, 0.01f, (l1 + l2) * 0.999f);
            var dir = d.normalized;
            float cos = Mathf.Clamp((l1 * l1 + dist * dist - l2 * l2) / (2f * l1 * dist), -1f, 1f);
            float sin = Mathf.Sqrt(1f - cos * cos);
            var bend = Vector3.ProjectOnPlane(forward, dir).normalized;
            if (bend.sqrMagnitude < 0.001f) bend = forward;
            return hip + dir * (l1 * cos) + bend * (l1 * sin);
        }

        public float FootContact(int side) => feet[side].Stepping ? 0f : 1f;
    }
}

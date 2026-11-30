using UnityEngine;

namespace Creature.Simulation
{
    /// <summary>
    /// Le corps de la créature : un corps sphérique porté par deux jambes articulées
    /// (hanche, genou, pied), deux bras, deux yeux et une bouche.
    /// Le corps ne sait rien des comportements : il est piloté par un contrôleur de locomotion
    /// et enregistre ce qu'il touche.
    /// </summary>
    public class CreatureBody : MonoBehaviour
    {
        public const float BodyRadius = 0.45f;
        public const float BodyHeight = 0.95f;     // hauteur du centre du corps au-dessus du sol
        public const float ThighLength = 0.34f;
        public const float ShinLength = 0.34f;
        public static readonly Vector3 HipLocalL = new Vector3(-0.2f, -0.33f, 0f);
        public static readonly Vector3 HipLocalR = new Vector3(0.2f, -0.33f, 0f);

        public static readonly Color SkinColor = new Color(0.98f, 0.62f, 0.25f);
        static readonly Color LimbColor = new Color(0.85f, 0.48f, 0.18f);

        public Rigidbody Rb { get; private set; }
        public Collider Floor { get; private set; }
        public Transform Visual { get; private set; }

        // Jambes : segments visuels repositionnés à chaque pas
        public Transform ThighL, ShinL, FootL, ThighR, ShinR, FootR;
        public Transform ArmL, ArmR, PupilL, PupilR, Mouth, EyeL, EyeR;

        // Contacts physiques depuis la dernière lecture des capteurs
        public readonly bool[] Touching = new bool[Stimulus.KindCount];
        public readonly Stimulus[] LastTouched = new Stimulus[Stimulus.KindCount];

        public static CreatureBody Create(Transform parent, Vector3 groundPos, float yawDeg, Collider floor)
        {
            var go = new GameObject("Créature");
            go.transform.SetParent(parent, false);
            go.transform.position = groundPos + Vector3.up * BodyHeight;
            go.transform.rotation = Quaternion.Euler(0f, yawDeg, 0f);
            var body = go.AddComponent<CreatureBody>();
            body.Floor = floor;
            body.Build();
            Visuals.SetLayerRecursive(go, 2); // calque "Ignore Raycast" : les capteurs ne se voient pas eux-mêmes
            return body;
        }

        void Build()
        {
            Rb = gameObject.AddComponent<Rigidbody>();
            Rb.mass = 5f;
            Rb.useGravity = true;
            Rb.constraints = RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;
            Rb.interpolation = RigidbodyInterpolation.None;
            Rb.collisionDetectionMode = CollisionDetectionMode.Discrete;

            // Volume de collision : du corps jusqu'à un peu au-dessus du sol (les pieds sont visuels en P0).
            var cap = gameObject.AddComponent<CapsuleCollider>();
            cap.radius = 0.4f;
            cap.height = 1.25f;
            cap.center = new Vector3(0f, -0.22f, 0f);

            Visual = new GameObject("Visuel").transform;
            Visual.SetParent(transform, false);

            Visuals.Prim(PrimitiveType.Sphere, "Corps", Visual, Vector3.zero, Vector3.one * (2f * BodyRadius), SkinColor, false);

            // Yeux et bouche
            var white = Color.white;
            var black = new Color(0.08f, 0.08f, 0.1f);
            var eyeL = Visuals.Prim(PrimitiveType.Sphere, "Oeil G", Visual, new Vector3(-0.15f, 0.16f, 0.36f), Vector3.one * 0.2f, white, false);
            var eyeR = Visuals.Prim(PrimitiveType.Sphere, "Oeil D", Visual, new Vector3(0.15f, 0.16f, 0.36f), Vector3.one * 0.2f, white, false);
            EyeL = eyeL.transform; EyeR = eyeR.transform;
            PupilL = Visuals.Prim(PrimitiveType.Sphere, "Pupille G", eyeL.transform, new Vector3(0f, 0f, 0.38f), Vector3.one * 0.45f, black, false).transform;
            PupilR = Visuals.Prim(PrimitiveType.Sphere, "Pupille D", eyeR.transform, new Vector3(0f, 0f, 0.38f), Vector3.one * 0.45f, black, false).transform;
            Mouth = Visuals.Prim(PrimitiveType.Sphere, "Bouche", Visual, new Vector3(0f, -0.1f, 0.43f), new Vector3(0.18f, 0.04f, 0.08f), new Color(0.45f, 0.08f, 0.1f), false).transform;

            // Bras attachés au corps (pivot à l'épaule)
            ArmL = new GameObject("Bras G").transform;
            ArmL.SetParent(Visual, false);
            ArmL.localPosition = new Vector3(-0.44f, 0.02f, 0f);
            Visuals.Prim(PrimitiveType.Capsule, "Bras", ArmL, new Vector3(-0.05f, -0.2f, 0f), new Vector3(0.12f, 0.2f, 0.12f), LimbColor, false);
            ArmR = new GameObject("Bras D").transform;
            ArmR.SetParent(Visual, false);
            ArmR.localPosition = new Vector3(0.44f, 0.02f, 0f);
            Visuals.Prim(PrimitiveType.Capsule, "Bras", ArmR, new Vector3(0.05f, -0.2f, 0f), new Vector3(0.12f, 0.2f, 0.12f), LimbColor, false);

            // Jambes (segments placés par cinématique inverse, dans le repère du monde)
            ThighL = Segment("Cuisse G"); ShinL = Segment("Tibia G");
            ThighR = Segment("Cuisse D"); ShinR = Segment("Tibia D");
            FootL = Visuals.Prim(PrimitiveType.Cube, "Pied G", transform, Vector3.zero, new Vector3(0.14f, 0.07f, 0.24f), LimbColor, false).transform;
            FootR = Visuals.Prim(PrimitiveType.Cube, "Pied D", transform, Vector3.zero, new Vector3(0.14f, 0.07f, 0.24f), LimbColor, false).transform;
        }

        Transform Segment(string name)
        {
            return Visuals.Prim(PrimitiveType.Capsule, name, transform, Vector3.zero, new Vector3(0.11f, 0.2f, 0.11f), LimbColor, false).transform;
        }

        /// <summary>Place un segment de jambe (capsule) entre deux points du monde.</summary>
        public static void PlaceSegment(Transform seg, Vector3 a, Vector3 b, float thickness)
        {
            var d = b - a;
            float len = Mathf.Max(0.01f, d.magnitude);
            seg.position = (a + b) * 0.5f;
            seg.rotation = Quaternion.FromToRotation(Vector3.up, d / len);
            seg.localScale = new Vector3(thickness, len * 0.5f, thickness);
        }

        /// <summary>Direction du regard (radians, relative à l'avant), telle que demandée au dernier pas.</summary>
        public float LookAngle { get; private set; }

        /// <summary>Oriente les pupilles vers un angle (radians, positif = à droite).</summary>
        public void SetLook(float angle)
        {
            float a = Mathf.Clamp(angle, -1.2f, 1.2f);
            LookAngle = a;
            var p = new Vector3(Mathf.Sin(a) * 0.3f, 0f, 0.25f + Mathf.Cos(a) * 0.13f);
            PupilL.localPosition = Vector3.Lerp(PupilL.localPosition, p, 0.3f);
            PupilR.localPosition = Vector3.Lerp(PupilR.localPosition, p, 0.3f);
        }

        bool asleep;

        /// <summary>Endormie : les yeux se ferment.</summary>
        public void SetAsleep(bool on)
        {
            if (on == asleep) return;
            asleep = on;
            var sc = on ? new Vector3(0.2f, 0.03f, 0.2f) : Vector3.one * 0.2f;
            EyeL.localScale = sc; EyeR.localScale = sc;
        }

        /// <summary>Parties du corps visibles selon les organes : yeux (Vue), bras (Toucher), bouche (Manger).</summary>
        public void SetOrgans(bool eyes, bool arms, bool mouth)
        {
            if (EyeL.gameObject.activeSelf != eyes) { EyeL.gameObject.SetActive(eyes); EyeR.gameObject.SetActive(eyes); }
            if (ArmL.gameObject.activeSelf != arms) { ArmL.gameObject.SetActive(arms); ArmR.gameObject.SetActive(arms); }
            if (Mouth.gameObject.activeSelf != mouth) Mouth.gameObject.SetActive(mouth);
        }

        public void SetMouthOpen(float open)
        {
            Mouth.localScale = new Vector3(0.18f, Mathf.Lerp(0.04f, 0.14f, open), 0.08f);
        }

        public void ClearContacts()
        {
            for (int i = 0; i < Touching.Length; i++) { Touching[i] = false; LastTouched[i] = null; }
        }

        void Record(Collision c)
        {
            var s = c.collider.GetComponentInParent<Stimulus>();
            if (s == null || s.Consumed) return;
            Touching[(int)s.Kind] = true;
            LastTouched[(int)s.Kind] = s;
        }

        void OnCollisionEnter(Collision c) => Record(c);
        void OnCollisionStay(Collision c) => Record(c);
    }
}

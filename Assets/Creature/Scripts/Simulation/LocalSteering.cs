using UnityEngine;

namespace Creature.Simulation
{
    /// <summary>
    /// Pilote local du système moteur : corrige légèrement la direction demandée par le cerveau
    /// pour ne pas foncer dans un obstacle tout proche. Ce n'est PAS une navigation :
    /// pas de carte, pas d'itinéraire, aucune mémoire de trajet. À chaque pas, il compare quelques
    /// directions autour de l'intention (±90°) et garde la plus proche de l'intention qui reste libre.
    /// La seule mémoire est le côté de contournement choisi, gardé moins d'une seconde
    /// (sinon il hésiterait entre gauche et droite devant un mur plat).
    /// Le but reste celui du cerveau : s'il ne peut pas être atteint, le compte rendu moteur le dira.
    /// </summary>
    public sealed class LocalSteering
    {
        public float Range = 2f;              // m, pour une force de 1
        public float ProbeRadius = 0.3f;      // largeur du couloir testé (le corps fait 0,4 m de rayon)
        public float ProbeHeight = 0.5f;
        public int Steps = 5;                 // de chaque côté : 5 × 18° = 90°
        public float StepDeg = 18f;
        public float SideKeep = 0.8f;         // s
        public float SideBonus = 0.08f;
        public float MinSlow = 0.4f;          // vitesse gardée quand la direction choisie est très encombrée

        /// <summary>Angle (rad, signé, + = vers la droite) dont la direction a été corrigée au dernier pas.</summary>
        public float Deviation { get; private set; }
        /// <summary>Encombrement dans la direction demandée par le cerveau (0 = libre, 1 = obstacle au contact).</summary>
        public float Hindrance { get; private set; }

        int side;          // -1 gauche, +1 droite, 0 aucun
        float sideTimer;
        readonly RaycastHit[] hits = new RaycastHit[16];

        public void Reset()
        {
            side = 0;
            sideTimer = 0f;
            Deviation = 0f;
            Hindrance = 0f;
        }

        /// <summary>
        /// desired : direction voulue dans le repère du corps (x = droite, y = avant), norme 0..1.
        /// Renvoie la direction réalisable (même repère). enabled = false : mesure l'encombrement sans rien corriger.
        /// </summary>
        public Vector2 Steer(Vector2 desired, Transform body, bool enabled, float strength, float dt)
        {
            sideTimer = Mathf.Max(0f, sideTimer - dt);
            if (sideTimer <= 0f) side = 0;
            Deviation = 0f;

            float range = Range * Mathf.Clamp(strength, 0.1f, 2f);
            float mag = Mathf.Clamp01(desired.magnitude);
            float bodyYaw = Mathf.Atan2(body.forward.x, body.forward.z);
            float rel = mag > 0.01f ? Mathf.Atan2(desired.x, desired.y) : 0f;
            float baseYaw = bodyYaw + rel;
            float direct = Clearance(body.position, baseYaw, range);
            Hindrance = 1f - direct;
            if (!enabled || mag <= 0.01f || direct >= 0.999f) return desired;

            float step = StepDeg * Mathf.Deg2Rad;
            float bestScore = float.MinValue, bestOff = 0f, bestClear = direct;
            for (int k = -Steps; k <= Steps; k++)
            {
                float off = k * step;
                float c = k == 0 ? direct : Clearance(body.position, baseYaw + off, range);
                float score = c * (1f + Mathf.Cos(off)) * 0.5f;
                if (k != 0 && side != 0 && (int)Mathf.Sign(k) == side) score += SideBonus;
                if (score > bestScore) { bestScore = score; bestOff = off; bestClear = c; }
            }
            if (bestOff != 0f)
            {
                side = bestOff > 0f ? 1 : -1;
                sideTimer = SideKeep;
            }
            Deviation = bestOff;
            float speed = mag * Mathf.Lerp(MinSlow, 1f, bestClear);
            float a = rel + bestOff;
            return new Vector2(Mathf.Sin(a), Mathf.Cos(a)) * speed;
        }

        /// <summary>
        /// Part libre (0..1) du couloir dans la direction yaw (rad, repère de l'arène).
        /// Seuls les obstacles, objets neutres et plantes gênent ; si autre chose (fruit, individu, danger...)
        /// se trouve avant l'obstacle, la direction compte comme libre : la cible est atteinte d'abord,
        /// et décider quoi faire d'un danger revient au cerveau.
        /// </summary>
        float Clearance(Vector3 pos, float yaw, float range)
        {
            var origin = new Vector3(pos.x, ProbeHeight, pos.z);
            var dir = new Vector3(Mathf.Sin(yaw), 0f, Mathf.Cos(yaw));
            int n = Physics.SphereCastNonAlloc(origin, ProbeRadius, dir, hits, range, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float block = range, other = range;
            for (int i = 0; i < n; i++)
            {
                var h = hits[i];
                if (h.distance <= 0f && h.point == Vector3.zero) continue;   // déjà en contact au départ : ignoré
                var s = h.collider.GetComponentInParent<Stimulus>();
                if (s == null) continue;   // le sol, le corps
                bool blocking = s.Kind == StimulusKind.Obstacle || s.Kind == StimulusKind.Neutral || s.Kind == StimulusKind.Plant;
                if (blocking) block = Mathf.Min(block, h.distance);
                else if (!s.Consumed) other = Mathf.Min(other, h.distance);
            }
            if (other < block) return 1f;
            return Mathf.Clamp01(block / range);
        }
    }
}

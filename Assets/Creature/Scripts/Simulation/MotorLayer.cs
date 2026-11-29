using System.Collections.Generic;
using Creature.Brain;
using UnityEngine;

namespace Creature.Simulation
{
    /// <summary>
    /// Couche motrice : reçoit les commandes finales de chaque canal et les applique au corps.
    /// Le cerveau décide ; le moteur exécute. La direction demandée passe par le pilote local
    /// (évitement immédiat des obstacles, réglable dans la composition), puis par le contrôleur de locomotion.
    /// Regarder et manger sont gérés ici (yeux, bouche, consommation de la nourriture).
    /// Le moteur ne résout pas les impasses : il rend compte au cerveau (signaux moteur.*), qui décide.
    /// </summary>
    public sealed class MotorLayer
    {
        public float EatDuration = 0.6f;
        public float EatCooldown = 0.4f;
        public float EatSatiety = 0.6f;

        public bool Eating => eatTimer > 0f;
        public int MealsEaten { get; private set; }
        public string LastEvent { get; private set; } = "";

        /// <summary>Réglages de la composition courante (évitement moteur...). null = valeurs par défaut.</summary>
        public MotorSettings Settings;
        public readonly LocalSteering Steering = new LocalSteering();

        // Compte rendu moteur (lu par le cerveau au pas suivant)
        public float BlockedRamp = 2f;     // s de quasi-immobilité (alors qu'on demande d'avancer) pour moteur.bloque = 1
        public float BlockedRelease = 0.5f;
        public float Progress { get; private set; } = 1f;
        public float Blocked { get; private set; }

        /// <summary>Intention du cerveau et direction réalisable, dans l'arène (norme = vitesse 0..1). Pour l'affichage.</summary>
        public Vector3 IntentWorld { get; private set; }
        public Vector3 SteeredWorld { get; private set; }

        float eatTimer, cooldown;
        float requested;   // vitesse demandée au dernier pas (m/s)

        public void Reset()
        {
            Steering.Reset();
            Progress = 1f;
            Blocked = 0f;
            requested = 0f;
            IntentWorld = SteeredWorld = Vector3.zero;
            eatTimer = cooldown = 0f;
            MealsEaten = 0;
            LastEvent = "";
        }

        public void Apply(Dictionary<string, ChannelCommand> cmds, CreatureBody body, ILocomotionController loco,
            InternalState inner, float dt)
        {
            // Déplacement
            Vector2 desired = Vector2.zero;
            if (cmds.TryGetValue("move", out var move) && move.Active && move.Values.Length >= 2)
                desired = new Vector2(Mathf.Sin(move.Values[0]), Mathf.Cos(move.Values[0])) * Mathf.Clamp01(move.Values[1]);
            float turn = 0f;
            if (cmds.TryGetValue("turn", out var tc) && tc.Active && tc.Values.Length >= 1) turn = tc.Values[0];
            if (Eating) desired = Vector2.zero; // on ne marche pas en mangeant
            var settings = Settings ?? new MotorSettings();
            var steered = Steering.Steer(desired, body.transform, settings.localAvoidance, settings.avoidanceStrength, dt);
            requested = Mathf.Clamp01(desired.magnitude) * loco.MaxSpeed;
            IntentWorld = ToWorld(body.transform, desired);
            SteeredWorld = ToWorld(body.transform, steered);
            loco.Drive(steered, turn, dt);

            // Regard
            if (cmds.TryGetValue("look", out var look) && look.Active && look.Values.Length >= 1) body.SetLook(look.Values[0]);
            else body.SetLook(desired.sqrMagnitude > 0.01f ? Mathf.Atan2(desired.x, desired.y) : 0f);

            // Manger (action ponctuelle : un déclenchement, une durée, puis une pause)
            cooldown = Mathf.Max(0f, cooldown - dt);
            if (eatTimer > 0f)
            {
                eatTimer -= dt;
                if (eatTimer <= 0f) cooldown = EatCooldown;
            }
            else if (cooldown <= 0f && cmds.TryGetValue("eat", out var eat) && eat.Active && eat.Strength >= 0.5f)
            {
                eatTimer = EatDuration;
                var food = body.LastTouched[(int)StimulusKind.Food];
                if (food != null && !food.Consumed)
                {
                    food.Consume();
                    inner.Eat(EatSatiety);
                    MealsEaten++;
                    LastEvent = "a mangé " + food.name;
                }
                else LastEvent = "mâche dans le vide";
            }
            float open = eatTimer > 0f ? Mathf.Abs(Mathf.Sin((EatDuration - eatTimer) / EatDuration * Mathf.PI * 3f)) : 0f;
            body.SetMouthOpen(open);
        }

        static Vector3 ToWorld(Transform t, Vector2 v)
        {
            var f = new Vector3(t.forward.x, 0f, t.forward.z).normalized;
            var r = new Vector3(f.z, 0f, -f.x);
            return r * v.x + f * v.y;
        }

        /// <summary>
        /// Compte rendu du dernier déplacement, écrit sur le tableau des signaux avant le pas du cerveau.
        /// Ce ne sont que des mesures : aucune décision n'est prise ici.
        /// moteur.progression : vitesse obtenue dans la direction voulue par le cerveau / vitesse demandée (1 si rien n'est demandé) ;
        /// moteur.ecart : correction appliquée par le pilote local (rad, + = vers la droite) ;
        /// moteur.gene : encombrement dans la direction voulue (0 libre, 1 obstacle au contact) ;
        /// moteur.bloque : monte quand le corps n'avance presque pas alors qu'on lui demande d'avancer.
        /// </summary>
        public void Report(SignalBoard board, CreatureBody body, float dt)
        {
#if UNITY_6000_0_OR_NEWER
            var v = body.Rb.linearVelocity;
#else
            var v = body.Rb.velocity;
#endif
            var horiz = new Vector3(v.x, 0f, v.z);
            float raw = 1f;
            bool asked = requested > 0.05f;
            if (asked)
            {
                var dir = IntentWorld.sqrMagnitude > 1e-6f ? IntentWorld.normalized : Vector3.zero;
                raw = Mathf.Clamp01(Vector3.Dot(horiz, dir) / requested);
            }
            Progress = Mathf.Lerp(Progress, raw, 1f - Mathf.Exp(-dt / 0.3f));
            bool stalled = asked && horiz.magnitude < 0.25f * requested;
            Blocked = stalled ? Mathf.Min(1f, Blocked + dt / BlockedRamp) : Mathf.Max(0f, Blocked - dt / BlockedRelease);

            board.Set("moteur.progression", Progress);
            board.Set("moteur.ecart", Steering.Deviation);
            board.Set("moteur.gene", Steering.Hindrance);
            board.Set("moteur.bloque", Blocked);
        }
    }
}

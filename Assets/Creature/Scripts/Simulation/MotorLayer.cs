using System.Collections.Generic;
using Creature.Brain;
using UnityEngine;

namespace Creature.Simulation
{
    /// <summary>
    /// Organes d'action : reçoivent les commandes finales de chaque canal et les appliquent au corps.
    /// Le cerveau décide ; les organes exécutent, seulement s'ils sont présents :
    /// - Se déplacer (move, turn) : la direction passe par le pilote local (évitement immédiat des obstacles),
    ///   puis par le contrôleur de locomotion ; l'allure (marche, course, sprint) découle de la vitesse demandée ;
    /// - Manger (eat) : mange ce qui est touché ;
    /// - Dormir (sleep) : immobile, aveugle, la vigueur remonte vite. Le corps peut aussi s'effondrer (sommeil forcé).
    /// Les organes ne résolvent pas les impasses : ils rendent compte au cerveau (deplacer.*, manger.*, dormir.*), qui décide.
    /// </summary>
    public sealed class MotorLayer
    {
        public float EatDuration = 0.6f;
        public float EatCooldown = 0.4f;
        public float EatSatiety = 0.6f;
        public float ReportPulse = 1f;     // s : durée d'un retour ponctuel (a mangé, rien à manger)
        public float ArriveDistance = 0.6f; // m (jusqu'à la surface de la cible) : arrivée

        public bool Eating => eatTimer > 0f;
        public bool Sleeping { get; private set; }
        public int MealsEaten { get; private set; }
        public string LastEvent { get; private set; } = "";
        /// <summary>Allure réalisée au dernier pas (voir Gaits.Of).</summary>
        public int Gait { get; private set; }

        /// <summary>Réglages de la composition courante (évitement moteur...). null = valeurs par défaut.</summary>
        public MotorSettings Settings;
        public readonly LocalSteering Steering = new LocalSteering();

        // Compte rendu (lu par le cerveau au pas suivant)
        public float BlockedRamp = 2f;     // s de quasi-immobilité (alors qu'on demande d'avancer) pour deplacer.bloque = 1
        public float BlockedRelease = 0.5f;
        public float Progress { get; private set; } = 1f;
        public float Blocked { get; private set; }

        /// <summary>Intention du cerveau et direction réalisable, dans l'arène (norme = vitesse 0..1). Pour l'affichage.</summary>
        public Vector3 IntentWorld { get; private set; }
        public Vector3 SteeredWorld { get; private set; }

        float eatTimer, cooldown, ateTimer, emptyTimer;
        float requested;    // vitesse demandée au dernier pas (m/s)
        float moveTarget;   // cible du déplacement au dernier pas (0 = aucune)
        bool targetStill;   // la commande retenue demande l'arrêt près de sa cible

        public void Reset()
        {
            Steering.Reset();
            Progress = 1f;
            Blocked = 0f;
            requested = 0f;
            moveTarget = 0f;
            targetStill = false;
            Gait = 0;
            Sleeping = false;
            IntentWorld = SteeredWorld = Vector3.zero;
            eatTimer = cooldown = ateTimer = emptyTimer = 0f;
            MealsEaten = 0;
            LastEvent = "";
        }

        public void Apply(Dictionary<string, ChannelCommand> cmds, CreatureBody body, ILocomotionController loco,
            InternalState inner, System.Func<string, bool> has, float dt)
        {
            // Sommeil : demandé par le bloc Dormir, ou imposé par l'épuisement
            bool wantSleep = has("dormir") && cmds.TryGetValue("sleep", out var sl) && sl.Active && sl.Strength >= 0.5f;
            if (wantSleep && !Sleeping) LastEvent = "s'endort";
            Sleeping = wantSleep || inner.ForcedSleep;

            // Déplacement
            Vector2 desired = Vector2.zero;
            float turn = 0f;
            moveTarget = 0f;
            targetStill = false;
            bool legs = has("deplacer");
            if (legs && cmds.TryGetValue("move", out var move) && move.Active && move.Values.Length >= 2)
            {
                float speed = Mathf.Clamp01(move.Values[1]);
                // le sprint est limité : sans souffle, on ne dépasse pas la course
                if (inner.SprintExhausted) speed = Mathf.Min(speed, Gaits.Speeds[1]);
                desired = new Vector2(Mathf.Sin(move.Values[0]), Mathf.Cos(move.Values[0])) * speed;
                moveTarget = move.Target;
                targetStill = speed < 0.01f;
            }
            if (legs && cmds.TryGetValue("turn", out var tc) && tc.Active && tc.Values.Length >= 1) turn = tc.Values[0];
            if (Eating || Sleeping) { desired = Vector2.zero; turn = 0f; } // on ne marche pas en mangeant ni en dormant
            var settings = Settings ?? new MotorSettings();
            var steered = Steering.Steer(desired, body.transform, settings.localAvoidance, settings.avoidanceStrength, dt);
            requested = Mathf.Clamp01(desired.magnitude) * loco.MaxSpeed;
            Gait = Gaits.Of(Mathf.Clamp01(steered.magnitude));
            IntentWorld = ToWorld(body.transform, desired);
            SteeredWorld = ToWorld(body.transform, steered);
            loco.Drive(steered, turn, dt);

            // Regard : pas d'organe ; les yeux suivent la direction de marche (affichage seulement)
            body.SetLook(desired.sqrMagnitude > 0.01f ? Mathf.Atan2(desired.x, desired.y) : 0f);
            body.SetAsleep(Sleeping);

            // Manger (action ponctuelle : un déclenchement, une durée, puis une pause)
            cooldown = Mathf.Max(0f, cooldown - dt);
            ateTimer = Mathf.Max(0f, ateTimer - dt);
            emptyTimer = Mathf.Max(0f, emptyTimer - dt);
            if (eatTimer > 0f)
            {
                eatTimer -= dt;
                if (eatTimer <= 0f) cooldown = EatCooldown;
            }
            else if (!Sleeping && has("manger") && cooldown <= 0f && cmds.TryGetValue("eat", out var eat) && eat.Active && eat.Strength >= 0.5f)
            {
                eatTimer = EatDuration;
                var food = body.LastTouched[(int)StimulusKind.Food];
                if (food != null && !food.Consumed)
                {
                    food.Consume();
                    inner.Eat(EatSatiety);
                    MealsEaten++;
                    ateTimer = ReportPulse;
                    LastEvent = "a mangé " + food.name;
                }
                else
                {
                    emptyTimer = ReportPulse;
                    LastEvent = "mâche dans le vide";
                }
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
        /// Compte rendu des organes d'action, écrit sur le tableau des signaux avant le pas du cerveau.
        /// Ce ne sont que des mesures : aucune décision n'est prise ici. Un organe absent n'écrit rien (0).
        /// deplacer.en_route : avance vers ce qui est demandé ; deplacer.arrive : la cible est atteinte ;
        /// deplacer.bloque : monte quand le corps n'avance presque pas alors qu'on lui demande d'avancer ;
        /// deplacer.sprint_epuise : plus de souffle pour sprinter.
        /// manger.a_mange / manger.rien : pendant 1 s après un repas / une bouchée dans le vide.
        /// dormir.endormi : endormie (volontairement ou de force).
        /// </summary>
        public void Report(SignalBoard board, CreatureBody body, InternalState inner, TargetRegistry targets, System.Func<string, bool> has, float dt)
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

            bool arrived = false;
            if (moveTarget != 0f && targets.Locate(moveTarget, out _, out float dist))
                arrived = dist <= ArriveDistance || (targetStill && dist <= ArriveDistance + 1.5f);

            bool legs = has("deplacer");
            board.Set("deplacer.en_route", legs && asked && Progress > 0.3f && Blocked < 0.5f ? 1f : 0f);
            board.Set("deplacer.arrive", legs && arrived ? 1f : 0f);
            board.Set("deplacer.bloque", legs ? Blocked : 0f);
            board.Set("deplacer.sprint_epuise", legs && inner.SprintExhausted ? 1f : 0f);
            bool mouth = has("manger");
            board.Set("manger.a_mange", mouth && ateTimer > 0f ? 1f : 0f);
            board.Set("manger.rien", mouth && emptyTimer > 0f ? 1f : 0f);
            board.Set("dormir.endormi", has("dormir") && Sleeping ? 1f : 0f);
        }
    }
}

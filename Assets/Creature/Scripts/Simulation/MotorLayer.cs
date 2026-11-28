using System.Collections.Generic;
using Creature.Brain;
using UnityEngine;

namespace Creature.Simulation
{
    /// <summary>
    /// Couche motrice : reçoit les commandes finales de chaque canal et les applique au corps.
    /// Déplacement et rotation passent par le contrôleur de locomotion ; regarder et manger
    /// sont gérés ici (yeux, bouche, consommation de la nourriture).
    /// </summary>
    public sealed class MotorLayer
    {
        public float EatDuration = 0.6f;
        public float EatCooldown = 0.4f;
        public float EatSatiety = 0.6f;

        public bool Eating => eatTimer > 0f;
        public int MealsEaten { get; private set; }
        public string LastEvent { get; private set; } = "";

        float eatTimer, cooldown;

        public void Reset()
        {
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
            loco.Drive(desired, turn, dt);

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
                    inner.Hunger = Mathf.Max(0f, inner.Hunger - EatSatiety);
                    MealsEaten++;
                    LastEvent = "a mangé " + food.name;
                }
                else LastEvent = "mâche dans le vide";
            }
            float open = eatTimer > 0f ? Mathf.Abs(Mathf.Sin((EatDuration - eatTimer) / EatDuration * Mathf.PI * 3f)) : 0f;
            body.SetMouthOpen(open);
        }
    }
}

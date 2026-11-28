using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Creature.Simulation
{
    /// <summary>Lecture souris/clavier compatible avec l'ancien et le nouveau système d'entrée.</summary>
    public static class InputCompat
    {
        public static bool OrbitHeld()
        {
#if ENABLE_INPUT_SYSTEM
            var m = Mouse.current;
            return m != null && (m.rightButton.isPressed || m.middleButton.isPressed);
#elif ENABLE_LEGACY_INPUT_MANAGER
            return Input.GetMouseButton(1) || Input.GetMouseButton(2);
#else
            return false;
#endif
        }

        /// <summary>Déplacement de la souris en pixels depuis la dernière image.</summary>
        public static Vector2 MouseDelta()
        {
#if ENABLE_INPUT_SYSTEM
            var m = Mouse.current;
            return m != null ? m.delta.ReadValue() : Vector2.zero;
#elif ENABLE_LEGACY_INPUT_MANAGER
            return new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")) * 10f;
#else
            return Vector2.zero;
#endif
        }

        /// <summary>Molette : environ +1 / -1 par cran.</summary>
        public static float Scroll()
        {
#if ENABLE_INPUT_SYSTEM
            var m = Mouse.current;
            return m != null ? Mathf.Clamp(m.scroll.ReadValue().y / 120f, -3f, 3f) : 0f;
#elif ENABLE_LEGACY_INPUT_MANAGER
            return Input.mouseScrollDelta.y;
#else
            return 0f;
#endif
        }

        public static bool SpacePressed()
        {
#if ENABLE_INPUT_SYSTEM
            var k = Keyboard.current;
            return k != null && k.spaceKey.wasPressedThisFrame;
#elif ENABLE_LEGACY_INPUT_MANAGER
            return Input.GetKeyDown(KeyCode.Space);
#else
            return false;
#endif
        }
    
        /// <summary>Touche Suppr (ou Retour arrière) pressée à cette image.</summary>
        public static bool DeletePressed()
        {
#if ENABLE_INPUT_SYSTEM
            var k = Keyboard.current;
            return k != null && (k.deleteKey.wasPressedThisFrame || k.backspaceKey.wasPressedThisFrame);
#elif ENABLE_LEGACY_INPUT_MANAGER
            return Input.GetKeyDown(KeyCode.Delete) || Input.GetKeyDown(KeyCode.Backspace);
#else
            return false;
#endif
        }
    }
}

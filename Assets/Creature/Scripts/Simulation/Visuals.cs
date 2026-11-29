using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Creature.Simulation
{
    /// <summary>Matériaux et primitives créés par code (aucun asset à configurer).</summary>
    public static class Visuals
    {
        static Shader shader;
        static readonly Dictionary<Color, Material> cache = new Dictionary<Color, Material>();

        static Shader FindShader()
        {
            Shader s = null;
            if (GraphicsSettings.currentRenderPipeline != null) s = Shader.Find("Universal Render Pipeline/Lit");
            if (s == null) s = Shader.Find("Standard");
            if (s == null) s = Shader.Find("Universal Render Pipeline/Lit");
            if (s == null) s = Shader.Find("Sprites/Default");
            return s;
        }

        public static Material Mat(Color c)
        {
            if (cache.TryGetValue(c, out var m) && m != null) return m;
            if (shader == null) shader = FindShader();
            m = new Material(shader) { name = "Creature_" + ColorUtility.ToHtmlStringRGB(c) };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.25f);
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0.25f);
            cache[c] = m;
            return m;
        }

        public static Color Hex(string hex, Color fallback)
        {
            return ColorUtility.TryParseHtmlString(hex, out var c) ? c : fallback;
        }

        /// <summary>Crée une primitive colorée. keepCollider=false pour les éléments purement visuels.</summary>
        public static GameObject Prim(PrimitiveType type, string name, Transform parent, Vector3 localPos,
            Vector3 localScale, Color color, bool keepCollider)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;
            go.GetComponent<Renderer>().sharedMaterial = Mat(color);
            if (!keepCollider)
            {
                var col = go.GetComponent<Collider>();
                if (col != null)
                {
                    col.enabled = false;   // retiré tout de suite de la physique
                    Object.Destroy(col);
                }
            }
            return go;
        }

        public static void SetLayerRecursive(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform t in go.transform) SetLayerRecursive(t.gameObject, layer);
        }
    }
}

namespace Creature.Simulation
{
    /// <summary>
    /// Deux flèches au sol : l'intention du cerveau (blanc) et la direction réalisée par le moteur (orange).
    /// Quand elles divergent, c'est le pilote local qui contourne un obstacle.
    /// </summary>
    public sealed class MotorArrows
    {
        readonly LineRenderer intent, steered;
        const float Length = 1.4f;

        public MotorArrows(Transform parent)
        {
            intent = Make(parent, "Flèche intention", new Color(1f, 1f, 1f, 0.85f), 0.06f);
            steered = Make(parent, "Flèche moteur", new Color(1f, 0.6f, 0.15f, 0.95f), 0.09f);
        }

        static LineRenderer Make(Transform parent, string name, Color c, float width)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.positionCount = 5;
            lr.useWorldSpace = true;
            lr.widthMultiplier = width;
            lr.numCapVertices = 2;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            var sh = Shader.Find("Sprites/Default");
            lr.sharedMaterial = sh != null ? new Material(sh) : Visuals.Mat(c);
            lr.startColor = lr.endColor = c;
            lr.enabled = false;
            return lr;
        }

        public void Show(Vector3 origin, Vector3 intentDir, Vector3 steeredDir)
        {
            Set(intent, origin, intentDir, 0.06f);
            Set(steered, origin, steeredDir, 0.09f);
        }

        static void Set(LineRenderer lr, Vector3 origin, Vector3 v, float y)
        {
            float m = v.magnitude;
            if (m < 0.02f) { lr.enabled = false; return; }
            lr.enabled = true;
            var d = v / m;
            var o = new Vector3(origin.x, y, origin.z) + d * 0.5f;
            var tip = o + d * (Length * Mathf.Clamp01(m) + 0.2f);
            var side = new Vector3(d.z, 0f, -d.x) * 0.15f;
            var back = tip - d * 0.25f;
            // corps de la flèche, puis le triangle de la pointe
            lr.SetPosition(0, o);
            lr.SetPosition(1, tip);
            lr.SetPosition(2, back + side);
            lr.SetPosition(3, back - side);
            lr.SetPosition(4, tip);
        }
    }
}

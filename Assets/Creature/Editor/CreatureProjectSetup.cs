using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Creature.EditorTools
{
    /// <summary>
    /// Configuration automatique du projet à l'ouverture dans l'éditeur :
    /// crée et active un pipeline URP si aucun n'est défini.
    /// </summary>
    [InitializeOnLoad]
    static class CreatureProjectSetup
    {
        const string Folder = "Assets/Creature/Settings";

        static CreatureProjectSetup()
        {
            EditorApplication.delayCall += SetupUrp;
        }

        [MenuItem("Creature/Configurer URP")]
        static void SetupUrp()
        {
            if (GraphicsSettings.defaultRenderPipeline != null) return;
            try
            {
                if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/Creature", "Settings");
                string path = Folder + "/Creature_URP.asset";
                var asset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(path);
                if (asset == null)
                {
                    var renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
                    AssetDatabase.CreateAsset(renderer, Folder + "/Creature_URP_Renderer.asset");
                    asset = UniversalRenderPipelineAsset.Create(renderer);
                    AssetDatabase.CreateAsset(asset, path);
                }
                GraphicsSettings.defaultRenderPipeline = asset;
                AssetDatabase.SaveAssets();
                Debug.Log("[Creature] Pipeline URP créé et activé : " + path);
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[Creature] Configuration URP automatique impossible (" + e.Message +
                                 "). Le jeu fonctionne quand même avec le rendu intégré.");
            }
        }
    }
}

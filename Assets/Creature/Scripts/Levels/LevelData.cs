// Données d'un niveau (JSON dans Resources/Levels, copie modifiable dans Sauvegardes/Niveaux).
// Aucun chiffre propre à un niveau n'est écrit dans le code : tout est ici, avec des valeurs par défaut.
// Un niveau ne fournit qu'un environnement, des règles et une condition de réussite : jamais de logique
// qui pilote la créature.
using System;

namespace Creature.Levels
{
    [Serializable]
    public class LevelData
    {
        public string id;
        public int order;
        public string name;
        public string description;
        public LevelSize size = new LevelSize();
        /// <summary>Gabarit des obstacles : "empty" (aucun), "convex", "complex".</summary>
        public string layout = "empty";
        public ObstacleParams obstacles = new ObstacleParams();
        public PlantParams plants = new PlantParams();
        public DangerParams dangers = new DangerParams();
        public HostileParams hostiles = new HostileParams();
        public HealthParams health = new HealthParams();
        public EnergyParams energy = new EnergyParams();
        public FogParams fog = new FogParams();
        public SuccessParams success = new SuccessParams();
        public LevelRules rules = new LevelRules();
        public SpawnParams spawn = new SpawnParams();
    }

    [Serializable]
    public class LevelSize
    {
        /// <summary>Surface de la carte de référence du mode Niveaux (5 × la carte du bac à sable, 20 × 20 m).</summary>
        public const float ReferenceArea = 2000f;
        /// <summary>Côté de la carte carrée en mètres. 0 = calculé à partir de areaFactor.</summary>
        public float side = 0f;
        /// <summary>Surface rapportée à la surface de référence (1 = 2000 m², soit environ 44,7 × 44,7 m).</summary>
        public float areaFactor = 1f;

        public float Side => side > 0f ? side : (float)Math.Sqrt(ReferenceArea * Math.Max(0.001f, areaFactor));
    }

    [Serializable]
    public class ObstacleParams
    {
        public int count = 0;
        public float sizeMin = 1f;
        public float sizeMax = 4f;
        /// <summary>Passage minimal entre deux obstacles, et entre un obstacle et un mur (m).</summary>
        public float minPassage = 1.6f;
        /// <summary>Nombre minimal de culs-de-sac (formes en U ou couloirs fermés) pour le gabarit "complex".</summary>
        public int deadEndsMin = 0;
        /// <summary>Part de la carte (au centre) où se trouvent les obstacles (1 = toute la carte).</summary>
        public float centerFraction = 0.85f;
        /// <summary>Gabarit "complex" : part d'obstacles convexes mélangés aux formes complexes.</summary>
        public float convexShare = 0.25f;
        public float height = 1.2f;
    }

    [Serializable]
    public class PlantParams
    {
        public int count = 1;
        /// <summary>Délai de repousse du fruit après consommation (secondes de simulation).</summary>
        public float regrowSeconds = 30f;
        /// <summary>Variation aléatoire du délai (0,2 = ±20 %), tirée de la graine.</summary>
        public float regrowJitter = 0f;
        public float minSpacing = 3f;
    }

    [Serializable]
    public class DangerParams
    {
        public int count = 0;
        /// <summary>Points de vie perdus par seconde de contact.</summary>
        public float damagePerSecond = 20f;
        public float minSpacing = 2.5f;
    }

    [Serializable]
    public class HostileParams
    {
        public int count = 0;
        /// <summary>Vitesse en chasse, en fraction de la vitesse maximale de la créature.</summary>
        public float speedRatio = 0.8f;
        /// <summary>Vitesse d'errance, en fraction de la vitesse de chasse.</summary>
        public float wanderFactor = 0.5f;
        public float visionRange = 8f;
        public float visionHalfAngle = 75f;
        /// <summary>Abandon de la poursuite après tant de secondes sans voir la créature.</summary>
        public float loseSeconds = 4f;
        public float damagePerSecond = 30f;
        /// <summary>Distance minimale au départ de la créature.</summary>
        public float minSpawnDistance = 12f;
        public float minSpacing = 4f;
    }

    [Serializable]
    public class HealthParams
    {
        public bool enabled = false;
        public float initial = 100f;
    }

    [Serializable]
    public class EnergyParams
    {
        /// <summary>Énergie au départ (0..1). La faim ressentie vaut 1 - énergie.</summary>
        public float initial = 0.8f;
        /// <summary>Multiplie la dépense d'énergie de l'individu (sa vitesse de faim) dans ce niveau.</summary>
        public float drainScale = 0.25f;
        /// <summary>Plus d'énergie = mort.</summary>
        public bool lethal = true;
    }

    [Serializable]
    public class FogParams
    {
        public float cell = 0.5f;
        /// <summary>Rayon visible autour de la créature, quelle que soit son orientation (m).</summary>
        public float nearRadius = 2.5f;
        /// <summary>Portée du cône de vision (m). Négatif = celle des sens de la créature.</summary>
        public float coneRange = -1f;
        /// <summary>Demi-angle du cône (degrés). Négatif = celui des sens de la créature.</summary>
        public float coneHalfAngle = -1f;
        /// <summary>Intervalle de calcul, en secondes de simulation.</summary>
        public float updateInterval = 0.1f;
    }

    [Serializable]
    public class SuccessParams
    {
        /// <summary>Part des zones découvrables à découvrir (%).</summary>
        public float discoveredPercent = 100f;
        /// <summary>Il faut aussi avoir mangé au moins un fruit.</summary>
        public bool requireMeal = false;
    }

    [Serializable]
    public class LevelRules
    {
        /// <summary>Le premier fruit mangé révèle toute la carte (niveau 1).</summary>
        public bool revealAllOnMeal = false;
        /// <summary>Départ près d'un coin, dos tourné, plante dans ce coin masqué (niveau 1).</summary>
        public bool hiddenCornerPlant = false;
    }

    [Serializable]
    public class SpawnParams
    {
        /// <summary>Distance minimale entre le départ et tout obstacle (m).</summary>
        public float clearance = 2f;
        /// <summary>Distance minimale entre le départ et les plantes et dangers (m).</summary>
        public float itemDistance = 3f;
    }
}

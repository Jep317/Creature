# Creature

Jeu de composition de comportements : le joueur compose l'intelligence d'une créature,
lance la simulation et observe. Inspiré de Rodney Brooks (comportements parallèles,
inhibition, suppression, modulation).

Unity 6.3 LTS (6000.3.29f1), URP.

## Lancer

1. Ouvrir le projet dans Unity Hub.
2. Appuyer sur Play dans n'importe quelle scène (même vide) : l'arène, la créature et l'interface
   sont créées automatiquement.

Commandes : espace = pause, clic droit + glisser = tourner la caméra, molette = zoom.

## Architecture (P0a)

- `Scripts/Brain` : noyau C# pur, sans Unity. Graphe de nœuds (perception, condition, logique,
  action), comportements en parallèle, liens entre comportements, fusion locale par canal.
- `Resources/Behaviors/*.json` : les comportements préconstruits, en données.
- `Resources/Presets/*.json` : trois architectures de départ (subsomption, schémas moteurs,
  sélection d'action), modifiables.
- `Scripts/Simulation` : monde, corps, capteurs, couche motrice, locomotion bipède simplifiée
  (interchangeable), boucle de simulation déterministe.
- `Scripts/UI` : interface provisoire.
